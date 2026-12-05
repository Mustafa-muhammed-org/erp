-- ============================================================================
-- 61_operating_expenses_profitability_engine.sql
-- Operating Expenses ("Mahruqat" Overheads), Multi-Branch Cost Allocations,
-- Monthly Budgets, Recurring Links, Reversal Ledger Rules & Net Profit Engine
-- ============================================================================

-- 1. Extend expense_categories with group classification & template marker
ALTER TABLE IF EXISTS expense_categories
    ADD COLUMN IF NOT EXISTS group_type VARCHAR(30) NOT NULL DEFAULT 'Variable',
    ADD COLUMN IF NOT EXISTS is_default BOOLEAN NOT NULL DEFAULT FALSE;

UPDATE expense_categories
SET group_type = 'Fixed'
WHERE group_type = 'Variable'
  AND UPPER(code) IN ('RENT', 'SALARIES', 'UTILITIES_POWER_INTERNET', 'SOFTWARE_SUBSCRIPTIONS', 'GOVERNMENT_FEES_TAXES');

UPDATE expense_categories
SET group_type = 'Marketing'
WHERE group_type = 'Variable'
  AND UPPER(code) IN ('PAID_ADS_MARKETING', 'PRINT_MEDIA_CREATORS');

UPDATE expense_categories
SET group_type = 'HiddenLoss'
WHERE group_type = 'Variable'
  AND UPPER(code) IN ('EXPIRY_DAMAGE_LOSS', 'SHRINKAGE_VARIANCE', 'BAD_DEBTS', 'EQUIPMENT_DEPRECIATION');

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_expense_categories_group_type') THEN
        ALTER TABLE expense_categories
            ADD CONSTRAINT chk_expense_categories_group_type
            CHECK (group_type IN ('Fixed', 'Variable', 'Marketing', 'HiddenLoss'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_expense_categories_monthly_budget_cap') THEN
        ALTER TABLE expense_categories
            ADD CONSTRAINT chk_expense_categories_monthly_budget_cap
            CHECK (monthly_budget_cap >= 0);
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS ix_expense_categories_tenant_group_active
    ON expense_categories (tenant_id, group_type, is_active);

-- 2. Extend expense_vouchers with payment source, shift, reversal & linked loss refs
ALTER TABLE IF EXISTS expense_vouchers
    ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS payment_source VARCHAR(30) NOT NULL DEFAULT 'CashDrawer',
    ADD COLUMN IF NOT EXISTS shift_id VARCHAR(100) NULL,
    ADD COLUMN IF NOT EXISTS reversal_of_expense_id UUID NULL REFERENCES expense_vouchers(id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS linked_reference_type VARCHAR(50) NULL,
    ADD COLUMN IF NOT EXISTS linked_reference_id UUID NULL;

-- Backfill payment_source and normalize historical statuses safely before adding CHECK constraints
UPDATE expense_vouchers
SET status = UPPER(TRIM(COALESCE(status, 'DRAFT')))
WHERE status IS NULL OR status <> UPPER(TRIM(status));

UPDATE expense_vouchers
SET status = CASE status
    WHEN 'PENDING' THEN 'DRAFT'
    WHEN 'VOID' THEN 'VOIDED'
    ELSE status
END
WHERE status IN ('PENDING', 'VOID');

UPDATE expense_vouchers
SET payment_source = CASE
    WHEN UPPER(payment_method) IN ('BANK_TRANSFER', 'BANKTRANSFER', 'CHECK') THEN 'BankAccount'
    WHEN UPPER(payment_method) IN ('EWALLET', 'E_WALLET', 'ZAIN_CASH', 'QI_CARD') THEN 'EWallet'
    WHEN UPPER(payment_method) IN ('OWNER_LOAN', 'OWNERLOAN', 'EXTERNAL') THEN 'OwnerLoan'
    ELSE 'CashDrawer'
END
WHERE payment_source = 'CashDrawer' AND UPPER(payment_method) <> 'CASH';

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_expense_vouchers_amount_positive') THEN
        BEGIN
            ALTER TABLE expense_vouchers
                ADD CONSTRAINT chk_expense_vouchers_amount_positive
                CHECK (amount > 0 AND base_currency_amount > 0 AND exchange_rate > 0);
        EXCEPTION WHEN check_violation THEN
            RAISE NOTICE 'Skipped chk_expense_vouchers_amount_positive due to historical rows';
        END;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_expense_vouchers_payment_source') THEN
        BEGIN
            ALTER TABLE expense_vouchers
                ADD CONSTRAINT chk_expense_vouchers_payment_source
                CHECK (payment_source IN ('CashDrawer', 'BankAccount', 'EWallet', 'OwnerLoan', 'External'));
        EXCEPTION WHEN check_violation THEN
            RAISE NOTICE 'Skipped chk_expense_vouchers_payment_source due to historical rows';
        END;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_expense_vouchers_status') THEN
        BEGIN
            ALTER TABLE expense_vouchers
                ADD CONSTRAINT chk_expense_vouchers_status
                CHECK (status IN ('DRAFT', 'APPROVED', 'POSTED', 'REJECTED', 'CANCELLED', 'VOIDED', 'REVERSED', 'REVERSAL'));
        EXCEPTION WHEN check_violation THEN
            RAISE NOTICE 'Skipped chk_expense_vouchers_status due to historical rows';
        END;
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS ix_expense_vouchers_tenant_branch_date
    ON expense_vouchers (tenant_id, branch_id, voucher_date DESC);

CREATE INDEX IF NOT EXISTS ix_expense_vouchers_tenant_reversal
    ON expense_vouchers (tenant_id, reversal_of_expense_id)
    WHERE reversal_of_expense_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_expense_vouchers_tenant_linked_ref
    ON expense_vouchers (tenant_id, linked_reference_type, linked_reference_id)
    WHERE linked_reference_id IS NOT NULL;

-- 3. Multi-branch expense allocations (sum of allocations = voucher amount)
CREATE TABLE IF NOT EXISTS expense_allocations (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    expense_id UUID NOT NULL REFERENCES expense_vouchers(id) ON DELETE RESTRICT,
    branch_id UUID NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
    allocated_amount NUMERIC(18, 4) NOT NULL,
    allocation_percentage NUMERIC(18, 4) NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT chk_expense_allocations_positive CHECK (allocated_amount > 0 AND allocation_percentage > 0 AND allocation_percentage <= 100),
    CONSTRAINT uq_expense_allocations_expense_branch UNIQUE (tenant_id, expense_id, branch_id)
);

CREATE INDEX IF NOT EXISTS ix_expense_allocations_tenant_branch_expense
    ON expense_allocations (tenant_id, branch_id, expense_id);

-- 4. Monthly expense budgets & threshold alerts per category and optional branch
CREATE TABLE IF NOT EXISTS expense_budgets (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT,
    category_id UUID NOT NULL REFERENCES expense_categories(id) ON DELETE RESTRICT,
    period_type VARCHAR(20) NOT NULL DEFAULT 'Monthly',
    limit_amount NUMERIC(18, 4) NOT NULL,
    warning_threshold_percent NUMERIC(18, 4) NOT NULL DEFAULT 80.0000,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT chk_expense_budgets_period CHECK (period_type IN ('Monthly')),
    CONSTRAINT chk_expense_budgets_limit CHECK (limit_amount >= 0),
    CONSTRAINT chk_expense_budgets_threshold CHECK (warning_threshold_percent > 0 AND warning_threshold_percent <= 100)
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_expense_budgets_scope
    ON expense_budgets (tenant_id, COALESCE(branch_id, '00000000-0000-0000-0000-000000000000'::uuid), category_id, period_type);

CREATE INDEX IF NOT EXISTS ix_expense_budgets_tenant_category
    ON expense_budgets (tenant_id, category_id, branch_id);

-- 5. Extend recurring_expenses with normalized category/branch/account/auto-post fields
ALTER TABLE IF EXISTS recurring_expenses
    ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS category_id UUID NULL REFERENCES expense_categories(id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS cash_box_id UUID NULL REFERENCES cash_boxes(id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS payment_source VARCHAR(30) NOT NULL DEFAULT 'CashDrawer',
    ADD COLUMN IF NOT EXISTS auto_post_enabled BOOLEAN NOT NULL DEFAULT FALSE;

UPDATE recurring_expenses
SET auto_post_enabled = TRUE
WHERE execution_mode = 'AutoPost' AND auto_post_enabled = FALSE;

CREATE INDEX IF NOT EXISTS ix_recurring_expenses_tenant_branch_cat
    ON recurring_expenses (tenant_id, branch_id, category_id);

-- 6. Database-level immutability guards on financial expense & treasury ledgers
-- Uses erp.internal_system_reset = 'active' guard matching fn_prevent_ledger_modification()
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_proc WHERE proname = 'fn_prevent_ledger_modification') THEN
        CREATE OR REPLACE FUNCTION fn_prevent_ledger_modification()
        RETURNS TRIGGER AS $fn$
        BEGIN
            IF TG_OP = 'DELETE' AND current_setting('erp.internal_system_reset', true) = 'active' THEN
                RETURN OLD;
            END IF;
            RAISE EXCEPTION 'ERR_LEDGER_IMMUTABLE'
                USING ERRCODE = 'P0001',
                      DETAIL = 'ERR_LEDGER_IMMUTABLE';
        END;
        $fn$ LANGUAGE plpgsql;
    END IF;
END $$;

DROP TRIGGER IF EXISTS trg_prevent_expense_allocations_modification ON expense_allocations;
CREATE TRIGGER trg_prevent_expense_allocations_modification
BEFORE UPDATE OR DELETE ON expense_allocations
FOR EACH ROW
EXECUTE FUNCTION fn_prevent_ledger_modification();

DROP TRIGGER IF EXISTS trg_prevent_treasury_transactions_modification ON treasury_transactions;
CREATE TRIGGER trg_prevent_treasury_transactions_modification
BEFORE UPDATE OR DELETE ON treasury_transactions
FOR EACH ROW
EXECUTE FUNCTION fn_prevent_ledger_modification();

CREATE OR REPLACE FUNCTION fn_prevent_posted_expense_voucher_mutation()
RETURNS TRIGGER AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF current_setting('erp.internal_system_reset', true) = 'active' THEN
            RETURN OLD;
        END IF;
        IF OLD.status IN ('APPROVED', 'POSTED', 'VOIDED', 'REVERSED', 'REVERSAL') THEN
            RAISE EXCEPTION 'ERR_LEDGER_IMMUTABLE'
                USING ERRCODE = 'P0001',
                      DETAIL = 'ERR_LEDGER_IMMUTABLE';
        END IF;
        RETURN OLD;
    END IF;

    -- Allow Draft -> Approved/Posted/Rejected/Cancelled mutations
    IF OLD.status IN ('DRAFT') THEN
        RETURN NEW;
    END IF;

    -- Posted vouchers are immutable except transitioning once to REVERSED/VOIDED via formal reversal
    IF OLD.status IN ('APPROVED', 'POSTED')
       AND NEW.status IN ('VOIDED', 'REVERSED')
       AND NEW.amount = OLD.amount
       AND NEW.base_currency_amount = OLD.base_currency_amount
       AND NEW.currency = OLD.currency
       AND NEW.exchange_rate = OLD.exchange_rate
       AND NEW.expense_category_id IS NOT DISTINCT FROM OLD.expense_category_id
       AND NEW.cash_box_id IS NOT DISTINCT FROM OLD.cash_box_id
       AND NEW.branch_id IS NOT DISTINCT FROM OLD.branch_id
       AND NEW.voucher_date = OLD.voucher_date THEN
        RETURN NEW;
    END IF;

    RAISE EXCEPTION 'ERR_LEDGER_IMMUTABLE'
        USING ERRCODE = 'P0001',
              DETAIL = 'ERR_LEDGER_IMMUTABLE';
END;
$$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS trg_prevent_posted_expense_voucher_mutation ON expense_vouchers;
CREATE TRIGGER trg_prevent_posted_expense_voucher_mutation
BEFORE UPDATE OR DELETE ON expense_vouchers
FOR EACH ROW
EXECUTE FUNCTION fn_prevent_posted_expense_voucher_mutation();
