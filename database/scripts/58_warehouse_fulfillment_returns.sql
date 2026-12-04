-- 58_warehouse_fulfillment_returns.sql
-- Adds pre-dispatch invoice/order cancellation, two-step prep & driver handover tracking,
-- live edit revision snapshots, and warehouse return receipt condition grading.

ALTER TABLE IF EXISTS sales_invoices
    ADD COLUMN IF NOT EXISTS status VARCHAR(30) NOT NULL DEFAULT 'ACTIVE',
    ADD COLUMN IF NOT EXISTS cancelled_at TIMESTAMPTZ NULL,
    ADD COLUMN IF NOT EXISTS cancelled_by VARCHAR(150) NULL,
    ADD COLUMN IF NOT EXISTS cancel_reason TEXT NULL;

DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_sales_invoices_status') THEN
        ALTER TABLE sales_invoices
            ADD CONSTRAINT chk_sales_invoices_status CHECK (status IN ('ACTIVE', 'CANCELLED'));
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS ix_sales_invoices_tenant_status
    ON sales_invoices (tenant_id, status, created_at DESC);

ALTER TABLE IF EXISTS warehouse_dispatch_orders
    ADD COLUMN IF NOT EXISTS prepared_at TIMESTAMPTZ NULL,
    ADD COLUMN IF NOT EXISTS prepared_by VARCHAR(150) NULL,
    ADD COLUMN IF NOT EXISTS handed_over_at TIMESTAMPTZ NULL,
    ADD COLUMN IF NOT EXISTS handed_over_by VARCHAR(150) NULL,
    ADD COLUMN IF NOT EXISTS handover_driver_id UUID NULL,
    ADD COLUMN IF NOT EXISTS handover_driver_name VARCHAR(150) NULL,
    ADD COLUMN IF NOT EXISTS handover_reference VARCHAR(100) NULL,
    ADD COLUMN IF NOT EXISTS handover_notes TEXT NULL,
    ADD COLUMN IF NOT EXISTS cancelled_at TIMESTAMPTZ NULL,
    ADD COLUMN IF NOT EXISTS cancelled_by VARCHAR(150) NULL,
    ADD COLUMN IF NOT EXISTS cancel_reason TEXT NULL,
    ADD COLUMN IF NOT EXISTS previous_items_snapshot JSONB NULL,
    ADD COLUMN IF NOT EXISTS revision_number INTEGER NOT NULL DEFAULT 1,
    ADD COLUMN IF NOT EXISTS last_edited_at TIMESTAMPTZ NULL;

DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_warehouse_dispatch_orders_status') THEN
        ALTER TABLE warehouse_dispatch_orders
            ADD CONSTRAINT chk_warehouse_dispatch_orders_status
            CHECK (status IN ('PENDING', 'PREPARED', 'FULFILLED', 'CANCELLED'));
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS ix_warehouse_dispatch_orders_tenant_wh_status_created
    ON warehouse_dispatch_orders (tenant_id, warehouse_id, status, created_at DESC);

ALTER TABLE IF EXISTS rma_return_requests
    ADD COLUMN IF NOT EXISTS condition_grade VARCHAR(30) NULL,
    ADD COLUMN IF NOT EXISTS sellable_quantity INTEGER NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS damaged_quantity INTEGER NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS inspection_notes TEXT NULL,
    ADD COLUMN IF NOT EXISTS inspected_at TIMESTAMPTZ NULL,
    ADD COLUMN IF NOT EXISTS inspected_by VARCHAR(150) NULL;

DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_rma_return_condition_grade') THEN
        ALTER TABLE rma_return_requests
            ADD CONSTRAINT chk_rma_return_condition_grade
            CHECK (condition_grade IS NULL OR condition_grade IN ('SELLABLE', 'DAMAGED', 'PARTIAL'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_rma_return_sellable_qty') THEN
        ALTER TABLE rma_return_requests
            ADD CONSTRAINT chk_rma_return_sellable_qty CHECK (sellable_quantity >= 0);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_rma_return_damaged_qty') THEN
        ALTER TABLE rma_return_requests
            ADD CONSTRAINT chk_rma_return_damaged_qty CHECK (damaged_quantity >= 0);
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS ix_rma_return_requests_tenant_wh_decision
    ON rma_return_requests (tenant_id, warehouse_id, decision, created_at DESC);
