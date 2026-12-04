-- 58_warehouse_location_type_schema.sql
-- Schema only: guarantees warehouses.location_type ('StoreInternal' | 'RealWarehouse') and its
-- CHECK constraint. Replaces the per-boot execution of script 51, whose legacy
-- "المخزن الرئيسي" / "المستودع الرئيسي" / "Main Warehouse" merge moved stock without stock
-- movements and deleted warehouses on every startup. That data cleanup is intentionally not here.
--
-- Idempotent and safe to run at every startup:
--   * the column is added only if it is missing;
--   * only when it is added for the first time, its value is set once from is_store_internal
--     (the DEFAULT 'RealWarehouse' would otherwise be wrong for internal store locations);
--   * existing location_type values are never rewritten.

DO $$
BEGIN
    IF to_regclass('warehouses') IS NULL THEN
        RETURN;
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = current_schema() AND table_name = 'warehouses' AND column_name = 'location_type'
    ) THEN
        ALTER TABLE warehouses
            ADD COLUMN location_type VARCHAR(24) NOT NULL DEFAULT 'RealWarehouse';

        IF EXISTS (
            SELECT 1 FROM information_schema.columns
            WHERE table_schema = current_schema() AND table_name = 'warehouses' AND column_name = 'is_store_internal'
        ) THEN
            UPDATE warehouses SET location_type = 'StoreInternal' WHERE is_store_internal = TRUE;
        END IF;
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'chk_warehouses_location_type' AND conrelid = to_regclass('warehouses')
    ) THEN
        ALTER TABLE warehouses
            ADD CONSTRAINT chk_warehouses_location_type
            CHECK (location_type IN ('StoreInternal', 'RealWarehouse'));
    END IF;
END $$;
