import { getStoredJwtToken } from '../lib/api-client';
import type {
  BatchScanResult,
  ExpiryRadarSummary,
  InventoryBatchItem,
} from '../types/batches';

export class BatchApiError extends Error {
  public readonly statusCode: number;
  public readonly errorCode: string;
  public readonly domain: string;
  public readonly metadata?: Record<string, unknown>;

  constructor(
    statusCode: number,
    errorCode: string,
    domain = 'INVENTORY',
    metadata?: Record<string, unknown>,
  ) {
    super(errorCode);
    this.statusCode = statusCode;
    this.errorCode = errorCode;
    this.domain = domain;
    this.metadata = metadata;
  }
}

interface ApiEnvelope<T> {
  success?: boolean;
  data?: T;
  errorCode?: string;
  domain?: string;
  metadata?: Record<string, unknown>;
}

function authHeaders(withJson = false): HeadersInit {
  const token = getStoredJwtToken();
  const headers: Record<string, string> = {};
  if (token) {
    headers.Authorization = `Bearer ${token}`;
  }
  if (withJson) {
    headers['Content-Type'] = 'application/json';
  }
  return headers;
}

async function parseApiResponse<T>(res: Response): Promise<T> {
  const body = (await res.json().catch(() => null)) as ApiEnvelope<T> | null;
  if (!res.ok) {
    throw new BatchApiError(
      res.status,
      body?.errorCode ?? 'ERR_UNKNOWN',
      body?.domain ?? 'INVENTORY',
      body?.metadata,
    );
  }
  if (body && body.data !== undefined) {
    return body.data;
  }
  throw new BatchApiError(res.status, 'ERR_UNKNOWN', 'COMMON');
}

export async function fetchInventoryBatches(params?: {
  branchId?: string | null;
  warehouseId?: string | null;
  productId?: string | null;
  alertLevel?: string | null;
  status?: string | null;
  search?: string | null;
  includeDepleted?: boolean;
  limit?: number;
}): Promise<InventoryBatchItem[]> {
  const qs = new URLSearchParams();
  if (params?.branchId) qs.set('branchId', params.branchId);
  if (params?.warehouseId && params.warehouseId !== 'ALL') qs.set('warehouseId', params.warehouseId);
  if (params?.productId) qs.set('productId', params.productId);
  if (params?.alertLevel && params.alertLevel !== 'ALL') qs.set('alertLevel', params.alertLevel);
  if (params?.status && params.status !== 'ALL') qs.set('status', params.status);
  if (params?.search) qs.set('search', params.search);
  if (params?.includeDepleted) qs.set('includeDepleted', 'true');
  if (params?.limit) qs.set('limit', String(params.limit));

  const query = qs.toString();
  const res = await fetch(`/api/inventory/batches${query ? `?${query}` : ''}`, {
    headers: authHeaders(),
  });
  return parseApiResponse<InventoryBatchItem[]>(res);
}

export async function fetchPosProductBatches(
  productId: string,
  warehouseId: string,
): Promise<InventoryBatchItem[]> {
  const qs = new URLSearchParams({ warehouseId });
  const res = await fetch(
    `/api/inventory/batches/pos-product/${encodeURIComponent(productId)}?${qs.toString()}`,
    { headers: authHeaders() },
  );
  return parseApiResponse<InventoryBatchItem[]>(res);
}

export async function lookupBatchByCode(
  warehouseId: string,
  code: string,
): Promise<InventoryBatchItem> {
  const qs = new URLSearchParams({ warehouseId, code });
  const res = await fetch(`/api/inventory/batches/lookup?${qs.toString()}`, {
    headers: authHeaders(),
  });
  return parseApiResponse<InventoryBatchItem>(res);
}

export async function fetchExpiryRadarSummary(params?: {
  branchId?: string | null;
  warehouseId?: string | null;
  refresh?: boolean;
}): Promise<ExpiryRadarSummary> {
  const qs = new URLSearchParams();
  if (params?.branchId) qs.set('branchId', params.branchId);
  if (params?.warehouseId && params.warehouseId !== 'ALL') qs.set('warehouseId', params.warehouseId);
  if (params?.refresh) qs.set('refresh', 'true');
  const query = qs.toString();

  const res = await fetch(`/api/inventory/batches/radar-summary${query ? `?${query}` : ''}`, {
    headers: authHeaders(),
  });
  return parseApiResponse<ExpiryRadarSummary>(res);
}

export async function triggerExpiryScan(): Promise<BatchScanResult> {
  const res = await fetch('/api/inventory/batches/scan', {
    method: 'POST',
    headers: authHeaders(true),
  });
  return parseApiResponse<BatchScanResult>(res);
}

export async function disposeExpiredBatch(
  batchId: string,
  payload: { reason: string; notes?: string },
): Promise<InventoryBatchItem> {
  const res = await fetch(`/api/inventory/batches/${encodeURIComponent(batchId)}/dispose`, {
    method: 'POST',
    headers: authHeaders(true),
    body: JSON.stringify(payload),
  });
  return parseApiResponse<InventoryBatchItem>(res);
}

export async function returnBatchToSupplier(
  batchId: string,
  payload: {
    supplierId?: string;
    quantity?: number;
    refundMethod: 'SUPPLIER_CREDIT' | 'CASH_REFUND' | 'BANK_REFUND';
    cashBoxId?: string;
    reason?: string;
    notes?: string;
  },
): Promise<{
  returnNumber: string;
  batch: InventoryBatchItem;
  supplierId: string;
  supplierNewBalance: number;
  totalAmount: number;
  refundMethod: string;
}> {
  const res = await fetch(`/api/inventory/batches/${encodeURIComponent(batchId)}/return-to-supplier`, {
    method: 'POST',
    headers: authHeaders(true),
    body: JSON.stringify(payload),
  });
  return parseApiResponse(res);
}

export async function createExpiryClearancePromo(
  batchId: string,
  payload: {
    clearanceDiscountPercent: number;
    clearanceBundleTag?: string;
    notes?: string;
  },
): Promise<InventoryBatchItem> {
  const res = await fetch(`/api/inventory/batches/${encodeURIComponent(batchId)}/clearance-promo`, {
    method: 'POST',
    headers: authHeaders(true),
    body: JSON.stringify(payload),
  });
  return parseApiResponse<InventoryBatchItem>(res);
}

export async function setBatchQuarantine(
  batchId: string,
  payload: { quarantined: boolean; reason?: string },
): Promise<InventoryBatchItem> {
  const res = await fetch(`/api/inventory/batches/${encodeURIComponent(batchId)}/quarantine`, {
    method: 'POST',
    headers: authHeaders(true),
    body: JSON.stringify(payload),
  });
  return parseApiResponse<InventoryBatchItem>(res);
}
