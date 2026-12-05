import { getStoredJwtToken } from '../lib/api-client';
import { getTranslation } from '../lib/i18n';
import {
  ExpenseBudgetStatus,
  ExpenseCategory,
  ExpenseVoucher,
  ProfitabilityInsightsResponse,
  ProfitabilityReport,
  ProfitabilitySimulationRequest,
  ProfitabilitySimulationResult,
} from '../types/businessModules';

export class ExpenseApiError extends Error {
  public readonly errorCode: string;
  public readonly domain: string;
  public readonly status: number;

  constructor(errorCode: string, domain: string, status: number, message?: string) {
    super(message || errorCode);
    this.errorCode = errorCode;
    this.domain = domain;
    this.status = status;
  }
}

function buildStrictBearerHeaders(): Record<string, string> {
  const token = getStoredJwtToken();
  const headers: Record<string, string> = {
    'Content-Type': 'application/json',
  };
  if (token) {
    headers.Authorization = `Bearer ${token}`;
  }
  return headers;
}

async function parseApiEnvelope<T>(res: Response): Promise<T> {
  const body = await res.json().catch(() => null);
  if (!res.ok || body?.success === false) {
    const fallbackCode =
      res.status === 401
        ? 'ERR_UNAUTHORIZED'
        : res.status === 403
          ? 'ERR_FORBIDDEN_PERMISSION_DENIED'
          : res.status === 404
            ? 'ERR_ENDPOINT_NOT_FOUND'
            : res.status >= 500
              ? 'ERR_EXPENSES_SERVER_ERROR'
              : 'ERR_UNKNOWN';
    const fallbackDomain = res.status === 401 || res.status === 403 ? 'SECURITY' : 'EXPENSES';

    throw new ExpenseApiError(
      String(body?.errorCode || fallbackCode),
      String(body?.domain || fallbackDomain),
      res.status,
      typeof body?.message === 'string' ? body.message : undefined
    );
  }
  return (body?.data ?? body) as T;
}

export function translateExpenseApiError(lang: 'ar' | 'en', err: unknown): string {
  if (err instanceof ExpenseApiError) {
    const candidates = [
      `errors.ERR.${err.domain}.${err.errorCode}`,
      `errors.ERR.EXPENSES.${err.errorCode}`,
      `errors.ERR.RECURRING.${err.errorCode}`,
      `errors.ERR.TREASURY.${err.errorCode}`,
      `errors.ERR.SECURITY.${err.errorCode}`,
      `errors.ERR.COMMON.${err.errorCode}`,
      `errors.EXPENSES.${err.errorCode}`,
      `errors.${err.errorCode}`,
    ];
    for (const key of candidates) {
      const val = getTranslation(lang, key, '');
      if (val && val !== key) return val;
    }
    return getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN');
  }

  if (err instanceof TypeError) {
    return getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK');
  }

  const rawCode = (err as { errorCode?: string })?.errorCode;
  if (rawCode) {
    const val =
      getTranslation(lang, `errors.ERR.EXPENSES.${rawCode}`, '') ||
      getTranslation(lang, `errors.ERR.COMMON.${rawCode}`, '');
    if (val && !val.startsWith('errors.')) return val;
  }

  return getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN');
}

export function resolveCategoryDisplayName(
  lang: 'ar' | 'en',
  category?: Pick<ExpenseCategory, 'code' | 'name' | 'isDefault'> | null
): string {
  if (!category) return getTranslation(lang, 'expenses.uncategorized');
  if (category.isDefault && category.code) {
    return getTranslation(lang, `expenses.categoryNames.${category.code}`, category.name);
  }
  return category.name;
}

export async function fetchExpenseCategoriesApi(): Promise<ExpenseCategory[]> {
  const res = await fetch('/api/expenses/categories', { headers: buildStrictBearerHeaders() });
  return parseApiEnvelope<ExpenseCategory[]>(res);
}

export async function seedDefaultExpenseCategoriesApi(locale: 'ar' | 'en'): Promise<ExpenseCategory[]> {
  const res = await fetch(`/api/expenses/categories/seed-defaults?locale=${encodeURIComponent(locale)}`, {
    method: 'POST',
    headers: buildStrictBearerHeaders(),
  });
  return parseApiEnvelope<ExpenseCategory[]>(res);
}

export async function fetchExpenseVouchersApi(params?: {
  fromDate?: string;
  toDate?: string;
  categoryId?: string;
  status?: string;
  groupType?: string;
  branchId?: string | null;
  budgetStatus?: string;
}): Promise<ExpenseVoucher[]> {
  const qs = new URLSearchParams();
  if (params?.fromDate) qs.set('fromDate', params.fromDate);
  if (params?.toDate) qs.set('toDate', params.toDate);
  if (params?.categoryId && params.categoryId !== 'ALL') qs.set('categoryId', params.categoryId);
  if (params?.status && params.status !== 'ALL') qs.set('status', params.status);
  if (params?.groupType && params.groupType !== 'ALL') qs.set('groupType', params.groupType);
  if (params?.branchId && params.branchId !== 'ALL') qs.set('branchId', params.branchId);
  if (params?.budgetStatus && params.budgetStatus !== 'ALL') qs.set('budgetStatus', params.budgetStatus);

  const queryStr = qs.toString();
  const res = await fetch(`/api/expenses/vouchers${queryStr ? `?${queryStr}` : ''}`, {
    headers: buildStrictBearerHeaders(),
  });
  return parseApiEnvelope<ExpenseVoucher[]>(res);
}

export async function createExpenseVoucherApi(payload: {
  expenseCategoryId?: string | null;
  cashBoxId?: string | null;
  amount: number;
  currency: string;
  exchangeRate: number;
  paymentMethod: string;
  paymentSource: string;
  shiftId?: string | null;
  branchId?: string | null;
  expenseDate?: string | null;
  beneficiaryName?: string | null;
  notes?: string | null;
  autoApprove?: boolean;
  allocations?: Array<{ branchId: string; allocatedAmount?: number; allocationPercentage?: number }> | null;
}): Promise<ExpenseVoucher> {
  const res = await fetch('/api/expenses/vouchers', {
    method: 'POST',
    headers: buildStrictBearerHeaders(),
    body: JSON.stringify(payload),
  });
  return parseApiEnvelope<ExpenseVoucher>(res);
}

export async function approveExpenseVoucherApi(
  id: string,
  payload: { cashBoxId?: string | null; notes?: string | null; paymentSource?: string | null; shiftId?: string | null }
): Promise<ExpenseVoucher> {
  const res = await fetch(`/api/expenses/vouchers/${encodeURIComponent(id)}/approve`, {
    method: 'POST',
    headers: buildStrictBearerHeaders(),
    body: JSON.stringify(payload),
  });
  return parseApiEnvelope<ExpenseVoucher>(res);
}

export async function rejectExpenseVoucherApi(id: string): Promise<ExpenseVoucher> {
  const res = await fetch(`/api/expenses/vouchers/${encodeURIComponent(id)}/reject`, {
    method: 'POST',
    headers: buildStrictBearerHeaders(),
    body: JSON.stringify({}),
  });
  return parseApiEnvelope<ExpenseVoucher>(res);
}

export async function reverseExpenseVoucherApi(id: string, reason: string): Promise<ExpenseVoucher> {
  const res = await fetch(`/api/expenses/vouchers/${encodeURIComponent(id)}/reverse`, {
    method: 'POST',
    headers: buildStrictBearerHeaders(),
    body: JSON.stringify({ reason }),
  });
  return parseApiEnvelope<ExpenseVoucher>(res);
}

export async function fetchExpenseBudgetsApi(branchId?: string | null): Promise<ExpenseBudgetStatus[]> {
  const qs = branchId && branchId !== 'ALL' ? `?branchId=${encodeURIComponent(branchId)}` : '';
  const res = await fetch(`/api/expenses/budgets${qs}`, {
    headers: buildStrictBearerHeaders(),
  });
  return parseApiEnvelope<ExpenseBudgetStatus[]>(res);
}

export async function upsertExpenseBudgetApi(payload: {
  categoryId: string;
  branchId?: string | null;
  limitAmount: number;
  warningThresholdPercent: number;
}): Promise<ExpenseBudgetStatus> {
  const res = await fetch('/api/expenses/budgets', {
    method: 'PUT',
    headers: buildStrictBearerHeaders(),
    body: JSON.stringify({
      categoryId: payload.categoryId,
      branchId: payload.branchId || null,
      periodType: 'Monthly',
      limitAmount: payload.limitAmount,
      warningThresholdPercent: payload.warningThresholdPercent,
    }),
  });
  return parseApiEnvelope<ExpenseBudgetStatus>(res);
}

export async function createExpenseCategoryApi(payload: {
  name: string;
  nameAr?: string | null;
  groupType?: string;
  monthlyBudgetCap?: number;
  notes?: string | null;
}): Promise<ExpenseCategory> {
  const res = await fetch('/api/expenses/categories', {
    method: 'POST',
    headers: buildStrictBearerHeaders(),
    body: JSON.stringify(payload),
  });
  return parseApiEnvelope<ExpenseCategory>(res);
}

export async function fetchCurrentActiveShiftIdApi(): Promise<string | null> {
  const res = await fetch('/api/pos/shifts/current', {
    headers: buildStrictBearerHeaders(),
  });
  const data = await parseApiEnvelope<{ activeShift?: { id?: string | null } | null; shift?: { id?: string | null } | null; id?: string | null }>(res);
  return data?.activeShift?.id ?? data?.shift?.id ?? data?.id ?? null;
}

export async function fetchProfitabilityReportApi(params?: {
  fromDate?: string;
  toDate?: string;
  branchId?: string | null;
}): Promise<ProfitabilityReport> {
  const qs = new URLSearchParams();
  if (params?.fromDate) qs.set('fromDate', params.fromDate);
  if (params?.toDate) qs.set('toDate', params.toDate);
  if (params?.branchId && params.branchId !== 'ALL') qs.set('branchId', params.branchId);
  const queryStr = qs.toString();
  const res = await fetch(`/api/finance/profitability${queryStr ? `?${queryStr}` : ''}`, {
    headers: buildStrictBearerHeaders(),
  });
  return parseApiEnvelope<ProfitabilityReport>(res);
}

export async function simulateProfitabilityWhatIfApi(
  payload: ProfitabilitySimulationRequest
): Promise<ProfitabilitySimulationResult> {
  const res = await fetch('/api/finance/profitability/simulate', {
    method: 'POST',
    headers: buildStrictBearerHeaders(),
    body: JSON.stringify(payload),
  });
  return parseApiEnvelope<ProfitabilitySimulationResult>(res);
}

export async function fetchProfitabilityInsightsApi(params?: {
  fromDate?: string;
  toDate?: string;
  branchId?: string | null;
}): Promise<ProfitabilityInsightsResponse> {
  const qs = new URLSearchParams();
  if (params?.fromDate) qs.set('fromDate', params.fromDate);
  if (params?.toDate) qs.set('toDate', params.toDate);
  if (params?.branchId && params.branchId !== 'ALL') qs.set('branchId', params.branchId);
  const queryStr = qs.toString();
  const res = await fetch(`/api/finance/profitability/insights${queryStr ? `?${queryStr}` : ''}`, {
    headers: buildStrictBearerHeaders(),
  });
  return parseApiEnvelope<ProfitabilityInsightsResponse>(res);
}
