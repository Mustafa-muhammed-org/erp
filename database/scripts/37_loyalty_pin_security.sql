-- Loyalty 4-digit PIN security for public portal and POS redemption
ALTER TABLE customers
    ADD COLUMN IF NOT EXISTS loyalty_pin_hash VARCHAR(255),
    ADD COLUMN IF NOT EXISTS loyalty_failed_pin_attempts INT NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS loyalty_pin_locked_until TIMESTAMPTZ;

ALTER TABLE loyalty_settings
    ADD COLUMN IF NOT EXISTS require_pin_on_pos_redemption BOOLEAN NOT NULL DEFAULT TRUE;

ALTER TABLE sales_invoices
    ALTER COLUMN created_by SET DEFAULT 'System';
