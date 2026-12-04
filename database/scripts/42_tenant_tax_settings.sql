-- ============================================================================
-- Script 42: Tenant-level VAT / Tax configuration (disabled by default)
-- ============================================================================
ALTER TABLE tenants
    ADD COLUMN IF NOT EXISTS is_tax_enabled BOOLEAN NOT NULL DEFAULT FALSE,
    ADD COLUMN IF NOT EXISTS tax_rate NUMERIC(5, 2) NOT NULL DEFAULT 0.00;
