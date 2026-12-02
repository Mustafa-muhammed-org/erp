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
  }

  return headers;
}

interface DecodedJwtPayload {
  exp?: number;
  support_session?: string;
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

export function triggerSessionExpiredLogout(errorCode = 'ERR_UNAUTHORIZED'): void {
  if (typeof window === 'undefined') return;
  const now = Date.now();
  if (now - lastReloginDispatchAt < 1500) return;
  lastReloginDispatchAt = now;
  window.dispatchEvent(new CustomEvent('zilox_require_relogin', { detail: { errorCode } }));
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
