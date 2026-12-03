import { useState, useEffect, useCallback } from 'react';
import { UserProfile, CompanyFeatures } from '../types/rbac';
import { getStoredAuthSession, safeSet, KEYS } from '../services/storageService';
import {
  getJwtPermissions,
  getJwtRole,
  getStoredJwtToken,
  getTenantAuthHeaders,
  isJwtExpiringSoon,
  isJwtSupportSession,
  performImmediateLockout,
  silentRefreshSession,
} from '../lib/api-client';
import { queryClient } from './useUsersQuery';

export interface LiveAuthEntitlements {
  planTier: string;
  features: Record<string, boolean>;
  quotas?: {
    maxBranches: number;
    maxUsers: number;
    maxWarehouses: number;
  };
}

let cachedAuthEntitlements: LiveAuthEntitlements | null = null;
let inFlightAuthMePromise: Promise<void> | null = null;
let lastAuthMeFetchAt = 0;

function hasSessionEntitlementChanges(prev: UserProfile, next: UserProfile): boolean {
  return (
    JSON.stringify(prev.features ?? null) !== JSON.stringify(next.features ?? null) ||
    (prev as any).plan !== (next as any).plan ||
    JSON.stringify(prev.permissions ?? null) !== JSON.stringify(next.permissions ?? null) ||
    prev.role !== next.role
  );
}

export function useAuth() {
  const [currentUser, setCurrentUser] = useState<UserProfile | null>(() => getStoredAuthSession());

  const refreshUser = useCallback(() => {
    const next = getStoredAuthSession();
    setCurrentUser((prev) => {
      if (!prev && !next) return prev;
      if (prev && next && JSON.stringify(prev) === JSON.stringify(next)) return prev;
      return next;
    });
  }, []);

  useEffect(() => {
    const handleInvalidate = (e: Event) => {
      const customEvent = e as CustomEvent<{ queryKey: string[] }>;
      if (!customEvent.detail || customEvent.detail.queryKey.some(k => k === 'currentUser' || k === 'auth')) {
        refreshUser();
      }
    };

    window.addEventListener('zilox_query_invalidate', handleInvalidate);
    window.addEventListener('storage', refreshUser);
    return () => {
      window.removeEventListener('zilox_query_invalidate', handleInvalidate);
      window.removeEventListener('storage', refreshUser);
    };
  }, [refreshUser]);

  const updateAvatar = async (avatarUrl: string): Promise<boolean> => {
    if (!currentUser) return false;

    // 1. Optimistic update of local session
    const updatedUser: UserProfile = {
      ...currentUser,
      avatarUrl
    };
    safeSet(KEYS.AUTH_SESSION, updatedUser);
    setCurrentUser(updatedUser);

    // 2. Call backend API if possible
    try {
      const token = localStorage.getItem('token') || localStorage.getItem('zilox_token');
      await fetch(`/api/v1/users/${currentUser.id}/avatar`, {
        method: 'PATCH',
        headers: {
          'Content-Type': 'application/json',
          ...(token ? { Authorization: `Bearer ${token}` } : {})
        },
        body: JSON.stringify({ avatarUrl })
      });
    } catch {
      // Fallback gracefully
    }

    // 3. Invalidate cache across topbar and users table
    await queryClient.invalidateQueries({ queryKey: ['currentUser'] });
    await queryClient.invalidateQueries({ queryKey: ['users'] });
    return true;
  };

  return {
    currentUser,
    setCurrentUser,
    refreshUser,
    updateAvatar
  };
}

/**
 * Hook to retrieve and check tenant feature flags (Super Admin feature matrix).
 */
export function useTenantFeatures(userOverride?: UserProfile | null) {
  const { currentUser, refreshUser } = useAuth();
  const [session, setSession] = useState<UserProfile | null>(() => getStoredAuthSession() || currentUser || userOverride || null);

  useEffect(() => {
    const handleUpdate = () => {
      const fresh = getStoredAuthSession();
      setSession((prev) => {
        if (!prev && !fresh) return prev;
        if (prev && fresh && JSON.stringify(prev) === JSON.stringify(fresh)) return prev;
        return fresh;
      });
      refreshUser();
    };

    window.addEventListener('storage', handleUpdate);
    window.addEventListener('zilox_query_invalidate', handleUpdate);
    window.addEventListener('zilox_features_updated', handleUpdate);
    return () => {
      window.removeEventListener('storage', handleUpdate);
      window.removeEventListener('zilox_query_invalidate', handleUpdate);
      window.removeEventListener('zilox_features_updated', handleUpdate);
    };
  }, [refreshUser]);

  useEffect(() => {
    if (currentUser) {
      setSession((prev) => {
        if (prev && JSON.stringify(prev) === JSON.stringify(currentUser)) return prev;
        return currentUser;
      });
    }
  }, [currentUser]);

  const activeProfile = session || currentUser || userOverride || getStoredAuthSession();
  const [liveEntitlements, setLiveEntitlements] = useState<LiveAuthEntitlements | null>(() => cachedAuthEntitlements);

  const fetchLiveAuthMe = useCallback(async (force = false) => {
    const isForced = force === true;
    const token = getStoredJwtToken();
    if (!token) return;

    const now = Date.now();
    if (!isForced && inFlightAuthMePromise) {
      await inFlightAuthMePromise;
      if (cachedAuthEntitlements) {
        setLiveEntitlements((prev) =>
          prev && JSON.stringify(prev) === JSON.stringify(cachedAuthEntitlements) ? prev : cachedAuthEntitlements
        );
      }
      return;
    }

    if (!isForced && now - lastAuthMeFetchAt < 2000 && cachedAuthEntitlements) {
      return;
    }

    const run = async () => {
      lastAuthMeFetchAt = Date.now();
      try {
        const storedBefore = getStoredAuthSession();
        const supportMode = Boolean(storedBefore?.isSupportSession || isJwtSupportSession(token));

        if (!supportMode && isJwtExpiringSoon(token, 15 * 60 * 1000)) {
          await silentRefreshSession();
        }

        let res = await fetch('/api/auth/me', {
          headers: getTenantAuthHeaders(),
          credentials: 'include',
        });

        if (res.status === 401) {
          const errData = await res.clone().json().catch(() => null);
          const errCode = typeof errData?.errorCode === 'string' ? errData.errorCode : '';
          if (
            supportMode ||
            errCode === 'ERR_ACCOUNT_DISABLED' ||
            errCode === 'ERR_SESSION_REVOKED'
          ) {
            performImmediateLockout(errCode || 'ERR_UNAUTHORIZED');
            return;
          }

          const refreshed = await silentRefreshSession();
          if (!refreshed) {
            performImmediateLockout(errCode || 'ERR_UNAUTHORIZED');
            return;
          }

          res = await fetch('/api/auth/me', {
            headers: getTenantAuthHeaders(),
            credentials: 'include',
          });
        }

        if (res.status === 401) {
          const retryErr = await res.clone().json().catch(() => null);
          performImmediateLockout(retryErr?.errorCode || 'ERR_UNAUTHORIZED');
          return;
        }

        if (res.status === 403) {
          const errData = await res.json().catch(() => null);
          const code = errData?.errorCode;
          if (
            code === 'ERR_ACCOUNT_DISABLED' ||
            code === 'ERR_ACCOUNT_INACTIVE' ||
            code === 'ERR_TENANT_SUSPENDED' ||
            code === 'ERR_SUPPORT_CODE_INVALID_OR_EXPIRED'
          ) {
            performImmediateLockout(code);
          }
          return;
        }

        if (!res.ok) return;
        const data = await res.json();
        if (data?.entitlements) {
          cachedAuthEntitlements = data.entitlements;
          setLiveEntitlements((prev) =>
            prev && JSON.stringify(prev) === JSON.stringify(data.entitlements) ? prev : data.entitlements
          );
        }
        const storedProfile = getStoredAuthSession();
        if (storedProfile && (data?.features || data?.entitlements || Array.isArray(data?.permissions) || Array.isArray(data?.permissionsList))) {
          const livePermissions = Array.isArray(data?.permissions)
            ? data.permissions
            : (Array.isArray(data?.permissionsList) ? data.permissionsList : storedProfile.permissions);

          if (!supportMode && Array.isArray(livePermissions)) {
            const latestToken = getStoredJwtToken();
            const jwtPerms = getJwtPermissions(latestToken).map(p => p.toLowerCase().trim()).sort();
            const liveNorm = livePermissions.map(p => String(p).toLowerCase().trim()).sort();
            const jwtRole = getJwtRole(latestToken);
            const liveRole = data?.role ? String(data.role).toLowerCase() : null;
            const roleDesynced = Boolean(liveRole && jwtRole && liveRole !== jwtRole.toLowerCase());
            const permsDesynced = jwtPerms.length > 0 && JSON.stringify(liveNorm) !== JSON.stringify(jwtPerms);

            if (roleDesynced || permsDesynced) {
              const rotated = await silentRefreshSession();
              if (rotated) {
                return;
              }
            }
          }

          const updatedProfile: UserProfile = {
            ...storedProfile,
            ...(data?.features ? { features: data.features } : {}),
            plan: data?.entitlements?.planTier || (storedProfile as any).plan,
            ...(livePermissions ? { permissions: livePermissions, permissionsList: livePermissions } : {}),
            ...(data?.role ? { role: data.role } : {}),
          };
          if (hasSessionEntitlementChanges(storedProfile, updatedProfile)) {
            safeSet(KEYS.AUTH_SESSION, updatedProfile);
            setSession(updatedProfile);
            window.dispatchEvent(new CustomEvent('zilox_query_invalidate', { detail: { queryKey: ['currentUser', 'auth'] } }));
          }
        }
      } catch (err) {
        console.warn('[Auth] Failed refreshing live entitlements:', err);
      } finally {
        inFlightAuthMePromise = null;
      }
    };

    const p = run();
    inFlightAuthMePromise = p;
    await p;
  }, []);

  useEffect(() => {
    void fetchLiveAuthMe(false);
    const onFocusSync = () => {
      void fetchLiveAuthMe(false);
    };
    const onForcedSync = () => {
      void fetchLiveAuthMe(true);
    };
    window.addEventListener('focus', onFocusSync);
    window.addEventListener('zilox_subscription_updated', onForcedSync);
    window.addEventListener('zilox_features_updated', onForcedSync);
    return () => {
      window.removeEventListener('focus', onFocusSync);
      window.removeEventListener('zilox_subscription_updated', onForcedSync);
      window.removeEventListener('zilox_features_updated', onForcedSync);
    };
  }, [fetchLiveAuthMe]);

  const features: CompanyFeatures | undefined = activeProfile?.features;

  const isFeatureEnabled = useCallback((key: keyof CompanyFeatures): boolean => {
    if (activeProfile?.role === 'PlatformSuperAdmin') return true;
    if (liveEntitlements?.planTier?.toLowerCase() === 'enterprise') return true;
    // Barcode scales are enabled/available for all subscription packages and plans
    if (key === 'enableBarcodeScales') return true;
    if (key === 'enableSerialNumbers' || key === 'enableSerialTrackingModule') {
      return Boolean(features?.enableSerialNumbers ?? features?.enableSerialTrackingModule);
    }
    if (!features) {
      return true;
    }
    return features[key] !== false;
  }, [features, activeProfile, liveEntitlements]);

  return {
    features,
    entitlements: liveEntitlements,
    isFeatureEnabled,
    refreshEntitlements: fetchLiveAuthMe,
    tenantId: activeProfile?.tenantId,
    tenantSlug: activeProfile?.tenantSlug,
    businessPreset: activeProfile?.businessPreset
  };
}

export function useFeatureAccess() {
  const { entitlements, refreshEntitlements } = useTenantFeatures();

  const hasFeature = useCallback((featureKey: string): boolean => {
    const session = getStoredAuthSession();
    if (session?.role === 'PlatformSuperAdmin') return true;
    if (entitlements?.planTier?.toLowerCase() === 'enterprise') return true;

    const map = entitlements?.features;
    if (!map) return true;

    const target = featureKey.trim().toLowerCase();
    for (const [k, v] of Object.entries(map)) {
      if (k.toLowerCase() === target) {
        return Boolean(v);
      }
    }
    return false;
  }, [entitlements]);

  return {
    planTier: entitlements?.planTier || 'Business',
    features: entitlements?.features || {},
    quotas: entitlements?.quotas,
    hasFeature,
    refreshEntitlements
  };
}

export const useCompanySettings = useTenantFeatures;

export default useAuth;

