-- Migration 53: Storekeeper Direct Warehouse Scope & Commercial Warehouse Prep Slip Sequence
-- Idempotent PostgreSQL script safe to run multiple times at startup.

CREATE TABLE IF NOT EXISTS user_warehouses (
    id UUID PRIMARY KEY,
    tenant_id UUID NULL,
    user_id UUID NOT NULL,
    warehouse_id UUID NOT NULL,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_user_warehouses_user_wh UNIQUE (user_id, warehouse_id)
);

CREATE INDEX IF NOT EXISTS ix_user_warehouses_tenant_user
    ON user_warehouses (tenant_id, user_id);

CREATE INDEX IF NOT EXISTS ix_user_warehouses_tenant_wh
    ON user_warehouses (tenant_id, warehouse_id);

ALTER TABLE IF EXISTS sales_invoices
    ADD COLUMN IF NOT EXISTS daily_prep_number INTEGER NULL,
    ADD COLUMN IF NOT EXISTS prep_notes TEXT NULL;

CREATE TABLE IF NOT EXISTS branch_daily_prep_sequences (
    id UUID PRIMARY KEY,
    tenant_id UUID NULL,
    branch_id UUID NOT NULL,
    business_date DATE NOT NULL,
    last_number INTEGER NOT NULL DEFAULT 0,
    updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_branch_daily_prep_seq UNIQUE (tenant_id, branch_id, business_date)
);

CREATE INDEX IF NOT EXISTS ix_branch_daily_prep_seq_lookup
    ON branch_daily_prep_sequences (tenant_id, branch_id, business_date);
