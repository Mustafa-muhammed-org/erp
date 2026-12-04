import React, { useState, useMemo, useEffect, useCallback } from 'react';
import {
  Users,
  Search,
  ShieldCheck,
  Building2,
  Power,
  KeyRound,
  UserCheck,
  RefreshCw,
  AlertTriangle,
  X,
  Eye,
  EyeOff
} from '@/components/shared/icons';
import { toast } from 'sonner';
import {
  Tenant,
  GlobalPlatformUserItem,
  fetchGlobalUsersApi,
  resetGlobalUserPasswordApi,
  toggleGlobalUserStatusApi
} from '../../../services/tenantService';
import { getAllStoredUsersMaster, toggleUserStatus } from '../../../services/storageService';
import { getStoredJwtToken } from '../../../lib/api-client';
import { getTranslation } from '../../../lib/i18n';
import { formatLatinNumber, toLatinDigits } from '../../../lib/formatters';
import { PRACTICAL_MIN_PASSWORD_LENGTH, resolveAuthErrorMessage } from '../../../lib/authValidation';

interface PlatformUsersViewProps {
  lang: 'ar' | 'en';
  onImpersonateTenant: (tenant: Tenant) => void;
}

function formatDateYYYYMMDD(raw?: string | null): string {
  if (!raw) return '';
  const d = new Date(raw);
  if (Number.isNaN(d.getTime())) return '';
  const yyyy = d.getFullYear();
  const mm = String(d.getMonth() + 1).padStart(2, '0');
  const dd = String(d.getDate()).padStart(2, '0');
  return `${yyyy}/${mm}/${dd}`;
}

export default function PlatformUsersView({ lang }: PlatformUsersViewProps) {
  const t = (key: string) => getTranslation(lang, `superAdmin.users.${key}`);

  const [users, setUsers] = useState<GlobalPlatformUserItem[]>([]);
  const [isLoading, setIsLoading] = useState<boolean>(() => Boolean(getStoredJwtToken()));
  const [loadError, setLoadError] = useState('');

  const [searchTerm, setSearchTerm] = useState('');
  const [tenantFilter, setTenantFilter] = useState('all');
  const [roleFilter, setRoleFilter] = useState('all');
  const [statusFilter, setStatusFilter] = useState<'all' | 'active' | 'inactive'>('all');

  const [resetTarget, setResetTarget] = useState<GlobalPlatformUserItem | null>(null);
  const [newPassword, setNewPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [isSaving, setIsSaving] = useState(false);

  const loadUsers = useCallback(async () => {
    const token = getStoredJwtToken();
    if (!token) {
      const local = getAllStoredUsersMaster().map((u) => ({
        id: u.id,
        fullName: u.fullName,
        username: u.username,
        rawUsername: u.username,
        phone: u.phone || '',
        email: u.email || '',
        role: u.role,
        tenantId: '',
        tenantSlug: u.tenantSlug || '',
        tenantName: u.tenantName || '',
        branchId: u.branchId || 'WH-01',
        isActive: u.isActive,
        createdAt: u.createdAt || '',
        lastLoginAt: null
      }));
      setUsers(local);
      setIsLoading(false);
      return;
    }

    setIsLoading(true);
    setLoadError('');
    try {
      const res = await fetchGlobalUsersApi();
      setUsers(res.users);
    } catch (err) {
      setLoadError(resolveAuthErrorMessage(err, lang, 'ERR_LOAD_FAILED'));
    } finally {
      setIsLoading(false);
    }
  }, [lang]);

  useEffect(() => {
    void loadUsers();
  }, [loadUsers]);

  const uniqueTenants = useMemo(() => {
    const map = new Map<string, string>();
    users.forEach((u) => {
      if (u.tenantSlug) {
        map.set(u.tenantSlug, u.tenantName || u.tenantSlug);
      }
    });
    return Array.from(map.entries());
  }, [users]);

  const filteredUsers = useMemo(() => {
    const q = searchTerm.trim().toLowerCase();
    return users.filter((u) => {
      const matchSearch =
        !q ||
        u.fullName.toLowerCase().includes(q) ||
        u.username.toLowerCase().includes(q) ||
        u.phone.toLowerCase().includes(q) ||
        u.email.toLowerCase().includes(q) ||
        u.tenantName.toLowerCase().includes(q) ||
        u.tenantSlug.toLowerCase().includes(q);

      const matchTenant = tenantFilter === 'all' || u.tenantSlug === tenantFilter;
      const matchRole = roleFilter === 'all' || u.role === roleFilter;
      const matchStatus =
        statusFilter === 'all' ||
        (statusFilter === 'active' && u.isActive) ||
        (statusFilter === 'inactive' && !u.isActive);

      return matchSearch && matchTenant && matchRole && matchStatus;
    });
  }, [users, searchTerm, tenantFilter, roleFilter, statusFilter]);

  const metrics = useMemo(() => {
    const total = users.length;
    const active = users.filter((u) => u.isActive).length;
    const owners = users.filter((u) => u.role === 'SuperAdmin').length;
    const cashiers = users.filter((u) => u.role === 'Cashier').length;
    return { total, active, owners, cashiers };
  }, [users]);

  const handleToggleStatus = async (user: GlobalPlatformUserItem) => {
    const token = getStoredJwtToken();
    if (!token) {
      toggleUserStatus(user.id);
      toast.success(t('toasts.statusUpdated'));
      await loadUsers();
      return;
    }

    const res = await toggleGlobalUserStatusApi(user.id);
    if (!res.ok) {
      toast.error(resolveAuthErrorMessage(res.errorCode, lang));
      return;
    }
    toast.success(t('toasts.statusUpdated'));
    await loadUsers();
  };

  const [issuedResetCode, setIssuedResetCode] = useState<{ resetCode: string; username?: string } | null>(null);

  const handleResetPassword = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!resetTarget) return;

    setIsSaving(true);
    try {
      const res = await resetGlobalUserPasswordApi(resetTarget.id);
      if (!res.ok || !res.resetCode) {
        toast.error(resolveAuthErrorMessage(res, lang));
        return;
      }
      setIssuedResetCode({ resetCode: res.resetCode, username: res.username });
      toast.success(getTranslation(lang, 'privacy.resetCodeIssued'));
    } finally {
      setIsSaving(false);
    }
  };

  return (
    <div className="space-y-6">
      {/* Header */}
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h2 className="text-lg font-extrabold text-slate-900 dark:text-zinc-100 m-0">
            {t('title')}
          </h2>
          <p className="text-xs text-slate-500 dark:text-zinc-400 mt-1 m-0">
            {t('subtitle')}
          </p>
        </div>

        <button
          type="button"
          onClick={() => void loadUsers()}
          disabled={isLoading}
          className="inline-flex items-center gap-2 px-3.5 py-2 rounded-xl border border-slate-200 dark:border-zinc-700 bg-white dark:bg-zinc-900 text-slate-700 dark:text-zinc-200 hover:bg-slate-50 dark:hover:bg-zinc-800 text-xs font-bold transition-colors cursor-pointer disabled:opacity-60"
        >
          <RefreshCw size={14} className={isLoading ? 'animate-spin' : ''} />
          <span>{getTranslation(lang, 'superAdmin.tenants.actions.refresh')}</span>
        </button>
      </div>

      {/* 4 KPI Cards */}
      <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-4 gap-4">
        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-4 shadow-2xs">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-slate-500 dark:text-zinc-400">{t('kpis.total')}</span>
            <span className="w-8 h-8 rounded-xl bg-blue-50 text-blue-600 dark:bg-blue-950/60 dark:text-blue-400 flex items-center justify-center">
              <Users size={16} />
            </span>
          </div>
          <div className="text-2xl font-extrabold text-slate-900 dark:text-zinc-100 mt-2 tabular-nums">
            {formatLatinNumber(metrics.total)}
          </div>
        </div>

        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-4 shadow-2xs">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-slate-500 dark:text-zinc-400">{t('kpis.active')}</span>
            <span className="w-8 h-8 rounded-xl bg-emerald-50 text-emerald-600 dark:bg-emerald-950/60 dark:text-emerald-400 flex items-center justify-center">
              <UserCheck size={16} />
            </span>
          </div>
          <div className="text-2xl font-extrabold text-emerald-600 dark:text-emerald-400 mt-2 tabular-nums">
            {formatLatinNumber(metrics.active)}
          </div>
        </div>

        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-4 shadow-2xs">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-slate-500 dark:text-zinc-400">{t('kpis.owners')}</span>
            <span className="w-8 h-8 rounded-xl bg-violet-50 text-violet-600 dark:bg-violet-950/60 dark:text-violet-400 flex items-center justify-center">
              <ShieldCheck size={16} />
            </span>
          </div>
          <div className="text-2xl font-extrabold text-slate-900 dark:text-zinc-100 mt-2 tabular-nums">
            {formatLatinNumber(metrics.owners)}
          </div>
        </div>

        <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl p-4 shadow-2xs">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-slate-500 dark:text-zinc-400">{t('kpis.cashiers')}</span>
            <span className="w-8 h-8 rounded-xl bg-amber-50 text-amber-600 dark:bg-amber-950/60 dark:text-amber-400 flex items-center justify-center">
              <Building2 size={16} />
            </span>
          </div>
          <div className="text-2xl font-extrabold text-slate-900 dark:text-zinc-100 mt-2 tabular-nums">
            {formatLatinNumber(metrics.cashiers)}
          </div>
        </div>
      </div>

      {/* Filters */}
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
          value={tenantFilter}
          onChange={(e) => setTenantFilter(e.target.value)}
          className="h-10 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-semibold text-slate-700 dark:text-zinc-200"
        >
          <option value="all">{t('filters.allTenants')}</option>
          {uniqueTenants.map(([slug, name]) => (
            <option key={slug} value={slug}>
              {name} (@{slug})
            </option>
          ))}
        </select>

        <select
          value={roleFilter}
          onChange={(e) => setRoleFilter(e.target.value)}
          className="h-10 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-semibold text-slate-700 dark:text-zinc-200"
        >
          <option value="all">{t('filters.allRoles')}</option>
          <option value="SuperAdmin">{t('roles.SuperAdmin')}</option>
          <option value="BranchManager">{t('roles.BranchManager')}</option>
          <option value="Accountant">{t('roles.Accountant')}</option>
          <option value="Storekeeper">{t('roles.Storekeeper')}</option>
          <option value="Cashier">{t('roles.Cashier')}</option>
        </select>

        <select
          value={statusFilter}
          onChange={(e) => setStatusFilter(e.target.value as any)}
          className="h-10 px-3 rounded-xl border border-slate-200 dark:border-zinc-700 bg-slate-50 dark:bg-zinc-950 text-xs font-semibold text-slate-700 dark:text-zinc-200"
        >
          <option value="all">{t('filters.allStatuses')}</option>
          <option value="active">{t('filters.activeOnly')}</option>
          <option value="inactive">{t('filters.inactiveOnly')}</option>
        </select>
      </div>

      {loadError && (
        <div
          role="alert"
          className="flex items-center justify-between gap-3 p-4 rounded-2xl border border-rose-200 bg-rose-50 text-rose-700 dark:border-rose-800 dark:bg-rose-950/50 dark:text-rose-300 text-xs font-bold"
        >
          <div className="flex items-center gap-2">
            <AlertTriangle size={16} />
            <span>{loadError}</span>
          </div>
          <button type="button" onClick={() => void loadUsers()} className="underline cursor-pointer">
            {getTranslation(lang, 'superAdmin.tenants.actions.refresh')}
          </button>
        </div>
      )}

      {/* Table */}
      <div className="bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl overflow-hidden shadow-2xs">
        <div className="overflow-x-auto">
          <table className="w-full border-collapse text-start">
            <thead>
              <tr className="bg-slate-50/90 dark:bg-zinc-800/50 border-b border-slate-200 dark:border-zinc-800 text-[11px] font-bold text-slate-500 dark:text-zinc-400">
                <th className="py-3 px-4 text-start">{t('columns.user')}</th>
                <th className="py-3 px-4 text-start">{t('columns.usernamePhone')}</th>
                <th className="py-3 px-4 text-start">{t('columns.tenant')}</th>
                <th className="py-3 px-4 text-start">{t('columns.role')}</th>
                <th className="py-3 px-4 text-start">{t('columns.status')}</th>
                <th className="py-3 px-4 text-start">{t('columns.lastLogin')}</th>
                <th className="py-3 px-4 text-center">{t('columns.actions')}</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100 dark:divide-zinc-800 text-xs">
              {filteredUsers.length === 0 ? (
                <tr>
                  <td colSpan={7} className="py-12 text-center text-slate-400 dark:text-zinc-500 font-semibold">
                    {t('labels.emptyState')}
                  </td>
                </tr>
              ) : (
                filteredUsers.map((u) => (
                  <tr key={u.id} className="hover:bg-slate-50/80 dark:hover:bg-zinc-800/30 transition-colors">
                    <td className="py-3 px-4 font-bold text-slate-900 dark:text-zinc-100">
                      {u.fullName}
                    </td>

                    <td className="py-3 px-4">
                      <div className="font-semibold text-slate-800 dark:text-zinc-200" dir="ltr">
                        {u.username}
                      </div>
                      {(u.phone || u.email) && (
                        <div className="text-[11px] text-slate-400 tabular-nums" dir="ltr">
                          {u.phone || u.email}
                        </div>
                      )}
                    </td>

                    <td className="py-3 px-4">
                      {u.tenantName ? (
                        <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-bold bg-slate-100 text-slate-700 border border-slate-200 dark:bg-zinc-800 dark:text-zinc-300 dark:border-zinc-700">
                          {u.tenantName}
                        </span>
                      ) : (
                        <span className="inline-flex items-center px-2.5 py-1 rounded-full text-[11px] font-bold bg-blue-50 text-blue-700 border border-blue-200 dark:bg-blue-950/60 dark:text-blue-300 dark:border-blue-800">
                          {t('labels.platformAccount')}
                        </span>
                      )}
                    </td>

                    <td className="py-3 px-4 font-semibold text-slate-700 dark:text-zinc-300">
                      {getTranslation(lang, `superAdmin.users.roles.${u.role}`, u.role)}
                    </td>

                    <td className="py-3 px-4">
                      <span
                        className={`inline-flex items-center gap-1.5 px-2.5 py-0.5 rounded-full text-xs font-bold border ${
                          u.isActive
                            ? 'bg-emerald-50 text-emerald-700 border-emerald-200 dark:bg-emerald-950/50 dark:text-emerald-300 dark:border-emerald-800'
                            : 'bg-rose-50 text-rose-700 border-rose-200 dark:bg-rose-950/50 dark:text-rose-300 dark:border-rose-800'
                        }`}
                      >
                        <span className={`w-1.5 h-1.5 rounded-full ${u.isActive ? 'bg-emerald-500' : 'bg-rose-500'}`} />
                        <span>{u.isActive ? t('status.active') : t('status.inactive')}</span>
                      </span>
                    </td>

                    <td className="py-3 px-4 text-slate-500 dark:text-zinc-400 tabular-nums" dir="ltr">
                      {u.lastLoginAt ? formatDateYYYYMMDD(u.lastLoginAt) : t('labels.neverLoggedIn')}
                    </td>

                    <td className="py-3 px-4">
                      <div className="flex items-center justify-center gap-1.5">
                        <button
                          type="button"
                          onClick={() => {
                            setResetTarget(u);
                            setNewPassword('');
                            setShowPassword(false);
                          }}
                          className="inline-flex items-center gap-1 px-2.5 py-1 rounded-lg border border-slate-200 dark:border-zinc-700 text-slate-700 dark:text-zinc-200 hover:bg-slate-100 dark:hover:bg-zinc-800 text-[11px] font-bold cursor-pointer"
                        >
                          <KeyRound size={12} />
                          <span>{t('actions.resetPassword')}</span>
                        </button>

                        {u.role !== 'PlatformSuperAdmin' && (
                          <button
                            type="button"
                            onClick={() => void handleToggleStatus(u)}
                            className={`inline-flex items-center gap-1 px-2.5 py-1 rounded-lg border text-[11px] font-bold cursor-pointer ${
                              u.isActive
                                ? 'border-rose-200 text-rose-600 hover:bg-rose-50 dark:border-rose-900 dark:text-rose-400'
                                : 'border-emerald-200 text-emerald-600 hover:bg-emerald-50 dark:border-emerald-900 dark:text-emerald-400'
                            }`}
                          >
                            <Power size={12} />
                            <span>{u.isActive ? t('actions.disable') : t('actions.enable')}</span>
                          </button>
                        )}
                      </div>
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </div>

      {/* Reset User Password Modal */}
      {resetTarget && (
        <div className="fixed inset-0 z-50 bg-slate-950/50 backdrop-blur-[2px] flex items-center justify-center p-4">
          <div className="w-full max-w-sm bg-white dark:bg-zinc-900 border border-slate-200 dark:border-zinc-800 rounded-2xl shadow-2xl p-5 space-y-4">
            <div className="flex items-center justify-between">
              <h3 className="text-sm font-extrabold text-slate-900 dark:text-zinc-100 m-0">
                {getTranslation(lang, 'privacy.issueResetTitle')}
              </h3>
              <button
                type="button"
                onClick={() => { setResetTarget(null); setIssuedResetCode(null); }}
                className="p-1.5 rounded-lg text-slate-400 hover:text-slate-700 cursor-pointer"
              >
                <X size={16} />
              </button>
            </div>

            <p className="text-xs text-slate-500 dark:text-zinc-400 m-0">
              {getTranslation(lang, 'privacy.issueResetDesc').replace('{name}', resetTarget.fullName)}
            </p>

            {issuedResetCode ? (
              <div className="space-y-3 text-xs">
                <div className="p-3 rounded-xl bg-emerald-50 dark:bg-emerald-950/30 border border-emerald-200 dark:border-emerald-800 text-center space-y-1">
                  <div className="text-[11px] font-bold text-emerald-700 dark:text-emerald-300">
                    {getTranslation(lang, 'privacy.oneTimeResetCodeLabel')}
                  </div>
                  <div className="text-2xl font-black font-mono tracking-widest text-emerald-900 dark:text-emerald-100 tabular-nums" dir="ltr">
                    {issuedResetCode.resetCode}
                  </div>
                  <div className="text-[11px] text-emerald-700/80 dark:text-emerald-300/80">
                    {getTranslation(lang, 'privacy.resetCodeValidityNote')}
                  </div>
                </div>
                <div className="flex justify-end">
                  <button
                    type="button"
                    onClick={() => { setResetTarget(null); setIssuedResetCode(null); }}
                    className="px-4 py-2 rounded-xl bg-blue-600 hover:bg-blue-700 text-white font-bold cursor-pointer"
                  >
                    {getTranslation(lang, 'superAdmin.tenants.actions.cancel')}
                  </button>
                </div>
              </div>
            ) : (
              <form onSubmit={handleResetPassword} className="space-y-3 text-xs">
                <div className="flex justify-end gap-2">
                  <button
                    type="button"
                    onClick={() => { setResetTarget(null); setIssuedResetCode(null); }}
                    className="px-4 py-2 rounded-xl border border-slate-200 dark:border-zinc-700 font-bold cursor-pointer"
                  >
                    {getTranslation(lang, 'superAdmin.tenants.actions.cancel')}
                  </button>
                  <button
                    type="submit"
                    disabled={isSaving}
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
    </div>
  );
}
