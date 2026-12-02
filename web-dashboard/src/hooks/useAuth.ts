import { useState, useEffect, useCallback } from 'react';
import { UserProfile, CompanyFeatures } from '../types/rbac';
import { getStoredAuthSession, safeSet, KEYS } from '../services/storageService';
import { getStoredJwtToken, getTenantAuthHeaders } from '../lib/api-client';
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

export function useAuth() {
  const [currentUser, setCurrentUser] = useState<UserProfile | null>(() => getStoredAuthSession());

  const refreshUser = useCallback(() => {
    const session = getStoredAuthSession();
    setCurrentUser(session);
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
      setSession(fresh);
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
      setSession(currentUser);
    }
  }, [currentUser]);

  const activeProfile = session || currentUser || userOverride || getStoredAuthSession();
  const [liveEntitlements, setLiveEntitlements] = useState<LiveAuthEntitlements | null>(() => cachedAuthEntitlements);

  const fetchLiveAuthMe = useCallback(async () => {
    const token = getStoredJwtToken();
    if (!token) return;
    try {
      const res = await fetch('/api/auth/me', { headers: getTenantAuthHeaders() });
      if (!res.ok) return;
      const data = await res.json();
      if (data?.entitlements) {
        cachedAuthEntitlements = data.entitlements;
        setLiveEntitlements(data.entitlements);
      }
      if (data?.features && activeProfile) {
        const updatedProfile: UserProfile = {
          ...activeProfile,
          features: data.features,
          plan: data.entitlements?.planTier || (activeProfile as any).plan,
          ...(Array.isArray(data?.permissions) ? { permissions: data.permissions } : {}),
          ...(data?.role ? { role: data.role } : {}),
        };
        safeSet(KEYS.AUTH_SESSION, updatedProfile);
        setSession(updatedProfile);
        window.dispatchEvent(new CustomEvent('zilox_query_invalidate', { detail: { queryKey: ['currentUser', 'auth'] } }));
      }
    } catch (err) {
      console.warn('[Auth] Failed refreshing live entitlements:', err);
    }
  }, [activeProfile]);

  useEffect(() => {
    fetchLiveAuthMe();
    const onFocusOrSync = () => {
      fetchLiveAuthMe();
    };
    window.addEventListener('focus', onFocusOrSync);
    window.addEventListener('zilox_subscription_updated', onFocusOrSync);
    window.addEventListener('zilox_features_updated', onFocusOrSync);
    return () => {
      window.removeEventListener('focus', onFocusOrSync);
      window.removeEventListener('zilox_subscription_updated', onFocusOrSync);
      window.removeEventListener('zilox_features_updated', onFocusOrSync);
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

