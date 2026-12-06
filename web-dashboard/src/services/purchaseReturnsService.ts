import { getTranslation } from '../lib/i18n';
import { getStoredJwtToken, getTenantAuthHeaders } from '../lib/api-client';

/**
 * Purchase returns live on the server only (`/api/purchases/returns`).
 * Nothing here is cached in the browser: every read and write goes to the API,
 * and a failed request surfaces its error code instead of falling back to local data.
 */

export type PurchaseReturnStatus = 'DRAFT' | 'COMPLETED' | 'CANCELLED';
export type PurchaseReturnRefundMethod = 'SUPPLIER_CREDIT' | 'CASH_REFUND';

export interface PurchaseReturnItemRecord {
  id: string;
  purchaseBillItemId: string;
  productId: string;
  productSku: string;
  productName: string;
  unitOfMeasure: string;
  purchasedQuantity: number;
  previouslyReturnedQuantity: number;
  returnQuantity: number;
  unitCost: number;
  lineTotal: number;
  reason: string | null;
}

export interface PurchaseReturnRecord {
  id: string;
  returnNumber: string;
  originalBillId: string;
  originalBillNumber: string;
  supplierId: string;
  supplierName: string;
  warehouseId: string;
  warehouseName: string;
  returnDate: string;
  status: string;
  totalAmount: number;
  currency: string;
  refundMethod: string;
  cashBoxId: string | null;
  cashBoxName: string | null;
  notes: string | null;
  approvedBy: string | null;
  approvedAt: string | null;
  items: PurchaseReturnItemRecord[];
}

export interface ReturnableBillOption {
  id: string;
  billNumber: string;
  supplierName: string;
  targetWarehouseId: string;
}

export interface ReturnableBillItemRecord {
  purchaseBillItemId: string;
  productId: string;
  productSku: string;
  productName: string;
  unitOfMeasure: string;
  purchasedQuantity: number;
  previouslyReturnedQuantity: number;
  availableToReturnQuantity: number;
  unitCost: number;
}

export interface ReturnWarehouseOption {
  id: string;
  name: string;
}

export interface CreatePurchaseReturnInput {
  originalBillId: string;
  warehouseId: string;
  refundMethod: PurchaseReturnRefundMethod;
  cashBoxId?: string;
  notes?: string;
  items: Array<{ purchaseBillItemId: string; productId: string; returnQuantity: number; reason?: string }>;
}

/** Error carrying the server's error code and domain, so the screen can translate it. */
export class PurchaseReturnApiError extends Error {
  readonly errorCode: string;
  readonly domain: string;

  constructor(errorCode: string, domain: string) {
    super(errorCode);
    this.name = 'PurchaseReturnApiError';
    this.errorCode = errorCode;
    this.domain = domain;
  }
}

interface ServerEnvelope<T> {
  success?: boolean;
  data?: T;
  errorCode?: string;
  domain?: string;
}

const LOAD_FAILED = 'ERR_PURCHASE_RETURNS_LOAD_FAILED';
const WRITE_FAILED = 'ERR_PURCHASE_RETURN_REQUEST_FAILED';

async function sendRequest(url: string, init: RequestInit, fallbackCode: string): Promise<{ res: Response; body: unknown }> {
  if (!getStoredJwtToken()) throw new PurchaseReturnApiError('ERR_UNAUTHORIZED', 'COMMON');
  let res: Response;
  try {
    res = await fetch(url, { ...init, headers: getTenantAuthHeaders() });
  } catch {
    throw new PurchaseReturnApiError('ERR_NETWORK', 'COMMON');
  }
  let body: unknown = null;
  const text = await res.text();
  if (text) {
    try {
      body = JSON.parse(text);
    } catch {
      throw new PurchaseReturnApiError(fallbackCode, 'PURCHASES');
    }
  }
  return { res, body };
}

function failureFrom(body: unknown, fallbackCode: string): PurchaseReturnApiError {
  const env = (body && typeof body === 'object' ? body : {}) as ServerEnvelope<unknown>;
  return new PurchaseReturnApiError(
    env.errorCode || fallbackCode,
    env.domain || 'PURCHASES'
  );
}

/** For endpoints that answer with the `{ success, data, errorCode, domain }` envelope. */
async function envelopeRequest<T>(url: string, init: RequestInit, fallbackCode: string): Promise<T> {
  const { res, body } = await sendRequest(url, init, fallbackCode);
  const env = body as ServerEnvelope<T> | null;
  if (!res.ok || !env || env.success !== true || env.data === undefined) {
    throw failureFrom(body, fallbackCode);
  }
  return env.data;
}

/** For older endpoints that answer with a bare JSON array. */
async function arrayRequest<T>(url: string): Promise<T[]> {
  const { res, body } = await sendRequest(url, {}, LOAD_FAILED);
  if (!res.ok || !Array.isArray(body)) {
    throw failureFrom(body, LOAD_FAILED);
  }
  return body as T[];
}

interface ServerReturnItem {
  id: string;
  purchaseBillItemId: string;
  productId: string;
  productSku: string | null;
  productName: string | null;
  unitOfMeasure: string | null;
  purchasedQuantity: number;
  previouslyReturnedQuantity: number;
  returnQuantity: number;
  unitCost: number;
  lineTotal: number;
  reason: string | null;
}

interface ServerReturn {
  id: string;
  returnNumber: string;
  originalBillId: string;
  originalBillNumber: string | null;
  supplierId: string;
  supplierName: string | null;
  warehouseId: string;
  warehouseName: string | null;
  returnDate: string;
  status: string;
  totalAmount: number;
  currency: string;
  refundMethod: string;
  cashBoxId: string | null;
  cashBoxName: string | null;
  notes: string | null;
  approvedBy: string | null;
  approvedAt: string | null;
  items: ServerReturnItem[] | null;
}

function mapReturn(r: ServerReturn): PurchaseReturnRecord {
  return {
    id: r.id,
    returnNumber: r.returnNumber,
    originalBillId: r.originalBillId,
    originalBillNumber: r.originalBillNumber ?? '',
    supplierId: r.supplierId,
    supplierName: r.supplierName ?? '',
    warehouseId: r.warehouseId,
    warehouseName: r.warehouseName ?? '',
    returnDate: r.returnDate,
    status: r.status,
    totalAmount: r.totalAmount,
    currency: r.currency,
    refundMethod: r.refundMethod,
    cashBoxId: r.cashBoxId,
    cashBoxName: r.cashBoxName,
    notes: r.notes,
    approvedBy: r.approvedBy,
    approvedAt: r.approvedAt,
    items: (r.items ?? []).map(i => ({
      id: i.id,
      purchaseBillItemId: i.purchaseBillItemId,
      productId: i.productId,
      productSku: i.productSku ?? '',
      productName: i.productName ?? '',
      unitOfMeasure: i.unitOfMeasure ?? '',
      purchasedQuantity: i.purchasedQuantity,
      previouslyReturnedQuantity: i.previouslyReturnedQuantity,
      returnQuantity: i.returnQuantity,
      unitCost: i.unitCost,
      lineTotal: i.lineTotal,
      reason: i.reason
    }))
  };
}

export async function fetchPurchaseReturns(): Promise<PurchaseReturnRecord[]> {
  const rows = await envelopeRequest<ServerReturn[]>('/api/purchases/returns', {}, LOAD_FAILED);
  if (!Array.isArray(rows)) throw new PurchaseReturnApiError(LOAD_FAILED, 'PURCHASES');
  return rows.map(mapReturn);
}

interface ServerBillRow {
  id: string;
  billNumber: string;
  supplierName: string | null;
  targetWarehouseId: string | null;
  billStatus: string | null;
  receivingStatus: string | null;
}

/** Posted bills whose goods were received: the only bills the server accepts a return against. */
export async function fetchReturnableBills(): Promise<ReturnableBillOption[]> {
  const rows = await arrayRequest<ServerBillRow>('/api/purchases');
  return rows
    .filter(b =>
      b.billStatus === 'POSTED' &&
      (b.receivingStatus === 'RECEIVED' || b.receivingStatus === 'RECEIVED_WITH_DISCREPANCY'))
    .map(b => ({
      id: b.id,
      billNumber: b.billNumber,
      supplierName: b.supplierName ?? '',
      targetWarehouseId: b.targetWarehouseId ?? ''
    }));
}

export async function fetchReturnableItems(billId: string): Promise<ReturnableBillItemRecord[]> {
  const rows = await envelopeRequest<ReturnableBillItemRecord[]>(
    `/api/purchases/bills/${encodeURIComponent(billId)}/returnable-items`,
    {},
    LOAD_FAILED
  );
  if (!Array.isArray(rows)) throw new PurchaseReturnApiError(LOAD_FAILED, 'PURCHASES');
  return rows;
}

interface ServerWarehouseRow {
  id: string;
  name: string | null;
  code: string | null;
}

export async function fetchReturnWarehouses(): Promise<ReturnWarehouseOption[]> {
  const rows = await arrayRequest<ServerWarehouseRow>('/api/warehouses?includeRealWarehouses=true');
  return rows.map(w => ({ id: w.id, name: w.name || w.code || w.id }));
}

export async function createPurchaseReturn(input: CreatePurchaseReturnInput): Promise<PurchaseReturnRecord> {
  const created = await envelopeRequest<ServerReturn>('/api/purchases/returns', {
    method: 'POST',
    body: JSON.stringify({
      originalBillId: input.originalBillId,
      warehouseId: input.warehouseId,
      refundMethod: input.refundMethod,
      cashBoxId: input.refundMethod === 'CASH_REFUND' ? input.cashBoxId : undefined,
      notes: input.notes,
      items: input.items
    })
  }, WRITE_FAILED);
  return mapReturn(created);
}

export async function approvePurchaseReturn(id: string): Promise<PurchaseReturnRecord> {
  const approved = await envelopeRequest<ServerReturn>(
    `/api/purchases/returns/${encodeURIComponent(id)}/approve`,
    { method: 'POST', body: JSON.stringify({}) },
    WRITE_FAILED
  );
  return mapReturn(approved);
}

/** Server error code → translated message (server domain first, then PURCHASES, then shared keys). */
export function formatPurchaseReturnError(err: unknown, lang: string): string {
  const fallback = getTranslation(lang, `errors.ERR.PURCHASES.${WRITE_FAILED}`);
  if (!(err instanceof PurchaseReturnApiError)) return fallback;
  const candidates = [
    `errors.ERR.${err.domain}.${err.errorCode}`,
    `errors.ERR.PURCHASES.${err.errorCode}`,
    `errors.${err.errorCode}`,
    `errors.ERR.COMMON.${err.errorCode}`
  ];
  for (const key of candidates) {
    const text = getTranslation(lang, key, '');
    if (text) return text;
  }
  return fallback;
}
