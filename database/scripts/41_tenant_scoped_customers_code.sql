-- ============================================================================
-- Script 41: Make customers.code unique per tenant (tenant_id, code)
-- Fixes 23505 duplicate key on "customers_code_key" for WALK-IN-CASH across tenants
-- ============================================================================

DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM pg_constraint WHERE conname = 'customers_code_key'
    ) THEN
        ALTER TABLE customers DROP CONSTRAINT customers_code_key;
    END IF;
END $$;

DROP INDEX IF EXISTS ix_customers_code;
CREATE UNIQUE INDEX IF NOT EXISTS ix_customers_tenant_code
    ON customers (tenant_id, code)
    WHERE tenant_id IS NOT NULL;
