-- ============================================================================
-- Migration 26: Interactive 2D Warehouse Floor Plan & Multi-Level Shelf Bins
-- Idempotent & additive: safe for fresh and existing databases
-- ============================================================================

CREATE TABLE IF NOT EXISTS warehouse_floor_layouts (
    id               UUID          PRIMARY KEY,
    tenant_id        UUID          NOT NULL,
    warehouse_id     UUID          NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    grid_cols        INT           NOT NULL DEFAULT 24 CHECK (grid_cols >= 8 AND grid_cols <= 64),
    grid_rows        INT           NOT NULL DEFAULT 16 CHECK (grid_rows >= 8 AND grid_rows <= 64),
    cell_size_meters NUMERIC(6, 2) NOT NULL DEFAULT 0.50 CHECK (cell_size_meters > 0),
    updated_at       TIMESTAMPTZ   NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_warehouse_floor_layouts_tenant_wh UNIQUE (tenant_id, warehouse_id)
);

CREATE INDEX IF NOT EXISTS ix_warehouse_floor_layouts_tenant_wh
    ON warehouse_floor_layouts (tenant_id, warehouse_id);

CREATE TABLE IF NOT EXISTS warehouse_floor_elements (
    id           UUID         PRIMARY KEY,
    tenant_id    UUID         NOT NULL,
    warehouse_id UUID         NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    element_type VARCHAR(30)  NOT NULL CHECK (element_type IN ('RACK', 'SHOWCASE', 'WORKBENCH', 'DOOR', 'WALL', 'AISLE_LABEL')),
    code         VARCHAR(50)  NULL,
    label        VARCHAR(150) NOT NULL,
    zone_name    VARCHAR(100) NULL,
    pos_x        INT          NOT NULL CHECK (pos_x >= 0),
    pos_y        INT          NOT NULL CHECK (pos_y >= 0),
    width_cells  INT          NOT NULL CHECK (width_cells >= 1),
    height_cells INT          NOT NULL CHECK (height_cells >= 1),
    rotation     INT          NOT NULL DEFAULT 0 CHECK (rotation IN (0, 90)),
    levels_count INT          NOT NULL DEFAULT 4 CHECK (levels_count >= 1 AND levels_count <= 20),
    is_active    BOOLEAN      NOT NULL DEFAULT TRUE,
    created_at   TIMESTAMPTZ  NOT NULL DEFAULT NOW(),
    updated_at   TIMESTAMPTZ  NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS ix_warehouse_floor_elements_tenant_wh
    ON warehouse_floor_elements (tenant_id, warehouse_id, is_active);

CREATE UNIQUE INDEX IF NOT EXISTS ux_warehouse_floor_elements_tenant_wh_code
    ON warehouse_floor_elements (tenant_id, warehouse_id, LOWER(code))
    WHERE code IS NOT NULL AND code <> '' AND is_active = TRUE;

CREATE TABLE IF NOT EXISTS warehouse_floor_bin_allocations (
    id           UUID        PRIMARY KEY,
    tenant_id    UUID        NOT NULL,
    warehouse_id UUID        NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    element_id   UUID        NOT NULL REFERENCES warehouse_floor_elements(id) ON DELETE RESTRICT,
    level_number INT         NOT NULL CHECK (level_number >= 1),
    product_id   UUID        NOT NULL REFERENCES products(id) ON DELETE RESTRICT,
    quantity     INT         NOT NULL CHECK (quantity > 0),
    updated_at   TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_warehouse_floor_bin_allocations_slot UNIQUE (warehouse_id, element_id, level_number, product_id)
);

CREATE INDEX IF NOT EXISTS ix_warehouse_floor_bins_tenant_wh_prod
    ON warehouse_floor_bin_allocations (tenant_id, warehouse_id, product_id);

CREATE INDEX IF NOT EXISTS ix_warehouse_floor_bins_tenant_elem_lvl
    ON warehouse_floor_bin_allocations (tenant_id, element_id, level_number);
