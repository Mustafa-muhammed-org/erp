-- ============================================================================
-- Script 45: Centralized Multi-Tenant Atomic Sequences (tenant_sequences)
-- Standardizes sequential codes per tenant and ensures tenant-scoped uniques.
-- ============================================================================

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

CREATE INDEX IF NOT EXISTS ix_tenant_sequences_tenant
    ON tenant_sequences (tenant_id);

-- Keep Product.Barcode strictly optional & nullable (distinct from SKU PRD-1001)
ALTER TABLE IF EXISTS products
    ALTER COLUMN barcode DROP NOT NULL;

DROP INDEX IF EXISTS uq_products_tenant_barcode;
CREATE UNIQUE INDEX IF NOT EXISTS uq_products_tenant_barcode
    ON products (tenant_id, LOWER(barcode))
    WHERE barcode IS NOT NULL AND btrim(barcode) <> '';

-- Scope LoyaltyMemberCode uniqueness strictly per tenant so every tenant starts cleanly at LOY-1001
DROP INDEX IF EXISTS uq_customers_loyalty_member_code;
ALTER TABLE IF EXISTS customers
    DROP CONSTRAINT IF EXISTS customers_loyalty_member_code_key;

CREATE UNIQUE INDEX IF NOT EXISTS uq_customers_tenant_loyalty_member_code
    ON customers (tenant_id, UPPER(loyalty_member_code))
    WHERE tenant_id IS NOT NULL AND loyalty_member_code IS NOT NULL AND btrim(loyalty_member_code) <> '';

-- Seed existing tenants safely (never rewinding below existing numeric suffixes)
INSERT INTO tenant_sequences (id, tenant_id, entity_key, prefix, last_number, padding_length, created_at, updated_at)
SELECT
    gen_random_uuid(),
    t.id,
    'Product',
    'PRD-',
    GREATEST(1000, COALESCE((
        SELECT MAX(substring(p.sku FROM '^PRD-([0-9]+)$')::bigint)
        FROM products p
        WHERE p.tenant_id = t.id
          AND p.sku ~ '^PRD-[0-9]{1,15}$'
    ), 1000)),
    4,
    NOW(),
    NOW()
FROM tenants t
ON CONFLICT (tenant_id, entity_key) DO NOTHING;

INSERT INTO tenant_sequences (id, tenant_id, entity_key, prefix, last_number, padding_length, created_at, updated_at)
SELECT
    gen_random_uuid(),
    t.id,
    'Invoice',
    'INV-',
    GREATEST(1000, COALESCE((
        SELECT MAX(substring(si.invoice_number FROM '^INV-([0-9]+)$')::bigint)
        FROM sales_invoices si
        WHERE si.tenant_id = t.id
          AND si.invoice_number ~ '^INV-[0-9]{1,15}$'
    ), 1000)),
    4,
    NOW(),
    NOW()
FROM tenants t
ON CONFLICT (tenant_id, entity_key) DO NOTHING;

INSERT INTO tenant_sequences (id, tenant_id, entity_key, prefix, last_number, padding_length, created_at, updated_at)
SELECT
    gen_random_uuid(),
    t.id,
    'SalesReturn',
    'RTN-',
    GREATEST(1000, COALESCE((
        SELECT MAX(substring(r.rma_number FROM '^RTN-([0-9]+)$')::bigint)
        FROM rma_return_requests r
        WHERE r.tenant_id = t.id
          AND r.rma_number ~ '^RTN-[0-9]{1,15}$'
    ), 1000)),
    4,
    NOW(),
    NOW()
FROM tenants t
ON CONFLICT (tenant_id, entity_key) DO NOTHING;

INSERT INTO tenant_sequences (id, tenant_id, entity_key, prefix, last_number, padding_length, created_at, updated_at)
SELECT
    gen_random_uuid(),
    t.id,
    'Customer',
    'CUS-',
    GREATEST(1000, COALESCE((
        SELECT MAX(substring(c.code FROM '^CUS-([0-9]+)$')::bigint)
        FROM customers c
        WHERE c.tenant_id = t.id
          AND c.code ~ '^CUS-[0-9]{1,15}$'
    ), 1000)),
    4,
    NOW(),
    NOW()
FROM tenants t
ON CONFLICT (tenant_id, entity_key) DO NOTHING;

INSERT INTO tenant_sequences (id, tenant_id, entity_key, prefix, last_number, padding_length, created_at, updated_at)
SELECT
    gen_random_uuid(),
    t.id,
    'LoyaltyCard',
    'LOY-',
    GREATEST(1000, COALESCE((
        SELECT MAX(substring(c.loyalty_member_code FROM '^LOY-([0-9]+)$')::bigint)
        FROM customers c
        WHERE c.tenant_id = t.id
          AND c.loyalty_member_code ~ '^LOY-[0-9]{1,15}$'
    ), 1000)),
    4,
    NOW(),
    NOW()
FROM tenants t
ON CONFLICT (tenant_id, entity_key) DO NOTHING;

INSERT INTO tenant_sequences (id, tenant_id, entity_key, prefix, last_number, padding_length, created_at, updated_at)
SELECT
    gen_random_uuid(),
    t.id,
    'ReceiptVoucher',
    'REC-',
    GREATEST(1000, COALESCE((
        SELECT MAX(substring(tt.reference_number FROM '^REC-([0-9]+)$')::bigint)
        FROM treasury_transactions tt
        WHERE tt.tenant_id = t.id
          AND tt.reference_number ~ '^REC-[0-9]{1,15}$'
    ), 1000)),
    4,
    NOW(),
    NOW()
FROM tenants t
ON CONFLICT (tenant_id, entity_key) DO NOTHING;

INSERT INTO tenant_sequences (id, tenant_id, entity_key, prefix, last_number, padding_length, created_at, updated_at)
SELECT
    gen_random_uuid(),
    t.id,
    'PaymentVoucher',
    'PAY-',
    GREATEST(1000, COALESCE((
        SELECT MAX(substring(tt.reference_number FROM '^PAY-([0-9]+)$')::bigint)
        FROM treasury_transactions tt
        WHERE tt.tenant_id = t.id
          AND tt.reference_number ~ '^PAY-[0-9]{1,15}$'
    ), 1000)),
    4,
    NOW(),
    NOW()
FROM tenants t
ON CONFLICT (tenant_id, entity_key) DO NOTHING;

INSERT INTO tenant_sequences (id, tenant_id, entity_key, prefix, last_number, padding_length, created_at, updated_at)
SELECT
    gen_random_uuid(),
    t.id,
    'Warehouse',
    'WH-',
    GREATEST(0, COALESCE((
        SELECT MAX(substring(w.code FROM '^WH-([0-9]+)$')::bigint)
        FROM warehouses w
        WHERE w.tenant_id = t.id
          AND w.code ~ '^WH-[0-9]{1,15}$'
    ), 0)),
    2,
    NOW(),
    NOW()
FROM tenants t
ON CONFLICT (tenant_id, entity_key) DO NOTHING;

INSERT INTO tenant_sequences (id, tenant_id, entity_key, prefix, last_number, padding_length, created_at, updated_at)
SELECT
    gen_random_uuid(),
    t.id,
    'Branch',
    'BR-',
    GREATEST(0, COALESCE((
        SELECT MAX(substring(w.code FROM '^BR-([0-9]+)$')::bigint)
        FROM warehouses w
        WHERE w.tenant_id = t.id
          AND w.code ~ '^BR-[0-9]{1,15}$'
    ), 0)),
    2,
    NOW(),
    NOW()
FROM tenants t
ON CONFLICT (tenant_id, entity_key) DO NOTHING;

INSERT INTO tenant_sequences (id, tenant_id, entity_key, prefix, last_number, padding_length, created_at, updated_at)
SELECT
    gen_random_uuid(),
    t.id,
    'StockTransfer',
    'TRF-',
    GREATEST(1000, COALESCE((
        SELECT MAX(substring(sm.reference_number FROM '^TRF-([0-9]+)$')::bigint)
        FROM stock_movements sm
        WHERE sm.tenant_id = t.id
          AND sm.reference_number ~ '^TRF-[0-9]{1,15}$'
    ), 1000)),
    4,
    NOW(),
    NOW()
FROM tenants t
ON CONFLICT (tenant_id, entity_key) DO NOTHING;
