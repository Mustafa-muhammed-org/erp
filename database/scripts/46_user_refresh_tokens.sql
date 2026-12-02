-- ============================================================================
-- Script 46: Secure User Refresh Tokens (14-Day Sliding Rotation & Revocation)
-- Stores only SHA-256 token hashes; supports token family rotation and
-- immediate revocation on logout, password reset, user deactivation, or
-- tenant suspension.
-- ============================================================================

CREATE TABLE IF NOT EXISTS user_refresh_tokens (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    user_id UUID NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    tenant_id UUID NULL REFERENCES tenants(id),
    token_hash VARCHAR(128) NOT NULL,
    family_id UUID NOT NULL,
    expires_at TIMESTAMPTZ NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    revoked_at TIMESTAMPTZ NULL,
    replaced_by_hash VARCHAR(128) NULL,
    revoked_reason VARCHAR(100) NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_user_refresh_tokens_token_hash
    ON user_refresh_tokens (token_hash);

CREATE INDEX IF NOT EXISTS ix_user_refresh_tokens_tenant_user_active
    ON user_refresh_tokens (tenant_id, user_id, expires_at DESC)
    WHERE revoked_at IS NULL;

CREATE INDEX IF NOT EXISTS ix_user_refresh_tokens_user_active
    ON user_refresh_tokens (user_id, expires_at DESC)
    WHERE revoked_at IS NULL;
