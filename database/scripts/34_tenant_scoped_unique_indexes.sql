-- ============================================================================
-- Script 34: Ensure unique constraints are tenant-scoped (tenant_id, code/number)
-- Prevents cross-tenant collisions on WH-01 or invoice numbers.
-- ============================================================================

DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM pg_constraint WHERE conname = 'warehouses_code_key'
    ) THEN
        ALTER TABLE warehouses DROP CONSTRAINT warehouses_code_key;
    END IF;

    IF EXISTS (
        SELECT 1 FROM pg_constraint WHERE conname = 'sales_invoices_invoice_number_key'
    ) THEN
        ALTER TABLE sales_invoices DROP CONSTRAINT sales_invoices_invoice_number_key;
    END IF;
END $$;

DROP INDEX IF EXISTS ix_warehouses_code;
CREATE UNIQUE INDEX IF NOT EXISTS ix_warehouses_tenant_code
    ON warehouses (tenant_id, code)
    WHERE tenant_id IS NOT NULL;

DROP INDEX IF EXISTS ix_sales_invoices_invoice_number;
CREATE UNIQUE INDEX IF NOT EXISTS ix_sales_invoices_tenant_invoice_number
    ON sales_invoices (tenant_id, invoice_number)
    WHERE tenant_id IS NOT NULL;
