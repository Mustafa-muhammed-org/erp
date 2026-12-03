export interface ApiErrorResponse {
  success: false;
  errorCode: string;
  domain: string;
  details?: Array<{ field: string; code: string; attemptedValue?: unknown }>;
}

const JWT_TOKEN_STORAGE_KEYS = [
  'zilox_auth_token',
  'logistock_erp_jwt_token',
  'token',
  'zilox_token',
] as const;

const SESSION_STORAGE_KEYS = [
  'logistock_erp_v3_auth_session',
  'zilox_sys_auth_session',
  'zilox_auth_session',
] as const;

export const ACTIVE_BRANCH_STORAGE_KEY = 'zilox_active_branch_id';

export function getActiveBranchId(): string | null {
  if (typeof window === 'undefined') return null;
  try {
    const raw = localStorage.getItem(ACTIVE_BRANCH_STORAGE_KEY);
    if (!raw) return null;
    const trimmed = raw.trim();
    return trimmed ? trimmed : null;
  } catch {
    return null;
  }
}

export function setActiveBranchId(branchId: string | null): void {
  if (typeof window === 'undefined') return;
  try {
    const cleaned = branchId ? branchId.trim() : '';
    if (!cleaned) {
      localStorage.removeItem(ACTIVE_BRANCH_STORAGE_KEY);
    } else {
      localStorage.setItem(ACTIVE_BRANCH_STORAGE_KEY, cleaned);
    }
  } catch {
    // ignore storage access issues
  }
  window.dispatchEvent(new CustomEvent('zilox_branch_changed', { detail: { branchId } }));
}

export function clearActiveBranchId(): void {
  setActiveBranchId(null);
}

export function getStoredJwtToken(): string | null {
  if (typeof window === 'undefined') return null;

  try {
    for (const key of JWT_TOKEN_STORAGE_KEYS) {
      const direct = localStorage.getItem(key);
      if (direct && direct.trim()) {
        return direct.trim();
      }
    }

    for (const key of SESSION_STORAGE_KEYS) {
      const rawSession = localStorage.getItem(key);
      if (rawSession) {
        const parsed = JSON.parse(rawSession);
        if (parsed && typeof parsed.token === 'string' && parsed.token.trim()) {
          return parsed.token.trim();
        }
      }
    }
  } catch {
    // ignore storage errors
  }

  return null;
}

export function saveStoredJwtToken(token: string | null | undefined): void {
  if (typeof window === 'undefined') return;
  try {
    const cleaned = typeof token === 'string' ? token.trim() : '';
    if (!cleaned) return;
    for (const key of JWT_TOKEN_STORAGE_KEYS) {
      localStorage.setItem(key, cleaned);
    }
  } catch {
    // ignore storage errors
  }
}

export function getTenantAuthHeaders(): Record<string, string> {
  const headers: Record<string, string> = {
    'Content-Type': 'application/json',
  };

  if (typeof window !== 'undefined') {
    const token = getStoredJwtToken();
    if (token) {
      headers['Authorization'] = `Bearer ${token}`;
    }
    const activeBranchId = getActiveBranchId();
    if (activeBranchId) {
      headers['X-Branch-Id'] = activeBranchId;
    }
  }

  return headers;
}

interface DecodedJwtPayload {
  exp?: number;
  support_session?: string;
  role?: string;
  Permission?: string | string[];
  permission?: string | string[];
  permissions?: string | string[];
  [key: string]: unknown;
}

function parseJwtPayload(token: string | null | undefined): DecodedJwtPayload | null {
  if (!token || typeof window === 'undefined') return null;
  try {
    const parts = token.split('.');
    if (parts.length < 2) return null;
    const base64 = parts[1].replace(/-/g, '+').replace(/_/g, '/');
    const padded = base64.padEnd(base64.length + ((4 - (base64.length % 4)) % 4), '=');
    const json = window.atob(padded);
    return JSON.parse(json) as DecodedJwtPayload;
  } catch {
    return null;
  }
}

export function getJwtPermissions(token: string | null | undefined): string[] {
  const payload = parseJwtPayload(token);
  if (!payload) return [];
  const raw = payload.Permission ?? payload.permissions ?? payload.permission;
  if (Array.isArray(raw)) {
    return raw.map(v => String(v).trim()).filter(Boolean);
  }
  if (typeof raw === 'string' && raw.trim()) {
    return [raw.trim()];
  }
  return [];
}

export function getJwtRole(token: string | null | undefined): string | null {
  const payload = parseJwtPayload(token);
  if (!payload) return null;
  const roleVal = payload.role ?? payload['http://schemas.microsoft.com/ws/2008/06/identity/claims/role'];
  return typeof roleVal === 'string' && roleVal.trim() ? roleVal.trim() : null;
}

export function isJwtSupportSession(token: string | null | undefined): boolean {
  const payload = parseJwtPayload(token);
  return String(payload?.support_session || '').toLowerCase() === 'true';
}

export function isJwtExpiringSoon(
  token: string | null | undefined,
  leewayMs = 15 * 60 * 1000
): boolean {
  const payload = parseJwtPayload(token);
  if (!payload || typeof payload.exp !== 'number') return false;
  return payload.exp * 1000 - Date.now() <= leewayMs;
}

function isStoredSupportSession(): boolean {
  if (typeof window === 'undefined') return false;
  try {
    for (const key of SESSION_STORAGE_KEYS) {
      const raw = localStorage.getItem(key);
      if (!raw) continue;
      const parsed = JSON.parse(raw);
      if (parsed?.isSupportSession) return true;
    }
  } catch {
    // ignore storage errors
  }
  return isJwtSupportSession(getStoredJwtToken());
}

let inFlightRefreshPromise: Promise<boolean> | null = null;
let lastReloginDispatchAt = 0;
let fetchInterceptorInstalled = false;

const IMMEDIATE_LOCKOUT_ERROR_CODES = new Set([
  'ERR_ACCOUNT_DISABLED',
  'ERR_ACCOUNT_INACTIVE',
  'ERR_TENANT_SUSPENDED',
  'ERR_SESSION_REVOKED',
  'ERR_SUPPORT_CODE_INVALID_OR_EXPIRED',
]);

export function triggerSessionExpiredLogout(errorCode = 'ERR_UNAUTHORIZED'): void {
  if (typeof window === 'undefined') return;
  const now = Date.now();
  if (now - lastReloginDispatchAt < 1500) return;
  lastReloginDispatchAt = now;
  window.dispatchEvent(new CustomEvent('zilox_require_relogin', { detail: { errorCode } }));
}

export function performImmediateLockout(errorCode = 'ERR_SESSION_REVOKED'): void {
  if (typeof window === 'undefined') return;
  try {
    localStorage.removeItem('logistock_erp_v3_auth_session');
    localStorage.removeItem('zilox_sys_auth_session');
    localStorage.removeItem('zilox_auth_session');
    localStorage.removeItem('zilox_auth_token');
    localStorage.removeItem('logistock_erp_jwt_token');
    localStorage.removeItem('token');
    localStorage.removeItem('zilox_token');
    localStorage.removeItem('token_expires_at');

    const tenantKeys: string[] = [];
    for (let i = 0; i < localStorage.length; i++) {
      const k = localStorage.key(i);
      if (k && k.startsWith('zilox_tenant_')) {
        tenantKeys.push(k);
      }
    }
    tenantKeys.forEach((k) => localStorage.removeItem(k));
    localStorage.removeItem(ACTIVE_BRANCH_STORAGE_KEY);
    sessionStorage.clear();
  } catch {
    // ignore storage access issues
  }
  window.dispatchEvent(new CustomEvent('zilox_branch_changed', { detail: { branchId: null } }));
  window.dispatchEvent(new CustomEvent('zilox_auth_changed'));
  triggerSessionExpiredLogout(errorCode);
}

function shouldSkipAuthInterceptor(url: string): boolean {
  if (!url.startsWith('/api/') && !url.includes('/api/')) {
    return true;
  }
  const normalized = url.toLowerCase();
  return (
    normalized.includes('/api/auth/login') ||
    normalized.includes('/api/v1/auth/login') ||
    normalized.includes('/api/auth/refresh') ||
    normalized.includes('/api/v1/auth/refresh') ||
    normalized.includes('/api/auth/logout') ||
    normalized.includes('/api/v1/auth/logout') ||
    normalized.includes('/api/auth/complete-password-reset') ||
    normalized.includes('/api/v1/auth/complete-password-reset') ||
    normalized.includes('/api/public/') ||
    normalized.includes('/api/v1/public/')
  );
}

function getHeaderAuthorization(init?: RequestInit, input?: RequestInfo | URL): string | null {
  if (init?.headers) {
    const h = new Headers(init.headers);
    const val = h.get('Authorization') || h.get('authorization');
    if (val) return val;
  }
  if (typeof Request !== 'undefined' && input instanceof Request) {
    return input.headers.get('Authorization') || input.headers.get('authorization');
  }
  return null;
}

export function installGlobalAuthFetchInterceptor(): void {
  if (typeof window === 'undefined' || fetchInterceptorInstalled) return;
  fetchInterceptorInstalled = true;

  const nativeFetch = window.fetch.bind(window);
  window.fetch = async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url;
    let nextInit = init;

    if (!shouldSkipAuthInterceptor(url)) {
      const activeBranchId = getActiveBranchId();
      if (activeBranchId) {
        const reqHasBranchHeader =
          typeof Request !== 'undefined' &&
          input instanceof Request &&
          Boolean(input.headers.get('X-Branch-Id') || input.headers.get('x-branch-id'));
        const initHeaders = new Headers(init?.headers || (input instanceof Request ? input.headers : undefined));
        if (!reqHasBranchHeader && !initHeaders.has('X-Branch-Id') && !initHeaders.has('x-branch-id')) {
          initHeaders.set('X-Branch-Id', activeBranchId);
          nextInit = { ...init, headers: initHeaders };
        }
      }
    }

    const response = await nativeFetch(input, nextInit);

    if (response.status !== 401 || shouldSkipAuthInterceptor(url)) {
      return response;
    }

    const hadAuthHeader = Boolean(getHeaderAuthorization(init, input) || getStoredJwtToken());
    if (!hadAuthHeader) {
      return response;
    }

    const body = await response.clone().json().catch(() => null);
    const errorCode = typeof body?.errorCode === 'string' ? body.errorCode : '';

    if (IMMEDIATE_LOCKOUT_ERROR_CODES.has(errorCode)) {
      performImmediateLockout(errorCode);
      return response;
    }

    if (isStoredSupportSession()) {
      performImmediateLockout(errorCode || 'ERR_UNAUTHORIZED');
      return response;
    }

    const refreshed = await silentRefreshSession();
    if (!refreshed) {
      performImmediateLockout(errorCode || 'ERR_UNAUTHORIZED');
      return response;
    }

    const freshToken = getStoredJwtToken();
    if (!freshToken) {
      performImmediateLockout('ERR_UNAUTHORIZED');
      return response;
    }

    const canRetryBody =
      typeof ReadableStream === 'undefined' || !(init?.body instanceof ReadableStream);
    if (!canRetryBody || (typeof Request !== 'undefined' && input instanceof Request)) {
      return response;
    }

    const retryHeaders = new Headers(init?.headers || {});
    retryHeaders.set('Authorization', `Bearer ${freshToken}`);
    const retryResponse = await nativeFetch(input, {
      ...init,
      headers: retryHeaders,
      credentials: init?.credentials ?? 'include',
    });

    if (retryResponse.status === 401) {
      const retryBody = await retryResponse.clone().json().catch(() => null);
      performImmediateLockout(retryBody?.errorCode || 'ERR_UNAUTHORIZED');
    }

    return retryResponse;
  };
}

export async function silentRefreshSession(): Promise<boolean> {
  if (typeof window === 'undefined') return false;
  if (isStoredSupportSession()) {
    return false;
  }
  if (inFlightRefreshPromise) {
    return inFlightRefreshPromise;
  }

  inFlightRefreshPromise = (async () => {
    try {
      const res = await fetch('/api/auth/refresh', {
        method: 'POST',
        credentials: 'include',
        headers: { 'Content-Type': 'application/json' },
      });

      if (!res.ok) {
        return false;
      }

      const data = await res.json().catch(() => null);
      if (!data?.token) {
        return false;
      }

      saveStoredJwtToken(data.token);

      for (const key of SESSION_STORAGE_KEYS) {
        const raw = localStorage.getItem(key);
        if (!raw && key !== 'logistock_erp_v3_auth_session') continue;
        try {
          const prev = raw ? JSON.parse(raw) : {};
          const resolvedPermissions = Array.isArray(data.user?.permissions)
            ? data.user.permissions
            : (Array.isArray(data.user?.permissionsList) ? data.user.permissionsList : prev.permissions);
          const merged = {
            ...prev,
            ...(data.user || {}),
            token: data.token,
            ...(resolvedPermissions ? { permissions: resolvedPermissions } : {}),
            ...(data.user?.entitlements?.planTier ? { plan: data.user.entitlements.planTier } : {}),
          };
          localStorage.setItem(key, JSON.stringify(merged));
        } catch {
          // ignore storage parse failure
        }
      }

      window.dispatchEvent(new CustomEvent('zilox_auth_changed'));
      window.dispatchEvent(
        new CustomEvent('zilox_query_invalidate', { detail: { queryKey: ['currentUser', 'auth'] } })
      );
      return true;
    } catch {
      return false;
    } finally {
      inFlightRefreshPromise = null;
    }
  })();

  return inFlightRefreshPromise;
}

export async function logoutRemoteSession(): Promise<void> {
  if (typeof window === 'undefined') return;
  try {
    await fetch('/api/auth/logout', {
      method: 'POST',
      credentials: 'include',
      headers: getTenantAuthHeaders(),
    });
  } catch {
    // ignore network failure during logout cleanup
  }
}

export const apiClient = {
  get: async (url: string) => {
    const res = await fetch(url, {
      method: 'GET',
      headers: getTenantAuthHeaders(),
    });
    return res.json();
  },
  post: async (url: string, data: any) => {
    const res = await fetch(url, {
      method: 'POST',
      headers: getTenantAuthHeaders(),
      body: JSON.stringify(data),
    });
    return res.json();
  },
  put: async (url: string, data: any) => {
    const res = await fetch(url, {
      method: 'PUT',
      headers: getTenantAuthHeaders(),
      body: JSON.stringify(data),
    });
    return res.json();
  },
  delete: async (url: string) => {
    const res = await fetch(url, {
      method: 'DELETE',
      headers: getTenantAuthHeaders(),
    });
    return res.json();
  }
};

export function extractErrorMessage(
  error: unknown,
  tErrors: (key: string, values?: Record<string, unknown>) => string
): string {
  if (error && typeof error === 'object' && 'errorCode' in error) {
    const apiError = error as ApiErrorResponse;
    return tErrors(apiError.errorCode, { domain: apiError.domain });
  }
  return tErrors('ERR.UNKNOWN_INTERNAL_ERROR');
}
