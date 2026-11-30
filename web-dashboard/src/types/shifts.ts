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
