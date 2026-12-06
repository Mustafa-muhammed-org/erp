import { getStoredJwtToken } from '../lib/api-client';
import { getTranslation } from '../lib/i18n';
import {
  AddRepairPartPayload,
  CreateRepairTicketPayload,
  DeliverRepairTicketPayload,
  RepairCustomerOption,
  RepairProductOption,
  RepairTicket,
  RepairTicketListResponse,
  RepairWarehouseOption,
  RepairWorkshopSummary,
  UpdateRepairTicketPayload,
} from '../types/repair';

export class RepairApiError extends Error {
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

function authHeaders(): Record<string, string> {
  const token = getStoredJwtToken();
  const headers: Record<string, string> = {
    'Content-Type': 'application/json',
  };
  if (token) {
    headers.Authorization = `Bearer ${token}`;
  }
  return headers;
}

async function parseEnvelope<T>(res: Response): Promise<T> {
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
              ? 'ERR_REPAIR_SERVER_ERROR'
              : 'ERR_UNKNOWN';
    const fallbackDomain = res.status === 401 || res.status === 403 ? 'SECURITY' : 'REPAIRS';

    throw new RepairApiError(
      String(body?.errorCode || fallbackCode),
      String(body?.domain || fallbackDomain),
      res.status,
      typeof body?.message === 'string' ? body.message : undefined
    );
  }
  return (body?.data ?? body) as T;
}

export function translateRepairApiError(lang: 'ar' | 'en', err: unknown): string {
  if (err instanceof RepairApiError) {
    const candidates = [
      `errors.ERR.${err.domain}.${err.errorCode}`,
      `errors.ERR.REPAIRS.${err.errorCode}`,
      `errors.ERR.INVENTORY.${err.errorCode}`,
      `errors.ERR.SECURITY.${err.errorCode}`,
      `errors.ERR.COMMON.${err.errorCode}`,
    ];
    for (const key of candidates) {
      const translated = getTranslation(lang, key, '');
      if (translated && translated !== key) {
        return translated;
      }
    }
    return getTranslation(lang, 'errors.ERR.REPAIRS.ERR_UNKNOWN');
  }
  return getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK');
}

export async function fetchRepairTicketsApi(params?: {
  status?: string;
  branchId?: string | null;
  search?: string;
  page?: number;
  pageSize?: number;
}): Promise<RepairTicketListResponse> {
  const qs = new URLSearchParams();
  if (params?.status && params.status !== 'ALL') qs.set('status', params.status);
  if (params?.branchId) qs.set('branchId', params.branchId);
  if (params?.search?.trim()) qs.set('search', params.search.trim());
  qs.set('page', String(params?.page ?? 1));
  qs.set('pageSize', String(params?.pageSize ?? 25));

  const res = await fetch(`/api/repairs/tickets?${qs.toString()}`, {
    method: 'GET',
    headers: authHeaders(),
  });
  return parseEnvelope<RepairTicketListResponse>(res);
}

export async function fetchRepairSummaryApi(branchId?: string | null): Promise<RepairWorkshopSummary> {
  const qs = new URLSearchParams();
  if (branchId) qs.set('branchId', branchId);
  const query = qs.toString();
  const res = await fetch(`/api/repairs/summary${query ? `?${query}` : ''}`, {
    method: 'GET',
    headers: authHeaders(),
  });
  return parseEnvelope<RepairWorkshopSummary>(res);
}

export async function createRepairTicketApi(payload: CreateRepairTicketPayload): Promise<RepairTicket> {
  const res = await fetch('/api/repairs/tickets', {
    method: 'POST',
    headers: authHeaders(),
    body: JSON.stringify(payload),
  });
  return parseEnvelope<RepairTicket>(res);
}

export async function updateRepairTicketApi(id: string, payload: UpdateRepairTicketPayload): Promise<RepairTicket> {
  const res = await fetch(`/api/repairs/tickets/${encodeURIComponent(id)}`, {
    method: 'PUT',
    headers: authHeaders(),
    body: JSON.stringify(payload),
  });
  return parseEnvelope<RepairTicket>(res);
}

export async function updateRepairStatusApi(
  id: string,
  status: string,
  diagnosisNotes?: string | null,
  technicianName?: string | null
): Promise<RepairTicket> {
  const res = await fetch(`/api/repairs/tickets/${encodeURIComponent(id)}/status`, {
    method: 'POST',
    headers: authHeaders(),
    body: JSON.stringify({ status, diagnosisNotes, technicianName }),
  });
  return parseEnvelope<RepairTicket>(res);
}

export async function addRepairPartApi(id: string, payload: AddRepairPartPayload): Promise<RepairTicket> {
  const res = await fetch(`/api/repairs/tickets/${encodeURIComponent(id)}/parts`, {
    method: 'POST',
    headers: authHeaders(),
    body: JSON.stringify(payload),
  });
  return parseEnvelope<RepairTicket>(res);
}

export async function reverseRepairPartApi(id: string, partId: string, reason: string): Promise<RepairTicket> {
  const res = await fetch(`/api/repairs/tickets/${encodeURIComponent(id)}/parts/${encodeURIComponent(partId)}/reverse`, {
    method: 'POST',
    headers: authHeaders(),
    body: JSON.stringify({ reason }),
  });
  return parseEnvelope<RepairTicket>(res);
}

export async function deliverRepairTicketApi(id: string, payload: DeliverRepairTicketPayload): Promise<RepairTicket> {
  const res = await fetch(`/api/repairs/tickets/${encodeURIComponent(id)}/deliver`, {
    method: 'POST',
    headers: authHeaders(),
    body: JSON.stringify(payload),
  });
  return parseEnvelope<RepairTicket>(res);
}

export async function cancelRepairTicketApi(id: string, reason: string): Promise<RepairTicket> {
  const res = await fetch(`/api/repairs/tickets/${encodeURIComponent(id)}/cancel`, {
    method: 'POST',
    headers: authHeaders(),
    body: JSON.stringify({ reason }),
  });
  return parseEnvelope<RepairTicket>(res);
}

export async function fetchRepairWarehousesApi(branchId?: string | null): Promise<RepairWarehouseOption[]> {
  const qs = branchId ? `?branchId=${encodeURIComponent(branchId)}` : '';
  const res = await fetch(`/api/warehouses${qs}`, {
    method: 'GET',
    headers: authHeaders(),
  });
  const data = await parseEnvelope<RepairWarehouseOption[] | { items?: RepairWarehouseOption[] }>(res);
  return Array.isArray(data) ? data : (data.items ?? []);
}

export async function fetchRepairProductsApi(): Promise<RepairProductOption[]> {
  const res = await fetch('/api/products?pageSize=200', {
    method: 'GET',
    headers: authHeaders(),
  });
  const data = await parseEnvelope<RepairProductOption[] | { items?: RepairProductOption[] }>(res);
  return Array.isArray(data) ? data : (data.items ?? []);
}

export async function fetchRepairCustomersApi(): Promise<RepairCustomerOption[]> {
  const res = await fetch('/api/customers', {
    method: 'GET',
    headers: authHeaders(),
  });
  const data = await parseEnvelope<RepairCustomerOption[] | { items?: RepairCustomerOption[] }>(res);
  return Array.isArray(data) ? data : (data.items ?? []);
}
