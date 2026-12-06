export type ShiftAutomationMode = 'Manual' | 'Automatic';
export type ShiftOpeningBalancePolicy = 'CarryOverExpected' | 'FixedFloat' | 'Zero';
export type ShiftTriggerType = 'Manual' | 'Automatic';
export type CashierShiftStatus = 'ACTIVE' | 'CLOSED' | 'AutoClosedPendingAudit';

export interface ShiftConfigurationDto {
  id?: string | null;
  branchId?: string | null;
  shiftMode: ShiftAutomationMode;
  autoOpenTime: string;
  autoCloseTime: string;
  autoOpeningBalancePolicy: ShiftOpeningBalancePolicy;
  fixedOpeningAmount: number;
  allowManualOverride: boolean;
  timezone: string;
  crossesMidnight: boolean;
  isWithinScheduledWindow: boolean;
  currentWindowOpenAt?: string | null;
  currentWindowCloseAt?: string | null;
  updatedAt?: string | null;
}

export interface UpdateShiftConfigurationPayload {
  shiftMode: ShiftAutomationMode;
  autoOpenTime: string;
  autoCloseTime: string;
  autoOpeningBalancePolicy: ShiftOpeningBalancePolicy;
  fixedOpeningAmount: number;
  allowManualOverride: boolean;
  branchId?: string | null;
  timezone?: string;
}

export interface ServerShiftRecordDto {
  id: string;
  shiftEntityId?: string | null;
  zReportNumber: string;
  cashierName: string;
  terminalId: string;
  openedAt: string;
  closedAt?: string | null;
  startTime: string;
  endTime: string;
  duration: string;
  openingFloat: number;
  cashSales: number;
  cardSales: number;
  zainCashSales: number;
  qiCardSales: number;
  pettyExpenses: number;
  expectedCash: number;
  actualCash: number;
  actualCountedCash?: number | null;
  difference: number;
  variance?: number | null;
  status: CashierShiftStatus;
  openTrigger: ShiftTriggerType;
  closeTrigger?: ShiftTriggerType | null;
  scheduledOpenAt?: string | null;
  scheduledCloseAt?: string | null;
  reconciledBy?: string | null;
  reconciledAt?: string | null;
  reconciliationNotes?: string | null;
}

export interface ActiveShiftStatusDto {
  configuration: ShiftConfigurationDto;
  activeShift: ServerShiftRecordDto | null;
  canProcessPosCheckout: boolean;
  blockReasonCode?: string | null;
}

export interface ReconcileShiftPayload {
  actualCountedCash: number;
  notes?: string;
}

export interface ShiftInvoiceMovementDto {
  id: string;
  invoiceNumber: string;
  createdAt: string;
  paymentMethod: string;
  paymentStatus: string;
  dispenseMode: string;
  totalAmount: number;
  cashierName: string;
  itemsCount: number;
}

export interface ShiftRepairMovementDto {
  id: string;
  ticketNumber: string;
  deliveredAt?: string | null;
  paymentMethod: string;
  totalAmount: number;
}

export type ShiftInstallmentReceiptKind = 'DOWN_PAYMENT' | 'COLLECTION';

export interface ShiftInstallmentReceiptDto {
  kind: ShiftInstallmentReceiptKind;
  referenceNumber: string;
  partyName?: string | null;
  amount: number;
  createdAt: string;
}

export interface ShiftCashExpenseMovementDto {
  id: string;
  createdAt: string;
  categoryName: string;
  amount: number;
  currency: string;
  notes?: string | null;
  createdBy?: string | null;
}

/** expectedCash = openingFloat + cashSales + installmentDownPayments + installmentCollections - pettyExpenses */
export interface ShiftBreakdownSummaryDto {
  shiftId: string;
  shiftEntityId: string;
  status: CashierShiftStatus;
  openingFloat: number;
  cashSales: number;
  cardSales: number;
  zainCashSales: number;
  qiCardSales: number;
  installmentDownPayments: number;
  installmentCollections: number;
  pettyExpenses: number;
  expectedCash: number;
  invoicesCount: number;
  expensesCount: number;
  invoices: ShiftInvoiceMovementDto[];
  repairs: ShiftRepairMovementDto[];
  installmentReceipts: ShiftInstallmentReceiptDto[];
  expenses: ShiftCashExpenseMovementDto[];
}
