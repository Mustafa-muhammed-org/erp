-- ============================================================================
-- Migration 28: Financial Account Subtypes, Wallet/Card Number, Default POS, Notes
-- Idempotent & additive: safe for fresh and existing databases
-- ============================================================================

ALTER TABLE IF EXISTS cash_boxes
    ADD COLUMN IF NOT EXISTS account_subtype VARCHAR(30) NULL,
    ADD COLUMN IF NOT EXISTS wallet_or_account_number VARCHAR(100) NULL,
    ADD COLUMN IF NOT EXISTS is_default_pos BOOLEAN NOT NULL DEFAULT FALSE,
    ADD COLUMN IF NOT EXISTS notes VARCHAR(500) NULL;

CREATE INDEX IF NOT EXISTS ix_cash_boxes_tenant_default_pos
    ON cash_boxes (tenant_id, is_default_pos)
    WHERE is_default_pos = TRUE;
