-- 56_opening_balances.sql
-- Adds dedicated Owner/Admin-only Inventory Opening Balance tables and equity offset records.

CREATE TABLE IF NOT EXISTS opening_balance_batches (
    id UUID PRIMARY KEY,
    tenant_id UUID NOT NULL,
    branch_id UUID NULL,
    warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    reference_number VARCHAR(50) NOT NULL,
    effective_date TIMESTAMPTZ NOT NULL,
    notes TEXT NULL,
    status VARCHAR(30) NOT NULL DEFAULT 'POSTED'
        CHECK (status IN ('POSTED', 'VOIDED')),
    source_mode VARCHAR(30) NOT NULL DEFAULT 'MANUAL'
        CHECK (source_mode IN ('MANUAL', 'EXCEL_IMPORT')),
    total_items_count INTEGER NOT NULL DEFAULT 0,
    total_units_count INTEGER NOT NULL DEFAULT 0,
    total_valuation NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (total_valuation >= 0),
    equity_account_code VARCHAR(80) NOT NULL DEFAULT 'OPENING_BALANCE_EQUITY',
    created_by_user_id UUID NULL,
    created_by_name VARCHAR(150) NOT NULL DEFAULT 'System',
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_opening_balance_batches_tenant_ref UNIQUE (tenant_id, reference_number)
);

CREATE INDEX IF NOT EXISTS ix_opening_balance_batches_tenant_wh_date
    ON opening_balance_batches (tenant_id, warehouse_id, effective_date DESC);

CREATE INDEX IF NOT EXISTS ix_opening_balance_batches_tenant_created
    ON opening_balance_batches (tenant_id, created_at_utc DESC);

CREATE TABLE IF NOT EXISTS opening_balance_batch_items (
    id UUID PRIMARY KEY,
    tenant_id UUID NOT NULL,
    batch_id UUID NOT NULL REFERENCES opening_balance_batches(id) ON DELETE RESTRICT,
    product_id UUID NOT NULL REFERENCES products(id) ON DELETE RESTRICT,
    warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    shelf_id UUID NULL REFERENCES warehouse_shelves(id) ON DELETE SET NULL,
    shelf_code VARCHAR(80) NULL,
    is_new_product BOOLEAN NOT NULL DEFAULT FALSE,
    quantity INTEGER NOT NULL CHECK (quantity > 0),
    previous_quantity INTEGER NOT NULL DEFAULT 0,
    previous_unit_cost NUMERIC(18, 4) NOT NULL DEFAULT 0.0000,
    unit_cost NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (unit_cost >= 0),
    resulting_weighted_cost NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (resulting_weighted_cost >= 0),
    selling_price NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (selling_price >= 0),
    line_total NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (line_total >= 0),
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS ix_opening_balance_batch_items_tenant_batch
    ON opening_balance_batch_items (tenant_id, batch_id);

CREATE INDEX IF NOT EXISTS ix_opening_balance_batch_items_batch_id
    ON opening_balance_batch_items (batch_id);

CREATE INDEX IF NOT EXISTS ix_opening_balance_batch_items_product_id
    ON opening_balance_batch_items (product_id);

CREATE TABLE IF NOT EXISTS opening_balance_equity_entries (
    id UUID PRIMARY KEY,
    tenant_id UUID NOT NULL,
    branch_id UUID NULL,
    warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    batch_id UUID NOT NULL REFERENCES opening_balance_batches(id) ON DELETE RESTRICT,
    reference_number VARCHAR(50) NOT NULL,
    account_code VARCHAR(80) NOT NULL DEFAULT 'OPENING_BALANCE_EQUITY',
    account_name VARCHAR(150) NOT NULL DEFAULT 'Opening Balance Equity',
    debit_amount NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (debit_amount >= 0),
    credit_amount NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (credit_amount >= 0),
    entry_date TIMESTAMPTZ NOT NULL,
    notes TEXT NULL,
    created_by_user_id UUID NULL,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS ix_opening_balance_equity_tenant_batch
    ON opening_balance_equity_entries (tenant_id, batch_id);

CREATE INDEX IF NOT EXISTS ix_opening_balance_equity_tenant_date
    ON opening_balance_equity_entries (tenant_id, entry_date DESC);

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_name = 'permissions') THEN
        INSERT INTO permissions (id, code, group_name, name_ar, name_en, description_ar, description_en)
        VALUES
            (gen_random_uuid(), 'inventory.opening_balance.manage', 'Inventory', 'إدارة الرصيد الافتتاحي للمخزون', 'Manage Inventory Opening Balances', 'إدخال واستيراد بضاعة أول المدة وتكلفتها مقابل حساب رأس المال الافتتاحي (للمالك والمدير العام فقط)', 'Create and import opening inventory stock balances mapped to Opening Balance Equity (Owner/Admin only)')
        ON CONFLICT (code) DO NOTHING;
    END IF;
END $$;
