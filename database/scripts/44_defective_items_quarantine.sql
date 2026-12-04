-- 44_defective_items_quarantine.sql
-- Adds isolated defective_items quarantine registry so damaged/defective items are tracked outside sellable warehouse_stock.

CREATE TABLE IF NOT EXISTS defective_items (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    product_id uuid NOT NULL REFERENCES products(id) ON DELETE RESTRICT,
    warehouse_id uuid NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    rma_return_id uuid NULL REFERENCES rma_return_requests(id) ON DELETE RESTRICT,
    sku varchar(100) NOT NULL DEFAULT '',
    product_name varchar(200) NOT NULL DEFAULT '',
    serial_number varchar(120) NULL,
    source_type varchar(32) NOT NULL DEFAULT 'DIRECT_ENTRY',
    quantity integer NOT NULL CHECK (quantity > 0),
    reason text NOT NULL DEFAULT '',
    status varchar(32) NOT NULL DEFAULT 'DEFECTIVE',
    notes text NULL,
    created_by varchar(150) NOT NULL DEFAULT 'System',
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT chk_defective_items_source_type CHECK (source_type IN ('RETURN_WARRANTY', 'WAREHOUSE_DAMAGE', 'DIRECT_ENTRY')),
    CONSTRAINT chk_defective_items_status CHECK (status IN ('DEFECTIVE', 'IN_MAINTENANCE', 'SCRAPPED', 'REPAIRED_RESTOCKED'))
);

CREATE INDEX IF NOT EXISTS ix_defective_items_tenant_status_date
    ON defective_items (tenant_id, status, created_at DESC);

CREATE INDEX IF NOT EXISTS ix_defective_items_tenant_product
    ON defective_items (tenant_id, product_id);

CREATE INDEX IF NOT EXISTS ix_defective_items_rma_return
    ON defective_items (rma_return_id);
