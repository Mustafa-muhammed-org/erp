-- 55_dispatch_and_goods_receipt.sql
-- Adds warehouse dispatch branch metadata and 4-stage purchase inbound receiving tables.

ALTER TABLE IF EXISTS warehouse_dispatch_orders
    ADD COLUMN IF NOT EXISTS branch_id UUID NULL;

CREATE INDEX IF NOT EXISTS ix_warehouse_dispatch_orders_tenant_wh_status
    ON warehouse_dispatch_orders (tenant_id, warehouse_id, status);

ALTER TABLE IF EXISTS purchase_bills
    ADD COLUMN IF NOT EXISTS receiving_status VARCHAR(40) NOT NULL DEFAULT 'RECEIVED',
    ADD COLUMN IF NOT EXISTS goods_receipt_id UUID NULL,
    ADD COLUMN IF NOT EXISTS has_receiving_discrepancy BOOLEAN NOT NULL DEFAULT FALSE;

CREATE INDEX IF NOT EXISTS ix_purchase_bills_tenant_receiving
    ON purchase_bills (tenant_id, target_warehouse_id, receiving_status);

CREATE TABLE IF NOT EXISTS goods_receipt_orders (
    id UUID PRIMARY KEY,
    tenant_id UUID NOT NULL,
    branch_id UUID NULL,
    warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    purchase_bill_id UUID NULL REFERENCES purchase_bills(id) ON DELETE RESTRICT,
    receipt_number VARCHAR(50) NOT NULL,
    source_type VARCHAR(40) NOT NULL DEFAULT 'PURCHASE_BILL',
    source_reference VARCHAR(100) NOT NULL,
    supplier_name VARCHAR(200) NOT NULL,
    status VARCHAR(35) NOT NULL DEFAULT 'PENDING_RECEIPT'
        CHECK (status IN ('PENDING_RECEIPT', 'RECEIVED', 'CANCELLED')),
    has_discrepancy BOOLEAN NOT NULL DEFAULT FALSE,
    notes TEXT NULL,
    created_by_name VARCHAR(150) NOT NULL DEFAULT 'System',
    received_by_user_id UUID NULL,
    received_by_name VARCHAR(150) NULL,
    received_at_utc TIMESTAMPTZ NULL,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_goods_receipts_tenant_number UNIQUE (tenant_id, receipt_number)
);

CREATE INDEX IF NOT EXISTS ix_goods_receipt_orders_tenant_wh_status
    ON goods_receipt_orders (tenant_id, warehouse_id, status);

CREATE INDEX IF NOT EXISTS ix_goods_receipt_orders_tenant_bill
    ON goods_receipt_orders (tenant_id, purchase_bill_id);

CREATE INDEX IF NOT EXISTS ix_goods_receipt_orders_tenant_created
    ON goods_receipt_orders (tenant_id, created_at_utc DESC);

CREATE TABLE IF NOT EXISTS goods_receipt_order_items (
    id UUID PRIMARY KEY,
    tenant_id UUID NOT NULL,
    goods_receipt_order_id UUID NOT NULL REFERENCES goods_receipt_orders(id) ON DELETE RESTRICT,
    purchase_bill_item_id UUID NULL,
    product_id UUID NOT NULL REFERENCES products(id) ON DELETE RESTRICT,
    ordered_quantity NUMERIC(18, 4) NOT NULL CHECK (ordered_quantity > 0),
    received_quantity NUMERIC(18, 4) NULL CHECK (received_quantity IS NULL OR received_quantity >= 0),
    discrepancy_quantity NUMERIC(18, 4) NOT NULL DEFAULT 0.0000,
    unit_cost NUMERIC(18, 4) NOT NULL DEFAULT 0.0000,
    shelf_location VARCHAR(80) NULL,
    serial_numbers_json JSONB NULL,
    requires_serial_number BOOLEAN NOT NULL DEFAULT FALSE,
    warranty_months INTEGER NOT NULL DEFAULT 0,
    notes TEXT NULL
);

CREATE INDEX IF NOT EXISTS ix_goods_receipt_items_tenant_order
    ON goods_receipt_order_items (tenant_id, goods_receipt_order_id);

CREATE INDEX IF NOT EXISTS ix_goods_receipt_items_order_id
    ON goods_receipt_order_items (goods_receipt_order_id);
