-- 51_warehouse_location_type_and_legacy_cleanup.sql
-- Adds strict LocationType ('StoreInternal' | 'RealWarehouse') and safely cleans up
-- legacy "المخزن الرئيسي" / "المستودع الرئيسي" / "Main Warehouse" records without losing stock or FK history.

ALTER TABLE IF EXISTS warehouses
    ADD COLUMN IF NOT EXISTS location_type VARCHAR(24) NOT NULL DEFAULT 'RealWarehouse';

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'warehouses')
       AND NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_warehouses_location_type') THEN
        ALTER TABLE warehouses
            ADD CONSTRAINT chk_warehouses_location_type
            CHECK (location_type IN ('StoreInternal', 'RealWarehouse'));
    END IF;
END $$;

UPDATE warehouses
SET location_type = CASE WHEN is_store_internal = TRUE THEN 'StoreInternal' ELSE 'RealWarehouse' END
WHERE location_type IS DISTINCT FROM (CASE WHEN is_store_internal = TRUE THEN 'StoreInternal' ELSE 'RealWarehouse' END);

DO $$
DECLARE
    rec RECORD;
    fk_rec RECORD;
    has_refs BOOLEAN;
    ref_found BOOLEAN;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'warehouses')
       OR NOT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'branches') THEN
        RETURN;
    END IF;

    -- 1. If a Main Branch has NO StoreInternal location yet, promote its legacy main warehouse row directly
    FOR rec IN
        SELECT b.id AS branch_id, b.tenant_id, b.name AS branch_name,
               (
                   SELECT w.id
                   FROM warehouses w
                   WHERE w.tenant_id = b.tenant_id
                     AND w.is_store_internal = FALSE
                     AND w.owner_branch_id IS NULL
                     AND (
                         w.id = b.default_warehouse_id
                         OR TRIM(w.name) IN ('المخزن الرئيسي', 'المستودع الرئيسي', 'Main Warehouse')
                         OR UPPER(w.code) = 'WH-01'
                     )
                   ORDER BY CASE WHEN w.id = b.default_warehouse_id THEN 0 WHEN UPPER(w.code) = 'WH-01' THEN 1 ELSE 2 END, w.created_at ASC
                   LIMIT 1
               ) AS candidate_id
        FROM branches b
        WHERE b.is_main_branch = TRUE
          AND NOT EXISTS (
              SELECT 1 FROM warehouses wi
              WHERE wi.owner_branch_id = b.id AND wi.is_store_internal = TRUE
          )
    LOOP
        IF rec.candidate_id IS NOT NULL THEN
            UPDATE warehouses
            SET is_store_internal = TRUE,
                location_type = 'StoreInternal',
                owner_branch_id = rec.branch_id,
                branch_id = rec.branch_id,
                type = 'STORE',
                name = 'مخزون ' || rec.branch_name,
                is_active = TRUE,
                updated_at = NOW()
            WHERE id = rec.candidate_id;

            UPDATE branches
            SET default_warehouse_id = rec.candidate_id,
                updated_at_utc = NOW()
            WHERE id = rec.branch_id AND (default_warehouse_id IS NULL OR default_warehouse_id <> rec.candidate_id);

            IF to_regclass('public.branch_warehouse_links') IS NOT NULL THEN
                DELETE FROM branch_warehouse_links WHERE warehouse_id = rec.candidate_id;
            END IF;
        END IF;
    END LOOP;

    -- Rename any StoreInternal warehouse that still carries a legacy "المستودع الرئيسي" / "المخزن الرئيسي" name
    UPDATE warehouses w
    SET name = 'مخزون ' || b.name,
        location_type = 'StoreInternal',
        updated_at = NOW()
    FROM branches b
    WHERE w.owner_branch_id = b.id
      AND w.is_store_internal = TRUE
      AND TRIM(w.name) IN ('المخزن الرئيسي', 'المستودع الرئيسي', 'Main Warehouse', 'مخزون المحل — ' || b.name);

    -- 2. For any remaining legacy dummy main-warehouse row when the Main Branch already has a StoreInternal warehouse:
    --    Atomically merge its warehouse_stock balances into the Main Branch's StoreInternal warehouse, then delete if
    --    free of historical references or deactivate (is_active = FALSE) if historical documents reference it.
    FOR rec IN
        SELECT w.id AS legacy_id,
               w.tenant_id,
               b.id AS main_branch_id,
               b.name AS main_branch_name,
               wi.id AS internal_id
        FROM warehouses w
        JOIN branches b ON b.tenant_id = w.tenant_id AND b.is_main_branch = TRUE
        JOIN warehouses wi ON wi.owner_branch_id = b.id AND wi.is_store_internal = TRUE AND wi.id <> w.id
        WHERE w.is_store_internal = FALSE
          AND w.owner_branch_id IS NULL
          AND (
              TRIM(w.name) IN ('المخزن الرئيسي', 'المستودع الرئيسي', 'Main Warehouse')
              OR (UPPER(w.code) = 'WH-01' AND TRIM(w.name) LIKE '%الرئيسي%')
          )
    LOOP
        IF to_regclass('public.warehouse_stock') IS NOT NULL THEN
            UPDATE warehouse_stock ws_dst
            SET quantity = ws_dst.quantity + ws_src.quantity,
                reserved_quantity = ws_dst.reserved_quantity + ws_src.reserved_quantity,
                last_counted_at = NOW()
            FROM warehouse_stock ws_src
            WHERE ws_src.warehouse_id = rec.legacy_id
              AND ws_dst.warehouse_id = rec.internal_id
              AND ws_dst.product_id = ws_src.product_id;

            UPDATE warehouse_stock ws
            SET warehouse_id = rec.internal_id,
                last_counted_at = NOW()
            WHERE ws.warehouse_id = rec.legacy_id
              AND ws.product_id IS NOT NULL
              AND NOT EXISTS (
                  SELECT 1 FROM warehouse_stock ws_exist
                  WHERE ws_exist.warehouse_id = rec.internal_id AND ws_exist.product_id = ws.product_id
              );

            DELETE FROM warehouse_stock WHERE warehouse_id = rec.legacy_id;
        END IF;

        IF to_regclass('public.branch_warehouse_links') IS NOT NULL THEN
            DELETE FROM branch_warehouse_links WHERE warehouse_id = rec.legacy_id;
        END IF;

        UPDATE branches
        SET default_warehouse_id = rec.internal_id,
            updated_at_utc = NOW()
        WHERE tenant_id = rec.tenant_id AND default_warehouse_id = rec.legacy_id;

        IF to_regclass('public.cash_boxes') IS NOT NULL THEN
            UPDATE cash_boxes
            SET warehouse_id = rec.internal_id
            WHERE tenant_id = rec.tenant_id AND warehouse_id = rec.legacy_id;
        END IF;

        has_refs := FALSE;

        -- Check all FK references to warehouses
        FOR fk_rec IN
            SELECT c.conrelid::regclass::text AS tbl_name, a.attname AS col_name
            FROM pg_constraint c
            JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = ANY(c.conkey)
            WHERE c.contype = 'f'
              AND c.confrelid = 'warehouses'::regclass
              AND c.conrelid <> 'warehouse_stock'::regclass
              AND c.conrelid <> 'branch_warehouse_links'::regclass
              AND c.conrelid <> 'branches'::regclass
              AND c.conrelid <> 'cash_boxes'::regclass
        LOOP
            EXECUTE format('SELECT EXISTS (SELECT 1 FROM %s WHERE %I = $1)', fk_rec.tbl_name, fk_rec.col_name)
                INTO ref_found
                USING rec.legacy_id;
            IF ref_found THEN
                has_refs := TRUE;
                EXIT;
            END IF;
        END LOOP;

        -- Also check non-FK UUID warehouse columns in operational ledger tables
        IF NOT has_refs THEN
            FOR fk_rec IN
                SELECT table_name, column_name
                FROM information_schema.columns
                WHERE table_schema = 'public'
                  AND table_name NOT IN ('warehouses', 'warehouse_stock', 'branch_warehouse_links', 'branches', 'cash_boxes')
                  AND data_type = 'uuid'
                  AND column_name IN ('warehouse_id', 'from_warehouse_id', 'to_warehouse_id', 'target_warehouse_id', 'source_warehouse_id', 'destination_warehouse_id')
            LOOP
                EXECUTE format('SELECT EXISTS (SELECT 1 FROM %I WHERE %I = $1)', fk_rec.table_name, fk_rec.column_name)
                    INTO ref_found
                    USING rec.legacy_id;
                IF ref_found THEN
                    has_refs := TRUE;
                    EXIT;
                END IF;
            END LOOP;
        END IF;

        IF has_refs THEN
            UPDATE warehouses
            SET is_active = FALSE,
                is_store_internal = FALSE,
                location_type = 'RealWarehouse',
                owner_branch_id = NULL,
                branch_id = NULL,
                updated_at = NOW()
            WHERE id = rec.legacy_id;
        ELSE
            DELETE FROM warehouses WHERE id = rec.legacy_id;
        END IF;
    END LOOP;
END $$;
