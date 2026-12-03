-- 57_unified_delivery_system.sql
-- Unified Delivery System: internal drivers, pluggable external providers (Al-Waseet, Prime),
-- status history, idempotent stock return tracking, driver COD custody & settlement,
-- and PostgreSQL outbox retry queue.

-- 1. Expand sales_invoices payment_method CHECK constraint to allow COD alongside existing methods
ALTER TABLE IF EXISTS sales_invoices DROP CONSTRAINT IF EXISTS sales_invoices_payment_method_check;
ALTER TABLE IF EXISTS sales_invoices ADD CONSTRAINT sales_invoices_payment_method_check
    CHECK (payment_method IN (
        'CASH',
        'CARD',
        'CREDIT_CARD',
        'BANK_TRANSFER',
        'CREDIT',
        'INSTALLMENT',
        'CUSTOMER_ACCOUNT_DEBIT',
        'ZAIN_CASH',
        'QI_CARD',
        'ZAINCASH',
        'QICARD',
        'WALLET',
        'DIGITAL_WALLET',
        'COD'
    ));

-- Track latest delivery lifecycle state directly on sales_invoices for fast list views (optional, nullable)
ALTER TABLE IF EXISTS sales_invoices
    ADD COLUMN IF NOT EXISTS delivery_status VARCHAR(40) NULL
        CHECK (delivery_status IS NULL OR delivery_status IN (
            'pending_preparation',
            'dispatched',
            'delivered_collected',
            'postponed',
            'returned'
        ));

-- 2. Tenant-Scoped Delivery Providers Registry (Internal / External e.g. Al-Waseet, Prime)
CREATE TABLE IF NOT EXISTS delivery_providers (
    id UUID PRIMARY KEY,
    tenant_id UUID NOT NULL,
    code VARCHAR(50) NOT NULL,
    name VARCHAR(150) NOT NULL,
    provider_type VARCHAR(40) NOT NULL DEFAULT 'EXTERNAL'
        CHECK (provider_type IN ('INTERNAL', 'EXTERNAL')),
    api_base_url VARCHAR(500) NULL,
    api_key_encrypted TEXT NULL,
    merchant_id VARCHAR(120) NULL,
    webhook_secret_hash VARCHAR(128) NULL,
    region_mapping_json JSONB NOT NULL DEFAULT '{}'::jsonb,
    default_fee NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (default_fee >= 0),
    is_sandbox BOOLEAN NOT NULL DEFAULT TRUE,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_delivery_providers_tenant_code UNIQUE (tenant_id, code)
);

CREATE INDEX IF NOT EXISTS ix_delivery_providers_tenant_active
    ON delivery_providers (tenant_id, is_active);

-- 3. Driver / Provider COD Settlements Ledger Table (created before delivery_shipments for FK)
CREATE TABLE IF NOT EXISTS driver_cod_settlements (
    id UUID PRIMARY KEY,
    tenant_id UUID NOT NULL,
    branch_id UUID NULL,
    settlement_number VARCHAR(50) NOT NULL,
    driver_user_id UUID NULL REFERENCES users(id) ON DELETE RESTRICT,
    provider_id UUID NULL REFERENCES delivery_providers(id) ON DELETE RESTRICT,
    cash_box_id UUID NOT NULL REFERENCES cash_boxes(id) ON DELETE RESTRICT,
    currency VARCHAR(10) NOT NULL DEFAULT 'IQD',
    shipments_count INTEGER NOT NULL CHECK (shipments_count > 0),
    gross_cod_amount NUMERIC(18, 4) NOT NULL CHECK (gross_cod_amount >= 0),
    delivery_fee_deducted NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (delivery_fee_deducted >= 0),
    net_settled_amount NUMERIC(18, 4) NOT NULL CHECK (net_settled_amount >= 0),
    treasury_transaction_id UUID NULL REFERENCES treasury_transactions(id) ON DELETE RESTRICT,
    settled_by_user_id UUID NULL,
    settled_by_name VARCHAR(150) NOT NULL DEFAULT 'System',
    notes TEXT NULL,
    settled_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_driver_cod_settlements_tenant_num UNIQUE (tenant_id, settlement_number)
);

CREATE INDEX IF NOT EXISTS ix_driver_cod_settlements_tenant_date
    ON driver_cod_settlements (tenant_id, settled_at_utc DESC);

CREATE INDEX IF NOT EXISTS ix_driver_cod_settlements_driver
    ON driver_cod_settlements (tenant_id, driver_user_id);

-- 4. Unified Delivery Shipments (Covers POS / Sales Invoices / Online Store Orders)
CREATE TABLE IF NOT EXISTS delivery_shipments (
    id UUID PRIMARY KEY,
    tenant_id UUID NOT NULL,
    branch_id UUID NULL,
    warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    return_warehouse_id UUID NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    shipment_number VARCHAR(50) NOT NULL,
    sales_invoice_id UUID NULL REFERENCES sales_invoices(id) ON DELETE RESTRICT,
    invoice_number VARCHAR(100) NULL,
    source_channel VARCHAR(30) NOT NULL DEFAULT 'INVOICE'
        CHECK (source_channel IN ('POS', 'INVOICE', 'ONLINE_STORE')),
    source_order_reference VARCHAR(100) NULL,
    delivery_mode VARCHAR(30) NOT NULL
        CHECK (delivery_mode IN ('INTERNAL_DRIVER', 'EXTERNAL_PROVIDER')),
    driver_user_id UUID NULL REFERENCES users(id) ON DELETE RESTRICT,
    driver_name VARCHAR(150) NULL,
    provider_id UUID NULL REFERENCES delivery_providers(id) ON DELETE RESTRICT,
    provider_code VARCHAR(50) NULL,
    external_tracking_number VARCHAR(120) NULL,
    external_order_id VARCHAR(120) NULL,
    customer_id UUID NULL REFERENCES customers(id) ON DELETE RESTRICT,
    customer_name VARCHAR(200) NOT NULL,
    primary_phone VARCHAR(50) NOT NULL,
    secondary_phone VARCHAR(50) NULL,
    governorate VARCHAR(120) NOT NULL,
    district VARCHAR(120) NULL,
    address TEXT NOT NULL,
    nearest_landmark VARCHAR(250) NULL,
    delivery_notes TEXT NULL,
    currency VARCHAR(10) NOT NULL DEFAULT 'IQD',
    items_subtotal NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (items_subtotal >= 0),
    delivery_fee NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (delivery_fee >= 0),
    fee_bearer VARCHAR(20) NOT NULL DEFAULT 'CUSTOMER'
        CHECK (fee_bearer IN ('CUSTOMER', 'FREE', 'MERCHANT')),
    cod_amount NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (cod_amount >= 0),
    cod_collected_amount NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (cod_collected_amount >= 0),
    status VARCHAR(40) NOT NULL DEFAULT 'pending_preparation'
        CHECK (status IN (
            'pending_preparation',
            'dispatched',
            'delivered_collected',
            'postponed',
            'returned'
        )),
    postponed_reason TEXT NULL,
    return_reason TEXT NULL,
    stock_returned BOOLEAN NOT NULL DEFAULT FALSE,
    return_stock_movement_id UUID NULL REFERENCES stock_movements(id) ON DELETE RESTRICT,
    stock_returned_at_utc TIMESTAMPTZ NULL,
    stock_returned_by VARCHAR(150) NULL,
    cod_collected_at_utc TIMESTAMPTZ NULL,
    cod_collected_by_user_id UUID NULL,
    cod_settled BOOLEAN NOT NULL DEFAULT FALSE,
    cod_settlement_id UUID NULL REFERENCES driver_cod_settlements(id) ON DELETE RESTRICT,
    cod_settled_at_utc TIMESTAMPTZ NULL,
    dispatched_at_utc TIMESTAMPTZ NULL,
    delivered_at_utc TIMESTAMPTZ NULL,
    returned_at_utc TIMESTAMPTZ NULL,
    created_by_user_id UUID NULL,
    created_by_name VARCHAR(150) NOT NULL DEFAULT 'System',
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_delivery_shipments_tenant_num UNIQUE (tenant_id, shipment_number)
);

CREATE INDEX IF NOT EXISTS ix_delivery_shipments_tenant_status
    ON delivery_shipments (tenant_id, status, created_at_utc DESC);

CREATE INDEX IF NOT EXISTS ix_delivery_shipments_driver_status
    ON delivery_shipments (tenant_id, driver_user_id, status);

CREATE INDEX IF NOT EXISTS ix_delivery_shipments_invoice
    ON delivery_shipments (tenant_id, sales_invoice_id);

CREATE INDEX IF NOT EXISTS ix_delivery_shipments_tracking
    ON delivery_shipments (provider_code, external_tracking_number)
    WHERE external_tracking_number IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_delivery_shipments_unsettled_cod
    ON delivery_shipments (tenant_id, driver_user_id, cod_settled)
    WHERE status = 'delivered_collected' AND cod_settled = FALSE;

-- 5. Shipment Item Snapshots (No cost price / profit fields exposed to drivers)
CREATE TABLE IF NOT EXISTS delivery_shipment_items (
    id UUID PRIMARY KEY,
    tenant_id UUID NOT NULL,
    shipment_id UUID NOT NULL REFERENCES delivery_shipments(id) ON DELETE RESTRICT,
    product_id UUID NULL REFERENCES products(id) ON DELETE RESTRICT,
    product_name VARCHAR(250) NOT NULL,
    sku VARCHAR(100) NULL,
    quantity INTEGER NOT NULL CHECK (quantity > 0),
    unit_price NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (unit_price >= 0),
    line_total NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (line_total >= 0)
);

CREATE INDEX IF NOT EXISTS ix_delivery_shipment_items_tenant_shipment
    ON delivery_shipment_items (tenant_id, shipment_id);

-- 6. Immutable Delivery Status Audit Logs + Webhook Event Deduplication
CREATE TABLE IF NOT EXISTS delivery_status_logs (
    id UUID PRIMARY KEY,
    tenant_id UUID NOT NULL,
    shipment_id UUID NOT NULL REFERENCES delivery_shipments(id) ON DELETE RESTRICT,
    previous_status VARCHAR(40) NULL,
    new_status VARCHAR(40) NOT NULL
        CHECK (new_status IN (
            'pending_preparation',
            'dispatched',
            'delivered_collected',
            'postponed',
            'returned'
        )),
    source VARCHAR(40) NOT NULL
        CHECK (source IN ('SYSTEM', 'STAFF', 'DRIVER', 'WEBHOOK', 'POLLING')),
    provider_event_id VARCHAR(150) NULL,
    actor_user_id UUID NULL,
    actor_name VARCHAR(150) NOT NULL DEFAULT 'System',
    notes TEXT NULL,
    raw_payload_json JSONB NULL,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_delivery_status_logs_provider_event UNIQUE (tenant_id, shipment_id, provider_event_id)
);

CREATE INDEX IF NOT EXISTS ix_delivery_status_logs_tenant_shipment
    ON delivery_status_logs (tenant_id, shipment_id, created_at_utc DESC);

-- 7. Reliable PostgreSQL Outbox for External Provider Dispatch & Polling Retries
CREATE TABLE IF NOT EXISTS delivery_sync_outbox (
    id UUID PRIMARY KEY,
    tenant_id UUID NOT NULL,
    shipment_id UUID NOT NULL REFERENCES delivery_shipments(id) ON DELETE RESTRICT,
    provider_id UUID NOT NULL REFERENCES delivery_providers(id) ON DELETE RESTRICT,
    operation_type VARCHAR(40) NOT NULL
        CHECK (operation_type IN ('DISPATCH_ORDER', 'CANCEL_ORDER', 'SYNC_STATUS')),
    status VARCHAR(30) NOT NULL DEFAULT 'PENDING'
        CHECK (status IN ('PENDING', 'PROCESSING', 'SUCCEEDED', 'FAILED_PERMANENT')),
    attempt_count INTEGER NOT NULL DEFAULT 0,
    max_attempts INTEGER NOT NULL DEFAULT 5,
    next_attempt_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    last_error TEXT NULL,
    payload_json JSONB NOT NULL DEFAULT '{}'::jsonb,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS ix_delivery_sync_outbox_pending
    ON delivery_sync_outbox (status, next_attempt_at_utc)
    WHERE status = 'PENDING';

CREATE INDEX IF NOT EXISTS ix_delivery_sync_outbox_tenant_shipment
    ON delivery_sync_outbox (tenant_id, shipment_id);

-- 8. Seed Granular Delivery Permissions in PBAC Catalog
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_name = 'permissions') THEN
        INSERT INTO permissions (id, code, group_name, name_ar, name_en, description_ar, description_en)
        VALUES
            (gen_random_uuid(), 'delivery.orders.view_assigned', 'Delivery', 'عرض طلبات التوصيل المسندة', 'View Assigned Deliveries', 'عرض طلبات التوصيل الموكلة للسائق مع بيانات العميل والعنوان والمبلغ المطلوب للتحصيل', 'View deliveries assigned to the current driver including contact, address, items, and COD amount'),
            (gen_random_uuid(), 'delivery.orders.view_all', 'Delivery', 'عرض جميع شحنات التوصيل', 'View All Deliveries', 'الاطلاع على كافة شحنات التوصيل الداخلية والخارجية وحالاتها', 'Browse and filter all internal driver and external courier deliveries across the tenant'),
            (gen_random_uuid(), 'delivery.orders.assign', 'Delivery', 'إنشاء وتعيين شحنات التوصيل', 'Create & Assign Deliveries', 'إنشاء شحنة توصيل وإسنادها إلى سائق داخلي أو شركة توصيل خارجية', 'Create delivery orders and assign internal drivers or dispatch to external delivery companies'),
            (gen_random_uuid(), 'delivery.orders.update_status', 'Delivery', 'تحديث حالة شحنة التوصيل', 'Update Delivery Status', 'تحديث حالة الشحنة إلى قيد التوصيل أو مؤجل أو تم التسليم أو راجع', 'Transition shipment lifecycle statuses across dispatched, delivered_collected, postponed, and returned'),
            (gen_random_uuid(), 'delivery.cod.collect', 'Delivery', 'تحصيل مبالغ الدفع عند الاستلام', 'Collect COD Cash', 'تأكيد استلام مبلغ الدفع عند الاستلام في عهدة السائق', 'Record customer Cash-on-Delivery collection into driver custody'),
            (gen_random_uuid(), 'delivery.cod.settle', 'Delivery', 'تسوية وترحيل عهدة السائق للخزينة', 'Settle Driver COD', 'استلام مبالغ التحصيل من السائق أو شركة الشحن وإيداعها في الخزينة', 'Settle collected driver or courier COD cash into a CashBox with treasury ledger posting'),
            (gen_random_uuid(), 'delivery.stock.return', 'Delivery', 'إرجاع بضاعة الشحنة الراجعة للمخزن', 'Return Undelivered Stock', 'إرجاع كميات الشحنة الراجعة إلى المستودع بشكل آمن ومثبت بحركة مخزنية', 'Restock undelivered returned shipments back into warehouse stock with idempotent movement records'),
            (gen_random_uuid(), 'delivery.providers.manage', 'Delivery', 'إدارة شركات التوصيل والربط البرمجي', 'Manage Delivery Providers', 'إعداد مزودي التوصيل الخارجيين مثل الوسيط وبرايم ومفاتيح الربط والويب هوك', 'Configure external courier APIs (Al-Waseet, Prime), region mapping, and webhook credentials')
        ON CONFLICT (code) DO UPDATE SET
            group_name = EXCLUDED.group_name,
            name_ar = EXCLUDED.name_ar,
            name_en = EXCLUDED.name_en,
            description_ar = EXCLUDED.description_ar,
            description_en = EXCLUDED.description_en;
    END IF;
END $$;
