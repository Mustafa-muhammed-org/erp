-- 74_treasury_transactions_cashier_shift.sql
-- Links a treasury row to the cashier shift whose drawer took the cash.
--
-- Set for cash installment collections taken while a server shift is open. A schedule item keeps
-- only one shift id, overwritten by a later partial payment, so the receipt row is the per-payment
-- record the shift's expected cash is computed from. Sales invoices and repair tickets keep their
-- own shift reference and do not set this column, so nothing is counted twice.
--
-- Additive only: existing rows keep NULL (no shift). No data is updated or deleted.
--
-- No foreign key on purpose: treasury_transactions is an append-only ledger (the trigger
-- trg_prevent_treasury_transactions_modification rejects every UPDATE). A foreign key to
-- cashier_shifts would need an UPDATE (SET NULL) or block the delete (RESTRICT) whenever shifts
-- are removed by a tenant data reset that keeps the treasury, so the ledger row keeps the id as
-- written. The column is only read to sum one shift's receipts, and shift ids are never reused.

ALTER TABLE IF EXISTS treasury_transactions ADD COLUMN IF NOT EXISTS cashier_shift_id uuid NULL;

DO $$
BEGIN
    IF to_regclass('treasury_transactions') IS NULL THEN
        RETURN;
    END IF;

    IF to_regclass('ix_treasury_transactions_tenant_cashier_shift') IS NULL THEN
        CREATE INDEX ix_treasury_transactions_tenant_cashier_shift
            ON treasury_transactions (tenant_id, cashier_shift_id)
            WHERE cashier_shift_id IS NOT NULL;
    END IF;
END $$;
