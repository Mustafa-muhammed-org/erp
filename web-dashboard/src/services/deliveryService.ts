import { getTenantAuthHeaders } from '../lib/api-client';
import { getTranslation } from '../lib/i18n';

export type DeliveryStatus =
  | 'pending_preparation'
  | 'dispatched'
  | 'delivered_collected'
  | 'postponed'
  | 'returned';

export type DeliveryMode = 'INTERNAL_DRIVER' | 'EXTERNAL_PROVIDER';
export type DeliveryFeeBearer = 'CUSTOMER' | 'FREE' | 'MERCHANT';
export type DeliverySourceChannel = 'POS' | 'INVOICE' | 'ONLINE_STORE';

export interface DeliveryShipmentItemDto {
  id: string;
  productId?: string | null;
  productName: string;
  sku?: string | null;
  quantity: number;
  unitPrice: number;
  lineTotal: number;
}

export interface DeliveryStatusLogDto {
  id: string;
  previousStatus?: string | null;
  newStatus: DeliveryStatus;
  source: string;
  actorName: string;
  notes?: string | null;
  createdAtUtc: string;
}

export interface DeliveryShipmentDto {
  id: string;
  shipmentNumber: string;
  branchId?: string | null;
  warehouseId: string;
  warehouseName?: string | null;
  returnWarehouseId?: string | null;
  salesInvoiceId?: string | null;
  invoiceNumber?: string | null;
  sourceChannel: DeliverySourceChannel | string;
  sourceOrderReference?: string | null;
  deliveryMode: DeliveryMode;
  driverUserId?: string | null;
  driverName?: string | null;
  providerId?: string | null;
  providerCode?: string | null;
  providerName?: string | null;
  externalTrackingNumber?: string | null;
  externalOrderId?: string | null;
  customerId?: string | null;
  customerName: string;
  primaryPhone: string;
  secondaryPhone?: string | null;
  governorate: string;
  district?: string | null;
  address: string;
  nearestLandmark?: string | null;
  deliveryNotes?: string | null;
  currency: string;
  itemsSubtotal: number;
  deliveryFee: number;
  feeBearer: DeliveryFeeBearer;
  codAmount: number;
  codCollectedAmount: number;
  status: DeliveryStatus;
  postponedReason?: string | null;
  returnReason?: string | null;
  stockReturned: boolean;
  returnStockMovementId?: string | null;
  stockReturnedAtUtc?: string | null;
  codSettled: boolean;
  codSettlementId?: string | null;
  codSettledAtUtc?: string | null;
  dispatchedAtUtc?: string | null;
  deliveredAtUtc?: string | null;
  returnedAtUtc?: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  items: DeliveryShipmentItemDto[];
  statusLogs: DeliveryStatusLogDto[];
}

export interface DeliveryOverviewResponseDto {
  isDriverView: boolean;
  pendingCount: number;
  dispatchedCount: number;
  deliveredCollectedCount: number;
  postponedCount: number;
  returnedCount: number;
  pendingCodTotal: number;
  unsettledDriverCodTotal: number;
  shipments: DeliveryShipmentDto[];
}

export interface DriverSummaryDto {
  userId: string;
  username: string;
  fullName: string;
  phone?: string | null;
  activeShipmentsCount: number;
  unsettledCount: number;
  unsettledCodAmount: number;
}

export interface DeliveryProviderDto {
  id: string;
  code: string;
  name: string;
  providerType: string;
  apiBaseUrl?: string | null;
  merchantId?: string | null;
  hasApiKey: boolean;
  hasWebhookSecret: boolean;
  regionMapping: Record<string, string>;
  defaultFee: number;
  isSandbox: boolean;
  isActive: boolean;
  updatedAtUtc: string;
}

export interface DriverCodSettlementDto {
  id: string;
  settlementNumber: string;
  driverUserId?: string | null;
  driverName?: string | null;
  providerId?: string | null;
  providerName?: string | null;
  cashBoxId: string;
  cashBoxName?: string | null;
  currency: string;
  shipmentsCount: number;
  grossCodAmount: number;
  deliveryFeeDeducted: number;
  netSettledAmount: number;
  settledByName: string;
  notes?: string | null;
  settledAtUtc: string;
}

export interface CreateDeliveryInfoForInvoicePayload {
  deliveryMode: DeliveryMode;
  driverUserId?: string | null;
  providerId?: string | null;
  returnWarehouseId?: string | null;
  customerName?: string | null;
  primaryPhone: string;
  secondaryPhone?: string | null;
  governorate: string;
  district?: string | null;
  address: string;
  nearestLandmark?: string | null;
  deliveryNotes?: string | null;
  deliveryFee: number;
  feeBearer: DeliveryFeeBearer;
  codAmountOverride?: number | null;
}

export interface CreateStandaloneShipmentPayload {
  warehouseId: string;
  returnWarehouseId?: string | null;
  sourceChannel: DeliverySourceChannel;
  sourceOrderReference?: string;
  deliveryMode: DeliveryMode;
  driverUserId?: string | null;
  providerId?: string | null;
  customerName: string;
  primaryPhone: string;
  secondaryPhone?: string;
  governorate: string;
  district?: string;
  address: string;
  nearestLandmark?: string;
  deliveryNotes?: string;
  deliveryFee: number;
  feeBearer: DeliveryFeeBearer;
  codAmount: number;
  items: Array<{
    productId?: string | null;
    productName: string;
    sku?: string | null;
    quantity: number;
    unitPrice: number;
  }>;
}

export interface UpsertDeliveryProviderPayload {
  id?: string;
  code: string;
  name: string;
  providerType?: 'INTERNAL' | 'EXTERNAL';
  apiBaseUrl?: string | null;
  apiKey?: string | null;
  merchantId?: string | null;
  webhookSecret?: string | null;
  regionMapping?: Record<string, string>;
  defaultFee: number;
  isSandbox: boolean;
  isActive: boolean;
}

export function resolveDeliveryError(lang: 'ar' | 'en', body: any, fallbackKey = 'errors.COMMON.ERR_UNKNOWN'): string {
  const code = body?.errorCode || body?.code;
  if (typeof code === 'string' && code.trim()) {
    const fromDelivery = getTranslation(lang, `errors.DELIVERY.${code}`, '');
    if (fromDelivery && fromDelivery !== `errors.DELIVERY.${code}`) return fromDelivery;
    const direct = getTranslation(lang, `errors.${code}`, '');
    if (direct && direct !== `errors.${code}`) return direct;
    const fromCommon = getTranslation(lang, `errors.COMMON.${code}`, '');
    if (fromCommon && fromCommon !== `errors.COMMON.${code}`) return fromCommon;
  }
  return getTranslation(lang, fallbackKey, lang === 'ar' ? 'حدث خطأ أثناء تنفيذ العملية' : 'Operation failed');
}

async function parseApiJson<T>(res: Response, lang: 'ar' | 'en'): Promise<T> {
  const body = await res.json().catch(() => null);
  if (!res.ok) {
    throw new Error(resolveDeliveryError(lang, body));
  }
  if (body && typeof body === 'object' && 'data' in body) {
    return body.data as T;
  }
  return body as T;
}

export async function fetchDeliveryOverview(
  lang: 'ar' | 'en',
  params?: { status?: string; deliveryMode?: string; driverUserId?: string; search?: string }
): Promise<DeliveryOverviewResponseDto> {
  const qs = new URLSearchParams();
  if (params?.status && params.status !== 'ALL') qs.set('status', params.status);
  if (params?.deliveryMode && params.deliveryMode !== 'ALL') qs.set('deliveryMode', params.deliveryMode);
  if (params?.driverUserId) qs.set('driverUserId', params.driverUserId);
  if (params?.search) qs.set('search', params.search);
  const query = qs.toString();
  const res = await fetch(`/api/v1/delivery/shipments${query ? `?${query}` : ''}`, {
    method: 'GET',
    headers: getTenantAuthHeaders()
  });
  return parseApiJson<DeliveryOverviewResponseDto>(res, lang);
}

export async function createDeliveryShipment(
  lang: 'ar' | 'en',
  payload: CreateStandaloneShipmentPayload
): Promise<DeliveryShipmentDto> {
  const res = await fetch('/api/v1/delivery/shipments', {
    method: 'POST',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify(payload)
  });
  return parseApiJson<DeliveryShipmentDto>(res, lang);
}

export async function assignDeliveryShipment(
  lang: 'ar' | 'en',
  shipmentId: string,
  payload: { deliveryMode: DeliveryMode; driverUserId?: string | null; providerId?: string | null; autoDispatch?: boolean; notes?: string }
): Promise<DeliveryShipmentDto> {
  const res = await fetch(`/api/v1/delivery/shipments/${encodeURIComponent(shipmentId)}/assign`, {
    method: 'POST',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify(payload)
  });
  return parseApiJson<DeliveryShipmentDto>(res, lang);
}

export async function updateDeliveryStatus(
  lang: 'ar' | 'en',
  shipmentId: string,
  payload: { status: DeliveryStatus; reason?: string; notes?: string; collectedAmount?: number; returnWarehouseId?: string }
): Promise<DeliveryShipmentDto> {
  const res = await fetch(`/api/v1/delivery/shipments/${encodeURIComponent(shipmentId)}/status`, {
    method: 'POST',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify(payload)
  });
  return parseApiJson<DeliveryShipmentDto>(res, lang);
}

export async function fetchDeliveryDrivers(lang: 'ar' | 'en'): Promise<DriverSummaryDto[]> {
  const res = await fetch('/api/v1/delivery/drivers', {
    method: 'GET',
    headers: getTenantAuthHeaders()
  });
  return parseApiJson<DriverSummaryDto[]>(res, lang);
}

export async function fetchDeliveryProviders(lang: 'ar' | 'en'): Promise<DeliveryProviderDto[]> {
  const res = await fetch('/api/v1/delivery/providers', {
    method: 'GET',
    headers: getTenantAuthHeaders()
  });
  return parseApiJson<DeliveryProviderDto[]>(res, lang);
}

export async function upsertDeliveryProvider(
  lang: 'ar' | 'en',
  payload: UpsertDeliveryProviderPayload
): Promise<DeliveryProviderDto> {
  const res = await fetch('/api/v1/delivery/providers', {
    method: 'PUT',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify(payload)
  });
  return parseApiJson<DeliveryProviderDto>(res, lang);
}

export async function fetchCodSettlements(lang: 'ar' | 'en', driverUserId?: string): Promise<DriverCodSettlementDto[]> {
  const qs = driverUserId ? `?driverUserId=${encodeURIComponent(driverUserId)}` : '';
  const res = await fetch(`/api/v1/delivery/settlements${qs}`, {
    method: 'GET',
    headers: getTenantAuthHeaders()
  });
  return parseApiJson<DriverCodSettlementDto[]>(res, lang);
}

export async function settleDriverCod(
  lang: 'ar' | 'en',
  payload: {
    driverUserId?: string | null;
    providerId?: string | null;
    cashBoxId: string;
    deliveryFeeDeducted: number;
    notes?: string;
    shipmentIds: string[];
  }
): Promise<DriverCodSettlementDto> {
  const res = await fetch('/api/v1/delivery/settlements', {
    method: 'POST',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify(payload)
  });
  return parseApiJson<DriverCodSettlementDto>(res, lang);
}
