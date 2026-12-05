-- 67_expense_category_schema.sql
-- Schema only: the part of 17_remove_seeded_expense_categories.sql that the entity model needs.
-- Script 17 is not applied (it deletes expense categories), but it was the only script that gave
-- a fresh database expense_categories.monthly_budget_cap (mapped by ExpenseCategory) and a
-- nullable expense_vouchers.expense_category_id (Guid? on ExpenseVoucher). Existing databases
-- already have both from earlier boots, so this script changes nothing there.
--
-- No data is updated or deleted.

ALTER TABLE IF EXISTS expense_categories
    ADD COLUMN IF NOT EXISTS monthly_budget_cap NUMERIC(18, 4) NOT NULL DEFAULT 0.0000;

ALTER TABLE IF EXISTS expense_vouchers
    ALTER COLUMN expense_category_id DROP NOT NULL;

DO $$
DECLARE
    fk_name TEXT;
    fk_on_delete "char";
BEGIN
    IF to_regclass('expense_vouchers') IS NULL OR to_regclass('expense_categories') IS NULL THEN
        RETURN;
    END IF;

    SELECT c.conname, c.confdeltype INTO fk_name, fk_on_delete
    FROM pg_constraint c
    JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = ANY (c.conkey)
    WHERE c.conrelid = 'expense_vouchers'::regclass
      AND c.contype = 'f'
      AND a.attname = 'expense_category_id'
    LIMIT 1;

    -- Same key as existing databases: fk_expense_vouchers_expense_category_id, ON DELETE SET NULL.
    IF fk_name = 'fk_expense_vouchers_expense_category_id' AND fk_on_delete = 'n' THEN
        RETURN;
    END IF;

    IF fk_name IS NOT NULL THEN
        EXECUTE format('ALTER TABLE expense_vouchers DROP CONSTRAINT %I', fk_name);
    END IF;

    ALTER TABLE expense_vouchers
        ADD CONSTRAINT fk_expense_vouchers_expense_category_id
        FOREIGN KEY (expense_category_id) REFERENCES expense_categories(id) ON DELETE SET NULL;
END $$;
