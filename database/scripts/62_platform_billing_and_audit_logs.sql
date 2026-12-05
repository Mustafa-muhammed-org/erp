-- 62_platform_billing_and_audit_logs.sql
-- Tenant subscription and backup columns, platform plan/billing tables and audit_logs.
--
-- Moved verbatim from the inline startup DDL in backend/Program.cs (always-run block).
-- Applied once per database by SchemaScriptRunner and recorded in schema_scripts_applied.

ALTER TABLE IF EXISTS tenants
    ADD COLUMN IF NOT EXISTS plan_type INT NOT NULL DEFAULT 2,
    ADD COLUMN IF NOT EXISTS billing_cycle_type INT NOT NULL DEFAULT 1,
    ADD COLUMN IF NOT EXISTS subscription_expires_at TIMESTAMPTZ NULL,
    ADD COLUMN IF NOT EXISTS last_backup_at TIMESTAMPTZ NULL,
    ADD COLUMN IF NOT EXISTS ui_visibility_json jsonb NULL;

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

CREATE TABLE IF NOT EXISTS audit_logs (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NULL,
    user_id VARCHAR(100) NULL,
    username VARCHAR(200) NOT NULL DEFAULT '',
    action VARCHAR(100) NOT NULL,
    entity_name VARCHAR(100) NOT NULL,
    entity_id VARCHAR(100) NOT NULL,
    old_values JSONB NULL,
    new_values JSONB NULL,
    ip_address VARCHAR(45) NULL,
    timestamp TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
ALTER TABLE IF EXISTS audit_logs
    ADD COLUMN IF NOT EXISTS tenant_id UUID NULL,
    ADD COLUMN IF NOT EXISTS username VARCHAR(200) NULL,
    ADD COLUMN IF NOT EXISTS ip_address VARCHAR(45) NULL,
    ADD COLUMN IF NOT EXISTS timestamp TIMESTAMPTZ NOT NULL DEFAULT NOW();
ALTER TABLE IF EXISTS audit_logs DISABLE ROW LEVEL SECURITY;
ALTER TABLE IF EXISTS audit_logs ALTER COLUMN action TYPE VARCHAR(100);
ALTER TABLE IF EXISTS audit_logs ALTER COLUMN username TYPE VARCHAR(200);
CREATE INDEX IF NOT EXISTS ix_audit_logs_tenant_created ON audit_logs (tenant_id, timestamp DESC);
CREATE INDEX IF NOT EXISTS idx_audit_logs_tenant_entity ON audit_logs(tenant_id, entity_name, entity_id);
CREATE INDEX IF NOT EXISTS idx_audit_logs_timestamp ON audit_logs(timestamp DESC);
