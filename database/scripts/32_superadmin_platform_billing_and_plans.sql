-- Migration 32: Super Admin platform plan pricing/feature overrides & subscription billing payment ledger

CREATE TABLE IF NOT EXISTS platform_plan_configs (
    plan_key VARCHAR(30) PRIMARY KEY,
    monthly_price_iqd NUMERIC(18, 4) NOT NULL DEFAULT 0,
    annual_price_iqd NUMERIC(18, 4) NOT NULL DEFAULT 0,
    monthly_price_usd NUMERIC(18, 4) NOT NULL DEFAULT 0,
    annual_price_usd NUMERIC(18, 4) NOT NULL DEFAULT 0,
    max_users INT NULL,
    max_warehouses INT NULL,
    max_branches INT NULL,
    monthly_ai_requests INT NOT NULL DEFAULT 0,
    included_features_json jsonb NULL,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS platform_billing_payments (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL,
    tenant_name VARCHAR(200) NOT NULL,
    plan_tier VARCHAR(30) NOT NULL,
    billing_cycle VARCHAR(20) NOT NULL DEFAULT 'Monthly',
    amount NUMERIC(18, 4) NOT NULL,
    currency VARCHAR(10) NOT NULL DEFAULT 'IQD',
    payment_method VARCHAR(30) NOT NULL DEFAULT 'Cash',
    receipt_number VARCHAR(80) NOT NULL,
    notes VARCHAR(500) NULL,
    paid_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    recorded_by VARCHAR(150) NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS ix_platform_billing_payments_tenant_paid
    ON platform_billing_payments (tenant_id, paid_at DESC);

CREATE INDEX IF NOT EXISTS ix_platform_billing_payments_paid_at
    ON platform_billing_payments (paid_at DESC);
