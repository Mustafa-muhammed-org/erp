-- 48_otp_verifications.sql
-- Adds EmailConfirmed tracking on users and durable 6-digit SHA-256 OTP verifications.
-- Safe and idempotent for both fresh initialization and existing databases.

ALTER TABLE IF EXISTS users
    ADD COLUMN IF NOT EXISTS email_confirmed BOOLEAN NOT NULL DEFAULT TRUE;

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
