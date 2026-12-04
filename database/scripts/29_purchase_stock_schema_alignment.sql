-- ============================================================================
-- Migration 29: Purchase Bills, Warehouse Stock & Stock Movements Alignment
-- Fixes schema mismatches between legacy init scripts and EF Core entities
-- (e.g., stock_movements INT/UUID NOT NULL columns & warehouse_stock.item_id).
-- Strictly idempotent and additive for fresh and existing databases.
-- ============================================================================

-- 1. stock_movements: align with ERP.Warehouse.Api.Models.StockMovement
ALTER TABLE IF EXISTS stock_movements
    ADD COLUMN IF NOT EXISTS tenant_id UUID NULL,
    ADD COLUMN IF NOT EXISTS movement_number TEXT NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS from_warehouse_id UUID NULL,
    ADD COLUMN IF NOT EXISTS to_warehouse_id UUID NULL,
    ADD COLUMN IF NOT EXISTS reference_number TEXT NULL,
    ADD COLUMN IF NOT EXISTS reference_type VARCHAR(60) NULL,
    ADD COLUMN IF NOT EXISTS notes TEXT NULL,
    ADD COLUMN IF NOT EXISTS movement_date TIMESTAMPTZ NOT NULL DEFAULT NOW();

DO $$
DECLARE
    v_col_type TEXT;
    v_nullable TEXT;
BEGIN
    -- movement_type was INT NOT NULL in 02_create_tables.sql, but EF stores string codes (e.g. 'Inbound_Purchase')
    SELECT data_type INTO v_col_type
    FROM information_schema.columns
    WHERE table_schema = 'public' AND table_name = 'stock_movements' AND column_name = 'movement_type';

    IF v_col_type IN ('integer', 'bigint', 'smallint') THEN
        ALTER TABLE stock_movements
            ALTER COLUMN movement_type TYPE VARCHAR(50) USING movement_type::text;
    END IF;

    -- created_by was UUID NOT NULL in 02_create_tables.sql, but EF stores actor username/identifier text
    SELECT data_type INTO v_col_type
    FROM information_schema.columns
    WHERE table_schema = 'public' AND table_name = 'stock_movements' AND column_name = 'created_by';

    IF v_col_type = 'uuid' THEN
        ALTER TABLE stock_movements
            ALTER COLUMN created_by TYPE VARCHAR(150) USING created_by::text;
    END IF;

    SELECT is_nullable INTO v_nullable
    FROM information_schema.columns
    WHERE table_schema = 'public' AND table_name = 'stock_movements' AND column_name = 'created_by';
    IF v_nullable = 'NO' THEN
        ALTER TABLE stock_movements ALTER COLUMN created_by DROP NOT NULL;
    END IF;

    -- item_id & quantity moved to stock_movement_items in EF model
    SELECT is_nullable INTO v_nullable
    FROM information_schema.columns
    WHERE table_schema = 'public' AND table_name = 'stock_movements' AND column_name = 'item_id';
    IF v_nullable = 'NO' THEN
        ALTER TABLE stock_movements ALTER COLUMN item_id DROP NOT NULL;
    END IF;

    SELECT is_nullable INTO v_nullable
    FROM information_schema.columns
    WHERE table_schema = 'public' AND table_name = 'stock_movements' AND column_name = 'quantity';
    IF v_nullable = 'NO' THEN
        ALTER TABLE stock_movements ALTER COLUMN quantity DROP NOT NULL;
    END IF;
END $$;

ALTER TABLE IF EXISTS stock_movements
    DROP CONSTRAINT IF EXISTS chk_movement_qty_nonzero;

ALTER TABLE IF EXISTS stock_movements
    ADD CONSTRAINT chk_movement_qty_nonzero CHECK (quantity IS NULL OR quantity > 0);

-- 2. warehouse_stock: allow EF inserts using (warehouse_id, product_id) without legacy item_id
ALTER TABLE IF EXISTS warehouse_stock
    ADD COLUMN IF NOT EXISTS product_id UUID NULL,
    ADD COLUMN IF NOT EXISTS tenant_id UUID NULL,
    ADD COLUMN IF NOT EXISTS shelf_id UUID NULL,
    ADD COLUMN IF NOT EXISTS shelf_location VARCHAR(100) NULL,
    ADD COLUMN IF NOT EXISTS last_counted_at TIMESTAMPTZ NOT NULL DEFAULT NOW();

DO $$
DECLARE
    v_nullable TEXT;
BEGIN
    SELECT is_nullable INTO v_nullable
    FROM information_schema.columns
    WHERE table_schema = 'public' AND table_name = 'warehouse_stock' AND column_name = 'item_id';
    IF v_nullable = 'NO' THEN
        ALTER TABLE warehouse_stock ALTER COLUMN item_id DROP NOT NULL;
    END IF;

    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'warehouse_stock')
       AND NOT EXISTS (
           SELECT 1 FROM information_schema.table_constraints
           WHERE table_schema = 'public' AND table_name = 'warehouse_stock' AND constraint_name = 'uq_ws_warehouse_product'
       )
       AND NOT EXISTS (SELECT 1 FROM warehouse_stock WHERE product_id IS NULL) THEN
        ALTER TABLE warehouse_stock
            ADD CONSTRAINT uq_ws_warehouse_product UNIQUE (warehouse_id, product_id);
    END IF;
END $$;

-- 3. purchase_bills, purchase_bill_items, fifo_cost_batches, treasury_transactions, supplier_ledgers
ALTER TABLE IF EXISTS purchase_bills
    ADD COLUMN IF NOT EXISTS tenant_id UUID NULL,
    ADD COLUMN IF NOT EXISTS payment_type VARCHAR(20) NOT NULL DEFAULT 'Cash',
    ADD COLUMN IF NOT EXISTS remaining_amount NUMERIC(18, 4) NOT NULL DEFAULT 0.0000,
    ADD COLUMN IF NOT EXISTS cash_account_id UUID NULL,
    ADD COLUMN IF NOT EXISTS cancelled_at TIMESTAMPTZ NULL,
    ADD COLUMN IF NOT EXISTS cancelled_by VARCHAR(150) NULL,
    ADD COLUMN IF NOT EXISTS cancel_reason VARCHAR(500) NULL;

ALTER TABLE IF EXISTS purchase_bill_items
    ADD COLUMN IF NOT EXISTS tenant_id UUID NULL;

ALTER TABLE IF EXISTS fifo_cost_batches
    ADD COLUMN IF NOT EXISTS tenant_id UUID NULL;

ALTER TABLE IF EXISTS supplier_ledgers
    ADD COLUMN IF NOT EXISTS tenant_id UUID NULL;

ALTER TABLE IF EXISTS treasury_transactions
    ADD COLUMN IF NOT EXISTS purchase_bill_id UUID NULL,
    ADD COLUMN IF NOT EXISTS supplier_id UUID NULL,
    ADD COLUMN IF NOT EXISTS party_name VARCHAR(200) NULL,
    ADD COLUMN IF NOT EXISTS voucher_date TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    ADD COLUMN IF NOT EXISTS transfer_group_id UUID NULL;

DO $$
DECLARE
    v_col_type TEXT;
BEGIN
    SELECT data_type INTO v_col_type
    FROM information_schema.columns
    WHERE table_schema = 'public' AND table_name = 'purchase_bills' AND column_name = 'invoice_date';
    IF v_col_type = 'date' THEN
        ALTER TABLE purchase_bills
            ALTER COLUMN invoice_date TYPE TIMESTAMPTZ USING invoice_date::timestamptz;
    END IF;

    SELECT data_type INTO v_col_type
    FROM information_schema.columns
    WHERE table_schema = 'public' AND table_name = 'fifo_cost_batches' AND column_name = 'batch_date';
    IF v_col_type = 'date' THEN
        ALTER TABLE fifo_cost_batches
            ALTER COLUMN batch_date TYPE TIMESTAMPTZ USING batch_date::timestamptz;
    END IF;
END $$;

ALTER TABLE IF EXISTS supplier_ledgers
    DROP CONSTRAINT IF EXISTS supplier_ledgers_transaction_type_check;

ALTER TABLE IF EXISTS supplier_ledgers
    ADD CONSTRAINT supplier_ledgers_transaction_type_check
    CHECK (transaction_type IN ('PURCHASE_BILL', 'PAYMENT_VOUCHER', 'DEBIT_NOTE', 'OPENING_BALANCE', 'PURCHASE_RETURN', 'PURCHASE_CANCEL'));

-- 4. Multi-tenant scoping for suppliers.code and categories.code
ALTER TABLE IF EXISTS suppliers DROP CONSTRAINT IF EXISTS suppliers_code_key;
CREATE UNIQUE INDEX IF NOT EXISTS ux_suppliers_tenant_code ON suppliers (tenant_id, code);

ALTER TABLE IF EXISTS categories DROP CONSTRAINT IF EXISTS categories_code_key;
CREATE UNIQUE INDEX IF NOT EXISTS ux_categories_tenant_code ON categories (tenant_id, code);
