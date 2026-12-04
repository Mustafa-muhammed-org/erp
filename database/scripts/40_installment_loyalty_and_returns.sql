-- Installment loyalty points policy (FreezeUntilPaid / NoPoints / Immediate) and invoice return tracking
ALTER TABLE loyalty_settings
    ADD COLUMN IF NOT EXISTS installment_points_policy VARCHAR(32) NOT NULL DEFAULT 'FreezeUntilPaid';

ALTER TABLE customers
    ADD COLUMN IF NOT EXISTS pending_loyalty_points_balance NUMERIC(18, 4) NOT NULL DEFAULT 0.0000;

ALTER TABLE loyalty_transactions
    ADD COLUMN IF NOT EXISTS status VARCHAR(32) NOT NULL DEFAULT 'Active',
    ADD COLUMN IF NOT EXISTS related_installment_plan_id UUID NULL;

ALTER TABLE sales_invoices
    ADD COLUMN IF NOT EXISTS return_status VARCHAR(32) NOT NULL DEFAULT 'NONE',
    ADD COLUMN IF NOT EXISTS returned_amount NUMERIC(18, 4) NOT NULL DEFAULT 0.0000;
