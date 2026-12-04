import React, { useState, useMemo, useEffect, useCallback } from 'react';
import {
  Building2,
  Plus,
  Search,
  Power,
  Sliders,
  LogIn,
  AlertTriangle,
  CheckCircle2,
  Clock,
  Users,
  X,
  CreditCard,
  MoreHorizontal,
  ArrowLeft,
  Trash2,
  RefreshCw,
  KeyRound,
  Eye,
  EyeOff
} from '@/components/shared/icons';
import { toast } from 'sonner';
import {
  Tenant,
  fetchSuperAdminTenantsApi,
  renewOrChangeTenantPlanApi,
  updateTenantQuotasApi,
  toggleTenantStatusApi,
  resetTenantOwnerPasswordApi,
  deleteTenantApi,
  getStoredTenants,
  getPlatformMetrics,
  toggleTenantStatus as toggleLocalTenantStatus,
  updateTenantQuotas as updateLocalTenantQuotas,
  updateTenantPlan as updateLocalTenantPlan,
  deleteTenant as deleteLocalTenant
} from '../../../services/tenantService';
import { getStoredJwtToken } from '../../../lib/api-client';
import { getTranslation } from '../../../lib/i18n';
import { formatLatinNumber, toLatinDigits } from '../../../lib/formatters';
import { PRACTICAL_MIN_PASSWORD_LENGTH, resolveAuthErrorMessage } from '../../../lib/authValidation';
import { toCanonicalPlanTier, normalizeSubscriptionPlan } from '../../../types/subscription';
import CreateTenantModal from '../../modals/CreateTenantModal';
import {
  DropdownMenu,
  DropdownMenuTrigger,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuSeparator
} from '../../ui/dropdown-menu';

interface TenantsManagementViewProps {
  lang: 'ar' | 'en';
  onImpersonate: (tenant: Tenant, supportCode?: string) => Promise<boolean> | boolean | void;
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

export default function TenantsManagementView({ lang, onImpersonate }: TenantsManagementViewProps) {
  const isAr = lang === 'ar';
  const t = (key: string) => getTranslation(lang, `superAdmin.tenants.${key}`);

  const [tenants, setTenants] = useState<Tenant[]>(() => (getStoredJwtToken() ? [] : getStoredTenants()));
  const [serverMetrics, setServerMetrics] = useState<{
    totalTenants: number;
    activeTenants: number;
    suspendedCount: number;
    expiringSoonCount: number;
    totalEmployees: number;
    totalBranches: number;
  } | null>(null);
  const [isLoading, setIsLoading] = useState<boolean>(() => Boolean(getStoredJwtToken()));
  const [loadError, setLoadError] = useState<string>('');

  const [searchTerm, setSearchTerm] = useState('');
  const [statusFilter, setStatusFilter] = useState<'all' | 'active' | 'trial' | 'expired' | 'suspended'>('all');
  const [planFilter, setPlanFilter] = useState<string>('all');

  // Modals State
  const [showAddModal, setShowAddModal] = useState(false);

  const [renewModalTenant, setRenewModalTenant] = useState<Tenant | null>(null);
  const [renewPlan, setRenewPlan] = useState<'Starter' | 'Business' | 'Enterprise'>('Business');
  const [renewCycle, setRenewCycle] = useState<'Monthly' | 'Annual' | 'Lifetime'>('Annual');
  const [renewStatus, setRenewStatus] = useState<'active' | 'trial' | 'suspended'>('active');
  const [renewExpiresAt, setRenewExpiresAt] = useState('');
  const [isSavingModal, setIsSavingModal] = useState(false);

  const [quotaModalTenant, setQuotaModalTenant] = useState<Tenant | null>(null);
  const [quotaBranches, setQuotaBranches] = useState(1);
  const [quotaUsers, setQuotaUsers] = useState(5);

  const [resetPwTenant, setResetPwTenant] = useState<Tenant | null>(null);
  const [newOwnerPassword, setNewOwnerPassword] = useState('');
  const [showOwnerPassword, setShowOwnerPassword] = useState(false);

  const [deleteTenantTarget, setDeleteTenantTarget] = useState<Tenant | null>(null);
  const [deleteConfirmSlug, setDeleteConfirmSlug] = useState('');
  const [supportCodeTenant, setSupportCodeTenant] = useState<Tenant | null>(null);
  const [supportCodeInput, setSupportCodeInput] = useState('');
  const [issuedOwnerReset, setIssuedOwnerReset] = useState<{ resetCode: string; username?: string; expiresAt?: string } | null>(null);

  const refreshTenants = useCallback(async () => {
    const token = getStoredJwtToken();
    if (!token) {
      const localList = getStoredTenants();
      setTenants(localList);
      const localMetrics = getPlatformMetrics();
      setServerMetrics({
        totalTenants: localMetrics.totalTenants,
        activeTenants: localMetrics.activeTenants,
        suspendedCount: localMetrics.suspendedTenants,
        expiringSoonCount: localMetrics.expiringSoonTenants,
        totalEmployees: localMetrics.totalUsers,
        totalBranches: localMetrics.totalBranches
      });
      setLoadError('');
      setIsLoading(false);
      return;
    }

    setIsLoading(true);
    setLoadError('');
    try {
      const res = await fetchSuperAdminTenantsApi();
      setTenants(res.tenants);
      setServerMetrics({
        totalTenants: res.metrics.totalTenants,
        activeTenants: res.metrics.activeTenants,
        suspendedCount: res.metrics.suspendedCount,
        expiringSoonCount: res.metrics.expiringSoonCount,
        totalEmployees: res.metrics.totalEmployees,
        totalBranches: res.metrics.totalBranches
      });
    } catch (err) {
      setLoadError(resolveAuthErrorMessage(err, lang, 'ERR_LOAD_FAILED'));
    } finally {
      setIsLoading(false);
    }
  }, [lang]);

  useEffect(() => {
    void refreshTenants();
  }, [refreshTenants]);

  const metrics = useMemo(() => {
    if (serverMetrics) return serverMetrics;
    return {
      totalTenants: tenants.length,
      activeTenants: tenants.filter((x) => x.isActive).length,
      suspendedCount: tenants.filter((x) => !x.isActive).length,
      expiringSoonCount: 0,
      totalEmployees: tenants.filter((x) => x.isActive).reduce((acc, x) => acc + (x.activeUsersCount || 0), 0),
      totalBranches: tenants.filter((x) => x.isActive).reduce((acc, x) => acc + (x.activeBranchesCount || 0), 0)
    };
  }, [serverMetrics, tenants]);

  const filteredTenants = useMemo(() => {
    const q = searchTerm.trim().toLowerCase();
    return tenants.filter((item) => {
      const matchSearch =
        !q ||
        item.name.toLowerCase().includes(q) ||
        item.slug.toLowerCase().includes(q) ||
        item.adminFullName.toLowerCase().includes(q) ||
        item.adminUsername.toLowerCase().includes(q);

      const effectiveStatus = item.status || (item.isActive ? 'active' : 'suspended');
      const matchStatus =
        statusFilter === 'all' ||
        effectiveStatus === statusFilter;

      const canonicalPlan = toCanonicalPlanTier(normalizeSubscriptionPlan(item.plan));
      const matchPlan = planFilter === 'all' || canonicalPlan === planFilter;

      return matchSearch && matchStatus && matchPlan;
    });
  }, [tenants, searchTerm, statusFilter, planFilter]);

  const openRenewModal = (tenant: Tenant) => {
    setRenewModalTenant(tenant);
    setRenewPlan(toCanonicalPlanTier(normalizeSubscriptionPlan(tenant.plan)));
    setRenewCycle(tenant.billingCycle || 'Annual');
    setRenewStatus(tenant.status === 'trial' ? 'trial' : tenant.isActive ? 'active' : 'suspended');
    setRenewExpiresAt(tenant.expiresAt ? tenant.expiresAt.slice(0, 10) : '');
  };

  const handleSaveRenewOrChangePlan = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!renewModalTenant) return;
    setIsSavingModal(true);
    try {
      const token = getStoredJwtToken();
      if (!token) {
        updateLocalTenantPlan(
          renewModalTenant.id,
          renewPlan === 'Business' ? 'Pro' : renewPlan,
          renewCycle,
          renewExpiresAt ? new Date(renewExpiresAt).toISOString() : null
        );
        toast.success(t('toasts.planUpdated'));
        setRenewModalTenant(null);
        await refreshTenants();
        return;
      }

      const res = await renewOrChangeTenantPlanApi(renewModalTenant.id, {
        plan: renewPlan,
        billingCycle: renewCycle,
        status: renewStatus,
        expiresAt: renewCycle === 'Lifetime' ? null : (renewExpiresAt ? new Date(renewExpiresAt).toISOString() : null)
      });

      if (!res.ok) {
        toast.error(resolveAuthErrorMessage(res.errorCode, lang));
        return;
      }
      toast.success(t('toasts.planUpdated'));
      setRenewModalTenant(null);
      await refreshTenants();
    } finally {
      setIsSavingModal(false);
    }
  };

  const handleSaveQuotas = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!quotaModalTenant) return;
    setIsSavingModal(true);
    try {
      const token = getStoredJwtToken();
      if (!token) {
        updateLocalTenantQuotas(quotaModalTenant.id, quotaBranches, quotaUsers);
        toast.success(t('toasts.quotasUpdated'));
        setQuotaModalTenant(null);
        await refreshTenants();
        return;
      }

      const res = await updateTenantQuotasApi(quotaModalTenant.id, quotaBranches, quotaUsers);
      if (!res.ok) {
        toast.error(resolveAuthErrorMessage(res.errorCode, lang));
        return;
      }
      toast.success(t('toasts.quotasUpdated'));
      setQuotaModalTenant(null);
      await refreshTenants();
    } finally {
      setIsSavingModal(false);
    }
  };

  const handleToggleStatus = async (tenant: Tenant) => {
    const token = getStoredJwtToken();
    if (!token) {
      toggleLocalTenantStatus(tenant.id);
      toast.success(t('toasts.statusUpdated'));
      await refreshTenants();
      return;
    }

    const res = await toggleTenantStatusApi(tenant.id);
    if (!res.ok) {
      toast.error(resolveAuthErrorMessage(res.errorCode, lang));
      return;
    }
    toast.success(t('toasts.statusUpdated'));
    await refreshTenants();
  };

  const handleResetOwnerPassword = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!resetPwTenant) return;

    setIsSavingModal(true);
    try {
      const res = await resetTenantOwnerPasswordApi(resetPwTenant.id);
      if (!res.ok || !res.resetCode) {
        toast.error(resolveAuthErrorMessage(res, lang));
        return;
      }
      setIssuedOwnerReset({
        resetCode: res.resetCode,
        username: res.username,
        expiresAt: res.expiresAt,
      });
      toast.success(getTranslation(lang, 'privacy.resetCodeIssued'));
    } finally {
      setIsSavingModal(false);
    }
  };

  const handleSubmitSupportSession = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!supportCodeTenant) return;
    const cleanCode = toLatinDigits(supportCodeInput).replace(/\D/g, '');
    if (cleanCode.length !== 6) {
      toast.error(getTranslation(lang, 'errors.ERR.PRIVACY.ERR_SUPPORT_CODE_REQUIRED'));
      return;
    }
    setIsSavingModal(true);
    try {
      const ok = await onImpersonate(supportCodeTenant, cleanCode);
      if (ok !== false) {
        setSupportCodeTenant(null);
        setSupportCodeInput('');
      }
    } finally {
      setIsSavingModal(false);
    }
  };

  const handleDeleteTenant = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!deleteTenantTarget) return;
    const cleanConfirm = deleteConfirmSlug.trim().replace(/^@/, '').toLowerCase();
    if (cleanConfirm !== deleteTenantTarget.slug.trim().toLowerCase()) {
      toast.error(resolveAuthErrorMessage('ERR_CONFIRMATION_SLUG_MISMATCH', lang));
      return;
    }

    setIsSavingModal(true);
    try {
      const token = getStoredJwtToken();
      if (!token) {
        deleteLocalTenant(deleteTenantTarget.id);
        toast.success(t('toasts.tenantDeleted'));
        setDeleteTenantTarget(null);
        setDeleteConfirmSlug('');
        await refreshTenants();
        return;
      }

      const res = await deleteTenantApi(deleteTenantTarget.id, cleanConfirm);
      if (!res.ok) {
        toast.error(resolveAuthErrorMessage(res.errorCode, lang));
        return;
      }
      toast.success(t('toasts.tenantDeleted'));
      setDeleteTenantTarget(null);
      setDeleteConfirmSlug('');
      await refreshTenants();
    } finally {
      setIsSavingModal(false);
    }
  };

  const renderPlanTierBadge = (tenant: Tenant) => {
    const canonical = toCanonicalPlanTier(normalizeSubscriptionPlan(tenant.plan));
    const tierLabel = getTranslation(lang, `superAdmin.plans.tierNames.${canonical}`);
    const cycleLabel =
      tenant.billingCycle === 'Annual'
        ? t('labels.annual')
        : tenant.billingCycle === 'Lifetime'
          ? t('labels.lifetime')
          : t('labels.monthly');

    const pillColor =
      canonical === 'Enterprise'
        ? 'bg-violet-50 text-violet-700 border-violet-200 dark:bg-violet-950/50 dark:text-violet-300 dark:border-violet-800'
        : canonical === 'Business'
          ? 'bg-blue-50 text-blue-700 border-blue-200 dark:bg-blue-950/50 dark:text-blue-300 dark:border-blue-800'
          : 'bg-slate-100 text-slate-700 border-slate-200 dark:bg-zinc-800 dark:text-zinc-300 dark:border-zinc-700';

    return (
      <span className={`inline-flex items-center gap-1.5 px-2.5 py-0.5 rounded-full text-xs font-bold border ${pillColor}`}>
        <span>{tierLabel}</span>
        <span className="opacity-60">•</span>
        <span className="font-semibold">{cycleLabel}</span>
      </span>
    );
  };

  const renderStatusPill = (tenant: Tenant) => {
    const st = tenant.status || (tenant.isActive ? 'active' : 'suspended');
    if (st === 'suspended' || !tenant.isActive) {
      return (
        <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-xs font-bold bg-rose-50 text-rose-700 border border-rose-200 dark:bg-rose-950/50 dark:text-rose-300 dark:border-rose-800">
          <span className="w-1.5 h-1.5 rounded-full bg-rose-500" />
          <span>{t('status.suspended')}</span>
        </span>
      );
    }
    if (st === 'expired') {
      return (
        <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-xs font-bold bg-amber-50 text-amber-700 border border-amber-200 dark:bg-amber-950/50 dark:text-amber-300 dark:border-amber-800">
          <span className="w-1.5 h-1.5 rounded-full bg-amber-500" />
          <span>{t('status.expired')}</span>
        </span>
      );
    }
    if (st === 'trial') {
      return (
        <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-xs font-bold bg-blue-50 text-blue-700 border border-blue-200 dark:bg-blue-950/50 dark:text-blue-300 dark:border-blue-800">
          <span className="w-1.5 h-1.5 rounded-full bg-blue-500" />
          <span>{t('status.trial')}</span>
        </span>
      );
    }
    return (
      <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-xs font-bold bg-emerald-50 text-emerald-700 border border-emerald-200 dark:bg-emerald-950/50 dark:text-emerald-300 dark:border-emerald-800">
        <span className="w-1.5 h-1.5 rounded-full bg-emerald-500" />
        <span>{t('status.active')}</span>
      </span>
    );
  };

  return (
    <div className="space-y-6">
      {/* Page Header */}
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h2 className="text-lg font-extrabold text-slate-900 dark:text-zinc-100 m-0">
            {t('title')}
          </h2>
          <p className="text-xs text-slate-500 dark:text-zinc-400 mt-1 m-0">
            {t('subtitle')}
          </p>
        </div>

        <div className="flex items-center gap-2.5">
          <button
            type="button"
            onClick={() => void refreshTenants()}
            disabled={isLoading}
            className="inline-flex items-center gap-2 px-3.5 py-2 rounded-xl border border-slate-200 dark:border-zinc-700 bg-white dark:bg-zinc-900 text-slate-700 dark:text-zinc-200 hover:bg-slate-50 dark:hover:bg-zinc-800 text-xs font-bold transition-colors cursor-pointer disabled:opacity-60"
          >
            <RefreshCw size={14} className={isLoading ? 'animate-spin' : ''} />
            <span>{t('actions.refresh')}</span>
          </button>

          <button
            type="button"
            onClick={() => setShowAddModal(true)}
            className="inline-flex items-center gap-2 px-4 py-2 rounded-xl bg-blue-600 hover:bg-blue-700 text-white text-xs font-bold shadow-xs transition-colors cursor-pointer"
          >
            <Plus size={15} />
            <span>{t('actions.addTenant')}</span>
          </button>
        </div>
      </div>

      {/* 4 Crisp KPI Cards */}
      <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-4 gap-4">
        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-4 shadow-2xs">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-slate-500 dark:text-zinc-400">
              {t('kpis.totalTenants')}
            </span>
            <span className="w-8 h-8 rounded-xl bg-blue-50 text-blue-600 dark:bg-blue-950/60 dark:text-blue-400 flex items-center justify-center">
              <Building2 size={16} />
            </span>
          </div>
          <div className="text-2xl font-extrabold text-slate-900 dark:text-zinc-100 mt-2 tabular-nums">
            {formatLatinNumber(metrics.totalTenants)}
          </div>
          <div className="text-[11px] text-slate-500 dark:text-zinc-400 mt-1 tabular-nums">
            {t('kpis.totalBranchesHint').replace('{count}', formatLatinNumber(metrics.totalBranches))}
          </div>
        </div>

        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-4 shadow-2xs">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-slate-500 dark:text-zinc-400">
              {t('kpis.activeAndTrial')}
            </span>
            <span className="w-8 h-8 rounded-xl bg-emerald-50 text-emerald-600 dark:bg-emerald-950/60 dark:text-emerald-400 flex items-center justify-center">
              <CheckCircle2 size={16} />
            </span>
          </div>
          <div className="text-2xl font-extrabold text-emerald-600 dark:text-emerald-400 mt-2 tabular-nums">
            {formatLatinNumber(metrics.activeTenants)}
          </div>
          <div className="text-[11px] text-rose-600 dark:text-rose-400 mt-1 font-semibold tabular-nums">
            {t('kpis.suspendedCount').replace('{count}', formatLatinNumber(metrics.suspendedCount))}
          </div>
        </div>

        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-4 shadow-2xs">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-slate-500 dark:text-zinc-400">
              {t('kpis.expiringSoon')}
            </span>
            <span className="w-8 h-8 rounded-xl bg-amber-50 text-amber-600 dark:bg-amber-950/60 dark:text-amber-400 flex items-center justify-center">
              <Clock size={16} />
            </span>
          </div>
          <div className="text-2xl font-extrabold text-amber-600 dark:text-amber-400 mt-2 tabular-nums">
            {formatLatinNumber(metrics.expiringSoonCount)}
          </div>
          <div className="text-[11px] text-slate-500 dark:text-zinc-400 mt-1">
            {t('kpis.expiringHint')}
          </div>
        </div>

        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-4 shadow-2xs">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-slate-500 dark:text-zinc-400">
              {t('kpis.totalEmployees')}
            </span>
            <span className="w-8 h-8 rounded-xl bg-violet-50 text-violet-600 dark:bg-violet-950/60 dark:text-violet-400 flex items-center justify-center">
              <Users size={16} />
            </span>
          </div>
          <div className="text-2xl font-extrabold text-slate-900 dark:text-zinc-100 mt-2 tabular-nums">
            {formatLatinNumber(metrics.totalEmployees)}
          </div>
          <div className="text-[11px] text-slate-500 dark:text-zinc-400 mt-1">
            {t('kpis.employeesHint')}
          </div>
        </div>
      </div>

      {/* Filters Toolbar */}
      <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-3.5 flex flex-wrap items-center gap-3 shadow-2xs">
        <div className="relative flex-1 min-w-[240px]">
          <Search size={15} className="absolute top-1/2 -translate-y-1/2 start-3 text-slate-400" />
          <input
            type="text"
            value={searchTerm}
            onChange={(e) => setSearchTerm(e.target.value)}
            placeholder={t('filters.searchPlaceholder')}
            className="w-full h-10 ps-9 pe-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs text-slate-900 dark:text-zinc-100 placeholder:text-slate-400 focus:outline-none focus:border-blue-500"
          />
        </div>

        <select
          value={statusFilter}
          onChange={(e) => setStatusFilter(e.target.value as any)}
          className="h-10 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-semibold text-slate-700 dark:text-zinc-200 focus:outline-none focus:border-blue-500 cursor-pointer"
        >
          <option value="all">{t('filters.allStatuses')}</option>
          <option value="active">{t('status.active')}</option>
          <option value="trial">{t('status.trial')}</option>
          <option value="expired">{t('status.expired')}</option>
          <option value="suspended">{t('status.suspended')}</option>
        </select>

        <select
          value={planFilter}
          onChange={(e) => setPlanFilter(e.target.value)}
          className="h-10 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-semibold text-slate-700 dark:text-zinc-200 focus:outline-none focus:border-blue-500 cursor-pointer"
        >
          <option value="all">{t('filters.allPlans')}</option>
          <option value="Starter">{getTranslation(lang, 'superAdmin.plans.tierNames.Starter')}</option>
          <option value="Business">{getTranslation(lang, 'superAdmin.plans.tierNames.Business')}</option>
          <option value="Enterprise">{getTranslation(lang, 'superAdmin.plans.tierNames.Enterprise')}</option>
        </select>
      </div>

      {/* Explicit Server Load Error */}
      {loadError && (
        <div
          role="alert"
          className="flex items-center justify-between gap-3 p-4 rounded-2xl border border-rose-200 bg-rose-50 text-rose-700 dark:border-rose-800 dark:bg-rose-950/50 dark:text-rose-300 text-xs font-bold"
        >
          <div className="flex items-center gap-2">
            <AlertTriangle size={16} />
            <span>{loadError}</span>
          </div>
          <button
            type="button"
            onClick={() => void refreshTenants()}
            className="px-3 py-1 rounded-lg border border-rose-300 dark:border-rose-700 hover:bg-rose-100 dark:hover:bg-rose-900/40 cursor-pointer"
          >
            {t('actions.refresh')}
          </button>
        </div>
      )}

      {/* Tenants Table */}
      <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl overflow-hidden shadow-2xs">
        <div className="overflow-x-auto">
          <table className="w-full border-collapse text-start">
            <thead>
              <tr className="bg-slate-50/90 dark:bg-zinc-800/50 border-b border-slate-200 dark:border-zinc-800 text-[11px] font-bold text-slate-500 dark:text-zinc-400">
                <th className="py-3 px-4 text-start">{t('columns.tenant')}</th>
                <th className="py-3 px-4 text-start">{t('columns.region')}</th>
                <th className="py-3 px-4 text-start">{t('columns.planExpiry')}</th>
                <th className="py-3 px-4 text-start">{t('columns.quotas')}</th>
                <th className="py-3 px-4 text-start">{t('columns.status')}</th>
                <th className="py-3 px-4 text-center">{t('columns.actions')}</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100 dark:divide-zinc-800 text-xs">
              {filteredTenants.length === 0 ? (
                <tr>
                  <td colSpan={6} className="py-12 text-center text-slate-400 dark:text-zinc-500 font-semibold">
                    {t('labels.emptyState')}
                  </td>
                </tr>
              ) : (
                filteredTenants.map((tenant) => {
                  const maxBrDisplay = tenant.maxBranches >= 9999 ? t('labels.unlimited') : formatLatinNumber(tenant.maxBranches);
                  const maxUsDisplay = tenant.maxUsers >= 9999 ? t('labels.unlimited') : formatLatinNumber(tenant.maxUsers);

                  return (
                    <tr key={tenant.id} className="hover:bg-slate-50/80 dark:hover:bg-zinc-800/30 transition-colors">
                      <td className="py-3.5 px-4">
                        <div className="flex items-center gap-3">
                          <div className="w-9 h-9 rounded-xl bg-blue-50 text-blue-600 border border-blue-100 dark:bg-blue-950/60 dark:text-blue-400 dark:border-blue-900 flex items-center justify-center shrink-0">
                            <Building2 size={17} />
                          </div>
                          <div className="min-w-0">
                            <div className="font-bold text-slate-900 dark:text-zinc-100 truncate">
                              {tenant.name}
                            </div>
                            <div className="flex items-center gap-2 mt-0.5 flex-wrap">
                              <span
                                dir="ltr"
                                className="px-1.5 py-0.5 rounded bg-slate-100 dark:bg-zinc-800 text-slate-700 dark:text-zinc-300 font-semibold text-[11px]"
                              >
                                @{tenant.slug}
                              </span>
                              <span className="text-[11px] text-slate-500 dark:text-zinc-400" dir="ltr">
                                {tenant.adminUsername}
                              </span>
                            </div>
                          </div>
                        </div>
                      </td>

                      <td className="py-3.5 px-4">
                        <div className="font-bold text-slate-800 dark:text-zinc-200 tabular-nums" dir="ltr">
                          {tenant.countryCode} • {tenant.currency}
                        </div>
                        {tenant.contactInfo && (
                          <div className="text-[11px] text-slate-400 mt-0.5 tabular-nums" dir="ltr">
                            {tenant.contactInfo}
                          </div>
                        )}
                      </td>

                      <td className="py-3.5 px-4">
                        <div>{renderPlanTierBadge(tenant)}</div>
                        <div className="text-[11px] text-slate-500 dark:text-zinc-400 mt-1 flex items-center gap-1">
                          <span>{t('labels.expiresOn')}:</span>
                          <span dir="ltr" className="tabular-nums font-semibold text-slate-700 dark:text-zinc-300">
                            {tenant.billingCycle === 'Lifetime' ? t('labels.lifetime') : formatDateYYYYMMDD(tenant.expiresAt)}
                          </span>
                        </div>
                      </td>

                      <td className="py-3.5 px-4 tabular-nums">
                        <div className="font-semibold text-slate-800 dark:text-zinc-200">
                          {formatLatinNumber(tenant.activeBranchesCount)} / {maxBrDisplay} {t('labels.branchesUnit')}
                        </div>
                        <div className="text-[11px] text-slate-500 dark:text-zinc-400 mt-0.5">
                          {formatLatinNumber(tenant.activeUsersCount)} / {maxUsDisplay} {t('labels.usersUnit')}
                        </div>
                      </td>

                      <td className="py-3.5 px-4">
                        {renderStatusPill(tenant)}
                      </td>

                      <td className="py-3.5 px-4">
                        <div className="flex items-center justify-center gap-2">
                          <button
                            type="button"
                            disabled={!tenant.isActive}
                            onClick={() => {
                              setSupportCodeTenant(tenant);
                              setSupportCodeInput('');
                            }}
                            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg border border-blue-200 bg-blue-50 text-blue-700 hover:bg-blue-100 dark:border-blue-800 dark:bg-blue-950/50 dark:text-blue-300 dark:hover:bg-blue-900/60 text-xs font-bold transition-colors cursor-pointer disabled:opacity-45 disabled:cursor-not-allowed"
                          >
                            <LogIn size={13} />
                            <span>{t('actions.impersonate')}</span>
                            <ArrowLeft size={12} className={isAr ? '' : 'rotate-180'} />
                          </button>

                          <DropdownMenu dir={isAr ? 'rtl' : 'ltr'}>
                            <DropdownMenuTrigger asChild>
                              <button
                                type="button"
                                aria-label={t('columns.actions')}
                                className="w-8 h-8 rounded-lg border border-slate-200 dark:border-zinc-700 bg-white dark:bg-zinc-800 text-slate-600 dark:text-zinc-300 hover:bg-slate-50 dark:hover:bg-zinc-700 flex items-center justify-center cursor-pointer"
                              >
                                <MoreHorizontal size={15} />
                              </button>
                            </DropdownMenuTrigger>
                            <DropdownMenuContent align="end" className="w-56 p-1.5 bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 shadow-xl rounded-xl">
                              <DropdownMenuItem
                                onClick={() => openRenewModal(tenant)}
                                className="flex items-center gap-2 px-2.5 py-2 rounded-lg text-xs font-semibold cursor-pointer hover:bg-slate-100 dark:hover:bg-zinc-800"
                              >
                                <CreditCard size={14} className="text-blue-600" />
                                <span>{t('actions.renewOrChangePlan')}</span>
                              </DropdownMenuItem>

                              <DropdownMenuItem
                                onClick={() => {
                                  setQuotaModalTenant(tenant);
                                  setQuotaBranches(tenant.maxBranches >= 9999 ? 10 : tenant.maxBranches);
                                  setQuotaUsers(tenant.maxUsers >= 9999 ? 50 : tenant.maxUsers);
                                }}
                                className="flex items-center gap-2 px-2.5 py-2 rounded-lg text-xs font-semibold cursor-pointer hover:bg-slate-100 dark:hover:bg-zinc-800"
                              >
                                <Sliders size={14} className="text-slate-600 dark:text-zinc-400" />
                                <span>{t('actions.editQuotas')}</span>
                              </DropdownMenuItem>

                              <DropdownMenuItem
                                onClick={() => {
                                  setResetPwTenant(tenant);
                                  setNewOwnerPassword('');
                                  setShowOwnerPassword(false);
                                }}
                                className="flex items-center gap-2 px-2.5 py-2 rounded-lg text-xs font-semibold cursor-pointer hover:bg-slate-100 dark:hover:bg-zinc-800"
                              >
                                <KeyRound size={14} className="text-amber-600" />
                                <span>{t('actions.resetOwnerPassword')}</span>
                              </DropdownMenuItem>

                              <DropdownMenuItem
                                onClick={() => void handleToggleStatus(tenant)}
                                className="flex items-center gap-2 px-2.5 py-2 rounded-lg text-xs font-semibold cursor-pointer hover:bg-slate-100 dark:hover:bg-zinc-800"
                              >
                                <Power size={14} className={tenant.isActive ? 'text-amber-600' : 'text-emerald-600'} />
                                <span>{tenant.isActive ? t('actions.suspend') : t('actions.activate')}</span>
                              </DropdownMenuItem>

                              <DropdownMenuSeparator className="my-1 bg-slate-200 dark:bg-zinc-800" />

                              <DropdownMenuItem
                                onClick={() => {
                                  setDeleteTenantTarget(tenant);
                                  setDeleteConfirmSlug('');
                                }}
                                className="flex items-center gap-2 px-2.5 py-2 rounded-lg text-xs font-bold cursor-pointer text-rose-600 dark:text-rose-400 hover:bg-rose-50 dark:hover:bg-rose-950/40"
                              >
                                <Trash2 size={14} />
                                <span>{t('actions.delete')}</span>
                              </DropdownMenuItem>
                            </DropdownMenuContent>
                          </DropdownMenu>
                        </div>
                      </td>
                    </tr>
                  );
                })
              )}
            </tbody>
          </table>
        </div>
      </div>

      {/* Add Tenant Modal */}
      <CreateTenantModal
        isOpen={showAddModal}
        onClose={() => setShowAddModal(false)}
        onSuccess={(_created, message) => {
          toast.success(message);
          void refreshTenants();
        }}
        lang={lang}
      />

      {/* Renew / Change Plan Modal */}
      {renewModalTenant && (
        <div className="fixed inset-0 z-50 bg-slate-950/50 backdrop-blur-[2px] flex items-center justify-center p-4">
          <div className="w-full max-w-md bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl shadow-2xl p-5 space-y-4">
            <div className="flex items-center justify-between">
              <h3 className="text-sm font-extrabold text-slate-900 dark:text-zinc-100 m-0">
                {t('modals.renewTitle')}
              </h3>
              <button
                type="button"
                onClick={() => setRenewModalTenant(null)}
                className="p-1.5 rounded-lg text-slate-400 hover:text-slate-700 hover:bg-slate-100 dark:hover:bg-zinc-800 cursor-pointer"
              >
                <X size={16} />
              </button>
            </div>

            <form onSubmit={handleSaveRenewOrChangePlan} className="space-y-3.5 text-xs">
              <div>
                <label className="block font-bold text-slate-700 dark:text-zinc-300 mb-1.5">
                  {t('modals.renewPlanLabel')}
                </label>
                <div className="grid grid-cols-3 gap-2">
                  {(['Starter', 'Business', 'Enterprise'] as const).map((tier) => (
                    <button
                      key={tier}
                      type="button"
                      onClick={() => setRenewPlan(tier)}
                      className={`py-2 px-2 rounded-xl border text-center font-bold cursor-pointer transition-colors ${
                        renewPlan === tier
                          ? 'border-blue-600 bg-blue-50 text-blue-700 dark:bg-blue-950/50 dark:text-blue-300'
                          : 'border-slate-200 dark:border-zinc-700 text-slate-600 dark:text-zinc-300'
                      }`}
                    >
                      {getTranslation(lang, `superAdmin.plans.tierNames.${tier}`)}
                    </button>
                  ))}
                </div>
              </div>

              <div className="grid grid-cols-2 gap-3">
                <div>
                  <label className="block font-bold text-slate-700 dark:text-zinc-300 mb-1">
                    {t('modals.renewCycleLabel')}
                  </label>
                  <select
                    value={renewCycle}
                    onChange={(e) => setRenewCycle(e.target.value as any)}
                    className="w-full h-9 px-2.5 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-slate-900 dark:text-zinc-100"
                  >
                    <option value="Monthly">{t('labels.monthly')}</option>
                    <option value="Annual">{t('labels.annual')}</option>
                    <option value="Lifetime">{t('labels.lifetime')}</option>
                  </select>
                </div>

                <div>
                  <label className="block font-bold text-slate-700 dark:text-zinc-300 mb-1">
                    {t('modals.renewStatusLabel')}
                  </label>
                  <select
                    value={renewStatus}
                    onChange={(e) => setRenewStatus(e.target.value as any)}
                    className="w-full h-9 px-2.5 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-slate-900 dark:text-zinc-100"
                  >
                    <option value="active">{t('status.active')}</option>
                    <option value="trial">{t('status.trial')}</option>
                    <option value="suspended">{t('status.suspended')}</option>
                  </select>
                </div>
              </div>

              {renewCycle !== 'Lifetime' && (
                <div>
                  <label className="block font-bold text-slate-700 dark:text-zinc-300 mb-1">
                    {t('modals.renewExpiryLabel')}
                  </label>
                  <input
                    type="date"
                    dir="ltr"
                    value={renewExpiresAt}
                    onChange={(e) => setRenewExpiresAt(e.target.value)}
                    className="w-full h-9 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-slate-900 dark:text-zinc-100"
                  />
                </div>
              )}

              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setRenewModalTenant(null)}
                  className="px-4 py-2 rounded-xl border border-slate-200 dark:border-zinc-700 text-slate-700 dark:text-zinc-300 font-bold cursor-pointer"
                >
                  {t('actions.cancel')}
                </button>
                <button
                  type="submit"
                  disabled={isSavingModal}
                  className="px-4 py-2 rounded-xl bg-blue-600 hover:bg-blue-700 text-white font-bold cursor-pointer disabled:opacity-60"
                >
                  {t('actions.save')}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Edit Quotas Modal */}
      {quotaModalTenant && (
        <div className="fixed inset-0 z-50 bg-slate-950/50 backdrop-blur-[2px] flex items-center justify-center p-4">
          <div className="w-full max-w-sm bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl shadow-2xl p-5 space-y-4">
            <div className="flex items-center justify-between">
              <h3 className="text-sm font-extrabold text-slate-900 dark:text-zinc-100 m-0">
                {t('modals.quotasTitle')}
              </h3>
              <button
                type="button"
                onClick={() => setQuotaModalTenant(null)}
                className="p-1.5 rounded-lg text-slate-400 hover:text-slate-700 cursor-pointer"
              >
                <X size={16} />
              </button>
            </div>

            <form onSubmit={handleSaveQuotas} className="space-y-3 text-xs">
              <div>
                <label className="block font-bold text-slate-700 dark:text-zinc-300 mb-1">
                  {t('modals.maxBranchesLabel')}
                </label>
                <input
                  type="number"
                  min={1}
                  dir="ltr"
                  value={quotaBranches}
                  onChange={(e) => setQuotaBranches(Number(toLatinDigits(e.target.value)) || 1)}
                  className="w-full h-9 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-slate-900 dark:text-zinc-100 tabular-nums"
                />
              </div>
              <div>
                <label className="block font-bold text-slate-700 dark:text-zinc-300 mb-1">
                  {t('modals.maxUsersLabel')}
                </label>
                <input
                  type="number"
                  min={1}
                  dir="ltr"
                  value={quotaUsers}
                  onChange={(e) => setQuotaUsers(Number(toLatinDigits(e.target.value)) || 1)}
                  className="w-full h-9 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-slate-900 dark:text-zinc-100 tabular-nums"
                />
              </div>

              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setQuotaModalTenant(null)}
                  className="px-4 py-2 rounded-xl border border-slate-200 dark:border-zinc-700 font-bold cursor-pointer"
                >
                  {t('actions.cancel')}
                </button>
                <button
                  type="submit"
                  disabled={isSavingModal}
                  className="px-4 py-2 rounded-xl bg-blue-600 hover:bg-blue-700 text-white font-bold cursor-pointer"
                >
                  {t('actions.save')}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Issue Owner Password Reset Code Modal */}
      {resetPwTenant && (
        <div className="fixed inset-0 z-50 bg-slate-950/50 backdrop-blur-[2px] flex items-center justify-center p-4">
          <div className="w-full max-w-sm bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl shadow-2xl p-5 space-y-4">
            <div className="flex items-center justify-between">
              <h3 className="text-sm font-extrabold text-slate-900 dark:text-zinc-100 m-0">
                {getTranslation(lang, 'privacy.issueResetTitle')}
              </h3>
              <button
                type="button"
                onClick={() => { setResetPwTenant(null); setIssuedOwnerReset(null); }}
                className="p-1.5 rounded-lg text-slate-400 hover:text-slate-700 cursor-pointer"
              >
                <X size={16} />
              </button>
            </div>

            <p className="text-xs text-slate-500 dark:text-zinc-400 m-0">
              {getTranslation(lang, 'privacy.issueResetDesc').replace('{name}', resetPwTenant.name)}
            </p>

            {issuedOwnerReset ? (
              <div className="space-y-3 text-xs">
                <div className="p-3 rounded-xl bg-emerald-50 dark:bg-emerald-950/30 border border-emerald-200 dark:border-emerald-800 text-center space-y-1">
                  <div className="text-[11px] font-bold text-emerald-700 dark:text-emerald-300">
                    {getTranslation(lang, 'privacy.oneTimeResetCodeLabel')}
                  </div>
                  <div className="text-2xl font-black font-mono tracking-widest text-emerald-900 dark:text-emerald-100 tabular-nums" dir="ltr">
                    {issuedOwnerReset.resetCode}
                  </div>
                  <div className="text-[11px] text-emerald-700/80 dark:text-emerald-300/80">
                    {getTranslation(lang, 'privacy.resetCodeValidityNote')}
                  </div>
                </div>
                <div className="flex justify-end">
                  <button
                    type="button"
                    onClick={() => { setResetPwTenant(null); setIssuedOwnerReset(null); }}
                    className="px-4 py-2 rounded-xl bg-blue-600 hover:bg-blue-700 text-white font-bold cursor-pointer"
                  >
                    {t('actions.cancel')}
                  </button>
                </div>
              </div>
            ) : (
              <form onSubmit={handleResetOwnerPassword} className="space-y-3 text-xs">
                <div className="flex justify-end gap-2 pt-2">
                  <button
                    type="button"
                    onClick={() => { setResetPwTenant(null); setIssuedOwnerReset(null); }}
                    className="px-4 py-2 rounded-xl border border-slate-200 dark:border-zinc-700 font-bold cursor-pointer"
                  >
                    {t('actions.cancel')}
                  </button>
                  <button
                    type="submit"
                    disabled={isSavingModal}
                    className="px-4 py-2 rounded-xl bg-blue-600 hover:bg-blue-700 text-white font-bold cursor-pointer"
                  >
                    {getTranslation(lang, 'privacy.issueResetBtn')}
                  </button>
                </div>
              </form>
            )}
          </div>
        </div>
      )}

      {/* Support Access Consent Code Gate Modal */}
      {supportCodeTenant && (
        <div className="fixed inset-0 z-50 bg-slate-950/50 backdrop-blur-[2px] flex items-center justify-center p-4">
          <div className="w-full max-w-sm bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl shadow-2xl p-5 space-y-4">
            <div className="flex items-center justify-between">
              <h3 className="text-sm font-extrabold text-slate-900 dark:text-zinc-100 m-0">
                {getTranslation(lang, 'privacy.supportGateTitle')}
              </h3>
              <button
                type="button"
                onClick={() => setSupportCodeTenant(null)}
                className="p-1.5 rounded-lg text-slate-400 hover:text-slate-700 cursor-pointer"
              >
                <X size={16} />
              </button>
            </div>
            <p className="text-xs text-slate-500 dark:text-zinc-400 m-0">
              {getTranslation(lang, 'privacy.supportGateDesc').replace('{name}', supportCodeTenant.name)}
            </p>
            <form onSubmit={handleSubmitSupportSession} className="space-y-3 text-xs">
              <div>
                <label className="block font-bold text-slate-700 dark:text-zinc-300 mb-1">
                  {getTranslation(lang, 'privacy.supportCodeInputLabel')}
                </label>
                <input
                  type="text"
                  inputMode="numeric"
                  maxLength={6}
                  dir="ltr"
                  required
                  placeholder="000000"
                  value={supportCodeInput}
                  onChange={(e) => setSupportCodeInput(toLatinDigits(e.target.value).replace(/\D/g, '').slice(0, 6))}
                  className="w-full h-11 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-slate-900 dark:text-zinc-100 text-center text-lg font-mono font-black tracking-[0.35em] tabular-nums"
                />
              </div>
              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setSupportCodeTenant(null)}
                  className="px-4 py-2 rounded-xl border border-slate-200 dark:border-zinc-700 font-bold cursor-pointer"
                >
                  {t('actions.cancel')}
                </button>
                <button
                  type="submit"
                  disabled={isSavingModal}
                  className="px-4 py-2 rounded-xl bg-blue-600 hover:bg-blue-700 text-white font-bold cursor-pointer"
                >
                  {getTranslation(lang, 'privacy.enterSupportBtn')}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Safe Hard-Delete Confirmation Modal */}
      {deleteTenantTarget && (
        <div className="fixed inset-0 z-50 bg-slate-950/50 backdrop-blur-[2px] flex items-center justify-center p-4">
          <div className="w-full max-w-md bg-white dark:bg-zinc-900 border border-rose-200 dark:border-rose-900 rounded-2xl shadow-2xl p-5 space-y-4">
            <div className="flex items-center justify-between">
              <h3 className="text-sm font-extrabold text-rose-600 dark:text-rose-400 m-0">
                {t('modals.deleteTitle')}
              </h3>
              <button
                type="button"
                onClick={() => setDeleteTenantTarget(null)}
                className="p-1.5 rounded-lg text-slate-400 hover:text-slate-700 cursor-pointer"
              >
                <X size={16} />
              </button>
            </div>

            <div className="p-3 rounded-xl bg-rose-50 dark:bg-rose-950/40 border border-rose-200 dark:border-rose-900 text-xs text-rose-800 dark:text-rose-200 space-y-1.5">
              <p className="m-0">{t('modals.deleteWarning').replace('{name}', deleteTenantTarget.name)}</p>
              <div className="font-extrabold text-rose-700 dark:text-rose-300" dir="ltr">
                {deleteTenantTarget.slug}
              </div>
            </div>

            <form onSubmit={handleDeleteTenant} className="space-y-3 text-xs">
              <input
                type="text"
                dir="ltr"
                required
                value={deleteConfirmSlug}
                onChange={(e) => setDeleteConfirmSlug(toLatinDigits(e.target.value))}
                placeholder={t('modals.confirmSlugPlaceholder')}
                className="w-full h-9 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-slate-900 dark:text-zinc-100"
              />
              <div className="flex justify-end gap-2 pt-1">
                <button
                  type="button"
                  onClick={() => setDeleteTenantTarget(null)}
                  className="px-4 py-2 rounded-xl border border-slate-200 dark:border-zinc-700 font-bold cursor-pointer"
                >
                  {t('actions.cancel')}
                </button>
                <button
                  type="submit"
                  disabled={isSavingModal || deleteConfirmSlug.trim().replace(/^@/, '').toLowerCase() !== deleteTenantTarget.slug.toLowerCase()}
                  className="px-4 py-2 rounded-xl bg-rose-600 hover:bg-rose-700 text-white font-bold cursor-pointer disabled:opacity-50 disabled:cursor-not-allowed"
                >
                  {t('actions.confirmDelete')}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
