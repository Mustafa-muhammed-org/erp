-- ============================================================================
-- Migration 25: Add zone and status columns to warehouse_shelves
-- Idempotent & additive: safe to run on both fresh and existing databases
-- ============================================================================

ALTER TABLE IF EXISTS warehouse_shelves
    ADD COLUMN IF NOT EXISTS zone   VARCHAR(100) NULL,
    ADD COLUMN IF NOT EXISTS status VARCHAR(30)  NULL DEFAULT 'Available';

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint WHERE conname = 'chk_warehouse_shelves_status'
    ) THEN
        ALTER TABLE warehouse_shelves
            ADD CONSTRAINT chk_warehouse_shelves_status
            CHECK (status IS NULL OR status IN ('Available', 'Full'));
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS ix_warehouse_shelves_tenant_wh_zone
    ON warehouse_shelves (tenant_id, warehouse_id, zone);
