-- 30_cashier_shifts_and_automation.sql
-- Idempotent PostgreSQL schema for Dual-Mode Cashier Shifts (Manual & Automatic Scheduled)

CREATE TABLE IF NOT EXISTS shift_configurations (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    branch_id uuid NULL,
    shift_mode varchar(20) NOT NULL DEFAULT 'Manual'
        CHECK (shift_mode IN ('Manual', 'Automatic')),
    auto_open_time time NOT NULL DEFAULT '09:00:00',
    auto_close_time time NOT NULL DEFAULT '23:30:00',
    auto_opening_balance_policy varchar(30) NOT NULL DEFAULT 'CarryOverExpected'
        CHECK (auto_opening_balance_policy IN ('CarryOverExpected', 'FixedFloat', 'Zero')),
    fixed_opening_amount numeric(18, 4) NOT NULL DEFAULT 0
        CHECK (fixed_opening_amount >= 0),
    allow_manual_override boolean NOT NULL DEFAULT true,
    timezone varchar(64) NOT NULL DEFAULT 'Asia/Baghdad',
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_shift_configurations_tenant
    ON shift_configurations (tenant_id);

CREATE UNIQUE INDEX IF NOT EXISTS uq_shift_configurations_tenant_default
    ON shift_configurations (tenant_id)
    WHERE branch_id IS NULL;

CREATE UNIQUE INDEX IF NOT EXISTS uq_shift_configurations_tenant_branch
    ON shift_configurations (tenant_id, branch_id)
    WHERE branch_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS cashier_shifts (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    branch_id uuid NULL,
    shift_code varchar(64) NOT NULL,
    z_report_number varchar(64) NULL,
    cashier_id varchar(100) NULL,
    cashier_name varchar(200) NOT NULL,
    terminal_id varchar(120) NOT NULL,
    status varchar(40) NOT NULL DEFAULT 'ACTIVE'
        CHECK (status IN ('ACTIVE', 'CLOSED', 'AutoClosedPendingAudit')),
    open_trigger varchar(20) NOT NULL DEFAULT 'Manual'
        CHECK (open_trigger IN ('Manual', 'Automatic')),
    close_trigger varchar(20) NULL
        CHECK (close_trigger IS NULL OR close_trigger IN ('Manual', 'Automatic')),
    scheduled_open_at timestamptz NULL,
    scheduled_close_at timestamptz NULL,
    opening_float numeric(18, 4) NOT NULL DEFAULT 0
        CHECK (opening_float >= 0),
    cash_sales numeric(18, 4) NOT NULL DEFAULT 0,
    card_sales numeric(18, 4) NOT NULL DEFAULT 0,
    zain_cash_sales numeric(18, 4) NOT NULL DEFAULT 0,
    qi_card_sales numeric(18, 4) NOT NULL DEFAULT 0,
    petty_expenses numeric(18, 4) NOT NULL DEFAULT 0,
    expected_cash numeric(18, 4) NOT NULL DEFAULT 0,
    actual_counted_cash numeric(18, 4) NULL,
    variance numeric(18, 4) NULL,
    reconciled_by varchar(200) NULL,
    reconciled_at timestamptz NULL,
    reconciliation_notes varchar(500) NULL,
    opened_at timestamptz NOT NULL DEFAULT now(),
    closed_at timestamptz NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_cashier_shifts_tenant_code
    ON cashier_shifts (tenant_id, shift_code);

CREATE INDEX IF NOT EXISTS ix_cashier_shifts_tenant_status
    ON cashier_shifts (tenant_id, status, opened_at DESC);

CREATE INDEX IF NOT EXISTS ix_cashier_shifts_tenant_branch_status
    ON cashier_shifts (tenant_id, branch_id, status);

CREATE UNIQUE INDEX IF NOT EXISTS uq_cashier_shifts_one_active_default
    ON cashier_shifts (tenant_id)
    WHERE status = 'ACTIVE' AND branch_id IS NULL;

CREATE UNIQUE INDEX IF NOT EXISTS uq_cashier_shifts_one_active_branch
    ON cashier_shifts (tenant_id, branch_id)
    WHERE status = 'ACTIVE' AND branch_id IS NOT NULL;
