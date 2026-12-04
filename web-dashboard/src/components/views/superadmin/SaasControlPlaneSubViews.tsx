import React, { useState, useEffect, useCallback, useMemo } from 'react';
import {
  CheckCircle2,
  AlertTriangle,
  Activity,
  Server,
  Database,
  Cpu,
  HardDrive,
  RefreshCw,
  CreditCard,
  Plus,
  Download,
  Lock,
  Sparkles,
  Users,
  CalendarClock,
  Receipt,
  X,
  Save
} from '@/components/shared/icons';
import { toast } from 'sonner';
import {
  Tenant,
  PlatformPlanConfigItem,
  PlatformBillingPaymentItem,
  PlatformSystemHealthData,
  fetchPlatformPlansApi,
  updatePlatformPlanApi,
  fetchBillingSummaryApi,
  recordBillingPaymentApi,
  fetchSuperAdminTenantsApi,
  fetchSystemHealthApi,
  exportPlatformBackupApi,
  getStoredTenants
} from '../../../services/tenantService';
import { getStoredJwtToken } from '../../../lib/api-client';
import { getTranslation } from '../../../lib/i18n';
import { formatLatinNumber, toLatinDigits } from '../../../lib/formatters';
import { resolveAuthErrorMessage } from '../../../lib/authValidation';
import {
  PLAN_PRICING_MATRIX,
  PLAN_FEATURE_MIN_TIER,
  PlanFeatureKey,
  normalizeSubscriptionPlan,
  toCanonicalPlanTier
} from '../../../types/subscription';

interface ViewProps {
  lang: 'ar' | 'en';
}

function formatDateYYYYMMDD(raw?: string | null): string {
  if (!raw) return '—';
  const d = new Date(raw);
  if (Number.isNaN(d.getTime())) return '—';
  const yyyy = d.getFullYear();
  const mm = String(d.getMonth() + 1).padStart(2, '0');
  const dd = String(d.getDate()).padStart(2, '0');
  return `${yyyy}/${mm}/${dd}`;
}

function resolveFeatureTitle(lang: 'ar' | 'en', key: string): string {
  const path = `features.items.${key}.title`;
  const translated = getTranslation(lang, path);
  return translated === path ? key : translated;
}

function buildOfflineFallbackPlans(): {
  availableFeatureKeys: string[];
  plans: PlatformPlanConfigItem[];
} {
  const keys = Object.keys(PLAN_FEATURE_MIN_TIER) as PlanFeatureKey[];
  const rankMap: Record<'Starter' | 'Pro' | 'Enterprise', number> = {
    Starter: 1,
    Pro: 2,
    Enterprise: 3
  };
  const mapPlan = (
    planKey: 'Starter' | 'Business' | 'Enterprise',
    specKey: 'Starter' | 'Pro' | 'Enterprise'
  ): PlatformPlanConfigItem => {
    const spec = PLAN_PRICING_MATRIX[specKey];
    const minRank = rankMap[specKey];
    const includedFeatures = keys.filter((k) => rankMap[PLAN_FEATURE_MIN_TIER[k]] <= minRank);
    return {
      planKey,
      monthlyPriceIqd: spec.monthlyIqd,
      annualPriceIqd: spec.annualIqd,
      monthlyPriceUsd: specKey === 'Starter' ? 10 : specKey === 'Pro' ? 25 : 65,
      annualPriceUsd: specKey === 'Starter' ? 100 : specKey === 'Pro' ? 250 : 650,
      maxUsers: spec.maxUsers,
      maxWarehouses: spec.maxWarehouses,
      maxBranches: spec.maxBranches,
      monthlyAiRequests: spec.monthlyAiRequests,
      includedFeatures,
      subscribersCount: 0
    };
  };
  return {
    availableFeatureKeys: keys,
    plans: [
      mapPlan('Starter', 'Starter'),
      mapPlan('Business', 'Pro'),
      mapPlan('Enterprise', 'Enterprise')
    ]
  };
}

/* ══════════════════════════════════════════════════════════════════════════════
   PAGE 3 — Plans & Feature Entitlements (`الباقات وتراخيص الاستخدام`)
   ══════════════════════════════════════════════════════════════════════════════ */
export function PlansView({ lang }: ViewProps) {
  const t = useCallback((key: string) => getTranslation(lang, `superAdmin.plans.${key}`), [lang]);
  const tCommon = useCallback((key: string) => getTranslation(lang, `superAdmin.tenants.actions.${key}`), [lang]);

  const [plans, setPlans] = useState<PlatformPlanConfigItem[]>(() =>
    getStoredJwtToken() ? [] : buildOfflineFallbackPlans().plans
  );
  const [availableKeys, setAvailableKeys] = useState<string[]>(() =>
    getStoredJwtToken() ? [] : buildOfflineFallbackPlans().availableFeatureKeys
  );
  const [loading, setLoading] = useState<boolean>(() => Boolean(getStoredJwtToken()));
  const [errorCode, setErrorCode] = useState<string | null>(null);
  const [savingTier, setSavingTier] = useState<string | null>(null);

  const loadPlans = useCallback(async () => {
    if (!getStoredJwtToken()) {
      const fallback = buildOfflineFallbackPlans();
      setPlans(fallback.plans);
      setAvailableKeys(fallback.availableFeatureKeys);
      setLoading(false);
      return;
    }

    setLoading(true);
    setErrorCode(null);
    try {
      const data = await fetchPlatformPlansApi();
      setPlans(data.plans);
      setAvailableKeys(data.availableFeatureKeys);
    } catch (err) {
      setErrorCode(err instanceof Error ? err.message : 'ERR_LOAD_FAILED');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadPlans();
  }, [loadPlans]);

  const updatePlanField = (
    planKey: 'Starter' | 'Business' | 'Enterprise',
    patch: Partial<PlatformPlanConfigItem>
  ) => {
    setPlans((prev) => prev.map((p) => (p.planKey === planKey ? { ...p, ...patch } : p)));
  };

  const toggleFeature = (planKey: 'Starter' | 'Business' | 'Enterprise', featureKey: string) => {
    if (planKey === 'Enterprise') return;
    setPlans((prev) =>
      prev.map((p) => {
        if (p.planKey !== planKey) return p;
        const exists = p.includedFeatures.includes(featureKey);
        return {
          ...p,
          includedFeatures: exists
            ? p.includedFeatures.filter((k) => k !== featureKey)
            : [...p.includedFeatures, featureKey]
        };
      })
    );
  };

  const handleSaveAndSync = async (plan: PlatformPlanConfigItem) => {
    if (!getStoredJwtToken()) {
      toast.success(t('toasts.savedAndSynced').replace('{count}', formatLatinNumber(plan.subscribersCount)));
      return;
    }

    setSavingTier(plan.planKey);
    try {
      const res = await updatePlatformPlanApi(plan.planKey, {
        monthlyPriceIqd: Number(plan.monthlyPriceIqd) || 0,
        annualPriceIqd: Number(plan.annualPriceIqd) || 0,
        monthlyPriceUsd: Number(plan.monthlyPriceUsd) || 0,
        annualPriceUsd: Number(plan.annualPriceUsd) || 0,
        maxUsers: plan.maxUsers && plan.maxUsers > 0 ? plan.maxUsers : null,
        maxWarehouses: plan.maxWarehouses && plan.maxWarehouses > 0 ? plan.maxWarehouses : null,
        maxBranches: plan.maxBranches && plan.maxBranches > 0 ? plan.maxBranches : null,
        monthlyAiRequests: Number(plan.monthlyAiRequests) || 0,
        includedFeatures: plan.includedFeatures
      });

      if (!res.ok) {
        toast.error(resolveAuthErrorMessage(res.errorCode, lang, 'ERR_SUBSCRIPTION_UPDATE_FAILED'));
        return;
      }

      toast.success(
        t('toasts.savedAndSynced').replace('{count}', formatLatinNumber(res.syncedTenantsCount ?? plan.subscribersCount))
      );
      await loadPlans();
    } catch (err) {
      toast.error(resolveAuthErrorMessage(err, lang, 'ERR_SUBSCRIPTION_UPDATE_FAILED'));
    } finally {
      setSavingTier(null);
    }
  };

  const tierAccent = (planKey: 'Starter' | 'Business' | 'Enterprise') => {
    if (planKey === 'Enterprise') {
      return {
        badge: 'bg-violet-50 text-violet-700 border-violet-200 dark:bg-violet-950/60 dark:text-violet-300 dark:border-violet-800',
        ring: 'border-blue-200 dark:border-blue-900/60',
        button: 'bg-blue-600 hover:bg-blue-700 text-white'
      };
    }
    if (planKey === 'Business') {
      return {
        badge: 'bg-blue-50 text-blue-700 border-blue-200 dark:bg-blue-950/60 dark:text-blue-300 dark:border-blue-800',
        ring: 'border-slate-200 dark:border-zinc-800',
        button: 'bg-slate-900 hover:bg-slate-800 dark:bg-zinc-100 dark:hover:bg-zinc-200 text-white dark:text-zinc-900'
      };
    }
    return {
      badge: 'bg-slate-100 text-slate-700 border-slate-200 dark:bg-zinc-800 dark:text-zinc-300 dark:border-zinc-700',
      ring: 'border-slate-200 dark:border-zinc-800',
      button: 'bg-slate-900 hover:bg-slate-800 dark:bg-zinc-100 dark:hover:bg-zinc-200 text-white dark:text-zinc-900'
    };
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-xl font-extrabold text-slate-900 dark:text-zinc-100">{t('title')}</h1>
          <p className="text-xs text-slate-500 dark:text-zinc-400 mt-1">{t('subtitle')}</p>
        </div>

        <button
          type="button"
          onClick={() => void loadPlans()}
          disabled={loading}
          className="h-10 px-4 rounded-xl border border-slate-200 dark:border-zinc-700 bg-white dark:bg-zinc-900 text-xs font-semibold text-slate-700 dark:text-zinc-200 hover:bg-slate-50 dark:hover:bg-zinc-800 inline-flex items-center gap-2 transition disabled:opacity-60"
        >
          <RefreshCw size={15} className={loading ? 'animate-spin' : ''} />
          <span>{tCommon('refresh')}</span>
        </button>
      </div>

      {errorCode && (
        <div className="bg-red-50 dark:bg-red-950/40 border border-red-200 dark:border-red-900 rounded-2xl p-4 flex items-center justify-between gap-3">
          <div className="flex items-center gap-2.5 text-xs font-semibold text-red-700 dark:text-red-300">
            <AlertTriangle size={16} />
            <span>{resolveAuthErrorMessage(errorCode, lang, 'ERR_LOAD_FAILED')}</span>
          </div>
          <button
            type="button"
            onClick={() => void loadPlans()}
            className="h-8 px-3 rounded-lg bg-red-600 text-white text-xs font-bold hover:bg-red-700 transition"
          >
            {tCommon('refresh')}
          </button>
        </div>
      )}

      <div className="grid grid-cols-1 xl:grid-cols-3 gap-6">
        {plans.map((plan) => {
          const isEnterprise = plan.planKey === 'Enterprise';
          const accent = tierAccent(plan.planKey);
          const isSaving = savingTier === plan.planKey;
          const tierLabel = t(`tierNames.${plan.planKey}`);

          const parseNumInput = (val: string) => {
            const clean = toLatinDigits(val).replace(/[^0-9.]/g, '');
            return clean === '' ? 0 : Number(clean);
          };

          const parseNullableQuota = (val: string) => {
            const clean = toLatinDigits(val).replace(/[^0-9]/g, '');
            if (clean === '' || Number(clean) <= 0) return null;
            return Number(clean);
          };

          return (
            <section
              key={plan.planKey}
              data-testid={`plan-card-${plan.planKey}`}
              className={`bg-white dark:bg-zinc-900 border ${accent.ring} rounded-2xl p-5 shadow-2xs flex flex-col justify-between gap-5`}
            >
              <div className="space-y-4">
                <div className="flex items-start justify-between gap-3">
                  <div>
                    <span className={`inline-flex items-center gap-1.5 px-2.5 py-1 rounded-lg border text-[11px] font-bold ${accent.badge}`}>
                      {isEnterprise && <Sparkles size={12} />}
                      <span>{tierLabel}</span>
                    </span>
                    <div className="text-[11px] font-medium text-slate-500 dark:text-zinc-400 mt-2 flex items-center gap-1.5">
                      <Users size={13} />
                      <span className="tabular-nums">
                        {formatLatinNumber(plan.subscribersCount)} {t('fields.subscribers')}
                      </span>
                    </div>
                  </div>
                </div>

                {/* Pricing Matrix Inputs */}
                <div className="grid grid-cols-2 gap-3">
                  <div>
                    <label className="block text-[11px] font-semibold text-slate-600 dark:text-zinc-400 mb-1">
                      {t('fields.monthlyIqd')}
                    </label>
                    <input
                      type="text"
                      inputMode="numeric"
                      dir="ltr"
                      data-testid={`plan-monthly-iqd-${plan.planKey}`}
                      value={String(plan.monthlyPriceIqd)}
                      onChange={(e) =>
                        updatePlanField(plan.planKey, { monthlyPriceIqd: parseNumInput(e.target.value) })
                      }
                      className="w-full h-9 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-bold text-slate-900 dark:text-zinc-100 tabular-nums focus:outline-none focus:border-blue-500"
                    />
                  </div>
                  <div>
                    <label className="block text-[11px] font-semibold text-slate-600 dark:text-zinc-400 mb-1">
                      {t('fields.annualIqd')}
                    </label>
                    <input
                      type="text"
                      inputMode="numeric"
                      dir="ltr"
                      data-testid={`plan-annual-iqd-${plan.planKey}`}
                      value={String(plan.annualPriceIqd)}
                      onChange={(e) =>
                        updatePlanField(plan.planKey, { annualPriceIqd: parseNumInput(e.target.value) })
                      }
                      className="w-full h-9 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-bold text-slate-900 dark:text-zinc-100 tabular-nums focus:outline-none focus:border-blue-500"
                    />
                  </div>
                  <div>
                    <label className="block text-[11px] font-semibold text-slate-600 dark:text-zinc-400 mb-1">
                      {t('fields.monthlyUsd')}
                    </label>
                    <input
                      type="text"
                      inputMode="decimal"
                      dir="ltr"
                      value={String(plan.monthlyPriceUsd)}
                      onChange={(e) =>
                        updatePlanField(plan.planKey, { monthlyPriceUsd: parseNumInput(e.target.value) })
                      }
                      className="w-full h-9 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-bold text-slate-900 dark:text-zinc-100 tabular-nums focus:outline-none focus:border-blue-500"
                    />
                  </div>
                  <div>
                    <label className="block text-[11px] font-semibold text-slate-600 dark:text-zinc-400 mb-1">
                      {t('fields.annualUsd')}
                    </label>
                    <input
                      type="text"
                      inputMode="decimal"
                      dir="ltr"
                      value={String(plan.annualPriceUsd)}
                      onChange={(e) =>
                        updatePlanField(plan.planKey, { annualPriceUsd: parseNumInput(e.target.value) })
                      }
                      className="w-full h-9 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-bold text-slate-900 dark:text-zinc-100 tabular-nums focus:outline-none focus:border-blue-500"
                    />
                  </div>
                </div>

                {/* Quota Inputs */}
                <div className="grid grid-cols-2 gap-3 pt-2 border-t border-slate-100 dark:border-zinc-800">
                  <div>
                    <label className="block text-[11px] font-semibold text-slate-600 dark:text-zinc-400 mb-1">
                      {t('fields.maxUsers')}
                    </label>
                    <input
                      type="text"
                      inputMode="numeric"
                      dir="ltr"
                      placeholder={t('labels.unlimitedPlaceholder')}
                      value={plan.maxUsers === null ? '' : String(plan.maxUsers)}
                      onChange={(e) =>
                        updatePlanField(plan.planKey, { maxUsers: parseNullableQuota(e.target.value) })
                      }
                      className="w-full h-9 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-semibold text-slate-900 dark:text-zinc-100 placeholder:text-slate-400 tabular-nums focus:outline-none focus:border-blue-500"
                    />
                  </div>
                  <div>
                    <label className="block text-[11px] font-semibold text-slate-600 dark:text-zinc-400 mb-1">
                      {t('fields.maxWarehouses')}
                    </label>
                    <input
                      type="text"
                      inputMode="numeric"
                      dir="ltr"
                      placeholder={t('labels.unlimitedPlaceholder')}
                      value={plan.maxWarehouses === null ? '' : String(plan.maxWarehouses)}
                      onChange={(e) =>
                        updatePlanField(plan.planKey, { maxWarehouses: parseNullableQuota(e.target.value) })
                      }
                      className="w-full h-9 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-semibold text-slate-900 dark:text-zinc-100 placeholder:text-slate-400 tabular-nums focus:outline-none focus:border-blue-500"
                    />
                  </div>
                  <div>
                    <label className="block text-[11px] font-semibold text-slate-600 dark:text-zinc-400 mb-1">
                      {t('fields.maxBranches')}
                    </label>
                    <input
                      type="text"
                      inputMode="numeric"
                      dir="ltr"
                      placeholder={t('labels.unlimitedPlaceholder')}
                      value={plan.maxBranches === null ? '' : String(plan.maxBranches)}
                      onChange={(e) =>
                        updatePlanField(plan.planKey, { maxBranches: parseNullableQuota(e.target.value) })
                      }
                      className="w-full h-9 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-semibold text-slate-900 dark:text-zinc-100 placeholder:text-slate-400 tabular-nums focus:outline-none focus:border-blue-500"
                    />
                  </div>
                  <div>
                    <label className="block text-[11px] font-semibold text-slate-600 dark:text-zinc-400 mb-1">
                      {t('fields.aiRequests')}
                    </label>
                    <input
                      type="text"
                      inputMode="numeric"
                      dir="ltr"
                      value={String(plan.monthlyAiRequests)}
                      onChange={(e) =>
                        updatePlanField(plan.planKey, { monthlyAiRequests: parseNumInput(e.target.value) })
                      }
                      className="w-full h-9 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-semibold text-slate-900 dark:text-zinc-100 tabular-nums focus:outline-none focus:border-blue-500"
                    />
                  </div>
                </div>

                {/* Included Features Checklist */}
                <div className="pt-2 border-t border-slate-100 dark:border-zinc-800 space-y-2">
                  <div className="flex items-center justify-between gap-2">
                    <span className="text-[11px] font-bold text-slate-700 dark:text-zinc-300">
                      {t('fields.includedFeatures')} ({formatLatinNumber(isEnterprise ? availableKeys.length : plan.includedFeatures.length)})
                    </span>
                    {isEnterprise && (
                      <span className="inline-flex items-center gap-1 text-[10px] font-semibold text-violet-700 dark:text-violet-300">
                        <Lock size={11} />
                        <span>{t('labels.enterpriseLockedAll')}</span>
                      </span>
                    )}
                  </div>

                  <div className="max-h-56 overflow-y-auto rounded-xl border border-slate-200 dark:border-zinc-800 bg-slate-50/70 dark:bg-zinc-950/60 divide-y divide-slate-100 dark:divide-zinc-800/80">
                    {availableKeys.map((featKey) => {
                      const checked = isEnterprise || plan.includedFeatures.includes(featKey);
                      return (
                        <label
                          key={featKey}
                          className={`flex items-center justify-between gap-2 px-3 py-2 text-xs ${
                            isEnterprise ? 'cursor-not-allowed opacity-85' : 'cursor-pointer hover:bg-white dark:hover:bg-zinc-900'
                          }`}
                        >
                          <span className="text-slate-700 dark:text-zinc-300 font-medium truncate">
                            {resolveFeatureTitle(lang, featKey)}
                          </span>
                          <input
                            type="checkbox"
                            data-testid={`plan-feat-${plan.planKey}-${featKey}`}
                            checked={checked}
                            disabled={isEnterprise}
                            onChange={() => toggleFeature(plan.planKey, featKey)}
                            className="h-4 w-4 rounded border-slate-300 text-blue-600 focus:ring-blue-500 accent-blue-600 shrink-0"
                          />
                        </label>
                      );
                    })}
                  </div>
                </div>
              </div>

              <button
                type="button"
                data-testid={`plan-save-${plan.planKey}`}
                disabled={isSaving}
                onClick={() => void handleSaveAndSync(plan)}
                className={`w-full h-10 rounded-xl text-xs font-bold inline-flex items-center justify-center gap-2 transition disabled:opacity-60 ${accent.button}`}
              >
                {isSaving ? <RefreshCw size={14} className="animate-spin" /> : <Save size={14} />}
                <span>{isSaving ? t('actions.saving') : t('actions.saveAndSync')}</span>
              </button>
            </section>
          );
        })}
      </div>
    </div>
  );
}

/* ══════════════════════════════════════════════════════════════════════════════
   PAGE 4 — Platform Revenue & Billing (`إيرادات المنصة والتحصيل`)
   ══════════════════════════════════════════════════════════════════════════════ */
export function BillingView({ lang }: ViewProps) {
  const t = useCallback((key: string) => getTranslation(lang, `superAdmin.billing.${key}`), [lang]);
  const tPlans = useCallback((key: string) => getTranslation(lang, `superAdmin.plans.${key}`), [lang]);
  const tCommon = useCallback((key: string) => getTranslation(lang, `superAdmin.tenants.${key}`), [lang]);

  const [loading, setLoading] = useState<boolean>(() => Boolean(getStoredJwtToken()));
  const [errorCode, setErrorCode] = useState<string | null>(null);
  const [kpis, setKpis] = useState({
    monthlyRevenueIqd: 0,
    monthlyRevenueUsd: 0,
    activeSubscriptionsCount: 0,
    upcomingRenewalsCount: 0
  });
  const [upcomingRenewals, setUpcomingRenewals] = useState<
    Array<{ tenantId: string; tenantName: string; slug: string; planTier: string; expiresAt: string }>
  >([]);
  const [payments, setPayments] = useState<PlatformBillingPaymentItem[]>([]);
  const [tenantsList, setTenantsList] = useState<Tenant[]>(() =>
    getStoredJwtToken() ? [] : getStoredTenants()
  );

  // Record payment modal
  const [modalOpen, setModalOpen] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [selectedTenantId, setSelectedTenantId] = useState('');
  const [planTier, setPlanTier] = useState<'Starter' | 'Business' | 'Enterprise'>('Business');
  const [billingCycle, setBillingCycle] = useState<'Monthly' | 'Annual' | 'Lifetime'>('Monthly');
  const [amountInput, setAmountInput] = useState('25000');
  const [currency, setCurrency] = useState<'IQD' | 'USD'>('IQD');
  const [paymentMethod, setPaymentMethod] = useState<'ZainCash' | 'QiCard' | 'Cash' | 'BankTransfer'>('ZainCash');
  const [receiptNumber, setReceiptNumber] = useState('');
  const [notes, setNotes] = useState('');
  const [renewTenantSubscription, setRenewTenantSubscription] = useState(true);

  const loadBilling = useCallback(async () => {
    if (!getStoredJwtToken()) {
      const localTenants = getStoredTenants();
      setTenantsList(localTenants);
      setKpis({
        monthlyRevenueIqd: 0,
        monthlyRevenueUsd: 0,
        activeSubscriptionsCount: localTenants.filter((item) => item.status === 'active' || item.status === 'trial').length,
        upcomingRenewalsCount: 0
      });
      setLoading(false);
      return;
    }

    setLoading(true);
    setErrorCode(null);
    try {
      const [billingData, tenantsData] = await Promise.all([
        fetchBillingSummaryApi(),
        fetchSuperAdminTenantsApi()
      ]);
      setKpis(billingData.kpis);
      setUpcomingRenewals(billingData.upcomingRenewals);
      setPayments(billingData.payments);
      setTenantsList(tenantsData.tenants);
      if (!selectedTenantId && tenantsData.tenants.length > 0) {
        setSelectedTenantId(tenantsData.tenants[0].id);
      }
    } catch (err) {
      setErrorCode(err instanceof Error ? err.message : 'ERR_LOAD_FAILED');
    } finally {
      setLoading(false);
    }
  }, [selectedTenantId]);

  useEffect(() => {
    void loadBilling();
  }, [loadBilling]);

  const handleOpenModal = () => {
    if (!selectedTenantId && tenantsList.length > 0) {
      setSelectedTenantId(tenantsList[0].id);
    }
    setModalOpen(true);
  };

  const handleSubmitPayment = async (e: React.FormEvent) => {
    e.preventDefault();
    const numericAmount = Number(toLatinDigits(amountInput).replace(/[^0-9.]/g, ''));
    if (!selectedTenantId || !(numericAmount > 0)) {
      toast.error(resolveAuthErrorMessage('ERR_INVALID_PAYMENT_PAYLOAD', lang, 'ERR_INVALID_PAYMENT_PAYLOAD'));
      return;
    }

    if (!getStoredJwtToken()) {
      const foundTenant = tenantsList.find((item) => item.id === selectedTenantId);
      const localPayment: PlatformBillingPaymentItem = {
        id: `local-${Date.now()}`,
        tenantId: selectedTenantId,
        tenantName: foundTenant?.name || selectedTenantId,
        planTier,
        billingCycle,
        amount: numericAmount,
        currency,
        paymentMethod,
        receiptNumber: receiptNumber.trim() || `SUB-${formatLatinNumber(Date.now()).slice(-6)}`,
        notes: notes.trim(),
        paidAt: new Date().toISOString(),
        recordedBy: 'PlatformSuperAdmin'
      };
      setPayments((prev) => [localPayment, ...prev]);
      toast.success(t('toasts.paymentRecorded'));
      setModalOpen(false);
      return;
    }

    setSubmitting(true);
    try {
      const res = await recordBillingPaymentApi({
        tenantId: selectedTenantId,
        planTier,
        billingCycle,
        amount: numericAmount,
        currency,
        paymentMethod,
        receiptNumber: receiptNumber.trim() || undefined,
        notes: notes.trim() || undefined,
        renewTenantSubscription
      });

      if (!res.ok) {
        toast.error(resolveAuthErrorMessage(res.errorCode, lang, 'ERR_PAYMENT_RECORD_FAILED'));
        return;
      }

      toast.success(t('toasts.paymentRecorded'));
      setModalOpen(false);
      setReceiptNumber('');
      setNotes('');
      await loadBilling();
    } catch (err) {
      toast.error(resolveAuthErrorMessage(err, lang, 'ERR_PAYMENT_RECORD_FAILED'));
    } finally {
      setSubmitting(false);
    }
  };

  const resolveTierLabel = (rawTier: string) => {
    const canonical = toCanonicalPlanTier(normalizeSubscriptionPlan(rawTier));
    return tPlans(`tierNames.${canonical}`);
  };

  const resolveMethodLabel = (rawMethod: string) => {
    const translated = t(`methods.${rawMethod}`);
    return translated.includes(`methods.${rawMethod}`) ? rawMethod : translated;
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-xl font-extrabold text-slate-900 dark:text-zinc-100">{t('title')}</h1>
          <p className="text-xs text-slate-500 dark:text-zinc-400 mt-1">{t('subtitle')}</p>
        </div>

        <div className="flex items-center gap-2.5">
          <button
            type="button"
            onClick={() => void loadBilling()}
            disabled={loading}
            className="h-10 px-4 rounded-xl border border-slate-200 dark:border-zinc-700 bg-white dark:bg-zinc-900 text-xs font-semibold text-slate-700 dark:text-zinc-200 hover:bg-slate-50 dark:hover:bg-zinc-800 inline-flex items-center gap-2 transition disabled:opacity-60"
          >
            <RefreshCw size={15} className={loading ? 'animate-spin' : ''} />
            <span>{tCommon('actions.refresh')}</span>
          </button>

          <button
            type="button"
            data-testid="billing-record-payment-btn"
            onClick={handleOpenModal}
            className="h-10 px-4 rounded-xl bg-blue-600 hover:bg-blue-700 text-white text-xs font-bold inline-flex items-center gap-2 shadow-2xs transition"
          >
            <Plus size={15} />
            <span>{t('actions.recordPayment')}</span>
          </button>
        </div>
      </div>

      {errorCode && (
        <div className="bg-red-50 dark:bg-red-950/40 border border-red-200 dark:border-red-900 rounded-2xl p-4 flex items-center justify-between gap-3">
          <div className="flex items-center gap-2.5 text-xs font-semibold text-red-700 dark:text-red-300">
            <AlertTriangle size={16} />
            <span>{resolveAuthErrorMessage(errorCode, lang, 'ERR_LOAD_FAILED')}</span>
          </div>
          <button
            type="button"
            onClick={() => void loadBilling()}
            className="h-8 px-3 rounded-lg bg-red-600 text-white text-xs font-bold hover:bg-red-700 transition"
          >
            {tCommon('actions.refresh')}
          </button>
        </div>
      )}

      {/* 3 KPI Cards */}
      <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-4 shadow-2xs">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-slate-500 dark:text-zinc-400">
              {t('kpis.monthlyRevenue')}
            </span>
            <span className="w-8 h-8 rounded-xl bg-blue-50 text-blue-600 dark:bg-blue-950/60 dark:text-blue-400 flex items-center justify-center">
              <CreditCard size={16} />
            </span>
          </div>
          <div className="text-2xl font-extrabold text-slate-900 dark:text-zinc-100 mt-2 tabular-nums" dir="ltr">
            {formatLatinNumber(kpis.monthlyRevenueIqd)} IQD
          </div>
          {kpis.monthlyRevenueUsd > 0 && (
            <div className="text-xs font-semibold text-emerald-600 dark:text-emerald-400 mt-1 tabular-nums" dir="ltr">
              ${formatLatinNumber(kpis.monthlyRevenueUsd)} USD
            </div>
          )}
        </div>

        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-4 shadow-2xs">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-slate-500 dark:text-zinc-400">
              {t('kpis.activeSubscriptions')}
            </span>
            <span className="w-8 h-8 rounded-xl bg-emerald-50 text-emerald-600 dark:bg-emerald-950/60 dark:text-emerald-400 flex items-center justify-center">
              <CheckCircle2 size={16} />
            </span>
          </div>
          <div className="text-2xl font-extrabold text-emerald-600 dark:text-emerald-400 mt-2 tabular-nums">
            {formatLatinNumber(kpis.activeSubscriptionsCount)}
          </div>
        </div>

        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-4 shadow-2xs">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-slate-500 dark:text-zinc-400">
              {t('kpis.upcomingRenewals')}
            </span>
            <span className="w-8 h-8 rounded-xl bg-amber-50 text-amber-600 dark:bg-amber-950/60 dark:text-amber-400 flex items-center justify-center">
              <CalendarClock size={16} />
            </span>
          </div>
          <div className="text-2xl font-extrabold text-amber-600 dark:text-amber-400 mt-2 tabular-nums">
            {formatLatinNumber(kpis.upcomingRenewalsCount)}
          </div>
        </div>
      </div>

      {/* Upcoming Renewals Strip (when present) */}
      {upcomingRenewals.length > 0 && (
        <div className="bg-amber-50/70 dark:bg-amber-950/20 border border-amber-200 dark:border-amber-900/60 rounded-2xl p-4 space-y-2.5">
          <div className="text-xs font-bold text-amber-900 dark:text-amber-300 flex items-center gap-2">
            <CalendarClock size={15} />
            <span>{t('labels.upcomingTitle')}</span>
          </div>
          <div className="flex flex-wrap gap-2">
            {upcomingRenewals.map((item) => (
              <div
                key={item.tenantId}
                className="px-3 py-1.5 rounded-xl bg-white dark:bg-zinc-900 border border-amber-200 dark:border-amber-800/60 text-xs flex items-center gap-2"
              >
                <span className="font-bold text-slate-900 dark:text-zinc-100">{item.tenantName}</span>
                <span className="text-slate-400">·</span>
                <span className="text-blue-600 dark:text-blue-400 font-semibold">{resolveTierLabel(item.planTier)}</span>
                <span className="text-slate-400">·</span>
                <span className="font-mono text-amber-700 dark:text-amber-300 tabular-nums" dir="ltr">
                  {formatDateYYYYMMDD(item.expiresAt)}
                </span>
              </div>
            ))}
          </div>
        </div>
      )}

      {/* Payments Table */}
      <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl overflow-hidden shadow-2xs">
        <div className="overflow-x-auto">
          <table className="w-full text-start border-collapse">
            <thead>
              <tr className="bg-slate-50 dark:bg-zinc-950 border-b border-slate-200 dark:border-zinc-800 text-[11px] font-bold text-slate-500 dark:text-zinc-400">
                <th className="py-3 px-4 text-start">{t('columns.tenant')}</th>
                <th className="py-3 px-4 text-start">{t('columns.plan')}</th>
                <th className="py-3 px-4 text-start">{t('columns.amount')}</th>
                <th className="py-3 px-4 text-start">{t('columns.method')}</th>
                <th className="py-3 px-4 text-start">{t('columns.date')}</th>
                <th className="py-3 px-4 text-start">{t('columns.receipt')}</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100 dark:divide-zinc-800/80 text-xs">
              {payments.length === 0 ? (
                <tr>
                  <td colSpan={6} className="py-12 text-center text-slate-500 dark:text-zinc-400 font-medium">
                    {t('labels.emptyPayments')}
                  </td>
                </tr>
              ) : (
                payments.map((payment) => (
                  <tr
                    key={payment.id}
                    className="hover:bg-slate-50/80 dark:hover:bg-zinc-800/40 transition-colors"
                  >
                    <td className="py-3.5 px-4 font-bold text-slate-900 dark:text-zinc-100">
                      {payment.tenantName}
                    </td>
                    <td className="py-3.5 px-4">
                      <span className="inline-flex items-center px-2.5 py-0.5 rounded-lg bg-blue-50 text-blue-700 border border-blue-200 dark:bg-blue-950/60 dark:text-blue-300 dark:border-blue-800 text-[11px] font-bold">
                        {resolveTierLabel(payment.planTier)}
                      </span>
                    </td>
                    <td className="py-3.5 px-4 font-extrabold text-slate-900 dark:text-zinc-100 tabular-nums" dir="ltr">
                      {formatLatinNumber(payment.amount)} {payment.currency}
                    </td>
                    <td className="py-3.5 px-4 font-semibold text-slate-700 dark:text-zinc-300">
                      {resolveMethodLabel(payment.paymentMethod)}
                    </td>
                    <td className="py-3.5 px-4 font-mono text-slate-600 dark:text-zinc-400 tabular-nums" dir="ltr">
                      {formatDateYYYYMMDD(payment.paidAt)}
                    </td>
                    <td className="py-3.5 px-4 font-mono text-slate-700 dark:text-zinc-300" dir="ltr">
                      <span className="inline-flex items-center gap-1.5">
                        <Receipt size={13} className="text-slate-400" />
                        <span>{payment.receiptNumber}</span>
                      </span>
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </div>

      {/* Record Payment Modal */}
      {modalOpen && (
        <div className="fixed inset-0 z-50 bg-slate-950/40 backdrop-blur-2xs flex items-center justify-center p-4">
          <div className="w-full max-w-lg bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl shadow-2xl overflow-hidden">
            <div className="px-5 py-4 border-b border-slate-200 dark:border-zinc-800 flex items-center justify-between">
              <h2 className="text-sm font-extrabold text-slate-900 dark:text-zinc-100">{t('modal.title')}</h2>
              <button
                type="button"
                onClick={() => setModalOpen(false)}
                className="p-1.5 rounded-lg text-slate-400 hover:text-slate-700 dark:hover:text-zinc-200 hover:bg-slate-100 dark:hover:bg-zinc-800"
              >
                <X size={16} />
              </button>
            </div>

            <form onSubmit={handleSubmitPayment} className="p-5 space-y-4">
              <div>
                <label className="block text-xs font-semibold text-slate-700 dark:text-zinc-300 mb-1">
                  {t('modal.selectTenant')}
                </label>
                <select
                  value={selectedTenantId}
                  onChange={(e) => setSelectedTenantId(e.target.value)}
                  className="w-full h-10 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-semibold text-slate-900 dark:text-zinc-100"
                >
                  {tenantsList.map((tenant) => (
                    <option key={tenant.id} value={tenant.id}>
                      {tenant.name} (@{tenant.slug})
                    </option>
                  ))}
                </select>
              </div>

              <div className="grid grid-cols-2 gap-3">
                <div>
                  <label className="block text-xs font-semibold text-slate-700 dark:text-zinc-300 mb-1">
                    {t('modal.planTier')}
                  </label>
                  <select
                    value={planTier}
                    onChange={(e) => setPlanTier(e.target.value as 'Starter' | 'Business' | 'Enterprise')}
                    className="w-full h-10 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-semibold text-slate-900 dark:text-zinc-100"
                  >
                    <option value="Starter">{tPlans('tierNames.Starter')}</option>
                    <option value="Business">{tPlans('tierNames.Business')}</option>
                    <option value="Enterprise">{tPlans('tierNames.Enterprise')}</option>
                  </select>
                </div>

                <div>
                  <label className="block text-xs font-semibold text-slate-700 dark:text-zinc-300 mb-1">
                    {t('modal.cycle')}
                  </label>
                  <select
                    value={billingCycle}
                    onChange={(e) => setBillingCycle(e.target.value as 'Monthly' | 'Annual' | 'Lifetime')}
                    className="w-full h-10 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-semibold text-slate-900 dark:text-zinc-100"
                  >
                    <option value="Monthly">{tCommon('labels.monthly')}</option>
                    <option value="Annual">{tCommon('labels.annual')}</option>
                    <option value="Lifetime">{tCommon('labels.lifetime')}</option>
                  </select>
                </div>
              </div>

              <div className="grid grid-cols-3 gap-3">
                <div className="col-span-2">
                  <label className="block text-xs font-semibold text-slate-700 dark:text-zinc-300 mb-1">
                    {t('modal.amount')}
                  </label>
                  <input
                    type="text"
                    inputMode="decimal"
                    dir="ltr"
                    data-testid="billing-payment-amount-input"
                    value={amountInput}
                    onChange={(e) => setAmountInput(toLatinDigits(e.target.value))}
                    className="w-full h-10 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-bold text-slate-900 dark:text-zinc-100 tabular-nums focus:outline-none focus:border-blue-500"
                  />
                </div>
                <div>
                  <label className="block text-xs font-semibold text-slate-700 dark:text-zinc-300 mb-1">
                    {t('modal.currency')}
                  </label>
                  <select
                    value={currency}
                    onChange={(e) => setCurrency(e.target.value as 'IQD' | 'USD')}
                    className="w-full h-10 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-bold text-slate-900 dark:text-zinc-100"
                  >
                    <option value="IQD">IQD</option>
                    <option value="USD">USD</option>
                  </select>
                </div>
              </div>

              <div className="grid grid-cols-2 gap-3">
                <div>
                  <label className="block text-xs font-semibold text-slate-700 dark:text-zinc-300 mb-1">
                    {t('modal.method')}
                  </label>
                  <select
                    value={paymentMethod}
                    onChange={(e) =>
                      setPaymentMethod(e.target.value as 'ZainCash' | 'QiCard' | 'Cash' | 'BankTransfer')
                    }
                    className="w-full h-10 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-semibold text-slate-900 dark:text-zinc-100"
                  >
                    <option value="ZainCash">{t('methods.ZainCash')}</option>
                    <option value="QiCard">{t('methods.QiCard')}</option>
                    <option value="Cash">{t('methods.Cash')}</option>
                    <option value="BankTransfer">{t('methods.BankTransfer')}</option>
                  </select>
                </div>
                <div>
                  <label className="block text-xs font-semibold text-slate-700 dark:text-zinc-300 mb-1">
                    {t('modal.receipt')}
                  </label>
                  <input
                    type="text"
                    dir="ltr"
                    value={receiptNumber}
                    onChange={(e) => setReceiptNumber(toLatinDigits(e.target.value))}
                    className="w-full h-10 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-mono text-slate-900 dark:text-zinc-100 focus:outline-none focus:border-blue-500"
                  />
                </div>
              </div>

              <div>
                <label className="block text-xs font-semibold text-slate-700 dark:text-zinc-300 mb-1">
                  {t('modal.notes')}
                </label>
                <input
                  type="text"
                  value={notes}
                  onChange={(e) => setNotes(e.target.value)}
                  className="w-full h-10 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs text-slate-900 dark:text-zinc-100 focus:outline-none focus:border-blue-500"
                />
              </div>

              <label className="flex items-center gap-2.5 text-xs font-semibold text-slate-700 dark:text-zinc-300 cursor-pointer">
                <input
                  type="checkbox"
                  checked={renewTenantSubscription}
                  onChange={(e) => setRenewTenantSubscription(e.target.checked)}
                  className="h-4 w-4 rounded border-slate-300 text-blue-600 accent-blue-600"
                />
                <span>{t('modal.renewFlag')}</span>
              </label>

              <div className="pt-2 flex items-center justify-end gap-2.5">
                <button
                  type="button"
                  onClick={() => setModalOpen(false)}
                  className="h-10 px-4 rounded-xl border border-slate-200 dark:border-zinc-700 text-xs font-semibold text-slate-700 dark:text-zinc-300 hover:bg-slate-50 dark:hover:bg-zinc-800"
                >
                  {tCommon('actions.cancel')}
                </button>
                <button
                  type="submit"
                  data-testid="billing-submit-payment-btn"
                  disabled={submitting}
                  className="h-10 px-5 rounded-xl bg-blue-600 hover:bg-blue-700 text-white text-xs font-bold inline-flex items-center gap-2 disabled:opacity-60"
                >
                  {submitting && <RefreshCw size={14} className="animate-spin" />}
                  <span>{t('actions.submitPayment')}</span>
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}

/* ══════════════════════════════════════════════════════════════════════════════
   PAGE 5 — System Health & Backups (`صحة الخوادم وقواعد البيانات`)
   ══════════════════════════════════════════════════════════════════════════════ */
export function ServerHealthView({ lang }: ViewProps) {
  const t = useCallback((key: string) => getTranslation(lang, `superAdmin.health.${key}`), [lang]);
  const tRefresh = useCallback(() => getTranslation(lang, 'superAdmin.tenants.actions.refresh'), [lang]);

  const [health, setHealth] = useState<PlatformSystemHealthData | null>(null);
  const [loading, setLoading] = useState<boolean>(() => Boolean(getStoredJwtToken()));
  const [errorCode, setErrorCode] = useState<string | null>(null);
  const [downloading, setDownloading] = useState(false);

  const loadHealth = useCallback(async () => {
    if (!getStoredJwtToken()) {
      setHealth({
        checkedAtUtc: new Date().toISOString(),
        api: { status: 'healthy', uptimeSeconds: 3600, memoryMb: 128.4, runtime: '8.0.0' },
        database: { status: 'healthy', latencyMs: 4, sizeBytes: 18 * 1024 * 1024, provider: 'PostgreSQL' },
        redis: { status: 'not_configured', configured: false, latencyMs: 0 },
        metrics: {
          activeTenantsCount: getStoredTenants().length,
          totalTenantsCount: getStoredTenants().length,
          totalUsersCount: 0
        }
      });
      setLoading(false);
      return;
    }

    setLoading(true);
    setErrorCode(null);
    try {
      const data = await fetchSystemHealthApi();
      setHealth(data);
    } catch (err) {
      setErrorCode(err instanceof Error ? err.message : 'ERR_LOAD_FAILED');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadHealth();
  }, [loadHealth]);

  const handleDownloadBackup = async () => {
    setDownloading(true);
    try {
      if (!getStoredJwtToken()) {
        const snapshot = new Blob([JSON.stringify({ exportedAt: new Date().toISOString(), tenants: getStoredTenants() }, null, 2)], {
          type: 'application/json'
        });
        const url = URL.createObjectURL(snapshot);
        const link = document.createElement('a');
        link.href = url;
        link.download = `zilox-platform-backup-${formatDateYYYYMMDD(new Date().toISOString()).replace(/\//g, '')}.json`;
        document.body.appendChild(link);
        link.click();
        link.remove();
        URL.revokeObjectURL(url);
        toast.success(t('toasts.backupDownloaded'));
        return;
      }

      const blob = await exportPlatformBackupApi();
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = `zilox-platform-backup-${formatDateYYYYMMDD(new Date().toISOString()).replace(/\//g, '')}.json`;
      document.body.appendChild(link);
      link.click();
      link.remove();
      URL.revokeObjectURL(url);
      toast.success(t('toasts.backupDownloaded'));
    } catch (err) {
      toast.error(resolveAuthErrorMessage(err, lang, 'ERR_LOAD_FAILED') || t('toasts.backupFailed'));
    } finally {
      setDownloading(false);
    }
  };

  const statusBadge = (status?: string) => {
    if (status === 'healthy') {
      return (
        <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-lg bg-emerald-50 text-emerald-700 border border-emerald-200 dark:bg-emerald-950/60 dark:text-emerald-300 dark:border-emerald-800 text-[11px] font-bold">
          <CheckCircle2 size={12} />
          <span>{t('labels.healthy')}</span>
        </span>
      );
    }
    if (status === 'not_configured') {
      return (
        <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-lg bg-slate-100 text-slate-600 border border-slate-200 dark:bg-zinc-800 dark:text-zinc-300 dark:border-zinc-700 text-[11px] font-semibold">
          <Activity size={12} />
          <span>{t('labels.notConfigured')}</span>
        </span>
      );
    }
    return (
      <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-lg bg-red-50 text-red-700 border border-red-200 dark:bg-red-950/60 dark:text-red-300 dark:border-red-800 text-[11px] font-bold">
        <AlertTriangle size={12} />
        <span>{t('labels.unhealthy')}</span>
      </span>
    );
  };

  const uptimeMinutes = useMemo(
    () => (health ? Math.max(1, Math.round(health.api.uptimeSeconds / 60)) : 0),
    [health]
  );

  const dbSizeMb = useMemo(
    () => (health ? (health.database.sizeBytes / (1024 * 1024)).toFixed(1) : '0.0'),
    [health]
  );

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="text-xl font-extrabold text-slate-900 dark:text-zinc-100">{t('title')}</h1>
          <p className="text-xs text-slate-500 dark:text-zinc-400 mt-1">{t('subtitle')}</p>
        </div>

        <button
          type="button"
          onClick={() => void loadHealth()}
          disabled={loading}
          className="h-10 px-4 rounded-xl border border-slate-200 dark:border-zinc-700 bg-white dark:bg-zinc-900 text-xs font-semibold text-slate-700 dark:text-zinc-200 hover:bg-slate-50 dark:hover:bg-zinc-800 inline-flex items-center gap-2 transition disabled:opacity-60"
        >
          <RefreshCw size={15} className={loading ? 'animate-spin' : ''} />
          <span>{tRefresh()}</span>
        </button>
      </div>

      {errorCode && (
        <div className="bg-red-50 dark:bg-red-950/40 border border-red-200 dark:border-red-900 rounded-2xl p-4 flex items-center justify-between gap-3">
          <div className="flex items-center gap-2.5 text-xs font-semibold text-red-700 dark:text-red-300">
            <AlertTriangle size={16} />
            <span>{resolveAuthErrorMessage(errorCode, lang, 'ERR_LOAD_FAILED')}</span>
          </div>
          <button
            type="button"
            onClick={() => void loadHealth()}
            className="h-8 px-3 rounded-lg bg-red-600 text-white text-xs font-bold hover:bg-red-700 transition"
          >
            {tRefresh()}
          </button>
        </div>
      )}

      {/* Diagnostic Cards Grid */}
      <div className="grid grid-cols-1 md:grid-cols-2 xl:grid-cols-4 gap-4">
        {/* Card 1: .NET Core API */}
        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-5 shadow-2xs space-y-4">
          <div className="flex items-center justify-between gap-2">
            <span className="w-9 h-9 rounded-xl bg-blue-50 text-blue-600 dark:bg-blue-950/60 dark:text-blue-400 flex items-center justify-center">
              <Server size={18} />
            </span>
            {statusBadge(health?.api.status)}
          </div>
          <div>
            <h2 className="text-sm font-extrabold text-slate-900 dark:text-zinc-100">{t('cards.apiTitle')}</h2>
            <div className="mt-3 space-y-1.5 text-xs text-slate-600 dark:text-zinc-400">
              <div className="flex items-center justify-between">
                <span>{t('labels.uptime')}</span>
                <span className="font-bold text-slate-900 dark:text-zinc-100 tabular-nums">
                  {formatLatinNumber(uptimeMinutes)} {t('labels.minutes')}
                </span>
              </div>
              <div className="flex items-center justify-between">
                <span>{t('labels.memory')}</span>
                <span className="font-bold text-slate-900 dark:text-zinc-100 tabular-nums">
                  {formatLatinNumber(health?.api.memoryMb ?? 0)} {t('labels.mb')}
                </span>
              </div>
            </div>
          </div>
        </div>

        {/* Card 2: PostgreSQL */}
        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-5 shadow-2xs space-y-4">
          <div className="flex items-center justify-between gap-2">
            <span className="w-9 h-9 rounded-xl bg-emerald-50 text-emerald-600 dark:bg-emerald-950/60 dark:text-emerald-400 flex items-center justify-center">
              <Database size={18} />
            </span>
            {statusBadge(health?.database.status)}
          </div>
          <div>
            <h2 className="text-sm font-extrabold text-slate-900 dark:text-zinc-100">{t('cards.dbTitle')}</h2>
            <div className="mt-3 space-y-1.5 text-xs text-slate-600 dark:text-zinc-400">
              <div className="flex items-center justify-between">
                <span>{t('labels.latency')}</span>
                <span className="font-bold text-slate-900 dark:text-zinc-100 tabular-nums">
                  {formatLatinNumber(health?.database.latencyMs ?? 0)} {t('labels.ms')}
                </span>
              </div>
              <div className="flex items-center justify-between">
                <span>{t('labels.dbSize')}</span>
                <span className="font-bold text-slate-900 dark:text-zinc-100 tabular-nums">
                  {toLatinDigits(dbSizeMb)} {t('labels.mb')}
                </span>
              </div>
            </div>
          </div>
        </div>

        {/* Card 3: Redis */}
        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-5 shadow-2xs space-y-4">
          <div className="flex items-center justify-between gap-2">
            <span className="w-9 h-9 rounded-xl bg-violet-50 text-violet-600 dark:bg-violet-950/60 dark:text-violet-400 flex items-center justify-center">
              <Cpu size={18} />
            </span>
            {statusBadge(health?.redis.status)}
          </div>
          <div>
            <h2 className="text-sm font-extrabold text-slate-900 dark:text-zinc-100">{t('cards.redisTitle')}</h2>
            <div className="mt-3 space-y-1.5 text-xs text-slate-600 dark:text-zinc-400">
              <div className="flex items-center justify-between">
                <span>{t('labels.latency')}</span>
                <span className="font-bold text-slate-900 dark:text-zinc-100 tabular-nums">
                  {formatLatinNumber(health?.redis.latencyMs ?? 0)} {t('labels.ms')}
                </span>
              </div>
            </div>
          </div>
        </div>

        {/* Card 4: Platform Footprint */}
        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-5 shadow-2xs space-y-4">
          <div className="flex items-center justify-between gap-2">
            <span className="w-9 h-9 rounded-xl bg-amber-50 text-amber-600 dark:bg-amber-950/60 dark:text-amber-400 flex items-center justify-center">
              <HardDrive size={18} />
            </span>
            <span className="font-mono text-[11px] font-semibold text-slate-500 dark:text-zinc-400" dir="ltr">
              {formatDateYYYYMMDD(health?.checkedAtUtc)}
            </span>
          </div>
          <div>
            <h2 className="text-sm font-extrabold text-slate-900 dark:text-zinc-100">{t('cards.storageTitle')}</h2>
            <div className="mt-3 space-y-1.5 text-xs text-slate-600 dark:text-zinc-400">
              <div className="flex items-center justify-between">
                <span>{t('labels.activeTenants')}</span>
                <span className="font-bold text-slate-900 dark:text-zinc-100 tabular-nums" dir="ltr">
                  {formatLatinNumber(health?.metrics.activeTenantsCount ?? 0)} / {formatLatinNumber(health?.metrics.totalTenantsCount ?? 0)}
                </span>
              </div>
              <div className="flex items-center justify-between">
                <span>{t('labels.totalUsers')}</span>
                <span className="font-bold text-slate-900 dark:text-zinc-100 tabular-nums">
                  {formatLatinNumber(health?.metrics.totalUsersCount ?? 0)}
                </span>
              </div>
            </div>
          </div>
        </div>
      </div>

      {/* Full System Backup Action */}
      <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-5 shadow-2xs flex flex-wrap items-center justify-between gap-4">
        <div className="flex items-center gap-3">
          <div className="w-10 h-10 rounded-xl bg-blue-50 text-blue-600 dark:bg-blue-950/60 dark:text-blue-400 flex items-center justify-center shrink-0">
            <HardDrive size={18} />
          </div>
          <div>
            <h3 className="text-sm font-extrabold text-slate-900 dark:text-zinc-100">{t('actions.downloadFullBackup')}</h3>
            <p className="text-xs text-slate-500 dark:text-zinc-400 mt-0.5">{t('subtitle')}</p>
          </div>
        </div>

        <button
          type="button"
          data-testid="health-download-backup-btn"
          disabled={downloading}
          onClick={() => void handleDownloadBackup()}
          className="h-10 px-5 rounded-xl bg-blue-600 hover:bg-blue-700 text-white text-xs font-bold inline-flex items-center gap-2 shadow-2xs transition disabled:opacity-60"
        >
          {downloading ? <RefreshCw size={15} className="animate-spin" /> : <Download size={15} />}
          <span>{t('actions.downloadFullBackup')}</span>
        </button>
      </div>
    </div>
  );
}
