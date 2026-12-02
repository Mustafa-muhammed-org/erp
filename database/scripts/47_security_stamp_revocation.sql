-- ============================================================================
-- Script 47: Instant Session Revocation Security Stamps (users & tenants)
-- Adds security_stamp columns to users and tenants so deactivating a user/tenant,
-- resetting passwords, or logging out immediately invalidates all active JWTs.
-- ============================================================================

ALTER TABLE IF EXISTS users
    ADD COLUMN IF NOT EXISTS security_stamp VARCHAR(64) NOT NULL DEFAULT replace(gen_random_uuid()::text, '-', '');

ALTER TABLE IF EXISTS tenants
    ADD COLUMN IF NOT EXISTS security_stamp VARCHAR(64) NOT NULL DEFAULT replace(gen_random_uuid()::text, '-', '');
