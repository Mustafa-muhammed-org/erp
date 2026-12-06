-- 72_repair_maintenance_module.sql
-- Repair / Maintenance Workshop Module: repair_tickets, repair_ticket_parts,
-- tenant sequence seeding, strict CHECK constraints, and immutability triggers.

CREATE TABLE IF NOT EXISTS repair_tickets (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    branch_id UUID NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
    ticket_number VARCHAR(50) NOT NULL,
    customer_id UUID NULL REFERENCES customers(id) ON DELETE RESTRICT,
    customer_name VARCHAR(200) NOT NULL,
    customer_phone VARCHAR(50) NULL,
    device_name VARCHAR(200) NOT NULL,
    device_model VARCHAR(150) NULL,
    serial_number VARCHAR(150) NULL,
    issue_description VARCHAR(1500) NOT NULL,
    diagnosis_notes VARCHAR(1500) NULL,
    technician_name VARCHAR(150) NULL,
    status VARCHAR(30) NOT NULL DEFAULT 'Received'
        CHECK (status IN ('Received', 'InProgress', 'AwaitingApproval', 'ReadyForPickup', 'Delivered', 'Cancelled')),
    currency VARCHAR(10) NOT NULL DEFAULT 'IQD',
    estimated_cost NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (estimated_cost >= 0.0000),
    labor_fee NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (labor_fee >= 0.0000),
    parts_total_charge NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (parts_total_charge >= 0.0000),
    parts_total_cost NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (parts_total_cost >= 0.0000),
    discount_amount NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (discount_amount >= 0.0000),
    total_amount NUMERIC(18, 4) NOT NULL DEFAULT 0.0000 CHECK (total_amount >= 0.0000),
    payment_status VARCHAR(20) NOT NULL DEFAULT 'UNPAID'
        CHECK (payment_status IN ('UNPAID', 'PAID', 'VOID')),
    payment_method VARCHAR(40) NULL,
    cash_box_id UUID NULL REFERENCES cash_boxes(id) ON DELETE RESTRICT,
    shift_id VARCHAR(100) NULL,
    treasury_transaction_id UUID NULL REFERENCES treasury_transactions(id) ON DELETE RESTRICT,
    received_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    ready_at_utc TIMESTAMPTZ NULL,
    delivered_at_utc TIMESTAMPTZ NULL,
    cancelled_at_utc TIMESTAMPTZ NULL,
    cancel_reason VARCHAR(500) NULL,
    notes VARCHAR(1000) NULL,
    created_by VARCHAR(150) NOT NULL DEFAULT 'System',
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_repair_tickets_tenant_number UNIQUE (tenant_id, ticket_number)
);

CREATE INDEX IF NOT EXISTS ix_repair_tickets_tenant_status_created
    ON repair_tickets (tenant_id, status, created_at_utc DESC);
CREATE INDEX IF NOT EXISTS ix_repair_tickets_tenant_branch_status
    ON repair_tickets (tenant_id, branch_id, status, created_at_utc DESC);
CREATE INDEX IF NOT EXISTS ix_repair_tickets_tenant_delivered_paid
    ON repair_tickets (tenant_id, branch_id, delivered_at_utc)
    WHERE status = 'Delivered' AND payment_status = 'PAID';
CREATE INDEX IF NOT EXISTS ix_repair_tickets_tenant_shift
    ON repair_tickets (tenant_id, shift_id)
    WHERE shift_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_repair_tickets_customer
    ON repair_tickets (customer_id)
    WHERE customer_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS repair_ticket_parts (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    ticket_id UUID NOT NULL REFERENCES repair_tickets(id) ON DELETE RESTRICT,
    warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
    product_id UUID NOT NULL REFERENCES products(id) ON DELETE RESTRICT,
    quantity NUMERIC(18, 4) NOT NULL CHECK (quantity > 0.0000),
    unit_cost NUMERIC(18, 4) NOT NULL CHECK (unit_cost >= 0.0000),
    unit_price NUMERIC(18, 4) NOT NULL CHECK (unit_price >= 0.0000),
    line_cost_total NUMERIC(18, 4) NOT NULL CHECK (line_cost_total >= 0.0000),
    line_price_total NUMERIC(18, 4) NOT NULL CHECK (line_price_total >= 0.0000),
    stock_movement_id UUID NULL REFERENCES stock_movements(id) ON DELETE RESTRICT,
    status VARCHAR(20) NOT NULL DEFAULT 'POSTED'
        CHECK (status IN ('POSTED', 'REVERSED', 'REVERSAL')),
    reversal_of_part_id UUID NULL REFERENCES repair_ticket_parts(id) ON DELETE RESTRICT,
    reversed_by VARCHAR(150) NULL,
    reversed_at_utc TIMESTAMPTZ NULL,
    reversal_reason VARCHAR(500) NULL,
    notes VARCHAR(500) NULL,
    created_by VARCHAR(150) NOT NULL DEFAULT 'System',
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS ix_repair_ticket_parts_ticket
    ON repair_ticket_parts (tenant_id, ticket_id, created_at_utc);
CREATE INDEX IF NOT EXISTS ix_repair_ticket_parts_product
    ON repair_ticket_parts (tenant_id, product_id);
CREATE INDEX IF NOT EXISTS ix_repair_ticket_parts_reversal
    ON repair_ticket_parts (reversal_of_part_id)
    WHERE reversal_of_part_id IS NOT NULL;

-- Immutability guards (respecting erp.internal_system_reset = 'active' for admin transactional reset)
CREATE OR REPLACE FUNCTION fn_prevent_repair_part_mutation()
RETURNS TRIGGER AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF current_setting('erp.internal_system_reset', true) = 'active' THEN
            RETURN OLD;
        END IF;
        RAISE EXCEPTION 'ERR_LEDGER_IMMUTABLE'
            USING ERRCODE = 'P0001',
                  DETAIL = 'ERR_LEDGER_IMMUTABLE';
    END IF;

    -- Allow one-time status transition POSTED -> REVERSED while keeping numeric/entity columns immutable
    IF OLD.status = 'POSTED'
       AND NEW.status = 'REVERSED'
       AND NEW.tenant_id = OLD.tenant_id
       AND NEW.ticket_id = OLD.ticket_id
       AND NEW.warehouse_id = OLD.warehouse_id
       AND NEW.product_id = OLD.product_id
       AND NEW.quantity = OLD.quantity
       AND NEW.unit_cost = OLD.unit_cost
       AND NEW.unit_price = OLD.unit_price
       AND NEW.line_cost_total = OLD.line_cost_total
       AND NEW.line_price_total = OLD.line_price_total
       AND NEW.stock_movement_id IS NOT DISTINCT FROM OLD.stock_movement_id
       AND NEW.created_at_utc = OLD.created_at_utc THEN
        RETURN NEW;
    END IF;

    RAISE EXCEPTION 'ERR_LEDGER_IMMUTABLE'
        USING ERRCODE = 'P0001',
              DETAIL = 'ERR_LEDGER_IMMUTABLE';
END;
$$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS trg_prevent_repair_part_mutation ON repair_ticket_parts;
CREATE TRIGGER trg_prevent_repair_part_mutation
BEFORE UPDATE OR DELETE ON repair_ticket_parts
FOR EACH ROW
EXECUTE FUNCTION fn_prevent_repair_part_mutation();

CREATE OR REPLACE FUNCTION fn_prevent_delivered_repair_ticket_mutation()
RETURNS TRIGGER AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF current_setting('erp.internal_system_reset', true) = 'active' THEN
            RETURN OLD;
        END IF;
        RAISE EXCEPTION 'ERR_LEDGER_IMMUTABLE'
            USING ERRCODE = 'P0001',
                  DETAIL = 'ERR_LEDGER_IMMUTABLE';
    END IF;

    IF OLD.status = 'Delivered' AND OLD.payment_status = 'PAID' THEN
        RAISE EXCEPTION 'ERR_LEDGER_IMMUTABLE'
            USING ERRCODE = 'P0001',
                  DETAIL = 'ERR_LEDGER_IMMUTABLE';
    END IF;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS trg_prevent_delivered_repair_ticket_mutation ON repair_tickets;
CREATE TRIGGER trg_prevent_delivered_repair_ticket_mutation
BEFORE UPDATE OR DELETE ON repair_tickets
FOR EACH ROW
EXECUTE FUNCTION fn_prevent_delivered_repair_ticket_mutation();

-- Seed RepairTicket tenant sequences (REP-1001...)
INSERT INTO tenant_sequences (id, tenant_id, entity_key, prefix, last_number, padding_length, created_at, updated_at)
SELECT
    gen_random_uuid(),
    t.id,
    'RepairTicket',
    'REP-',
    1000,
    4,
    NOW(),
    NOW()
FROM tenants t
ON CONFLICT (tenant_id, entity_key) DO NOTHING;
