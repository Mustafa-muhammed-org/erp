-- ============================================================================
-- Migration 27: Persist Physical Warehouse Dimensions & Expand Grid Bounds
-- Idempotent & additive: safe for fresh and existing databases
-- ============================================================================

ALTER TABLE IF EXISTS warehouse_floor_layouts
    ADD COLUMN IF NOT EXISTS length_meters NUMERIC(6, 2) NULL;

ALTER TABLE IF EXISTS warehouse_floor_layouts
    ADD COLUMN IF NOT EXISTS width_meters NUMERIC(6, 2) NULL;

DO $$
DECLARE
    rec RECORD;
BEGIN
    IF to_regclass('public.warehouse_floor_layouts') IS NOT NULL THEN
        FOR rec IN
            SELECT conname
            FROM pg_constraint
            WHERE conrelid = 'warehouse_floor_layouts'::regclass
              AND contype = 'c'
              AND conname NOT IN (
                  'ck_warehouse_floor_layouts_grid_cols',
                  'ck_warehouse_floor_layouts_grid_rows',
                  'ck_warehouse_floor_layouts_dimensions_positive'
              )
              AND (
                  pg_get_constraintdef(oid) ILIKE '%grid_cols%'
                  OR pg_get_constraintdef(oid) ILIKE '%grid_rows%'
              )
        LOOP
            EXECUTE format('ALTER TABLE warehouse_floor_layouts DROP CONSTRAINT IF EXISTS %I', rec.conname);
        END LOOP;
    END IF;
END $$;

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_warehouse_floor_layouts_grid_cols') THEN
        ALTER TABLE warehouse_floor_layouts
            ADD CONSTRAINT ck_warehouse_floor_layouts_grid_cols CHECK (grid_cols >= 6 AND grid_cols <= 120);
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_warehouse_floor_layouts_grid_rows') THEN
        ALTER TABLE warehouse_floor_layouts
            ADD CONSTRAINT ck_warehouse_floor_layouts_grid_rows CHECK (grid_rows >= 6 AND grid_rows <= 120);
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_warehouse_floor_layouts_dimensions_positive') THEN
        ALTER TABLE warehouse_floor_layouts
            ADD CONSTRAINT ck_warehouse_floor_layouts_dimensions_positive CHECK (
                (length_meters IS NULL OR length_meters > 0) AND
                (width_meters IS NULL OR width_meters > 0)
            );
    END IF;
END $$;
