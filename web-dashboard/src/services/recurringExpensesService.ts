import { getStoredAuthSession } from './storageService';
import {
  RecurringExpenseRule,
  UpsertRecurringExpensePayload,
  ConfirmRecurringExpensePayload
} from '../types/businessModules';
import { getTranslation, MESSAGES } from '../lib/i18n';
import { getStoredJwtToken, getTenantAuthHeaders } from '../lib/api-client';
import { checkUserHasPermission } from '../config/navigationSchema';

function getAuthToken(): string | null {
  return getStoredJwtToken();
}

function authHeaders(): Record<string, string> {
  return getTenantAuthHeaders();
}

function isUuid(val?: string | null): boolean {
  return Boolean(val && /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(val));
}

function createApiError(code: string): Error {
  return new Error(code);
}

export function formatRecurringErrorMessage(err: unknown, lang: string): string {
  const code = String(err instanceof Error ? err.message : (err as { errorCode?: string })?.errorCode || 'ERR_UNKNOWN').trim();
  const candidates = [
    `errors.ERR.RECURRING.${code}`,
    `errors.ERR.EXPENSES.${code}`,
    `errors.ERR.TREASURY.${code}`,
    `errors.EXPENSES.${code}`,
    `errors.ERR.COMMON.${code}`
  ];
  for (const key of candidates) {
    const val = getTranslation(lang, key, '');
    if (val) return val;
  }
  return getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN', code);
}

export function computeProjectedMonthlyAmount(
  amount: number,
  frequency: string,
  intervalDays?: number | null
): number {
  const amt = Number(amount) || 0;
  if (amt <= 0) return 0;
  if (frequency === 'Weekly') return Math.round(amt * 4 * 10000) / 10000;
  if (frequency === 'Yearly') return Math.round((amt / 12) * 10000) / 10000;
  if (frequency === 'CustomDays') {
    const days = Math.max(1, Number(intervalDays) || 30);
    return Math.round((amt * (30 / days)) * 10000) / 10000;
  }
  return Math.round(amt * 10000) / 10000;
}

export function computeSuggestedSplitAmount(
  monthlyCap: number,
  frequency: string,
  intervalDays?: number | null
): number {
  if (monthlyCap <= 0) return 0;
  let raw = monthlyCap;
  if (frequency === 'Weekly') {
    raw = monthlyCap / 4;
  } else if (frequency === 'CustomDays') {
    const days = Math.max(1, Number(intervalDays) || 30);
    raw = monthlyCap / (30 / days);
  }
  if (raw >= 250) {
    return Math.round(raw / 250) * 250;
  }
  return Math.round(raw * 100) / 100;
}

export function formatRecurringScheduleLabel(rule: RecurringExpenseRule, lang: string): string {
  const normLocale = lang === 'ar' ? 'ar' : 'en';
  if (rule.frequency === 'Monthly') {
    return getTranslation(lang, 'ui.recurringExpenses.freqMonthlyDay').replace('{day}', String(rule.dayOfMonth ?? 1));
  }
  if (rule.frequency === 'Weekly') {
    const weekdays = (MESSAGES[normLocale]?.ui?.recurringExpenses?.weekdays as string[] | undefined) || [
      'Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'
    ];
    const idx = Math.min(6, Math.max(0, rule.dayOfWeek ?? 0));
    return getTranslation(lang, 'ui.recurringExpenses.freqWeeklyDay').replace('{weekday}', weekdays[idx] || '');
  }
  if (rule.frequency === 'Yearly') {
    return getTranslation(lang, 'ui.recurringExpenses.freqYearlyDay').replace('{day}', String(rule.dayOfMonth ?? 1));
  }
  return getTranslation(lang, 'ui.recurringExpenses.freqCustomDays').replace('{days}', String(rule.intervalDays ?? 30));
}

interface RecurringApiEnvelope<T> {
  success?: boolean;
  data?: T;
  errorCode?: string;
}

async function recurringRequest<T>(url: string, init: RequestInit = {}): Promise<RecurringApiEnvelope<T>> {
  if (!getAuthToken()) throw createApiError('ERR_UNAUTHORIZED');
  let res: Response;
  try {
    res = await fetch(url, { ...init, headers: authHeaders() });
  } catch {
    throw createApiError('ERR_NETWORK');
  }
  const json = (await res.json().catch(() => null)) as RecurringApiEnvelope<T> | null;
  if (!res.ok || !json?.success) {
    throw createApiError(json?.errorCode || 'ERR_REQUEST_FAILED');
  }
  return json;
}

function notifyRecurringChanged(): void {
  if (typeof window !== 'undefined') {
    window.dispatchEvent(new CustomEvent('erp_recurring_expenses_updated'));
  }
}

export async function fetchRecurringExpenses(): Promise<RecurringExpenseRule[]> {
  const json = await recurringRequest<RecurringExpenseRule[]>('/api/expenses/recurring');
  if (!Array.isArray(json.data)) throw createApiError('ERR_REQUEST_FAILED');
  return json.data;
}

export async function fetchDueRecurringExpenses(): Promise<RecurringExpenseRule[]> {
  const session = getStoredAuthSession();
  const canManageExpenses = checkUserHasPermission(session?.permissions ?? [], 'expenses.manage')
    || checkUserHasPermission(session?.permissions ?? [], 'finance.ledger');
  if (!canManageExpenses) {
    return [];
  }

  const json = await recurringRequest<{ dueRecurringExpenses?: RecurringExpenseRule[] }>(
    '/api/dashboard/summary?period=today'
  );
  if (!Array.isArray(json.data?.dueRecurringExpenses)) throw createApiError('ERR_REQUEST_FAILED');
  return json.data.dueRecurringExpenses;
}

export async function createRecurringExpense(payload: UpsertRecurringExpensePayload): Promise<RecurringExpenseRule> {
  if (!payload.title.trim()) throw createApiError('ERR_RECURRING_TITLE_REQUIRED');
  if (payload.amount <= 0) throw createApiError('ERR_INVALID_RECURRING_AMOUNT');

  const json = await recurringRequest<RecurringExpenseRule>('/api/expenses/recurring', {
    method: 'POST',
    body: JSON.stringify(payload)
  });
  if (!json.data) throw createApiError('ERR_REQUEST_FAILED');
  notifyRecurringChanged();
  return json.data;
}

export async function updateRecurringExpense(id: string, payload: UpsertRecurringExpensePayload): Promise<RecurringExpenseRule> {
  if (!payload.title.trim()) throw createApiError('ERR_RECURRING_TITLE_REQUIRED');
  if (payload.amount <= 0) throw createApiError('ERR_INVALID_RECURRING_AMOUNT');
  if (!isUuid(id)) throw createApiError('ERR_RECURRING_NOT_FOUND');

  const json = await recurringRequest<RecurringExpenseRule>(`/api/expenses/recurring/${encodeURIComponent(id)}`, {
    method: 'PUT',
    body: JSON.stringify(payload)
  });
  if (!json.data) throw createApiError('ERR_REQUEST_FAILED');
  notifyRecurringChanged();
  return json.data;
}

export async function toggleRecurringExpense(id: string): Promise<RecurringExpenseRule> {
  if (!isUuid(id)) throw createApiError('ERR_RECURRING_NOT_FOUND');

  const json = await recurringRequest<RecurringExpenseRule>(`/api/expenses/recurring/${encodeURIComponent(id)}/toggle`, {
    method: 'PATCH'
  });
  if (!json.data) throw createApiError('ERR_REQUEST_FAILED');
  notifyRecurringChanged();
  return json.data;
}

export async function deleteRecurringExpense(id: string): Promise<void> {
  if (!isUuid(id)) throw createApiError('ERR_RECURRING_NOT_FOUND');

  await recurringRequest<unknown>(`/api/expenses/recurring/${encodeURIComponent(id)}`, {
    method: 'DELETE'
  });
  notifyRecurringChanged();
}

export async function confirmRecurringExpense(
  id: string,
  payload: ConfirmRecurringExpensePayload
): Promise<RecurringExpenseRule> {
  if (payload.actualAmount !== undefined && payload.actualAmount <= 0) {
    throw createApiError('ERR_INVALID_RECURRING_AMOUNT');
  }

  if (!getAuthToken()) throw createApiError('ERR_UNAUTHORIZED');
  if (!isUuid(id)) throw createApiError('ERR_RECURRING_NOT_FOUND');

  let res: Response;
  try {
    res = await fetch(`/api/expenses/recurring/${encodeURIComponent(id)}/confirm`, {
      method: 'POST',
      headers: authHeaders(),
      body: JSON.stringify(payload)
    });
  } catch {
    throw createApiError('ERR_NETWORK');
  }
  const json = await res.json().catch(() => null);
  if (res.ok && json?.success && json.data?.rule) {
    if (typeof window !== 'undefined') {
      window.dispatchEvent(new CustomEvent('erp_recurring_expenses_updated'));
      window.dispatchEvent(new CustomEvent('erp_expenses_updated'));
      window.dispatchEvent(new CustomEvent('erp_treasury_updated'));
    }
    return json.data.rule;
  }
  throw createApiError(json?.errorCode || 'ERR_RECURRING_CONFIRM_FAILED');
}

export async function voidExpenseVoucher(voucherId: string, reason: string): Promise<void> {
  const trimmedReason = (reason ?? '').trim();
  if (trimmedReason.length < 3) {
    throw createApiError('ERR_REVERSAL_REASON_REQUIRED');
  }
  if (!getAuthToken()) throw createApiError('ERR_UNAUTHORIZED');
  if (!isUuid(voucherId)) throw createApiError('ERR_VOUCHER_NOT_FOUND');

  let res: Response;
  try {
    res = await fetch(`/api/expenses/${encodeURIComponent(voucherId)}/void`, {
      method: 'POST',
      headers: authHeaders(),
      body: JSON.stringify({ reason: trimmedReason })
    });
  } catch {
    throw createApiError('ERR_NETWORK');
  }
  const json = await res.json().catch(() => null);
  if (res.ok && json?.success) {
    if (typeof window !== 'undefined') {
      window.dispatchEvent(new CustomEvent('erp_expenses_updated'));
      window.dispatchEvent(new CustomEvent('erp_treasury_updated'));
    }
    return;
  }
  if (res.status === 403) throw createApiError(json?.errorCode || 'ERR_FORBIDDEN_ACTION');
  throw createApiError(json?.errorCode || 'ERR_VOUCHER_VOID_FAILED');
}
