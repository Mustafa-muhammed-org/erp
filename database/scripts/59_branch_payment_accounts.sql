-- 59_branch_payment_accounts.sql
-- Each branch names the treasury account that receives each non-cash payment method.
-- Cash keeps using branches.default_cash_box_id. A sale whose method has no account
-- configured for its branch is rejected by the API instead of being routed to a guessed account.
-- Additive and idempotent: adds nullable columns and foreign keys, changes no existing rows.

ALTER TABLE IF EXISTS branches ADD COLUMN IF NOT EXISTS card_account_id UUID NULL;
ALTER TABLE IF EXISTS branches ADD COLUMN IF NOT EXISTS bank_transfer_account_id UUID NULL;
ALTER TABLE IF EXISTS branches ADD COLUMN IF NOT EXISTS zain_cash_account_id UUID NULL;
ALTER TABLE IF EXISTS branches ADD COLUMN IF NOT EXISTS qi_card_account_id UUID NULL;

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_branches_card_account') THEN
        ALTER TABLE branches ADD CONSTRAINT fk_branches_card_account
            FOREIGN KEY (card_account_id) REFERENCES cash_boxes(id) ON DELETE RESTRICT;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_branches_bank_transfer_account') THEN
        ALTER TABLE branches ADD CONSTRAINT fk_branches_bank_transfer_account
            FOREIGN KEY (bank_transfer_account_id) REFERENCES cash_boxes(id) ON DELETE RESTRICT;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_branches_zain_cash_account') THEN
        ALTER TABLE branches ADD CONSTRAINT fk_branches_zain_cash_account
            FOREIGN KEY (zain_cash_account_id) REFERENCES cash_boxes(id) ON DELETE RESTRICT;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_branches_qi_card_account') THEN
        ALTER TABLE branches ADD CONSTRAINT fk_branches_qi_card_account
            FOREIGN KEY (qi_card_account_id) REFERENCES cash_boxes(id) ON DELETE RESTRICT;
    END IF;
END $$;
