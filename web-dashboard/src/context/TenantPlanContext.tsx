import React, { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import {
  BillingCycle,
  buildPlanFeatureMap,
  CanonicalPlanTier,
  FeatureEntitlementItem,
  normalizeBillingCycle,
  normalizeSubscriptionPlan,
  PLAN_FEATURE_MIN_TIER,
  PLAN_PRICING_MATRIX,
  PlanFeatureKey,
  SubscriptionPlan,
  TenantSubscriptionData,
  TenantSubscriptionUsage,
  toCanonicalPlanTier,
} from '../types/subscription';
import {
  getStoredAuthSession,
  getStoredUsers,
  getStoredWarehouses,
  saveStoredAuthSession,
} from '../services/storageService';
import { getStoredTenants } from '../services/tenantService';

interface TenantPlanContextValue {
  subscription: TenantSubscriptionData | null;
  plan: SubscriptionPlan;
  planTier: CanonicalPlanTier;
  billingCycle: BillingCycle;
  expiresAt: string | null;
  isExpired: boolean;
  usage: TenantSubscriptionUsage;
  features: Record<PlanFeatureKey, boolean>;
  entitlements: Record<string, FeatureEntitlementItem>;
  isLoading: boolean;
  entitlementsError: string | null;
  canAccess: (featureKey: PlanFeatureKey) => boolean;
  isEntitled: (featureKey: PlanFeatureKey) => boolean;
  isFeatureVisible: (featureKey: PlanFeatureKey) => boolean;
  toggleFeatureVisibility: (featureKey: PlanFeatureKey, nextVisible: boolean) => Promise<{ ok: boolean; errorCode?: string }>;
  getRequiredPlan: (featureKey: PlanFeatureKey) => SubscriptionPlan;
  refreshSubscription: () => Promise<void>;
  upgradeModalOpen: boolean;
  upgradeModalRequiredPlan: SubscriptionPlan | null;
  upgradeModalReasonKey: string | null;
  upgradeModalFeatureKey: PlanFeatureKey | null;
  upgradeModalQuotaMeta: { current?: number; max?: number } | null;
  openUpgradeModal: (
    requiredPlan?: SubscriptionPlan,
    reasonKey?: string,
    quotaMeta?: { current?: number; max?: number },
    featureKey?: PlanFeatureKey
  ) => void;
  closeUpgradeModal: () => void;
}

const TenantPlanContext = createContext<TenantPlanContextValue | null>(null);

function getAuthToken(): string | null {
  if (typeof window === 'undefined') return null;
  return (
    localStorage.getItem('zilox_auth_token') ||
    localStorage.getItem('logistock_erp_jwt_token') ||
    localStorage.getItem('token') ||
    localStorage.getItem('zilox_token')
  );
}

function buildEntitlementsMapForPlan(
  plan: SubscriptionPlan,
  existingVisibility?: Record<string, boolean>
): Record<string, FeatureEntitlementItem> {
  const map: Record<string, FeatureEntitlementItem> = {};
  (Object.keys(PLAN_FEATURE_MIN_TIER) as PlanFeatureKey[]).forEach((key) => {
    const req = PLAN_FEATURE_MIN_TIER[key];
    const entitled = plan === 'Enterprise' || PLAN_PRICING_MATRIX[plan].rank >= PLAN_PRICING_MATRIX[req].rank;
    const enabled = entitled && (existingVisibility && key in existingVisibility ? existingVisibility[key] : true);
    map[key] = {
      entitled,
      enabled,
      requiredPlan: toCanonicalPlanTier(req),
    };
  });
  return map;
}

function buildFallbackSubscription(): TenantSubscriptionData {
  const session = getStoredAuthSession();
  const tenants = getStoredTenants();
  const matchedTenant = tenants.find(
    (t) =>
      (session?.tenantId && t.id === session.tenantId) ||
      (session?.tenantSlug && t.slug?.toLowerCase() === session.tenantSlug.toLowerCase())
  );

  const plan = normalizeSubscriptionPlan(matchedTenant?.plan || session?.plan || 'Pro');
  const billingCycle = normalizeBillingCycle(matchedTenant?.billingCycle || matchedTenant?.subscriptionTerm || 'Monthly');
  const spec = PLAN_PRICING_MATRIX[plan];
  const usersCount = Math.max(1, getStoredUsers().filter((u) => u.isActive !== false).length);
  const warehouses = getStoredWarehouses();
  const warehousesCount = Math.max(1, warehouses.length);
  const branchesCount = Math.max(1, warehouses.filter((w) => w.type === 'STORE').length || 1);

  return {
    tenantId: session?.tenantId || matchedTenant?.id || '',
    tenantName: session?.tenantName || matchedTenant?.name || '',
    tenantSlug: session?.tenantSlug || matchedTenant?.slug || '',
    plan,
    planType: spec.rank,
    billingCycle,
    billingCycleType: billingCycle === 'Annual' ? 2 : billingCycle === 'Lifetime' ? 3 : 1,
    expiresAt: billingCycle === 'Lifetime' ? null : (matchedTenant?.expiresAt || null),
    isExpired: false,
    usage: {
      usersCount,
      maxUsers: spec.maxUsers,
      warehousesCount,
      maxWarehouses: spec.maxWarehouses,
      branchesCount,
      maxBranches: spec.maxBranches,
      aiRequestsThisMonth: 0,
      monthlyAiRequests: spec.monthlyAiRequests,
    },
    features: buildPlanFeatureMap(plan),
  };
}

export const TenantPlanProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [subscription, setSubscription] = useState<TenantSubscriptionData | null>(() => buildFallbackSubscription());
  const [entitlements, setEntitlements] = useState<Record<string, FeatureEntitlementItem>>(() =>
    buildEntitlementsMapForPlan(buildFallbackSubscription().plan)
  );
  const [isLoading, setIsLoading] = useState(false);
  const [entitlementsError, setEntitlementsError] = useState<string | null>(null);

  const [upgradeModalOpen, setUpgradeModalOpen] = useState(false);
  const [upgradeModalRequiredPlan, setUpgradeModalRequiredPlan] = useState<SubscriptionPlan | null>(null);
  const [upgradeModalReasonKey, setUpgradeModalReasonKey] = useState<string | null>(null);
  const [upgradeModalFeatureKey, setUpgradeModalFeatureKey] = useState<PlanFeatureKey | null>(null);
  const [upgradeModalQuotaMeta, setUpgradeModalQuotaMeta] = useState<{ current?: number; max?: number } | null>(null);

  const applyServerPayload = useCallback((raw: any, fallback: TenantSubscriptionData) => {
    const plan = normalizeSubscriptionPlan(raw.planTier ?? raw.planType ?? raw.plan);
    const billingCycle = normalizeBillingCycle(raw.billingCycleType ?? raw.billingCycle);
    const spec = PLAN_PRICING_MATRIX[plan];
    const rawFeatures = raw.features && typeof raw.features === 'object' ? raw.features : {};

    const nextEntitlements = buildEntitlementsMapForPlan(plan);
    const flatFeatures = { ...buildPlanFeatureMap(plan) } as Record<PlanFeatureKey, boolean>;

    Object.entries(rawFeatures).forEach(([key, val]) => {
      if (val && typeof val === 'object' && 'entitled' in (val as Record<string, unknown>)) {
        const item = val as FeatureEntitlementItem;
        const entitled = plan === 'Enterprise' ? true : Boolean(item.entitled);
        const enabled = entitled && (item.enabled !== undefined ? Boolean(item.enabled) : true);
        nextEntitlements[key] = {
          entitled,
          enabled,
          requiredPlan: String(item.requiredPlan || toCanonicalPlanTier(PLAN_FEATURE_MIN_TIER[key as PlanFeatureKey] || 'Starter')),
        };
        (flatFeatures as Record<string, boolean>)[key] = entitled;
      } else if (typeof val === 'boolean') {
        const entitled = plan === 'Enterprise' ? true : val;
        const existing = nextEntitlements[key];
        nextEntitlements[key] = {
          entitled,
          enabled: entitled,
          requiredPlan: existing?.requiredPlan || toCanonicalPlanTier(PLAN_FEATURE_MIN_TIER[key as PlanFeatureKey] || 'Starter'),
        };
        (flatFeatures as Record<string, boolean>)[key] = entitled;
      }
    });

    setEntitlements(nextEntitlements);
    setSubscription({
      tenantId: String(raw.tenantId || fallback.tenantId),
      tenantName: String(raw.tenantName || fallback.tenantName),
      tenantSlug: String(raw.tenantSlug || fallback.tenantSlug),
      plan,
      planType: Number(raw.planType || spec.rank),
      billingCycle,
      billingCycleType: Number(raw.billingCycleType || 1),
      expiresAt: raw.expiresAt ?? null,
      isExpired: Boolean(raw.isExpired),
      usage: {
        usersCount: Number(raw.usage?.usersCount ?? fallback.usage.usersCount),
        maxUsers: raw.usage?.maxUsers !== undefined ? raw.usage.maxUsers : (raw.maxUsers !== undefined ? raw.maxUsers : spec.maxUsers),
        warehousesCount: Number(raw.usage?.warehousesCount ?? fallback.usage.warehousesCount),
        maxWarehouses: raw.usage?.maxWarehouses !== undefined ? raw.usage.maxWarehouses : (raw.maxWarehouses !== undefined ? raw.maxWarehouses : spec.maxWarehouses),
        branchesCount: Number(raw.usage?.branchesCount ?? fallback.usage.branchesCount),
        maxBranches: raw.usage?.maxBranches !== undefined ? raw.usage.maxBranches : (raw.maxBranches !== undefined ? raw.maxBranches : spec.maxBranches),
        aiRequestsThisMonth: Number(raw.usage?.aiRequestsThisMonth ?? 0),
        monthlyAiRequests: Number(raw.usage?.monthlyAiRequests ?? raw.monthlyAiRequests ?? spec.monthlyAiRequests),
      },
      features: flatFeatures,
    });
  }, []);

  const refreshSubscription = useCallback(async () => {
    const session = getStoredAuthSession();
    const fallback = buildFallbackSubscription();

    if (!session) {
      setSubscription(fallback);
      setEntitlements(buildEntitlementsMapForPlan(fallback.plan));
      setEntitlementsError(null);
      return;
    }

    const token = getAuthToken();
    if (!token) {
      setSubscription(fallback);
      setEntitlements(buildEntitlementsMapForPlan(fallback.plan));
      return;
    }

    setIsLoading(true);
    setEntitlementsError(null);
    try {
      const headers: Record<string, string> = {
        Authorization: `Bearer ${token}`,
      };

      let res = await fetch('/api/tenant/entitlements', { headers });
      if (res.status === 404) {
        res = await fetch('/api/tenant/subscription', { headers });
      }
      if (!res.ok) {
        const errBody = await res.json().catch(() => null);
        setEntitlementsError(errBody?.errorCode || 'ERR_UNKNOWN');
        setSubscription(fallback);
        setEntitlements(buildEntitlementsMapForPlan(fallback.plan));
        return;
      }
      const json = await res.json();
      const raw = json?.data ?? json;
      if (!raw || (!raw.plan && !raw.planTier)) {
        setSubscription(fallback);
        setEntitlements(buildEntitlementsMapForPlan(fallback.plan));
        return;
      }

      applyServerPayload(raw, fallback);
    } catch (err) {
      setEntitlementsError(err instanceof Error ? err.message : 'ERR_NETWORK');
      setSubscription(fallback);
      setEntitlements(buildEntitlementsMapForPlan(fallback.plan));
    } finally {
      setIsLoading(false);
    }
  }, [applyServerPayload]);

  useEffect(() => {
    refreshSubscription();

    const handleSync = () => {
      refreshSubscription();
    };

    window.addEventListener('zilox_subscription_updated', handleSync);
    window.addEventListener('zilox_query_invalidate', handleSync);
    window.addEventListener('zilox_features_updated', handleSync);
    window.addEventListener('storage', handleSync);
    window.addEventListener('focus', handleSync);
    return () => {
      window.removeEventListener('zilox_subscription_updated', handleSync);
      window.removeEventListener('zilox_query_invalidate', handleSync);
      window.removeEventListener('zilox_features_updated', handleSync);
      window.removeEventListener('storage', handleSync);
      window.removeEventListener('focus', handleSync);
    };
  }, [refreshSubscription]);

  const activeSession = getStoredAuthSession();
  const plan: SubscriptionPlan = subscription?.plan || normalizeSubscriptionPlan(activeSession?.plan);
  const planTier: CanonicalPlanTier = toCanonicalPlanTier(plan);
  const billingCycle: BillingCycle = subscription?.billingCycle || 'Monthly';
  const features = useMemo<Record<PlanFeatureKey, boolean>>(
    () => subscription?.features || buildPlanFeatureMap(plan),
    [subscription?.features, plan]
  );

  const isEntitled = useCallback(
    (featureKey: PlanFeatureKey): boolean => {
      const session = getStoredAuthSession();
      if (session?.role === 'PlatformSuperAdmin') return true;
      if (plan === 'Enterprise') return true;
      const item = entitlements[featureKey];
      if (item && typeof item.entitled === 'boolean') {
        return item.entitled;
      }
      if (features && typeof features[featureKey] === 'boolean') {
        return features[featureKey];
      }
      const req = PLAN_FEATURE_MIN_TIER[featureKey] || 'Starter';
      return PLAN_PRICING_MATRIX[plan].rank >= PLAN_PRICING_MATRIX[req].rank;
    },
    [entitlements, features, plan]
  );

  const isFeatureVisible = useCallback(
    (featureKey: PlanFeatureKey): boolean => {
      if (plan === 'Enterprise') return true;
      if (!isEntitled(featureKey)) return false;
      const item = entitlements[featureKey];
      return item ? item.enabled !== false : true;
    },
    [entitlements, isEntitled, plan]
  );

  const canAccess = useCallback(
    (featureKey: PlanFeatureKey): boolean => isEntitled(featureKey),
    [isEntitled]
  );

  const toggleFeatureVisibility = useCallback(
    async (featureKey: PlanFeatureKey, nextVisible: boolean): Promise<{ ok: boolean; errorCode?: string }> => {
      const token = getAuthToken();
      if (!token) {
        return { ok: false, errorCode: 'ERR_TENANT_REQUIRED' };
      }

      const res = await fetch('/api/tenant/entitlements/visibility', {
        method: 'PUT',
        headers: {
          'Content-Type': 'application/json',
          Authorization: `Bearer ${token}`,
        },
        body: JSON.stringify({ visibility: { [featureKey]: nextVisible } }),
      });

      const json = await res.json().catch(() => null);
      if (!res.ok) {
        return { ok: false, errorCode: json?.errorCode || 'ERR_UNKNOWN' };
      }

      const raw = json?.data ?? json;
      if (raw) {
        applyServerPayload(raw, buildFallbackSubscription());
      }

      // Keep local auth session company flags in sync cleanly
      const currentSession = getStoredAuthSession();
      if (currentSession?.features) {
        if (featureKey === 'SerialTracking') {
          currentSession.features.enableSerialNumbers = nextVisible;
          currentSession.features.enableSerialTrackingModule = nextVisible;
        } else if (featureKey === 'Installments') {
          currentSession.features.enableInstallments = nextVisible;
        } else if (featureKey === 'Quotations') {
          currentSession.features.enableQuotations = nextVisible;
        } else if (featureKey === 'VolumePricingAndBundles') {
          currentSession.features.enablePriceLists = nextVisible;
        } else if (featureKey === 'MultiCurrency') {
          currentSession.features.enableMultiCurrency = nextVisible;
        } else if (featureKey === 'MultiWarehouse') {
          currentSession.features.multiWarehouse = nextVisible;
        } else if (featureKey === 'Variants') {
          currentSession.features.enableVariants = nextVisible;
        } else if (featureKey === 'ExpiryDates') {
          currentSession.features.enableExpiryDates = nextVisible;
        } else if (featureKey === 'BarcodeScales') {
          currentSession.features.enableBarcodeScales = nextVisible;
        }
        saveStoredAuthSession(currentSession);
      }
      window.dispatchEvent(new CustomEvent('zilox_features_updated', { detail: { [featureKey]: nextVisible } }));
      return { ok: true };
    },
    [applyServerPayload]
  );

  const getRequiredPlan = useCallback((featureKey: PlanFeatureKey): SubscriptionPlan => {
    return PLAN_FEATURE_MIN_TIER[featureKey] || 'Pro';
  }, []);

  const openUpgradeModal = useCallback(
    (
      requiredPlan?: SubscriptionPlan,
      reasonKey?: string,
      quotaMeta?: { current?: number; max?: number },
      featureKey?: PlanFeatureKey
    ) => {
      setUpgradeModalRequiredPlan(requiredPlan || null);
      setUpgradeModalReasonKey(reasonKey || null);
      setUpgradeModalFeatureKey(featureKey || null);
      setUpgradeModalQuotaMeta(quotaMeta || null);
      setUpgradeModalOpen(true);
    },
    []
  );

  const closeUpgradeModal = useCallback(() => {
    setUpgradeModalOpen(false);
  }, []);

  const value: TenantPlanContextValue = {
    subscription,
    plan,
    planTier,
    billingCycle,
    expiresAt: subscription?.expiresAt ?? null,
    isExpired: Boolean(subscription?.isExpired),
    usage: subscription?.usage || buildFallbackSubscription().usage,
    features,
    entitlements,
    isLoading,
    entitlementsError,
    canAccess,
    isEntitled,
    isFeatureVisible,
    toggleFeatureVisibility,
    getRequiredPlan,
    refreshSubscription,
    upgradeModalOpen,
    upgradeModalRequiredPlan,
    upgradeModalReasonKey,
    upgradeModalFeatureKey,
    upgradeModalQuotaMeta,
    openUpgradeModal,
    closeUpgradeModal,
  };

  return (
    <TenantPlanContext.Provider value={value}>
      {children}
    </TenantPlanContext.Provider>
  );
};

export function useTenantPlanContext(): TenantPlanContextValue {
  const ctx = useContext(TenantPlanContext);
  if (!ctx) {
    const fallback = buildFallbackSubscription();
    const fallbackEntitlements = buildEntitlementsMapForPlan(fallback.plan);
    return {
      subscription: fallback,
      plan: fallback.plan,
      planTier: toCanonicalPlanTier(fallback.plan),
      billingCycle: fallback.billingCycle,
      expiresAt: fallback.expiresAt,
      isExpired: false,
      usage: fallback.usage,
      features: fallback.features,
      entitlements: fallbackEntitlements,
      isLoading: false,
      entitlementsError: null,
      canAccess: (key) => Boolean(fallback.features[key]),
      isEntitled: (key) => Boolean(fallback.features[key]),
      isFeatureVisible: (key) => Boolean(fallback.features[key]),
      toggleFeatureVisibility: async () => ({ ok: false, errorCode: 'ERR_NOT_INITIALIZED' }),
      getRequiredPlan: (key) => PLAN_FEATURE_MIN_TIER[key] || 'Pro',
      refreshSubscription: async () => {},
      upgradeModalOpen: false,
      upgradeModalRequiredPlan: null,
      upgradeModalReasonKey: null,
      upgradeModalFeatureKey: null,
      upgradeModalQuotaMeta: null,
      openUpgradeModal: () => {},
      closeUpgradeModal: () => {},
    };
  }
  return ctx;
}
