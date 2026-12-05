-- 67_internal_store_and_branch_warehouse_links.sql
-- Store-internal stock warehouses, branch_warehouse_links and expense_vouchers.branch_id, with their one-time backfill.
--
-- Moved verbatim from the inline startup DDL in backend/Program.cs (always-run block).
-- Applied once per database by SchemaScriptRunner and recorded in schema_scripts_applied.

ALTER TABLE IF EXISTS warehouses
    ADD COLUMN IF NOT EXISTS is_store_internal BOOLEAN NOT NULL DEFAULT FALSE,
    ADD COLUMN IF NOT EXISTS owner_branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT;

CREATE UNIQUE INDEX IF NOT EXISTS ux_warehouses_owner_branch_internal
    ON warehouses (owner_branch_id)
    WHERE is_store_internal = TRUE AND owner_branch_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_warehouses_tenant_internal
    ON warehouses (tenant_id, is_store_internal, owner_branch_id);

ALTER TABLE IF EXISTS branches
    ADD COLUMN IF NOT EXISTS allow_linked_warehouse_sales BOOLEAN NOT NULL DEFAULT FALSE;

CREATE TABLE IF NOT EXISTS branch_warehouse_links (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    branch_id UUID NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
    warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_branch_warehouse_links_pair UNIQUE (branch_id, warehouse_id)
);
CREATE INDEX IF NOT EXISTS ix_branch_warehouse_links_tenant_branch
    ON branch_warehouse_links (tenant_id, branch_id);
CREATE INDEX IF NOT EXISTS ix_branch_warehouse_links_tenant_warehouse
    ON branch_warehouse_links (tenant_id, warehouse_id);

ALTER TABLE IF EXISTS expense_vouchers
    ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT;
CREATE INDEX IF NOT EXISTS ix_expense_vouchers_tenant_branch_date
    ON expense_vouchers (tenant_id, branch_id, voucher_date DESC);

UPDATE warehouses w
SET is_store_internal = TRUE,
    owner_branch_id = b.id,
    branch_id = b.id
FROM branches b
WHERE b.default_warehouse_id = w.id
  AND w.tenant_id = b.tenant_id
  AND UPPER(COALESCE(w.type, 'STORE')) = 'STORE'
  AND w.owner_branch_id IS NULL
  AND NOT EXISTS (
      SELECT 1 FROM warehouses w2
      WHERE w2.owner_branch_id = b.id AND w2.is_store_internal = TRUE
  )
  AND NOT EXISTS (
      SELECT 1 FROM branches b2
      WHERE b2.id <> b.id AND b2.default_warehouse_id = w.id
  );

WITH branches_missing_internal AS (
    SELECT b.id AS branch_id, b.tenant_id, b.code AS branch_code, b.name AS branch_name, b.address, b.city, b.phone
    FROM branches b
    WHERE b.tenant_id IS NOT NULL
      AND NOT EXISTS (
          SELECT 1 FROM warehouses w WHERE w.owner_branch_id = b.id AND w.is_store_internal = TRUE
      )
),
inserted_internal AS (
    INSERT INTO warehouses (
        id, tenant_id, branch_id, owner_branch_id, is_store_internal,
        code, name, location, contact_phone, type, storage_type, is_active, created_at, updated_at
    )
    SELECT
        gen_random_uuid(),
        bmi.tenant_id,
        bmi.branch_id,
        bmi.branch_id,
        TRUE,
        'INT-' || bmi.branch_code,
        'مخزون المحل — ' || bmi.branch_name,
        COALESCE(bmi.address, bmi.city, bmi.branch_name),
        bmi.phone,
        'STORE',
        'Standard',
        TRUE,
        NOW(),
        NOW()
    FROM branches_missing_internal bmi
    ON CONFLICT DO NOTHING
    RETURNING id, owner_branch_id
)
UPDATE branches b
SET default_warehouse_id = COALESCE(b.default_warehouse_id, ii.id)
FROM inserted_internal ii
WHERE b.id = ii.owner_branch_id
  AND b.default_warehouse_id IS NULL;

INSERT INTO branch_warehouse_links (id, tenant_id, branch_id, warehouse_id, created_at_utc)
SELECT gen_random_uuid(), w.tenant_id, w.branch_id, w.id, NOW()
FROM warehouses w
WHERE w.tenant_id IS NOT NULL
  AND w.branch_id IS NOT NULL
  AND w.is_store_internal = FALSE
ON CONFLICT (branch_id, warehouse_id) DO NOTHING;

INSERT INTO branch_warehouse_links (id, tenant_id, branch_id, warehouse_id, created_at_utc)
SELECT gen_random_uuid(), b.tenant_id, b.id, b.default_warehouse_id, NOW()
FROM branches b
JOIN warehouses w ON w.id = b.default_warehouse_id
WHERE b.tenant_id IS NOT NULL
  AND b.default_warehouse_id IS NOT NULL
  AND w.is_store_internal = FALSE
ON CONFLICT (branch_id, warehouse_id) DO NOTHING;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'expense_vouchers') THEN
        WITH main_branches AS (
            SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
            FROM branches
            ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
        )
        UPDATE expense_vouchers ev
        SET branch_id = COALESCE(
            (SELECT cb.branch_id FROM cash_boxes cb WHERE cb.id = ev.cash_box_id LIMIT 1),
            mb.main_branch_id
        )
        FROM main_branches mb
        WHERE ev.tenant_id = mb.tenant_id AND ev.branch_id IS NULL;
    END IF;
END $$;
