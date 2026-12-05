-- 65_refresh_tokens_and_otp.sql
-- user_refresh_tokens, security stamps and otp_verifications.
--
-- Moved verbatim from the inline startup DDL in backend/Program.cs (always-run block).
-- Applied once per database by SchemaScriptRunner and recorded in schema_scripts_applied.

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
ALTER TABLE IF EXISTS users
    ADD COLUMN IF NOT EXISTS security_stamp VARCHAR(64) NOT NULL DEFAULT replace(gen_random_uuid()::text, '-', ''),
    ADD COLUMN IF NOT EXISTS email_confirmed BOOLEAN NOT NULL DEFAULT TRUE;
ALTER TABLE IF EXISTS tenants
    ADD COLUMN IF NOT EXISTS security_stamp VARCHAR(64) NOT NULL DEFAULT replace(gen_random_uuid()::text, '-', '');
CREATE TABLE IF NOT EXISTS otp_verifications (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    email VARCHAR(150) NOT NULL,
    purpose VARCHAR(32) NOT NULL CHECK (purpose IN ('EmailVerification', 'PasswordReset')),
    code_hash VARCHAR(128) NOT NULL,
    expires_at_utc TIMESTAMPTZ NOT NULL,
    attempts_count INT NOT NULL DEFAULT 0 CHECK (attempts_count >= 0),
    is_used BOOLEAN NOT NULL DEFAULT FALSE,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS ix_otp_verifications_email_purpose_created
    ON otp_verifications (email, purpose, created_at_utc DESC);
CREATE INDEX IF NOT EXISTS ix_otp_verifications_active_lookup
    ON otp_verifications (email, purpose, is_used, expires_at_utc DESC)
    WHERE is_used = FALSE;
