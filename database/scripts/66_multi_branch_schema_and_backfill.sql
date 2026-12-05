-- 66_multi_branch_schema_and_backfill.sql
-- Multi-branch tables and columns, then the one-time BR-01 / branch_id backfill (including stock_movements).
--
-- Moved verbatim from the inline startup DDL in backend/Program.cs (always-run block).
-- Applied once per database by SchemaScriptRunner and recorded in schema_scripts_applied.

CREATE TABLE IF NOT EXISTS branches (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    code VARCHAR(30) NOT NULL,
    name VARCHAR(150) NOT NULL,
    city VARCHAR(120) NULL,
    address VARCHAR(300) NULL,
    phone VARCHAR(50) NULL,
    default_warehouse_id UUID NULL,
    default_cash_box_id UUID NULL,
    is_main_branch BOOLEAN NOT NULL DEFAULT FALSE,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_branches_tenant_code UNIQUE (tenant_id, code)
);
CREATE INDEX IF NOT EXISTS ix_branches_tenant_active
    ON branches (tenant_id, is_active);

ALTER TABLE IF EXISTS users
    ADD COLUMN IF NOT EXISTS all_branches BOOLEAN NOT NULL DEFAULT FALSE;

CREATE TABLE IF NOT EXISTS user_branches (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    user_id UUID NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    branch_id UUID NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_user_branches_user_branch UNIQUE (user_id, branch_id)
);
CREATE INDEX IF NOT EXISTS ix_user_branches_tenant_user
    ON user_branches (tenant_id, user_id);
CREATE INDEX IF NOT EXISTS ix_user_branches_tenant_branch
    ON user_branches (tenant_id, branch_id);

ALTER TABLE IF EXISTS warehouses
    ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS location VARCHAR(255) NULL,
    ADD COLUMN IF NOT EXISTS type VARCHAR(20) NOT NULL DEFAULT 'STORE',
    ADD COLUMN IF NOT EXISTS storage_type VARCHAR(30) NOT NULL DEFAULT 'Standard',
    ADD COLUMN IF NOT EXISTS total_capacity NUMERIC(12, 2) DEFAULT 10000.00;
ALTER TABLE IF EXISTS warehouses
    DROP CONSTRAINT IF EXISTS warehouses_code_key;
DROP INDEX IF EXISTS ix_warehouses_code;
CREATE UNIQUE INDEX IF NOT EXISTS ix_warehouses_tenant_code
    ON warehouses (tenant_id, code)
    WHERE tenant_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_warehouses_tenant_branch
    ON warehouses (tenant_id, branch_id);

ALTER TABLE IF EXISTS cash_boxes
    ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS account_type VARCHAR(30) NOT NULL DEFAULT 'Cashbox',
    ADD COLUMN IF NOT EXISTS account_subtype VARCHAR(30) NULL,
    ADD COLUMN IF NOT EXISTS is_default_pos BOOLEAN NOT NULL DEFAULT FALSE,
    ADD COLUMN IF NOT EXISTS wallet_or_account_number VARCHAR(100) NULL,
    ADD COLUMN IF NOT EXISTS notes VARCHAR(500) NULL;
CREATE INDEX IF NOT EXISTS ix_cash_boxes_tenant_branch
    ON cash_boxes (tenant_id, branch_id);

ALTER TABLE IF EXISTS sales_invoices
    ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT;
CREATE INDEX IF NOT EXISTS ix_sales_invoices_tenant_branch_date
    ON sales_invoices (tenant_id, branch_id, created_at DESC);

ALTER TABLE IF EXISTS rma_return_requests
    ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT;
CREATE INDEX IF NOT EXISTS ix_rma_return_requests_tenant_branch
    ON rma_return_requests (tenant_id, branch_id);

ALTER TABLE IF EXISTS purchase_bills
    ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT;
CREATE INDEX IF NOT EXISTS ix_purchase_bills_tenant_branch_date
    ON purchase_bills (tenant_id, branch_id, invoice_date DESC);

ALTER TABLE IF EXISTS treasury_transactions
    ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT;
CREATE INDEX IF NOT EXISTS ix_treasury_transactions_tenant_branch_date
    ON treasury_transactions (tenant_id, branch_id, voucher_date DESC);

ALTER TABLE IF EXISTS stock_movements
    ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT;
CREATE INDEX IF NOT EXISTS ix_stock_movements_tenant_branch_date
    ON stock_movements (tenant_id, branch_id, movement_date DESC);

ALTER TABLE IF EXISTS cashier_shifts
    ADD COLUMN IF NOT EXISTS branch_id UUID NULL;
CREATE INDEX IF NOT EXISTS ix_cashier_shifts_tenant_branch_status
    ON cashier_shifts (tenant_id, branch_id, status);

CREATE TABLE IF NOT EXISTS stock_transfers (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    transfer_number VARCHAR(50) NOT NULL,
    from_branch_id UUID NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
    from_warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    to_branch_id UUID NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
    to_warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    status VARCHAR(24) NOT NULL DEFAULT 'InTransit'
        CHECK (status IN ('InTransit', 'Completed', 'Cancelled')),
    notes VARCHAR(500) NULL,
    dispatched_by_user_id UUID NULL,
    dispatched_by VARCHAR(150) NOT NULL DEFAULT 'System',
    dispatched_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    received_by_user_id UUID NULL,
    received_by VARCHAR(150) NULL,
    received_at_utc TIMESTAMPTZ NULL,
    cancelled_by_user_id UUID NULL,
    cancelled_by VARCHAR(150) NULL,
    cancelled_at_utc TIMESTAMPTZ NULL,
    cancel_reason VARCHAR(500) NULL,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_stock_transfers_tenant_number UNIQUE (tenant_id, transfer_number)
);
CREATE INDEX IF NOT EXISTS ix_stock_transfers_tenant_status
    ON stock_transfers (tenant_id, status, created_at_utc DESC);
CREATE INDEX IF NOT EXISTS ix_stock_transfers_from_branch
    ON stock_transfers (tenant_id, from_branch_id, status);
CREATE INDEX IF NOT EXISTS ix_stock_transfers_to_branch
    ON stock_transfers (tenant_id, to_branch_id, status);

CREATE TABLE IF NOT EXISTS stock_transfer_items (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    transfer_id UUID NOT NULL REFERENCES stock_transfers(id) ON DELETE CASCADE,
    product_id UUID NOT NULL REFERENCES products(id) ON DELETE RESTRICT,
    quantity INT NOT NULL CHECK (quantity > 0),
    unit_cost NUMERIC(18, 4) NOT NULL DEFAULT 0.0000
);
CREATE INDEX IF NOT EXISTS ix_stock_transfer_items_transfer
    ON stock_transfer_items (transfer_id);

CREATE TABLE IF NOT EXISTS tenant_sequences (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    entity_key VARCHAR(64) NOT NULL,
    prefix VARCHAR(16) NOT NULL,
    last_number BIGINT NOT NULL DEFAULT 0 CHECK (last_number >= 0),
    padding_length INTEGER NOT NULL DEFAULT 4 CHECK (padding_length BETWEEN 1 AND 12),
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_tenant_sequences_tenant_entity
    ON tenant_sequences (tenant_id, entity_key);

INSERT INTO branches (
    id, tenant_id, code, name, default_warehouse_id, default_cash_box_id, is_main_branch, is_active, created_at_utc, updated_at_utc
)
SELECT
    gen_random_uuid(),
    t.id,
    'BR-01',
    'الفرع الرئيسي',
    (SELECT w.id FROM warehouses w WHERE w.tenant_id = t.id AND w.is_active = TRUE ORDER BY CASE WHEN UPPER(w.code) = 'WH-01' THEN 0 ELSE 1 END, w.created_at LIMIT 1),
    (SELECT cb.id FROM cash_boxes cb WHERE cb.tenant_id = t.id AND cb.is_active = TRUE ORDER BY CASE WHEN cb.is_default_pos THEN 0 ELSE 1 END, CASE WHEN UPPER(cb.code) = 'CB-01' THEN 0 ELSE 1 END, cb.created_at LIMIT 1),
    TRUE,
    TRUE,
    NOW(),
    NOW()
FROM tenants t
WHERE NOT EXISTS (
    SELECT 1 FROM branches b WHERE b.tenant_id = t.id
);

INSERT INTO tenant_sequences (id, tenant_id, entity_key, prefix, last_number, padding_length, created_at, updated_at)
SELECT gen_random_uuid(), b.tenant_id, 'Branch', 'BR-', 1, 2, NOW(), NOW()
FROM (SELECT DISTINCT tenant_id FROM branches) b
ON CONFLICT (tenant_id, entity_key) DO UPDATE
    SET last_number = GREATEST(tenant_sequences.last_number, 1),
        updated_at = NOW();

UPDATE users
SET all_branches = TRUE
WHERE tenant_id IS NOT NULL
  AND (
      UPPER(COALESCE(role::text, '')) IN ('SUPERADMIN', 'PLATFORMSUPERADMIN')
      OR UPPER(COALESCE(branch_id, '')) = 'ALL'
  );

WITH main_branches AS (
    SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
    FROM branches
    ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
)
INSERT INTO user_branches (id, tenant_id, user_id, branch_id, created_at_utc)
SELECT gen_random_uuid(), u.tenant_id, u.id, mb.main_branch_id, NOW()
FROM users u
JOIN main_branches mb ON u.tenant_id = mb.tenant_id
WHERE u.tenant_id IS NOT NULL
  AND NOT EXISTS (
      SELECT 1 FROM user_branches ub WHERE ub.user_id = u.id AND ub.branch_id = mb.main_branch_id
  );

WITH main_branches AS (
    SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
    FROM branches
    ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
)
UPDATE warehouses w
SET branch_id = mb.main_branch_id
FROM main_branches mb
WHERE w.tenant_id = mb.tenant_id AND w.branch_id IS NULL;

WITH main_branches AS (
    SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
    FROM branches
    ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
)
UPDATE cash_boxes cb
SET branch_id = COALESCE(
    (SELECT w.branch_id FROM warehouses w WHERE w.id = cb.warehouse_id LIMIT 1),
    mb.main_branch_id
)
FROM main_branches mb
WHERE cb.tenant_id = mb.tenant_id AND cb.branch_id IS NULL;

WITH main_branches AS (
    SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
    FROM branches
    ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
)
UPDATE sales_invoices si
SET branch_id = COALESCE(
    (SELECT w.branch_id FROM warehouses w WHERE w.id = si.warehouse_id LIMIT 1),
    mb.main_branch_id
)
FROM main_branches mb
WHERE si.tenant_id = mb.tenant_id AND si.branch_id IS NULL;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'rma_return_requests') THEN
        WITH main_branches AS (
            SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
            FROM branches
            ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
        )
        UPDATE rma_return_requests r
        SET branch_id = COALESCE(
            (SELECT si.branch_id FROM sales_invoices si WHERE si.id = r.invoice_id LIMIT 1),
            (SELECT w.branch_id FROM warehouses w WHERE w.id = r.warehouse_id LIMIT 1),
            mb.main_branch_id
        )
        FROM main_branches mb
        WHERE r.tenant_id = mb.tenant_id AND r.branch_id IS NULL;
    END IF;

    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'purchase_bills') THEN
        WITH main_branches AS (
            SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
            FROM branches
            ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
        )
        UPDATE purchase_bills pb
        SET branch_id = COALESCE(
            (SELECT w.branch_id FROM warehouses w WHERE w.id = pb.target_warehouse_id LIMIT 1),
            mb.main_branch_id
        )
        FROM main_branches mb
        WHERE pb.tenant_id = mb.tenant_id AND pb.branch_id IS NULL;
    END IF;

    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'treasury_transactions') THEN
        WITH main_branches AS (
            SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
            FROM branches
            ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
        )
        UPDATE treasury_transactions tt
        SET branch_id = COALESCE(
            (SELECT cb.branch_id FROM cash_boxes cb WHERE cb.id = tt.cash_box_id LIMIT 1),
            mb.main_branch_id
        )
        FROM main_branches mb
        WHERE tt.tenant_id = mb.tenant_id AND tt.branch_id IS NULL;
    END IF;

    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'cashier_shifts') THEN
        WITH main_branches AS (
            SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
            FROM branches
            ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
        )
        UPDATE cashier_shifts cs
        SET branch_id = mb.main_branch_id
        FROM main_branches mb
        WHERE cs.tenant_id = mb.tenant_id AND cs.branch_id IS NULL;
    END IF;
END $$;

DO $$
DECLARE
    has_immutable_trigger BOOLEAN := FALSE;
    has_unassigned_rows BOOLEAN := FALSE;
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'stock_movements') THEN
        SELECT EXISTS (SELECT 1 FROM stock_movements WHERE branch_id IS NULL AND tenant_id IS NOT NULL)
        INTO has_unassigned_rows;

        IF has_unassigned_rows THEN
            SELECT EXISTS (
                SELECT 1 FROM pg_trigger
                WHERE tgname = 'trg_stock_movements_immutable'
                  AND tgrelid = 'stock_movements'::regclass
                  AND tgenabled <> 'D'
            ) INTO has_immutable_trigger;

            IF has_immutable_trigger THEN
                EXECUTE 'ALTER TABLE stock_movements DISABLE TRIGGER trg_stock_movements_immutable';
            END IF;

            WITH main_branches AS (
                SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
                FROM branches
                ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
            )
            UPDATE stock_movements sm
            SET branch_id = COALESCE(
                (SELECT w.branch_id FROM warehouses w WHERE w.id = COALESCE(sm.from_warehouse_id, sm.to_warehouse_id) LIMIT 1),
                mb.main_branch_id
            )
            FROM main_branches mb
            WHERE sm.tenant_id = mb.tenant_id AND sm.branch_id IS NULL;

            IF has_immutable_trigger THEN
                EXECUTE 'ALTER TABLE stock_movements ENABLE TRIGGER trg_stock_movements_immutable';
            END IF;
        END IF;
    END IF;
END $$;
