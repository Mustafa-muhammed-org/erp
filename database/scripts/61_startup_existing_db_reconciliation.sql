-- 61_startup_existing_db_reconciliation.sql
-- Column and table reconciliation that used to run only on existing databases at every boot.
--
-- Moved verbatim from the inline startup DDL in backend/Program.cs (existing-database branch: incremental columns, warehouse_shelves reconciliation, recurring_expenses).
-- Applied once per database by SchemaScriptRunner and recorded in schema_scripts_applied.

ALTER TABLE IF EXISTS warehouses
    ADD COLUMN IF NOT EXISTS storage_type VARCHAR(30) NOT NULL DEFAULT 'Standard';
ALTER TABLE IF EXISTS products
    ADD COLUMN IF NOT EXISTS requires_serial_number BOOLEAN NOT NULL DEFAULT FALSE,
    ADD COLUMN IF NOT EXISTS warranty_months INT NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS is_bundle BOOLEAN NOT NULL DEFAULT FALSE;
ALTER TABLE IF EXISTS customers
    ADD COLUMN IF NOT EXISTS tenant_id UUID,
    ADD COLUMN IF NOT EXISTS price_list_id UUID;
ALTER TABLE IF EXISTS users
    ADD COLUMN IF NOT EXISTS avatar_url VARCHAR(255) NULL;

CREATE TABLE IF NOT EXISTS warehouse_shelves (
    id UUID PRIMARY KEY,
    tenant_id UUID NULL,
    warehouse_id UUID NOT NULL,
    name VARCHAR(150) NOT NULL,
    code VARCHAR(50) NULL,
    notes TEXT NULL,
    max_capacity INT NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NULL
);
ALTER TABLE IF EXISTS warehouse_shelves
    ADD COLUMN IF NOT EXISTS tenant_id UUID NULL,
    ADD COLUMN IF NOT EXISTS warehouse_id UUID NULL,
    ADD COLUMN IF NOT EXISTS name VARCHAR(150) NULL,
    ADD COLUMN IF NOT EXISTS code VARCHAR(50) NULL,
    ADD COLUMN IF NOT EXISTS notes TEXT NULL,
    ADD COLUMN IF NOT EXISTS max_capacity INT NULL,
    ADD COLUMN IF NOT EXISTS is_active BOOLEAN NOT NULL DEFAULT TRUE,
    ADD COLUMN IF NOT EXISTS created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    ADD COLUMN IF NOT EXISTS updated_at TIMESTAMPTZ NULL,
    ADD COLUMN IF NOT EXISTS created_by VARCHAR(150) NULL;
DO $$
DECLARE
    col_name TEXT;
BEGIN
    FOREACH col_name IN ARRAY ARRAY['code', 'notes', 'max_capacity', 'zone', 'aisle', 'rack', 'level', 'bin_code', 'shelf_type', 'status', 'updated_at', 'created_by']
    LOOP
        IF EXISTS (
            SELECT 1 FROM information_schema.columns
            WHERE table_name = 'warehouse_shelves'
              AND column_name = col_name
              AND is_nullable = 'NO'
        ) THEN
            EXECUTE format('ALTER TABLE warehouse_shelves ALTER COLUMN %I DROP NOT NULL', col_name);
        END IF;
    END LOOP;
END $$;
CREATE INDEX IF NOT EXISTS ix_warehouse_shelves_tenant_wh ON warehouse_shelves (tenant_id, warehouse_id);
DROP INDEX IF EXISTS ux_warehouse_shelves_tenant_wh_code;
CREATE UNIQUE INDEX IF NOT EXISTS ux_warehouse_shelves_tenant_wh_code_partial
    ON warehouse_shelves (tenant_id, warehouse_id, LOWER(code))
    WHERE code IS NOT NULL AND code <> '' AND is_active = TRUE;
ALTER TABLE IF EXISTS warehouse_stock
    ADD COLUMN IF NOT EXISTS shelf_id UUID NULL;

CREATE TABLE IF NOT EXISTS recurring_expenses (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NULL,
    title VARCHAR(200) NOT NULL,
    category VARCHAR(150) NOT NULL,
    amount NUMERIC(18, 4) NOT NULL,
    frequency VARCHAR(30) NOT NULL DEFAULT 'Monthly',
    day_of_month INT NULL,
    day_of_week INT NULL,
    interval_days INT NULL,
    next_due_date TIMESTAMPTZ NOT NULL,
    last_executed_date TIMESTAMPTZ NULL,
    execution_mode VARCHAR(30) NOT NULL DEFAULT 'RemindAndConfirm',
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    is_deleted BOOLEAN NOT NULL DEFAULT FALSE,
    notes VARCHAR(1000) NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS ix_recurring_expenses_tenant_due
    ON recurring_expenses (tenant_id, is_active, is_deleted, next_due_date);
