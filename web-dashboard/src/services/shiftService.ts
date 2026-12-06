import { getTranslation } from '../lib/i18n';
import { getAuthToken } from './purchasesService';
import {
  ActiveShiftStatusDto,
  ReconcileShiftPayload,
  ServerShiftRecordDto,
  ShiftBreakdownSummaryDto,
  ShiftConfigurationDto,
  UpdateShiftConfigurationPayload
} from '../types/shifts';

export class ShiftApiError extends Error {
  errorCode: string;
  domain: string;
  status: number;
  metadata?: Record<string, unknown>;

  constructor(
    errorCode: string,
    domain = 'POS',
    status = 400,
    metadata?: Record<string, unknown>
  ) {
    super(errorCode);
    this.errorCode = errorCode;
    this.domain = domain;
    this.status = status;
    this.metadata = metadata;
  }
}

function buildAuthHeaders(): HeadersInit {
  const token = getAuthToken();
  return {
    'Content-Type': 'application/json',
    ...(token ? { Authorization: `Bearer ${token}` } : {})
  };
}

async function parseApiResponse<T>(res: Response): Promise<T> {
  const json = await res.json().catch(() => null);
  if (!res.ok) {
    const defaultCode =
      res.status === 401
        ? 'ERR_UNAUTHORIZED'
        : res.status === 403
        ? 'ERR_FORBIDDEN_PERMISSION_DENIED'
        : res.status === 404
        ? 'ERR_ENDPOINT_NOT_FOUND'
        : res.status >= 500
        ? 'ERR_SHIFT_SERVER_ERROR'
        : 'ERR_UNKNOWN';
    const defaultDomain = res.status === 401 || res.status === 403 ? 'SECURITY' : 'POS';
    const code = json?.errorCode || defaultCode;
    const domain = json?.domain || defaultDomain;
    throw new ShiftApiError(code, domain, res.status, json?.metadata);
  }
  if (json && typeof json === 'object' && 'success' in json) {
    if (!json.success) {
      throw new ShiftApiError(json.errorCode || 'ERR_UNKNOWN', json.domain || 'POS', res.status, json.metadata);
    }
    return json.data as T;
  }
  return json as T;
}

export function isShiftAuthError(err: unknown): boolean {
  return err instanceof ShiftApiError && (err.status === 401 || err.errorCode === 'ERR_UNAUTHORIZED' || err.errorCode === 'ERR_TENANT_REQUIRED');
}

export function resolveShiftErrorMessage(lang: string, err: unknown, fallbackKey = 'errors.ERR.COMMON.ERR_UNKNOWN'): string {
  if (err instanceof ShiftApiError) {
    if (err.status === 401 || err.errorCode === 'ERR_UNAUTHORIZED') {
      return getTranslation(lang, 'errors.ERR.SECURITY.ERR_UNAUTHORIZED');
    }
    if (err.status === 403 || err.errorCode === 'ERR_FORBIDDEN_PERMISSION_DENIED') {
      return getTranslation(lang, 'errors.ERR.POS.ERR_FORBIDDEN_PERMISSION_DENIED');
    }
    const candidates = [
      `errors.ERR.${err.domain}.${err.errorCode}`,
      `errors.ERR.POS.${err.errorCode}`,
      `errors.ERR.AUTH.${err.errorCode}`,
      `errors.ERR.SECURITY.${err.errorCode}`,
      `errors.ERR.COMMON.${err.errorCode}`
    ];
    for (const pathKey of candidates) {
      const msg = getTranslation(lang, pathKey, '');
      if (msg && msg !== pathKey) {
        return err.status >= 500 || err.status === 404
          ? `${msg} (HTTP ${err.status})`
          : msg;
      }
    }
  }
  return getTranslation(lang, fallbackKey, getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN'));
}

/** The shift's drawer figures and documents, computed by the server exactly as the close computes them. */
export async function fetchShiftSummaryFromServer(
  shiftId: string,
  signal?: AbortSignal
): Promise<ShiftBreakdownSummaryDto> {
  const res = await fetch(`/api/pos/shifts/${encodeURIComponent(shiftId)}/summary`, {
    headers: buildAuthHeaders(),
    signal
  });
  return parseApiResponse<ShiftBreakdownSummaryDto>(res);
}

/** Opens a shift on the server. The cashier and the opening time are set by the server. */
export async function openShiftOnServer(payload: {
  terminalId: string;
  openingFloat: number;
  currencyCode: string;
}): Promise<ServerShiftRecordDto> {
  const res = await fetch('/api/pos/shifts/open', {
    method: 'POST',
    headers: buildAuthHeaders(),
    body: JSON.stringify(payload)
  });
  return parseApiResponse<ServerShiftRecordDto>(res);
}

export async function fetchShiftConfiguration(): Promise<ShiftConfigurationDto> {
  const res = await fetch('/api/pos/shifts/config', {
    headers: buildAuthHeaders()
  });
  return parseApiResponse<ShiftConfigurationDto>(res);
}

export async function saveShiftConfiguration(
  payload: UpdateShiftConfigurationPayload
): Promise<ShiftConfigurationDto> {
  const res = await fetch('/api/pos/shifts/config', {
    method: 'PUT',
    headers: buildAuthHeaders(),
    body: JSON.stringify(payload)
  });
  return parseApiResponse<ShiftConfigurationDto>(res);
}

export async function fetchCurrentShiftStatus(): Promise<ActiveShiftStatusDto> {
  const res = await fetch('/api/pos/shifts/current', {
    headers: buildAuthHeaders()
  });
  return parseApiResponse<ActiveShiftStatusDto>(res);
}

export async function fetchShiftHistoryFromServer(page = 1, pageSize = 50): Promise<ServerShiftRecordDto[]> {
  const res = await fetch(`/api/pos/shifts/history?page=${page}&pageSize=${pageSize}`, {
    headers: buildAuthHeaders()
  });
  return parseApiResponse<ServerShiftRecordDto[]>(res);
}

/** Closes the shift. The server computes every total; the client sends only the counted cash. */
export async function closeShiftOnServer(payload: {
  shiftId: string;
  actualCash: number;
  notes?: string;
}): Promise<ServerShiftRecordDto> {
  const res = await fetch('/api/pos/shifts/close', {
    method: 'POST',
    headers: buildAuthHeaders(),
    body: JSON.stringify(payload)
  });
  return parseApiResponse<ServerShiftRecordDto>(res);
}

export async function reconcileShiftOnServer(
  shiftEntityId: string,
  payload: ReconcileShiftPayload
): Promise<ServerShiftRecordDto> {
  const res = await fetch(`/api/pos/shifts/${encodeURIComponent(shiftEntityId)}/reconcile`, {
    method: 'POST',
    headers: buildAuthHeaders(),
    body: JSON.stringify(payload)
  });
  return parseApiResponse<ServerShiftRecordDto>(res);
}

export function formatShiftClockTime12h(hhmm: string): string {
  const parts = (hhmm || '').split(':');
  const h = Number(parts[0]);
  const m = Number(parts[1] ?? 0);
  if (Number.isNaN(h) || Number.isNaN(m)) return hhmm;
  const period = h >= 12 ? 'PM' : 'AM';
  const hour12 = h % 12 === 0 ? 12 : h % 12;
  return `${String(hour12).padStart(2, '0')}:${String(m).padStart(2, '0')} ${period}`;
}
