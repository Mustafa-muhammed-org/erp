-- 33_vouchers_customer_supplier_ledger.sql
-- Links treasury_transactions to customers and creates customer_ledgers for atomic receivable tracking.

ALTER TABLE IF EXISTS treasury_transactions
    ADD COLUMN IF NOT EXISTS customer_id UUID NULL REFERENCES customers(id) ON DELETE RESTRICT;

CREATE INDEX IF NOT EXISTS ix_treasury_transactions_customer_id
    ON treasury_transactions (customer_id);

CREATE TABLE IF NOT EXISTS customer_ledgers (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NULL,
    customer_id UUID NOT NULL REFERENCES customers(id) ON DELETE RESTRICT,
    transaction_type VARCHAR(50) NOT NULL CHECK (transaction_type IN ('CREDIT_SALE', 'RECEIPT_VOUCHER', 'CREDIT_NOTE', 'OPENING_BALANCE')),
    reference_id UUID NULL,
    reference_number VARCHAR(100) NOT NULL,
    debit NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (debit >= 0.0000),
    credit NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (credit >= 0.0000),
    running_balance NUMERIC(18, 4) NOT NULL DEFAULT 0.0000,
    notes TEXT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS ix_customer_ledgers_tenant_customer_date
    ON customer_ledgers (tenant_id, customer_id, created_at DESC);
