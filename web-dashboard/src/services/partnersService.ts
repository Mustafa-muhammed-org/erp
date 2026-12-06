import {
  KEYS,
  safeGet,
  safeSet
} from './storageService';
import { getTranslation } from '../lib/i18n';

export type PartnerPeriod = 'today' | 'week' | 'month' | 'last_month' | 'year' | 'custom';
export type PartnerTransactionType = 'Withdrawal' | 'ProfitPayout' | 'CapitalInjection';

export interface PartnerItemSummary {
  id: string;
  name: string;
  phone?: string | null;
  capitalAmount: number;
  profitSharePercent: number;
  isActive: boolean;
  notes?: string | null;
  earnedProfit: number;
  totalWithdrawals: number;
  netPayableBalance: number;
  createdAt: string;
}

export interface PartnersSummaryResponse {
  period: PartnerPeriod | string;
  fromDate: string;
  toDate: string;
  totalRevenue: number;
  totalCogs: number;
  totalExpenses: number;
  totalNetProfit: number;
  allocatedSharePercent: number;
  unallocatedSharePercent: number;
  partners: PartnerItemSummary[];
}

export interface PartnerTransactionItem {
  id: string;
  partnerId: string;
  transactionType: PartnerTransactionType | string;
  amount: number;
  notes?: string | null;
  shiftId?: string | null;
  createdBy?: string | null;
  createdAt: string;
}

export interface PaginatedPartnerTransactions {
  partnerId: string;
  partnerName: string;
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  items: PartnerTransactionItem[];
}

export interface UpsertPartnerPayload {
  name: string;
  phone?: string | null;
  capitalAmount: number;
  profitSharePercent: number;
  isActive: boolean;
  notes?: string | null;
}

export interface RecordPartnerTransactionPayload {
  transactionType: PartnerTransactionType;
  amount: number;
  notes?: string | null;
  shiftId?: string | null;
  deductFromTreasury: boolean;
  /** The cash box the money leaves or enters; required when deductFromTreasury is true. */
  cashBoxId?: string | null;
}

interface LocalPartnerRecord {
  id: string;
  name: string;
  phone?: string | null;
  capitalAmount: number;
  profitSharePercent: number;
  isActive: boolean;
  notes?: string | null;
  createdAt: string;
}

import { getStoredJwtToken, getTenantAuthHeaders } from '../lib/api-client';

function getAuthToken(): string | null {
  return getStoredJwtToken();
}

function authHeaders(): Record<string, string> {
  return getTenantAuthHeaders();
}

function isUuid(val?: string | null): boolean {
  return Boolean(val && /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(val));
}

function round4(n: number): number {
  return Math.round((Number(n) || 0) * 10000) / 10000;
}

function round2(n: number): number {
  return Math.round((Number(n) || 0) * 100) / 100;
}

function createApiError(errorCode: string, metadata?: Record<string, any>): Error & { metadata?: Record<string, any> } {
  const err = new Error(errorCode) as Error & { metadata?: Record<string, any> };
  if (metadata) err.metadata = metadata;
  return err;
}

export function formatPartnerErrorMessage(err: any, lang: string): string {
  const code = String(err?.message || 'ERR_UNKNOWN').trim();
  const translated = getTranslation(lang, `errors.ERR.PARTNERS.${code}`, '');
  if (translated) {
    const remaining = err?.metadata?.remainingAvailable ?? err?.metadata?.remaining ?? '';
    return translated.replace('{remaining}', String(remaining));
  }
  return code;
}

export async function fetchPartnersSummary(
  period: PartnerPeriod = 'month',
  customRange?: { from?: string; to?: string }
): Promise<PartnersSummaryResponse> {
  if (!getAuthToken()) throw createApiError('ERR_UNAUTHORIZED');

  const params = new URLSearchParams({ period });
  if (period === 'custom') {
    if (customRange?.from) params.set('fromDate', customRange.from);
    if (customRange?.to) params.set('toDate', customRange.to);
  }

  let res: Response;
  try {
    res = await fetch(`/api/partners/summary?${params.toString()}`, { headers: authHeaders() });
  } catch {
    throw createApiError('ERR_NETWORK');
  }
  const json = (await res.json().catch(() => null)) as
    | { success?: boolean; data?: PartnersSummaryResponse; errorCode?: string }
    | null;
  if (!res.ok || !json?.success || !json.data) {
    throw createApiError(json?.errorCode || 'ERR_PARTNERS_SUMMARY_FAILED');
  }
  return json.data;
}

export async function createPartner(payload: UpsertPartnerPayload): Promise<PartnerItemSummary> {
  if (!payload.name || !payload.name.trim()) {
    throw createApiError('ERR_PARTNER_NAME_REQUIRED');
  }
  if (payload.profitSharePercent <= 0 || payload.profitSharePercent > 100) {
    throw createApiError('ERR_INVALID_PARTNER_SHARE');
  }
  if (payload.capitalAmount < 0) {
    throw createApiError('ERR_INVALID_CAPITAL_AMOUNT');
  }

  const token = getAuthToken();
  if (token) {
    try {
      const res = await fetch('/api/partners', {
        method: 'POST',
        headers: authHeaders(),
        body: JSON.stringify(payload)
      });
      const json = await res.json().catch(() => null);
      if (res.ok && json?.success && json.data) {
        return json.data;
      }
      if (res.status >= 400 && res.status < 500 && json?.errorCode) {
        throw createApiError(json.errorCode, json.metadata);
      }
    } catch (err: any) {
      if (err?.message?.startsWith('ERR_')) throw err;
    }
  }

  const existing = safeGet<LocalPartnerRecord[]>(KEYS.PARTNERS, []);
  if (payload.isActive) {
    const currentAllocated = round2(existing.filter(p => p.isActive).reduce((s, p) => s + p.profitSharePercent, 0));
    const remaining = Math.max(0, round2(100 - currentAllocated));
    if (round2(currentAllocated + payload.profitSharePercent) > 100) {
      throw createApiError('ERR_PARTNER_SHARE_EXCEEDS_100', {
        currentAllocated,
        remainingAvailable: remaining
      });
    }
  }

  const created: LocalPartnerRecord = {
    id: `PRT-${Date.now()}-${Math.floor(100 + Math.random() * 900)}`,
    name: payload.name.trim(),
    phone: payload.phone?.trim() || null,
    capitalAmount: round4(payload.capitalAmount),
    profitSharePercent: round2(payload.profitSharePercent),
    isActive: payload.isActive,
    notes: payload.notes?.trim() || null,
    createdAt: new Date().toISOString()
  };

  safeSet(KEYS.PARTNERS, [created, ...existing]);
  return {
    ...created,
    earnedProfit: 0,
    totalWithdrawals: 0,
    netPayableBalance: 0
  };
}

export async function updatePartner(partnerId: string, payload: UpsertPartnerPayload): Promise<PartnerItemSummary> {
  if (!payload.name || !payload.name.trim()) {
    throw createApiError('ERR_PARTNER_NAME_REQUIRED');
  }
  if (payload.profitSharePercent <= 0 || payload.profitSharePercent > 100) {
    throw createApiError('ERR_INVALID_PARTNER_SHARE');
  }
  if (payload.capitalAmount < 0) {
    throw createApiError('ERR_INVALID_CAPITAL_AMOUNT');
  }

  const token = getAuthToken();
  if (token && isUuid(partnerId)) {
    try {
      const res = await fetch(`/api/partners/${encodeURIComponent(partnerId)}`, {
        method: 'PUT',
        headers: authHeaders(),
        body: JSON.stringify(payload)
      });
      const json = await res.json().catch(() => null);
      if (res.ok && json?.success && json.data) {
        return json.data;
      }
      if (res.status >= 400 && res.status < 500 && json?.errorCode) {
        throw createApiError(json.errorCode, json.metadata);
      }
    } catch (err: any) {
      if (err?.message?.startsWith('ERR_')) throw err;
    }
  }

  const existing = safeGet<LocalPartnerRecord[]>(KEYS.PARTNERS, []);
  const targetIndex = existing.findIndex(p => p.id === partnerId);
  if (targetIndex < 0) {
    throw createApiError('ERR_PARTNER_NOT_FOUND');
  }

  if (payload.isActive) {
    const currentAllocated = round2(
      existing.filter(p => p.isActive && p.id !== partnerId).reduce((s, p) => s + p.profitSharePercent, 0)
    );
    const remaining = Math.max(0, round2(100 - currentAllocated));
    if (round2(currentAllocated + payload.profitSharePercent) > 100) {
      throw createApiError('ERR_PARTNER_SHARE_EXCEEDS_100', {
        currentAllocated,
        remainingAvailable: remaining
      });
    }
  }

  const updated: LocalPartnerRecord = {
    ...existing[targetIndex],
    name: payload.name.trim(),
    phone: payload.phone?.trim() || null,
    capitalAmount: round4(payload.capitalAmount),
    profitSharePercent: round2(payload.profitSharePercent),
    isActive: payload.isActive,
    notes: payload.notes?.trim() || null
  };

  const next = [...existing];
  next[targetIndex] = updated;
  safeSet(KEYS.PARTNERS, next);

  return {
    ...updated,
    earnedProfit: 0,
    totalWithdrawals: 0,
    netPayableBalance: 0
  };
}

export async function recordPartnerTransaction(
  partnerId: string,
  payload: RecordPartnerTransactionPayload
): Promise<PartnerTransactionItem> {
  if (payload.amount <= 0) {
    throw createApiError('ERR_INVALID_TRANSACTION_AMOUNT');
  }
  if (payload.deductFromTreasury && !isUuid(payload.cashBoxId)) {
    throw createApiError('ERR_TREASURY_ACCOUNT_REQUIRED');
  }

  // Partner money moves are recorded by the server only: there is no local copy to fall back to.
  if (!getAuthToken()) {
    throw createApiError('ERR_UNAUTHORIZED');
  }
  if (!isUuid(partnerId)) {
    throw createApiError('ERR_PARTNER_NOT_FOUND');
  }

  let res: Response;
  try {
    res = await fetch(`/api/partners/${encodeURIComponent(partnerId)}/transactions`, {
      method: 'POST',
      headers: authHeaders(),
      body: JSON.stringify({
        transactionType: payload.transactionType,
        amount: payload.amount,
        notes: payload.notes ?? null,
        shiftId: isUuid(payload.shiftId) ? payload.shiftId : null,
        deductFromTreasury: payload.deductFromTreasury,
        cashBoxId: payload.deductFromTreasury ? payload.cashBoxId : null
      })
    });
  } catch {
    throw createApiError('ERR_NETWORK');
  }

  const json = await res.json().catch(() => null);
  if (res.ok && json?.success && json.data) {
    return json.data;
  }
  throw createApiError(json?.errorCode || 'ERR_PARTNER_TRANSACTION_FAILED', json?.metadata);
}

export async function fetchPartnerStatement(
  partnerId: string,
  page = 1,
  pageSize = 15
): Promise<PaginatedPartnerTransactions> {
  const token = getAuthToken();
  if (token && isUuid(partnerId)) {
    try {
      const res = await fetch(
        `/api/partners/${encodeURIComponent(partnerId)}/transactions?page=${page}&pageSize=${pageSize}`,
        { headers: authHeaders() }
      );
      if (res.ok) {
        const json = await res.json().catch(() => null);
        if (json?.success && json.data) {
          return json.data;
        }
      }
    } catch {
      // Fallback to local
    }
  }

  const partners = safeGet<LocalPartnerRecord[]>(KEYS.PARTNERS, []);
  const partner = partners.find(p => p.id === partnerId);
  if (!partner) {
    throw createApiError('ERR_PARTNER_NOT_FOUND');
  }

  const allTxs = safeGet<PartnerTransactionItem[]>(KEYS.PARTNER_TRANSACTIONS, [])
    .filter(t => t.partnerId === partnerId)
    .sort((a, b) => new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime());

  const safePageSize = Math.min(100, Math.max(1, pageSize));
  const totalCount = allTxs.length;
  const totalPages = Math.max(1, Math.ceil(totalCount / safePageSize));
  const safePage = Math.min(Math.max(1, page), totalPages);
  const start = (safePage - 1) * safePageSize;

  return {
    partnerId: partner.id,
    partnerName: partner.name,
    page: safePage,
    pageSize: safePageSize,
    totalCount,
    totalPages,
    items: allTxs.slice(start, start + safePageSize)
  };
}

export interface DashboardSummaryResponse {
  period: string;
  canViewProfits: boolean;
  totalRevenue: number;
  totalExpenses: number;
  netProfit: number;
  invoicesCount: number;
  treasuryCashBalance: number;
  treasuryBankBalance: number;
  treasuryTotalBalance: number;
  inventoryValuation: number;
  lowStockCount: number;
  receivablesTotalBalance: number;
  receivablesCustomersCount: number;
  overdueInstallmentsCount: number;
  overdueInstallmentsAmount: number;
  totalInstallmentsRemaining: number;
  partnersSummary: PartnersSummaryResponse | null;
}

const UUID_REGEX = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;

function mapDashboardPeriod(dateRangeId: string): PartnerPeriod {
  if (
    dateRangeId === 'today' ||
    dateRangeId === 'week' ||
    dateRangeId === 'month' ||
    dateRangeId === 'last_month' ||
    dateRangeId === 'year' ||
    dateRangeId === 'custom'
  ) {
    return dateRangeId;
  }
  return 'month';
}

export async function fetchDashboardSummary(
  dateRangeId: string,
  warehouseId?: string,
  customRange?: { from?: string; to?: string },
  branchId?: string
): Promise<DashboardSummaryResponse> {
  const mappedPeriod = mapDashboardPeriod(dateRangeId);
  if (!getAuthToken()) throw new Error('ERR_UNAUTHORIZED');

  const params = new URLSearchParams({ period: mappedPeriod });
  if (warehouseId && warehouseId !== 'ALL' && UUID_REGEX.test(warehouseId)) {
    params.set('warehouseId', warehouseId);
  }
  if (branchId && branchId !== 'ALL' && UUID_REGEX.test(branchId)) {
    params.set('branchId', branchId);
  }
  if (mappedPeriod === 'custom') {
    if (customRange?.from) params.set('fromDate', customRange.from);
    if (customRange?.to) params.set('toDate', customRange.to);
  }
  let res: Response;
  try {
    res = await fetch(`/api/dashboard/summary?${params.toString()}`, {
      headers: authHeaders()
    });
  } catch {
    throw new Error('ERR_NETWORK');
  }
  const json = await res.json().catch(() => null);
  if (!res.ok || !json?.success || !json.data) {
    throw new Error(json?.errorCode || 'ERR_DASHBOARD_SUMMARY_FAILED');
  }
  return json.data as DashboardSummaryResponse;
}

export async function fetchDashboardPartnersSummary(
  dateRangeId: string,
  warehouseId?: string,
  customRange?: { from?: string; to?: string }
): Promise<PartnersSummaryResponse | null> {
  if (!getAuthToken()) throw createApiError('ERR_UNAUTHORIZED');

  const mappedPeriod = mapDashboardPeriod(dateRangeId);
  const params = new URLSearchParams({ period: mappedPeriod });
  if (warehouseId && warehouseId !== 'ALL' && UUID_REGEX.test(warehouseId)) {
    params.set('warehouseId', warehouseId);
  }
  if (mappedPeriod === 'custom') {
    if (customRange?.from) params.set('fromDate', customRange.from);
    if (customRange?.to) params.set('toDate', customRange.to);
  }

  let res: Response;
  try {
    res = await fetch(`/api/dashboard/summary?${params.toString()}`, { headers: authHeaders() });
  } catch {
    throw createApiError('ERR_NETWORK');
  }
  const json = (await res.json().catch(() => null)) as
    | { success?: boolean; data?: { partnersSummary?: PartnersSummaryResponse | null }; errorCode?: string }
    | null;
  if (!res.ok || !json?.success || !json.data) {
    throw createApiError(json?.errorCode || 'ERR_PARTNERS_SUMMARY_FAILED');
  }
  return json.data.partnersSummary ?? null;
}
