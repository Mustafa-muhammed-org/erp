-- ============================================================================
-- Script 35: Zero-Trust Tenant Privacy & Consent-Based Support Access
-- Adds strict_privacy_lock on tenants, tenant_support_tokens table,
-- and self-service password reset fields on users.
-- ============================================================================

ALTER TABLE IF EXISTS tenants
    ADD COLUMN IF NOT EXISTS strict_privacy_lock BOOLEAN NOT NULL DEFAULT true;

ALTER TABLE IF EXISTS users
    ADD COLUMN IF NOT EXISTS must_change_password BOOLEAN NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS password_reset_token_hash VARCHAR(255) NULL,
    ADD COLUMN IF NOT EXISTS password_reset_expires_at TIMESTAMPTZ NULL;

CREATE TABLE IF NOT EXISTS tenant_support_tokens (
    id UUID PRIMARY KEY,
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    code_hash VARCHAR(255) NOT NULL,
    access_mode VARCHAR(30) NOT NULL DEFAULT 'ReadOnly' CHECK (access_mode IN ('ReadOnly')),
    generated_by_user_id UUID NOT NULL,
    expires_at TIMESTAMPTZ NOT NULL,
    revoked_at TIMESTAMPTZ NULL,
    consumed_at TIMESTAMPTZ NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS ix_tenant_support_tokens_tenant_expires
    ON tenant_support_tokens (tenant_id, expires_at DESC);
