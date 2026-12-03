-- 54_stock_count_drafts.sql
-- Two-step stocktake workflow: Storekeeper counts & submits draft; Owner/Admin approves final adjustment.

CREATE TABLE IF NOT EXISTS stock_counts (
    id UUID PRIMARY KEY,
    tenant_id UUID NOT NULL,
    branch_id UUID NULL,
    warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    count_number VARCHAR(50) NOT NULL,
    status VARCHAR(30) NOT NULL DEFAULT 'PENDING_APPROVAL'
        CHECK (status IN ('DRAFT', 'PENDING_APPROVAL', 'APPROVED', 'REJECTED')),
    notes TEXT NULL,
    submitted_by_user_id UUID NULL,
    submitted_by_name VARCHAR(150) NOT NULL DEFAULT 'System',
    submitted_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    reviewed_by_user_id UUID NULL,
    reviewed_by_name VARCHAR(150) NULL,
    reviewed_at_utc TIMESTAMPTZ NULL,
    rejection_reason TEXT NULL,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_stock_counts_tenant_number UNIQUE (tenant_id, count_number)
);

CREATE INDEX IF NOT EXISTS ix_stock_counts_tenant_wh_status
    ON stock_counts (tenant_id, warehouse_id, status);

CREATE INDEX IF NOT EXISTS ix_stock_counts_tenant_created
    ON stock_counts (tenant_id, created_at_utc DESC);

CREATE TABLE IF NOT EXISTS stock_count_items (
    id UUID PRIMARY KEY,
    tenant_id UUID NOT NULL,
    stock_count_id UUID NOT NULL REFERENCES stock_counts(id) ON DELETE RESTRICT,
    product_id UUID NOT NULL REFERENCES products(id) ON DELETE RESTRICT,
    book_quantity INTEGER NOT NULL,
    counted_quantity INTEGER NOT NULL CHECK (counted_quantity >= 0),
    variance INTEGER NOT NULL,
    unit_cost NUMERIC(18, 4) NOT NULL DEFAULT 0.0000,
    variance_value NUMERIC(18, 4) NOT NULL DEFAULT 0.0000,
    notes TEXT NULL
);

CREATE INDEX IF NOT EXISTS ix_stock_count_items_tenant_count
    ON stock_count_items (tenant_id, stock_count_id);

CREATE INDEX IF NOT EXISTS ix_stock_count_items_count_id
    ON stock_count_items (stock_count_id);
