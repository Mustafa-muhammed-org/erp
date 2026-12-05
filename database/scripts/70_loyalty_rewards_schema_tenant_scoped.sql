-- 70_loyalty_rewards_schema_tenant_scoped.sql
-- Schema only: replaces 14_loyalty_rewards_store_and_digital_wallet.sql in SchemaScriptRunner.OrderedScripts.
-- Script 14 created the obsolete global unique index uq_customers_loyalty_member_code on (loyalty_member_code),
-- which fails with SqlState 23505 once multiple tenants have identical codes (such as LOY-1001 from script 45),
-- and executed unconditional UPDATEs on customers.
--
-- Idempotent and additive:
--   * ensures loyalty columns, check constraint, and reward tables/indexes exist;
--   * removes any leftover global loyalty_member_code unique index/constraint;
--   * ensures uq_customers_tenant_loyalty_member_code is scoped to (tenant_id, UPPER(loyalty_member_code));
--   * never deletes or rewrites existing customer rows.

ALTER TABLE IF EXISTS tenants
    ADD COLUMN IF NOT EXISTS logo_url VARCHAR(1000);

ALTER TABLE IF EXISTS stock_movements
    ADD COLUMN IF NOT EXISTS reference_type VARCHAR(60);

ALTER TABLE IF EXISTS customers
    ADD COLUMN IF NOT EXISTS loyalty_member_code VARCHAR(40),
    ADD COLUMN IF NOT EXISTS loyalty_card_token VARCHAR(128),
    ADD COLUMN IF NOT EXISTS normalized_phone VARCHAR(40);

DROP INDEX IF EXISTS uq_customers_loyalty_member_code;
ALTER TABLE IF EXISTS customers
    DROP CONSTRAINT IF EXISTS customers_loyalty_member_code_key;

CREATE UNIQUE INDEX IF NOT EXISTS uq_customers_tenant_loyalty_member_code
    ON customers (tenant_id, UPPER(loyalty_member_code))
    WHERE tenant_id IS NOT NULL AND loyalty_member_code IS NOT NULL AND btrim(loyalty_member_code) <> '';

CREATE UNIQUE INDEX IF NOT EXISTS uq_customers_loyalty_card_token
    ON customers(loyalty_card_token)
    WHERE loyalty_card_token IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_customers_normalized_phone
    ON customers(normalized_phone)
    WHERE normalized_phone IS NOT NULL;

DO $$
BEGIN
    IF to_regclass('loyalty_transactions') IS NOT NULL
       AND NOT EXISTS (
           SELECT 1 FROM pg_constraint
           WHERE conname = 'loyalty_transactions_type_check'
             AND conrelid = to_regclass('loyalty_transactions')
             AND pg_get_constraintdef(oid) LIKE '%Refunded%'
       ) THEN
        ALTER TABLE loyalty_transactions
            DROP CONSTRAINT IF EXISTS loyalty_transactions_type_check;
        ALTER TABLE loyalty_transactions
            ADD CONSTRAINT loyalty_transactions_type_check
            CHECK (type IN ('Earned', 'Redeemed', 'ReversedOnReturn', 'ManualAdjustment', 'Refunded'));
    END IF;
END $$;

CREATE TABLE IF NOT EXISTS loyalty_rewards (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    title VARCHAR(200) NOT NULL,
    description VARCHAR(1000),
    image_url TEXT,
    points_cost NUMERIC(18, 4) NOT NULL CHECK (points_cost > 0),
    product_id UUID REFERENCES products(id) ON DELETE SET NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    display_order INT NOT NULL DEFAULT 0,
    is_deleted BOOLEAN NOT NULL DEFAULT FALSE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP
);

CREATE INDEX IF NOT EXISTS idx_loyalty_rewards_tenant_active
    ON loyalty_rewards(tenant_id, is_active, is_deleted, display_order);

CREATE INDEX IF NOT EXISTS idx_loyalty_rewards_product
    ON loyalty_rewards(product_id)
    WHERE product_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS loyalty_redemption_vouchers (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    customer_id UUID NOT NULL REFERENCES customers(id) ON DELETE RESTRICT,
    reward_id UUID NOT NULL REFERENCES loyalty_rewards(id) ON DELETE RESTRICT,
    voucher_code VARCHAR(40) NOT NULL,
    points_spent NUMERIC(18, 4) NOT NULL CHECK (points_spent > 0),
    status VARCHAR(30) NOT NULL DEFAULT 'PendingPickup' CHECK (status IN ('PendingPickup', 'Claimed', 'Cancelled')),
    created_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    claimed_at TIMESTAMPTZ,
    claimed_by_shift_id UUID
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_loyalty_redemption_vouchers_code
    ON loyalty_redemption_vouchers(voucher_code);

CREATE INDEX IF NOT EXISTS idx_loyalty_redemption_vouchers_tenant_customer
    ON loyalty_redemption_vouchers(tenant_id, customer_id, status, created_at DESC);
