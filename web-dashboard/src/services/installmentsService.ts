import { getTranslation } from '../lib/i18n';
import { getStoredJwtToken, getTenantAuthHeaders } from '../lib/api-client';
import type {
  InstallmentContract,
  InstallmentScheduleItem,
  InstallmentScheduleStatus,
  InstallmentStats,
  InstallmentStatus
} from '../types/warehouse';

/**
 * Installment contracts live on the server only (`/api/installments`).
 * Contracts are created by the server inside the sale's transaction (POS or sales invoice);
 * this module only reads them and records payments. Nothing is cached in the browser, and a
 * failed request surfaces its error code instead of falling back to local data.
 */

export type InstallmentPaymentMethod = 'CASH' | 'CARD';

export interface DueReminderRow {
  scheduleItemId: string;
  contractId: string;
  contractNumber: string;
  invoiceNumber: string;
  customerName: string;
  customerPhone: string;
  installmentNumber: number;
  dueDate: string;
  remainingInstallmentAmount: number;
  contractRemainingAmount: number;
  isOverdue: boolean;
  daysOverdue: number;
}

/** The contract summary returned by checkout (`installmentContract` on the POS / invoice response). */
export interface ServerInstallmentContractSummary {
  contractId: string;
  contractNumber: string;
  downPayment: number;
  remainingAmount: number;
  installmentCount: number;
  monthlyAmount: number;
  firstDueDate: string;
  guarantorName: string;
  guarantorPhone: string;
}

export interface InstallmentPaymentInput {
  scheduleItemId: string;
  paidAmount: number;
  paymentMethod: InstallmentPaymentMethod;
  notes?: string;
}

export interface InstallmentPaymentResult {
  scheduleItemId: string;
  receiptVoucherNumber: string;
  status: InstallmentScheduleStatus;
  paidAmount: number;
}

/** Error carrying the server's error code and domain, so the screen can translate it. */
export class InstallmentApiError extends Error {
  readonly errorCode: string;
  readonly domain: string;

  constructor(errorCode: string, domain: string) {
    super(errorCode);
    this.name = 'InstallmentApiError';
    this.errorCode = errorCode;
    this.domain = domain;
  }
}

interface ServerFailure {
  success?: boolean;
  data?: unknown;
  errorCode?: string;
  domain?: string;
}

export const LOAD_FAILED = 'ERR_INSTALLMENTS_LOAD_FAILED';
export const PAY_FAILED = 'ERR_PAY_INSTALLMENT';

async function sendRequest(url: string, init: RequestInit, fallbackCode: string): Promise<{ res: Response; body: unknown }> {
  if (!getStoredJwtToken()) throw new InstallmentApiError('ERR_UNAUTHORIZED', 'COMMON');
  let res: Response;
  try {
    res = await fetch(url, { ...init, headers: getTenantAuthHeaders() });
  } catch {
    throw new InstallmentApiError('ERR_NETWORK', 'COMMON');
  }
  let body: unknown = null;
  const text = await res.text();
  if (text) {
    try {
      body = JSON.parse(text);
    } catch {
      throw new InstallmentApiError(fallbackCode, 'INSTALLMENT');
    }
  }
  return { res, body };
}

function failureFrom(body: unknown, fallbackCode: string): InstallmentApiError {
  const env = (body && typeof body === 'object' ? body : {}) as ServerFailure;
  return new InstallmentApiError(env.errorCode || fallbackCode, env.domain || 'INSTALLMENT');
}

const CONTRACT_STATUS: Record<number, InstallmentStatus> = {
  1: 'ACTIVE',
  2: 'COMPLETED',
  3: 'DEFAULTED',
  4: 'CANCELLED'
};

const SCHEDULE_STATUS: Record<number, InstallmentScheduleStatus> = {
  1: 'PENDING',
  2: 'PARTIALLY_PAID',
  3: 'PAID',
  4: 'OVERDUE'
};

function contractStatusFrom(value: number): InstallmentStatus {
  const status = CONTRACT_STATUS[value];
  if (!status) throw new InstallmentApiError(LOAD_FAILED, 'INSTALLMENT');
  return status;
}

function scheduleStatusFrom(value: number): InstallmentScheduleStatus {
  const status = SCHEDULE_STATUS[value];
  if (!status) throw new InstallmentApiError(LOAD_FAILED, 'INSTALLMENT');
  return status;
}

interface ServerScheduleItem {
  id: string;
  contractId: string;
  installmentNumber: number;
  dueDate: string;
  amount: number;
  paidAmount: number;
  paidDate: string | null;
  status: number;
  cashierShiftId: string | null;
  paymentMethod: string | null;
  receiptVoucherNumber: string | null;
  notes: string | null;
  createdAt: string;
}

interface ServerContract {
  id: string;
  contractNumber: string;
  invoiceId: string;
  invoiceNumber: string;
  customerId: string;
  customerName: string;
  customerPhone: string | null;
  guarantorName: string;
  guarantorPhone: string;
  guarantorNationalId: string | null;
  totalCashPrice: number;
  totalInstallmentPrice: number;
  downPayment: number;
  remainingAmount: number;
  installmentCount: number;
  monthlyAmount: number;
  startDate: string;
  status: number;
  notes: string | null;
  createdAt: string;
  updatedAt: string | null;
  schedules: ServerScheduleItem[] | null;
}

function mapScheduleItem(s: ServerScheduleItem): InstallmentScheduleItem {
  return {
    id: s.id,
    contractId: s.contractId,
    installmentNumber: s.installmentNumber,
    // Due dates are calendar dates stored at UTC midnight: keep the date part only.
    dueDate: s.dueDate.slice(0, 10),
    amount: s.amount,
    paidAmount: s.paidAmount,
    paidDate: s.paidDate ?? undefined,
    status: scheduleStatusFrom(s.status),
    cashierShiftId: s.cashierShiftId ?? undefined,
    paymentMethod: s.paymentMethod ?? undefined,
    receiptVoucherNumber: s.receiptVoucherNumber ?? undefined,
    notes: s.notes ?? undefined,
    createdAt: s.createdAt
  };
}

function mapContract(c: ServerContract): InstallmentContract {
  return {
    id: c.id,
    contractNumber: c.contractNumber,
    invoiceId: c.invoiceId,
    invoiceNumber: c.invoiceNumber,
    customerId: c.customerId,
    customerName: c.customerName,
    customerPhone: c.customerPhone ?? '',
    guarantorName: c.guarantorName,
    guarantorPhone: c.guarantorPhone,
    guarantorNationalId: c.guarantorNationalId ?? undefined,
    totalCashPrice: c.totalCashPrice,
    totalInstallmentPrice: c.totalInstallmentPrice,
    downPayment: c.downPayment,
    remainingAmount: c.remainingAmount,
    installmentCount: c.installmentCount,
    monthlyAmount: c.monthlyAmount,
    startDate: c.startDate,
    status: contractStatusFrom(c.status),
    notes: c.notes ?? undefined,
    createdAt: c.createdAt,
    updatedAt: c.updatedAt ?? undefined,
    schedules: (c.schedules ?? [])
      .map(mapScheduleItem)
      .sort((a, b) => a.installmentNumber - b.installmentNumber)
  };
}

/** The server returns at most this many contracts, newest first. */
export const INSTALLMENT_CONTRACTS_LIMIT = 1000;

export async function fetchInstallmentContracts(): Promise<InstallmentContract[]> {
  const { res, body } = await sendRequest(`/api/installments/contracts?limit=${INSTALLMENT_CONTRACTS_LIMIT}`, {}, LOAD_FAILED);
  if (!res.ok || !Array.isArray(body)) throw failureFrom(body, LOAD_FAILED);
  return (body as ServerContract[]).map(mapContract);
}

export async function fetchInstallmentStats(): Promise<InstallmentStats> {
  const { res, body } = await sendRequest('/api/installments/stats', {}, LOAD_FAILED);
  if (!res.ok || !body || typeof body !== 'object') throw failureFrom(body, LOAD_FAILED);
  return body as InstallmentStats;
}

export async function fetchDueReminders(daysAhead: number): Promise<DueReminderRow[]> {
  const { res, body } = await sendRequest(`/api/installments/due-reminders?daysAhead=${daysAhead}`, {}, LOAD_FAILED);
  const env = body as ServerFailure | null;
  if (!res.ok || !env || env.success !== true || !Array.isArray(env.data)) throw failureFrom(body, LOAD_FAILED);
  return env.data as DueReminderRow[];
}

export async function payInstallment(input: InstallmentPaymentInput): Promise<InstallmentPaymentResult> {
  const { res, body } = await sendRequest('/api/installments/pay', {
    method: 'POST',
    body: JSON.stringify({
      scheduleItemId: input.scheduleItemId,
      paidAmount: input.paidAmount,
      paymentMethod: input.paymentMethod,
      notes: input.notes || undefined
    })
  }, PAY_FAILED);
  const item = body as ServerScheduleItem | null;
  if (!res.ok || !item || typeof item.id !== 'string' || !item.receiptVoucherNumber) {
    throw failureFrom(body, PAY_FAILED);
  }
  return {
    scheduleItemId: item.id,
    receiptVoucherNumber: item.receiptVoucherNumber,
    status: scheduleStatusFrom(item.status),
    paidAmount: item.paidAmount
  };
}

/**
 * Server error code → translated message (server domain first, then INSTALLMENT, PAYMENT and shared keys).
 * `fallbackCode` names what failed when the code has no translation: loading or paying.
 */
export function formatInstallmentError(
  err: unknown,
  lang: string,
  fallbackCode: typeof LOAD_FAILED | typeof PAY_FAILED
): string {
  const fallback = getTranslation(lang, `errors.ERR.INSTALLMENT.${fallbackCode}`);
  if (!(err instanceof InstallmentApiError)) return fallback;
  const candidates = [
    `errors.ERR.${err.domain}.${err.errorCode}`,
    `errors.ERR.INSTALLMENT.${err.errorCode}`,
    `errors.ERR.PAYMENT.${err.errorCode}`,
    `errors.${err.errorCode}`,
    `errors.ERR.COMMON.${err.errorCode}`
  ];
  for (const key of candidates) {
    const text = getTranslation(lang, key, '');
    if (text) return text;
  }
  return fallback;
}
