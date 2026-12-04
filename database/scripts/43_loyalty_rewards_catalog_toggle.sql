-- 43_loyalty_rewards_catalog_toggle.sql
-- Adds is_rewards_catalog_enabled to loyalty_settings (idempotent, non-destructive).

ALTER TABLE IF EXISTS loyalty_settings
    ADD COLUMN IF NOT EXISTS is_rewards_catalog_enabled boolean NOT NULL DEFAULT true;
