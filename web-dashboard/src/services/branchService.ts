import { getStoredJwtToken, getTenantAuthHeaders } from '../lib/api-client';
import { BranchSummaryOption } from '../types/rbac';
import { getTranslation } from '../lib/i18n';

export interface BranchRecord {
  id: string;
  code: string;
  name: string;
  city?: string | null;
  address?: string | null;
  phone?: string | null;
  defaultWarehouseId?: string | null;
  defaultWarehouseName?: string | null;
  defaultCashBoxId?: string | null;
  defaultCashBoxName?: string | null;
  cardAccountId?: string | null;
  bankTransferAccountId?: string | null;
  zainCashAccountId?: string | null;
  qiCardAccountId?: string | null;
  isMainBranch: boolean;
  allowLinkedWarehouseSales?: boolean;
  internalWarehouseId?: string | null;
  internalWarehouseName?: string | null;
  linkedWarehouseIds?: string[];
  isActive: boolean;
  createdAtUtc: string;
  assignedUsersCount: number;
}

export interface BranchPlanQuota {
  currentCount: number;
  maxAllowed: number | null;
  canCreateMore: boolean;
  currentPlan: string;
  requiredPlan: string;
}

export interface BranchListResponse {
  branches: BranchRecord[];
  quota: BranchPlanQuota;
}

export interface MyBranchesResponse {
  allBranches: boolean;
  defaultBranchId: string | null;
  branches: BranchSummaryOption[];
}

export interface UpsertBranchPayload {
  name: string;
  city?: string | null;
  address?: string | null;
  phone?: string | null;
  defaultWarehouseId?: string | null;
  defaultCashBoxId?: string | null;
  createDefaultWarehouse?: boolean;
  createDefaultCashBox?: boolean;
  allowLinkedWarehouseSales?: boolean;
  linkedWarehouseIds?: string[];
}

/** Treasury accounts that receive non-cash sale payments in a branch. Null means not configured. */
export interface BranchPaymentAccountsPayload {
  cardAccountId: string | null;
  bankTransferAccountId: string | null;
  zainCashAccountId: string | null;
  qiCardAccountId: string | null;
}

export interface BranchPaymentAccountsResult extends BranchPaymentAccountsPayload {
  branchId: string;
  cashAccountId: string | null;
}

export interface StockTransferItemDto {
  id: string;
  productId: string;
  productName: string;
  sku: string;
  quantity: number;
  unitCost: number;
}

export type StockTransferStatus = 'InTransit' | 'Completed' | 'Cancelled';

export interface StockTransferDto {
  id: string;
  transferNumber: string;
  fromBranchId: string;
  fromBranchCode: string;
  fromBranchName: string;
  fromWarehouseId: string;
  fromWarehouseName: string;
  toBranchId: string;
  toBranchCode: string;
  toBranchName: string;
  toWarehouseId: string;
  toWarehouseName: string;
  status: StockTransferStatus | string;
  notes?: string | null;
  dispatchedBy: string;
  dispatchedAtUtc: string;
  receivedBy?: string | null;
  receivedAtUtc?: string | null;
  cancelledBy?: string | null;
  cancelledAtUtc?: string | null;
  cancelReason?: string | null;
  createdAtUtc: string;
  items: StockTransferItemDto[];
}

export interface StockTransferListResponse {
  transfers: StockTransferDto[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface CreateStockTransferPayload {
  fromBranchId?: string | null;
  fromWarehouseId: string;
  toBranchId: string;
  toWarehouseId: string;
  items: Array<{ productId: string; quantity: number }>;
  notes?: string | null;
}

export class BranchApiError extends Error {
  errorCode: string;
  domain: string;
  status: number;
  metadata?: Record<string, unknown>;

  constructor(
    errorCode: string,
    domain = 'BRANCH',
    status = 400,
    metadata?: Record<string, unknown>
  ) {
    super(errorCode);
    this.name = 'BranchApiError';
    this.errorCode = errorCode;
    this.domain = domain;
    this.status = status;
    this.metadata = metadata;
  }
}

async function parseApiEnvelope<T>(res: Response): Promise<T> {
  const payload = await res.json().catch(() => null);
  if (!res.ok || payload?.success === false) {
    const errorCode =
      typeof payload?.errorCode === 'string' && payload.errorCode
        ? payload.errorCode
        : 'ERR_UNKNOWN';
    const domain =
      typeof payload?.domain === 'string' && payload.domain
        ? payload.domain
        : 'BRANCH';
    throw new BranchApiError(errorCode, domain, res.status, payload?.metadata ?? payload?.details);
  }
  return (payload?.data !== undefined ? payload.data : payload) as T;
}

export function formatBranchErrorMessage(err: unknown, lang: 'ar' | 'en'): string {
  const code =
    err instanceof BranchApiError
      ? err.errorCode
      : typeof (err as any)?.errorCode === 'string'
        ? String((err as any).errorCode)
        : typeof (err as any)?.message === 'string' && (err as any).message.startsWith('ERR_')
          ? String((err as any).message)
          : 'ERR_UNKNOWN';

  const lookupKeys = [
    `errors.ERR.BRANCH.${code}`,
    `errors.ERR.PAYMENT.${code}`,
    `errors.ERR.SUBSCRIPTION.${code}`,
    `errors.ERR.INVENTORY.${code}`,
    `errors.ERR.AUTH.${code}`,
    `errors.ERR.SECURITY.${code}`,
    `errors.ERR.COMMON.${code}`,
    `errors.${code}`,
    'errors.ERR.COMMON.ERR_UNKNOWN',
  ];

  for (const key of lookupKeys) {
    const resolved = getTranslation(lang, key, '__MISSING__');
    if (resolved !== '__MISSING__' && resolved !== key) {
      const meta = err instanceof BranchApiError ? err.metadata : (err as any)?.metadata;
      if (meta && typeof meta === 'object') {
        return Object.entries(meta).reduce((acc, [k, v]) => {
          return acc.replace(`{${k}}`, String(v ?? ''));
        }, resolved);
      }
      return resolved;
    }
  }

  return getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN');
}

export async function fetchMyBranches(): Promise<MyBranchesResponse> {
  const res = await fetch('/api/branches/my', {
    method: 'GET',
    headers: getTenantAuthHeaders(),
  });
  return parseApiEnvelope<MyBranchesResponse>(res);
}

export async function fetchAllBranches(includeInactive = true): Promise<BranchListResponse> {
  const res = await fetch(`/api/branches?includeInactive=${includeInactive ? 'true' : 'false'}`, {
    method: 'GET',
    headers: getTenantAuthHeaders(),
  });
  return parseApiEnvelope<BranchListResponse>(res);
}

export async function createBranch(payload: UpsertBranchPayload): Promise<BranchRecord> {
  const res = await fetch('/api/branches', {
    method: 'POST',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify(payload),
  });
  const created = await parseApiEnvelope<BranchRecord>(res);
  window.dispatchEvent(new CustomEvent('zilox_branches_mutated'));
  return created;
}

export async function updateBranch(id: string, payload: UpsertBranchPayload): Promise<BranchRecord> {
  const res = await fetch(`/api/branches/${id}`, {
    method: 'PUT',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify(payload),
  });
  const updated = await parseApiEnvelope<BranchRecord>(res);
  window.dispatchEvent(new CustomEvent('zilox_branches_mutated'));
  return updated;
}

export async function setBranchPaymentAccounts(
  id: string,
  payload: BranchPaymentAccountsPayload
): Promise<BranchPaymentAccountsResult> {
  const token = getStoredJwtToken();
  const res = await fetch(`/api/branches/${id}/payment-accounts`, {
    method: 'PUT',
    headers: {
      'Content-Type': 'application/json',
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: JSON.stringify(payload),
  });
  const saved = await parseApiEnvelope<BranchPaymentAccountsResult>(res);
  window.dispatchEvent(new CustomEvent('zilox_branches_mutated'));
  return saved;
}

export async function toggleBranchStatus(id: string, isActive?: boolean): Promise<BranchRecord> {
  const res = await fetch(`/api/branches/${id}/status`, {
    method: 'PATCH',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify({ isActive }),
  });
  const updated = await parseApiEnvelope<BranchRecord>(res);
  window.dispatchEvent(new CustomEvent('zilox_branches_mutated'));
  return updated;
}

export async function fetchBranchUserIds(branchId: string): Promise<string[]> {
  const res = await fetch(`/api/branches/${branchId}/users`, {
    method: 'GET',
    headers: getTenantAuthHeaders(),
  });
  return parseApiEnvelope<string[]>(res);
}

export async function setBranchUserIds(branchId: string, userIds: string[]): Promise<string[]> {
  const res = await fetch(`/api/branches/${branchId}/users`, {
    method: 'PUT',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify({ userIds }),
  });
  const updated = await parseApiEnvelope<string[]>(res);
  window.dispatchEvent(new CustomEvent('zilox_branches_mutated'));
  return updated;
}

export async function fetchStockTransfers(params?: {
  status?: string;
  branchId?: string | null;
  page?: number;
  pageSize?: number;
}): Promise<StockTransferListResponse> {
  const qs = new URLSearchParams();
  if (params?.status && params.status !== 'ALL') qs.set('status', params.status);
  if (params?.branchId && params.branchId !== 'ALL') qs.set('branchId', params.branchId);
  if (params?.page) qs.set('page', String(params.page));
  if (params?.pageSize) qs.set('pageSize', String(params.pageSize));
  const suffix = qs.toString() ? `?${qs.toString()}` : '';
  const res = await fetch(`/api/stock-transfers${suffix}`, {
    method: 'GET',
    headers: getTenantAuthHeaders(),
  });
  return parseApiEnvelope<StockTransferListResponse>(res);
}

export async function dispatchStockTransfer(
  payload: CreateStockTransferPayload
): Promise<StockTransferDto> {
  const res = await fetch('/api/stock-transfers', {
    method: 'POST',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify(payload),
  });
  return parseApiEnvelope<StockTransferDto>(res);
}

export async function receiveStockTransfer(transferId: string): Promise<StockTransferDto> {
  const res = await fetch(`/api/stock-transfers/${transferId}/receive`, {
    method: 'POST',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify({}),
  });
  return parseApiEnvelope<StockTransferDto>(res);
}

export async function cancelStockTransfer(
  transferId: string,
  reason?: string
): Promise<StockTransferDto> {
  const res = await fetch(`/api/stock-transfers/${transferId}/cancel`, {
    method: 'POST',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify({ reason: reason || null }),
  });
  return parseApiEnvelope<StockTransferDto>(res);
}

export async function setBranchWarehouses(
  branchId: string,
  warehouseIds: string[]
): Promise<string[]> {
  const res = await fetch(`/api/branches/${branchId}/warehouses`, {
    method: 'PUT',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify({ warehouseIds }),
  });
  const updated = await parseApiEnvelope<string[]>(res);
  window.dispatchEvent(new CustomEvent('zilox_branches_mutated'));
  return updated;
}

export interface CreateRealWarehousePayload {
  name: string;
  code?: string | null;
  location?: string | null;
  managerName?: string | null;
  contactPhone?: string | null;
  storageType?: string | null;
  type?: 'WAREHOUSE' | 'STORE';
  totalCapacity?: number | null;
  branchId?: string | null;
  linkedBranchIds?: string[];
}

export interface RealWarehouseRecord {
  id: string;
  branchId?: string | null;
  branchName?: string;
  isStoreInternal?: boolean;
  locationType?: 'StoreInternal' | 'RealWarehouse';
  ownerBranchId?: string | null;
  ownerBranchName?: string;
  linkedBranchIds?: string[];
  type?: string;
  code: string;
  name: string;
  location?: string | null;
  manager?: string | null;
  phone?: string | null;
  storageType?: string;
  totalCapacity?: number;
  occupied?: number;
  itemsCount?: number;
  isActive?: boolean;
}

export async function fetchManagedWarehouses(allBranches = false): Promise<RealWarehouseRecord[]> {
  const res = await fetch(`/api/v1/warehouses?allBranches=${allBranches ? 'true' : 'false'}`, {
    method: 'GET',
    headers: getTenantAuthHeaders(),
  });
  if (!res.ok) {
    const body = await res.json().catch(() => null);
    throw new BranchApiError(
      body?.errorCode || `HTTP_${res.status}`,
      body?.domain || 'INVENTORY',
      res.status,
      body?.metadata
    );
  }
  const data = await res.json().catch(() => []);
  return Array.isArray(data) ? data : [];
}

export async function createRealWarehouse(
  payload: CreateRealWarehousePayload
): Promise<RealWarehouseRecord> {
  const res = await fetch('/api/v1/warehouses', {
    method: 'POST',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify({
      ...payload,
      type: payload.type || 'WAREHOUSE',
    }),
  });
  if (!res.ok) {
    const body = await res.json().catch(() => null);
    throw new BranchApiError(
      body?.errorCode || `HTTP_${res.status}`,
      body?.domain || 'INVENTORY',
      res.status,
      body?.metadata || body?.details
    );
  }
  const created = (await res.json()) as RealWarehouseRecord;
  window.dispatchEvent(new CustomEvent('zilox_branches_mutated'));
  return created;
}

export async function setWarehouseBranches(
  warehouseId: string,
  branchIds: string[]
): Promise<{ success: boolean; warehouseId: string; linkedBranchIds: string[] }> {
  const res = await fetch(`/api/v1/warehouses/${warehouseId}/branches`, {
    method: 'PUT',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify({ branchIds }),
  });
  if (!res.ok) {
    const body = await res.json().catch(() => null);
    throw new BranchApiError(
      body?.errorCode || `HTTP_${res.status}`,
      body?.domain || 'BRANCH',
      res.status,
      body?.metadata
    );
  }
  const updated = await res.json();
  window.dispatchEvent(new CustomEvent('zilox_branches_mutated'));
  return updated;
}
