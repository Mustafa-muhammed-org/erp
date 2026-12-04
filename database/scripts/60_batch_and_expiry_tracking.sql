-- ============================================================================
-- 59_batch_and_expiry_tracking.sql
-- Enterprise Batch / Lot & Expiry Date Tracking (FEFO, Alerts, Disposal & Clearance)
-- Idempotent & additive schema script
-- ============================================================================

-- 1. Product-level expiry configuration
ALTER TABLE IF EXISTS products
    ADD COLUMN IF NOT EXISTS has_expiry_date BOOLEAN NOT NULL DEFAULT FALSE,
    ADD COLUMN IF NOT EXISTS default_shelf_life_days INTEGER NULL,
    ADD COLUMN IF NOT EXISTS expiry_alert_days_warning INTEGER NULL,
    ADD COLUMN IF NOT EXISTS expiry_alert_days_critical INTEGER NULL;

DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_products_shelf_life_days') THEN
        ALTER TABLE products
            ADD CONSTRAINT chk_products_shelf_life_days
            CHECK (default_shelf_life_days IS NULL OR default_shelf_life_days > 0);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_products_expiry_warning_days') THEN
        ALTER TABLE products
            ADD CONSTRAINT chk_products_expiry_warning_days
            CHECK (expiry_alert_days_warning IS NULL OR expiry_alert_days_warning >= 0);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_products_expiry_critical_days') THEN
        ALTER TABLE products
            ADD CONSTRAINT chk_products_expiry_critical_days
            CHECK (expiry_alert_days_critical IS NULL OR expiry_alert_days_critical >= 0);
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS ix_products_tenant_has_expiry
    ON products (tenant_id, has_expiry_date)
    WHERE has_expiry_date = TRUE;

-- 2. Inventory Batches / Lots
CREATE TABLE IF NOT EXISTS inventory_batches (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT,
    warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    product_id UUID NOT NULL REFERENCES products(id) ON DELETE RESTRICT,
    batch_number VARCHAR(100) NOT NULL,
    barcode VARCHAR(120) NULL,
    production_date DATE NULL,
    expiry_date DATE NOT NULL,
    initial_quantity NUMERIC(18, 4) NOT NULL CHECK (initial_quantity > 0),
    remaining_quantity NUMERIC(18, 4) NOT NULL CHECK (remaining_quantity >= 0),
    reserved_quantity NUMERIC(18, 4) NOT NULL DEFAULT 0 CHECK (reserved_quantity >= 0),
    unit_cost NUMERIC(18, 4) NOT NULL DEFAULT 0 CHECK (unit_cost >= 0),
    status VARCHAR(32) NOT NULL DEFAULT 'Active'
        CHECK (status IN ('Active', 'NearExpiry', 'Expired', 'Quarantined', 'Depleted', 'WrittenOff')),
    alert_level VARCHAR(24) NOT NULL DEFAULT 'Safe'
        CHECK (alert_level IN ('Safe', 'Warning', 'Critical', 'Expired')),
    clearance_discount_percent NUMERIC(5, 2) NULL
        CHECK (clearance_discount_percent IS NULL OR (clearance_discount_percent >= 0 AND clearance_discount_percent <= 100)),
    clearance_bundle_tag VARCHAR(100) NULL,
    source_type VARCHAR(50) NULL,
    source_id UUID NULL,
    supplier_id UUID NULL REFERENCES suppliers(id) ON DELETE RESTRICT,
    notes TEXT NULL,
    last_scanned_at TIMESTAMPTZ NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT chk_inventory_batches_reserved_not_exceed_remaining CHECK (reserved_quantity <= remaining_quantity)
);

DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'uq_inventory_batches_tenant_wh_prod_lot') THEN
        ALTER TABLE inventory_batches
            ADD CONSTRAINT uq_inventory_batches_tenant_wh_prod_lot
            UNIQUE (tenant_id, warehouse_id, product_id, batch_number);
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS ix_inventory_batches_fefo
    ON inventory_batches (tenant_id, warehouse_id, product_id, expiry_date ASC, created_at ASC);

CREATE INDEX IF NOT EXISTS ix_inventory_batches_tenant_status_expiry
    ON inventory_batches (tenant_id, status, expiry_date ASC);

CREATE INDEX IF NOT EXISTS ix_inventory_batches_tenant_alert
    ON inventory_batches (tenant_id, alert_level, expiry_date ASC);

CREATE INDEX IF NOT EXISTS ix_inventory_batches_tenant_barcode
    ON inventory_batches (tenant_id, barcode)
    WHERE barcode IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_inventory_batches_tenant_lot_number
    ON inventory_batches (tenant_id, batch_number);

-- 3. Batch Allocations (FEFO / Dispatch / Return / Transfer Traceability)
CREATE TABLE IF NOT EXISTS inventory_batch_allocations (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    batch_id UUID NOT NULL REFERENCES inventory_batches(id) ON DELETE RESTRICT,
    product_id UUID NOT NULL REFERENCES products(id) ON DELETE RESTRICT,
    warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    document_type VARCHAR(50) NOT NULL
        CHECK (document_type IN ('POS_SALE', 'SALES_INVOICE', 'DISPATCH_ORDER', 'STOCK_TRANSFER')),
    document_id UUID NOT NULL,
    document_line_id UUID NULL,
    quantity NUMERIC(18, 4) NOT NULL CHECK (quantity > 0),
    reserved_quantity NUMERIC(18, 4) NOT NULL DEFAULT 0 CHECK (reserved_quantity >= 0),
    returned_quantity NUMERIC(18, 4) NOT NULL DEFAULT 0 CHECK (returned_quantity >= 0),
    unit_cost NUMERIC(18, 4) NOT NULL DEFAULT 0 CHECK (unit_cost >= 0),
    status VARCHAR(32) NOT NULL DEFAULT 'ALLOCATED'
        CHECK (status IN ('RESERVED', 'ALLOCATED', 'RELEASED', 'RETURNED')),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_inventory_batch_allocations_doc
    ON inventory_batch_allocations (tenant_id, document_type, document_id);

CREATE INDEX IF NOT EXISTS ix_inventory_batch_allocations_batch
    ON inventory_batch_allocations (tenant_id, batch_id, status);

-- 4. Ledger & Document Batch Traceability Columns
ALTER TABLE IF EXISTS stock_movement_items
    ADD COLUMN IF NOT EXISTS batch_id UUID NULL REFERENCES inventory_batches(id) ON DELETE RESTRICT;

DO $$ BEGIN
    IF EXISTS (
        SELECT 1 FROM information_schema.tables
        WHERE table_schema = 'public' AND table_name = 'stock_movement_items'
    ) THEN
        CREATE INDEX IF NOT EXISTS ix_stock_movement_items_batch
            ON stock_movement_items (tenant_id, batch_id)
            WHERE batch_id IS NOT NULL;
    END IF;
END $$;

ALTER TABLE IF EXISTS purchase_bill_items
    ADD COLUMN IF NOT EXISTS batch_splits_json JSONB NULL;

ALTER TABLE IF EXISTS goods_receipt_order_items
    ADD COLUMN IF NOT EXISTS batch_splits_json JSONB NULL;

ALTER TABLE IF EXISTS opening_balance_batch_items
    ADD COLUMN IF NOT EXISTS inventory_batch_id UUID NULL REFERENCES inventory_batches(id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS batch_number VARCHAR(100) NULL,
    ADD COLUMN IF NOT EXISTS production_date DATE NULL,
    ADD COLUMN IF NOT EXISTS expiry_date DATE NULL;

ALTER TABLE IF EXISTS stock_transfer_items
    ADD COLUMN IF NOT EXISTS batch_id UUID NULL REFERENCES inventory_batches(id) ON DELETE RESTRICT;

ALTER TABLE IF EXISTS rma_return_requests
    ADD COLUMN IF NOT EXISTS batch_id UUID NULL REFERENCES inventory_batches(id) ON DELETE RESTRICT;

ALTER TABLE IF EXISTS purchase_return_items
    ADD COLUMN IF NOT EXISTS batch_id UUID NULL REFERENCES inventory_batches(id) ON DELETE RESTRICT;

ALTER TABLE IF EXISTS defective_items
    ADD COLUMN IF NOT EXISTS batch_id UUID NULL REFERENCES inventory_batches(id) ON DELETE RESTRICT;
