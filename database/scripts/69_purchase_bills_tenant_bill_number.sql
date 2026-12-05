-- 69_purchase_bills_tenant_bill_number.sql
-- Purchase bill numbers now come from the per-tenant sequence (tenant_sequences, entity 'PurchaseBill'),
-- so two tenants can both have PUR-1001. The old UNIQUE (bill_number) was global across tenants;
-- it is replaced by UNIQUE (tenant_id, bill_number), the same shape as sales invoices and goods receipts.
--
-- Existing bill numbers were globally unique, so the new constraint cannot fail on existing rows.
-- No data is updated or deleted.

DO $$
DECLARE
    con_name TEXT;
BEGIN
    IF to_regclass('purchase_bills') IS NULL THEN
        RETURN;
    END IF;

    -- Drop every single-column unique constraint on bill_number, whatever it was named.
    FOR con_name IN
        SELECT c.conname
        FROM pg_constraint c
        WHERE c.conrelid = 'purchase_bills'::regclass
          AND c.contype = 'u'
          AND c.conkey = ARRAY[(
              SELECT a.attnum FROM pg_attribute a
              WHERE a.attrelid = 'purchase_bills'::regclass AND a.attname = 'bill_number'
          )]::smallint[]
    LOOP
        EXECUTE format('ALTER TABLE purchase_bills DROP CONSTRAINT %I', con_name);
    END LOOP;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conrelid = 'purchase_bills'::regclass AND conname = 'uq_purchase_bills_tenant_bill_number'
    ) THEN
        ALTER TABLE purchase_bills
            ADD CONSTRAINT uq_purchase_bills_tenant_bill_number UNIQUE (tenant_id, bill_number);
    END IF;
END $$;
