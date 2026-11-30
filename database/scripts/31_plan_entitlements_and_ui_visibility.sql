-- Migration 31: Add UI visibility preferences column for tenant Store Customization
-- Keeps plan entitlement (server-authoritative) separate from personal UI visibility toggles.

ALTER TABLE IF EXISTS tenants
    ADD COLUMN IF NOT EXISTS ui_visibility_json jsonb NULL;
