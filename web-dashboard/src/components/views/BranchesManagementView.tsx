import React, { useCallback, useEffect, useState } from 'react';
import {
  Building2,
  CheckCircle2,
  Crown,
  Edit3,
  Loader2,
  MapPin,
  Phone,
  Plus,
  Power,
  RefreshCw,
  ShieldAlert,
  Users,
  Vault,
  Wallet,
  Warehouse as WarehouseIcon,
  X,
} from '@/components/shared/icons';
import BranchPaymentAccountsDialog, {
  PaymentAccountOption,
} from '../branches/BranchPaymentAccountsDialog';
import { getTenantAuthHeaders } from '../../lib/api-client';
import { formatLatinNumber } from '../../lib/formatters';
import { getTranslation } from '../../lib/i18n';
import { useTenantPlan } from '../../hooks/useTenantPlan';
import { UserProfile } from '../../types/rbac';
import { ModalBackdropPortal } from '../ui/dialog';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { Label } from '../ui/label';
import {
  BranchApiError,
  BranchPlanQuota,
  BranchRecord,
  createBranch,
  createRealWarehouse,
  fetchAllBranches,
  fetchBranchUserIds,
  formatBranchErrorMessage,
  setBranchUserIds,
  setWarehouseBranches,
  toggleBranchStatus,
  updateBranch,
} from '../../services/branchService';
import { toast } from 'sonner';

interface SimpleWarehouseOption {
  id: string;
  code: string;
  name: string;
  branchId?: string | null;
  isStoreInternal?: boolean;
  ownerBranchId?: string | null;
  ownerBranchName?: string | null;
  linkedBranchIds?: string[];
  location?: string | null;
  isActive?: boolean;
}


interface SimpleStaffOption {
  id: string;
  fullName: string;
  username: string;
  role: string;
  allBranches?: boolean;
  isActive: boolean;
}

export interface BranchesManagementViewProps {
  lang: 'ar' | 'en';
  currentUser?: UserProfile | null;
  onBranchSaved?: () => void;
}

export default function BranchesManagementView({
  lang,
  currentUser,
  onBranchSaved,
}: BranchesManagementViewProps) {
  const { openUpgradeModal } = useTenantPlan();

  const [branches, setBranches] = useState<BranchRecord[]>([]);
  const [quota, setQuota] = useState<BranchPlanQuota | null>(null);
  const [warehouses, setWarehouses] = useState<SimpleWarehouseOption[]>([]);
  const [cashBoxes, setCashBoxes] = useState<PaymentAccountOption[]>([]);
  const [staffList, setStaffList] = useState<SimpleStaffOption[]>([]);
  const [isLoading, setIsLoading] = useState<boolean>(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [togglingId, setTogglingId] = useState<string | null>(null);

  // Create / Edit Branch Modal State
  const [isFormOpen, setIsFormOpen] = useState<boolean>(false);
  const [editingBranch, setEditingBranch] = useState<BranchRecord | null>(null);
  const [name, setName] = useState<string>('');
  const [city, setCity] = useState<string>('');
  const [address, setAddress] = useState<string>('');
  const [phone, setPhone] = useState<string>('');
  const [defaultWarehouseId, setDefaultWarehouseId] = useState<string>('');
  const [defaultCashBoxId, setDefaultCashBoxId] = useState<string>('');
  const [createDefaultWarehouse, setCreateDefaultWarehouse] = useState<boolean>(true);
  const [createDefaultCashBox, setCreateDefaultCashBox] = useState<boolean>(true);
  const [allowLinkedWarehouseSales, setAllowLinkedWarehouseSales] = useState<boolean>(false);
  const [linkedWarehouseIds, setLinkedWarehouseIds] = useState<string[]>([]);
  const [formError, setFormError] = useState<string | null>(null);
  const [isSaving, setIsSaving] = useState<boolean>(false);

  // Real Warehouses & Multi-Branch Linking State
  const [whLinksDraft, setWhLinksDraft] = useState<Record<string, string[]>>({});
  const [savingWhLinksId, setSavingWhLinksId] = useState<string | null>(null);
  const [isRealWhModalOpen, setIsRealWhModalOpen] = useState<boolean>(false);
  const [realWhName, setRealWhName] = useState<string>('');
  const [realWhCode, setRealWhCode] = useState<string>('');
  const [realWhLocation, setRealWhLocation] = useState<string>('');
  const [realWhLinkedBranchIds, setRealWhLinkedBranchIds] = useState<string[]>([]);
  const [realWhError, setRealWhError] = useState<string | null>(null);
  const [isSavingRealWh, setIsSavingRealWh] = useState<boolean>(false);

  // Staff Assignment Modal State
  const [assigningBranch, setAssigningBranch] = useState<BranchRecord | null>(null);
  const [selectedUserIds, setSelectedUserIds] = useState<string[]>([]);
  const [isLoadingUsers, setIsLoadingUsers] = useState<boolean>(false);
  const [isSavingUsers, setIsSavingUsers] = useState<boolean>(false);
  const [assignError, setAssignError] = useState<string | null>(null);

  // Payment Accounts Dialog State
  const [paymentAccountsBranch, setPaymentAccountsBranch] = useState<BranchRecord | null>(null);

  const loadData = useCallback(async () => {
    setIsLoading(true);
    setLoadError(null);
    try {
      const headers = getTenantAuthHeaders();
      const [branchRes, whRes, cbRes, usersRes] = await Promise.all([
        fetchAllBranches(true),
        fetch('/api/v1/warehouses?allBranches=true', { headers }).catch(() => null),
        fetch('/api/treasury/accounts?allBranches=true', { headers }).catch(() => null),
        fetch('/api/v1/users', { headers }).catch(() => null),
      ]);

      setBranches(branchRes.branches || []);
      setQuota(branchRes.quota || null);

      if (whRes && whRes.ok) {
        const whData = await whRes.json().catch(() => []);
        if (Array.isArray(whData)) {
          const mappedWarehouses: SimpleWarehouseOption[] = whData
            .filter((w: any) => w?.id && w.id !== 'WH-01')
            .map((w: any) => ({
              id: String(w.id),
              code: String(w.code || ''),
              name: String(w.name || w.nameAr || w.code || ''),
              branchId: w.branchId ? String(w.branchId) : null,
              isStoreInternal: Boolean(w.isStoreInternal),
              ownerBranchId: w.ownerBranchId ? String(w.ownerBranchId) : null,
              ownerBranchName: w.ownerBranchName ? String(w.ownerBranchName) : null,
              linkedBranchIds: Array.isArray(w.linkedBranchIds) ? w.linkedBranchIds.map(String) : [],
              location: w.location ? String(w.location) : null,
              isActive: w.isActive !== false,
            }));
          setWarehouses(mappedWarehouses);
          const draftMap: Record<string, string[]> = {};
          mappedWarehouses.forEach((w) => {
            draftMap[w.id] = w.linkedBranchIds || [];
          });
          setWhLinksDraft(draftMap);
        }
      }

      if (cbRes && cbRes.ok) {
        const cbData = await cbRes.json().catch(() => []);
        if (Array.isArray(cbData)) {
          setCashBoxes(
            cbData.map((cb: any) => ({
              id: String(cb.id),
              code: String(cb.code || ''),
              name: String(cb.name || cb.code || ''),
              currency: String(cb.currency || 'IQD'),
              branchId: cb.branchId ? String(cb.branchId) : null,
              accountType: String(cb.accountType || ''),
              isActive: cb.isActive !== false,
            }))
          );
        }
      }

      if (usersRes && usersRes.ok) {
        const usersPayload = await usersRes.json().catch(() => null);
        const rawUsers = Array.isArray(usersPayload)
          ? usersPayload
          : Array.isArray(usersPayload?.users)
            ? usersPayload.users
            : Array.isArray(usersPayload?.data)
              ? usersPayload.data
              : [];
        setStaffList(
          rawUsers.map((u: any) => ({
            id: String(u.id),
            fullName: String(u.fullName || u.username || ''),
            username: String(u.username || ''),
            role: String(u.role || 'Cashier'),
            allBranches: Boolean(u.allBranches),
            isActive: u.isActive !== false,
          }))
        );
      }
    } catch (err) {
      setLoadError(formatBranchErrorMessage(err, lang));
    } finally {
      setIsLoading(false);
    }
  }, [lang]);

  useEffect(() => {
    void loadData();
  }, [loadData]);

  const openCreateModal = () => {
    if (quota && !quota.canCreateMore) {
      openUpgradeModal(
        (quota.requiredPlan as any) || 'Enterprise',
        'ERR_PLAN_BRANCH_LIMIT_REACHED',
        { current: quota.currentCount, max: quota.maxAllowed ?? undefined }
      );
      return;
    }

    setEditingBranch(null);
    setName('');
    setCity('');
    setAddress('');
    setPhone('');
    setDefaultWarehouseId('');
    setDefaultCashBoxId('');
    setCreateDefaultWarehouse(true);
    setCreateDefaultCashBox(true);
    setAllowLinkedWarehouseSales(false);
    setLinkedWarehouseIds([]);
    setFormError(null);
    setIsFormOpen(true);
  };

  const openEditModal = (branch: BranchRecord) => {
    setEditingBranch(branch);
    setName(branch.name);
    setCity(branch.city || '');
    setAddress(branch.address || '');
    setPhone(branch.phone || '');
    setDefaultWarehouseId(branch.defaultWarehouseId || '');
    setDefaultCashBoxId(branch.defaultCashBoxId || '');
    setCreateDefaultWarehouse(false);
    setCreateDefaultCashBox(false);
    setAllowLinkedWarehouseSales(Boolean(branch.allowLinkedWarehouseSales));
    setLinkedWarehouseIds(Array.isArray(branch.linkedWarehouseIds) ? branch.linkedWarehouseIds : []);
    setFormError(null);
    setIsFormOpen(true);
  };

  const handleSaveBranch = async (e: React.FormEvent) => {
    e.preventDefault();
    setFormError(null);

    if (!name.trim()) {
      setFormError(getTranslation(lang, 'errors.ERR.BRANCH.ERR_BRANCH_NAME_REQUIRED'));
      return;
    }

    setIsSaving(true);
    try {
      const payload = {
        name: name.trim(),
        city: city.trim() || null,
        address: address.trim() || null,
        phone: phone.trim() || null,
        defaultWarehouseId: defaultWarehouseId || null,
        defaultCashBoxId: defaultCashBoxId || null,
        createDefaultWarehouse: !editingBranch && !defaultWarehouseId && createDefaultWarehouse,
        createDefaultCashBox: !editingBranch && !defaultCashBoxId && createDefaultCashBox,
        allowLinkedWarehouseSales,
        linkedWarehouseIds,
      };

      if (editingBranch) {
        await updateBranch(editingBranch.id, payload);
        toast.success(getTranslation(lang, 'branches.updatedToast'));
      } else {
        await createBranch(payload);
        toast.success(getTranslation(lang, 'branches.createdToast'));
      }

      setIsFormOpen(false);
      await loadData();
      onBranchSaved?.();
    } catch (err) {
      if (err instanceof BranchApiError && err.errorCode === 'ERR_PLAN_BRANCH_LIMIT_REACHED') {
        setIsFormOpen(false);
        openUpgradeModal(
          ((err.metadata?.requiredPlan as string) || 'Enterprise') as any,
          'ERR_PLAN_BRANCH_LIMIT_REACHED',
          err.metadata
        );
      } else {
        setFormError(formatBranchErrorMessage(err, lang));
      }
    } finally {
      setIsSaving(false);
    }
  };

  const handleToggleStatus = async (branch: BranchRecord) => {
    setTogglingId(branch.id);
    try {
      const updated = await toggleBranchStatus(branch.id, !branch.isActive);
      toast.success(
        updated.isActive
          ? getTranslation(lang, 'branches.activatedToast')
          : getTranslation(lang, 'branches.deactivatedToast')
      );
      await loadData();
      onBranchSaved?.();
    } catch (err) {
      toast.error(formatBranchErrorMessage(err, lang));
    } finally {
      setTogglingId(null);
    }
  };

  const openAssignUsersModal = async (branch: BranchRecord) => {
    setAssigningBranch(branch);
    setSelectedUserIds([]);
    setAssignError(null);
    setIsLoadingUsers(true);
    try {
      const ids = await fetchBranchUserIds(branch.id);
      setSelectedUserIds(Array.isArray(ids) ? ids : []);
    } catch (err) {
      setAssignError(formatBranchErrorMessage(err, lang));
    } finally {
      setIsLoadingUsers(false);
    }
  };

  const handleToggleUser = (userId: string) => {
    setSelectedUserIds((prev) =>
      prev.includes(userId) ? prev.filter((id) => id !== userId) : [...prev, userId]
    );
  };

  const handleSaveUsers = async () => {
    if (!assigningBranch) return;
    setIsSavingUsers(true);
    setAssignError(null);
    try {
      await setBranchUserIds(assigningBranch.id, selectedUserIds);
      toast.success(getTranslation(lang, 'branches.usersSavedToast'));
      setAssigningBranch(null);
      await loadData();
      onBranchSaved?.();
    } catch (err) {
      setAssignError(formatBranchErrorMessage(err, lang));
    } finally {
      setIsSavingUsers(false);
    }
  };

  const handleToggleRealWhBranchDraft = (warehouseId: string, branchId: string) => {
    setWhLinksDraft((prev) => {
      const current = prev[warehouseId] || [];
      const next = current.includes(branchId)
        ? current.filter((id) => id !== branchId)
        : [...current, branchId];
      return { ...prev, [warehouseId]: next };
    });
  };

  const handleSaveRealWhLinks = async (warehouseId: string) => {
    setSavingWhLinksId(warehouseId);
    try {
      const selected = whLinksDraft[warehouseId] || [];
      await setWarehouseBranches(warehouseId, selected);
      toast.success(getTranslation(lang, 'branches.warehouseLinksSavedToast'));
      await loadData();
      onBranchSaved?.();
    } catch (err) {
      toast.error(formatBranchErrorMessage(err, lang));
    } finally {
      setSavingWhLinksId(null);
    }
  };

  const openCreateRealWhModal = () => {
    setRealWhName('');
    setRealWhCode('');
    setRealWhLocation('');
    setRealWhLinkedBranchIds([]);
    setRealWhError(null);
    setIsRealWhModalOpen(true);
  };

  const handleCreateRealWhSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setRealWhError(null);
    if (!realWhName.trim()) {
      setRealWhError(getTranslation(lang, 'errors.ERR.INVENTORY.ERR_WAREHOUSE_NAME_REQUIRED'));
      return;
    }
    setIsSavingRealWh(true);
    try {
      await createRealWarehouse({
        name: realWhName.trim(),
        code: realWhCode.trim() || null,
        location: realWhLocation.trim() || null,
        type: 'WAREHOUSE',
        linkedBranchIds: realWhLinkedBranchIds,
      });
      toast.success(getTranslation(lang, 'branches.realWarehouseCreatedToast'));
      setIsRealWhModalOpen(false);
      await loadData();
      onBranchSaved?.();
    } catch (err) {
      setRealWhError(formatBranchErrorMessage(err, lang));
    } finally {
      setIsSavingRealWh(false);
    }
  };

  const realWarehouses = warehouses.filter((w) => !w.isStoreInternal && w.isActive !== false);
  const isLimitReached = Boolean(quota && !quota.canCreateMore);
  const canEditBranches =
    !currentUser ||
    currentUser.role === 'SuperAdmin' ||
    (currentUser.permissions || []).includes('system.settings.manage');

  return (
    <div className="space-y-5">
      {/* Header + Plan Quota Card */}
      <div className="bg-card border border-border rounded-xl p-5 shadow-sm flex flex-wrap items-center justify-between gap-4">
        <div className="flex items-start gap-3">
          <div className="w-10 h-10 rounded-xl bg-primary/10 text-primary flex items-center justify-center shrink-0">
            <Building2 size={20} />
          </div>
          <div>
            <h3 className="text-base font-bold text-foreground m-0">
              {getTranslation(lang, 'branches.title')}
            </h3>
            <p className="text-xs text-muted-foreground mt-1 m-0">
              {getTranslation(lang, 'branches.subtitle')}
            </p>
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-3">
          {quota && (
            <div className="inline-flex items-center gap-2 px-3 py-1.5 rounded-lg border border-border bg-muted/40 text-xs font-bold">
              <span className="text-muted-foreground">{getTranslation(lang, 'branches.planQuotaLabel')}:</span>
              <span className="tabular-nums text-foreground" dir="ltr">
                {formatLatinNumber(quota.currentCount)} /{' '}
                {quota.maxAllowed !== null ? formatLatinNumber(quota.maxAllowed) : getTranslation(lang, 'branches.unlimited')}
              </span>
              <span className="px-2 py-0.5 rounded-full bg-primary/10 text-primary text-[10px]">
                {quota.currentPlan}
              </span>
            </div>
          )}

          <button
            type="button"
            onClick={() => void loadData()}
            disabled={isLoading}
            className="inline-flex items-center gap-1.5 h-9 px-3 rounded-lg border border-border bg-background hover:bg-muted text-xs font-semibold text-foreground transition-colors"
          >
            <RefreshCw size={14} className={isLoading ? 'animate-spin' : ''} />
            <span>{getTranslation(lang, 'branches.refreshBtn')}</span>
          </button>

          {canEditBranches && (
            <Button
              type="button"
              onClick={openCreateModal}
              className="h-9 px-4 text-xs font-bold gap-1.5"
            >
              {isLimitReached ? <Crown size={14} /> : <Plus size={14} />}
              <span>
                {isLimitReached
                  ? getTranslation(lang, 'branches.upgradeToAddBtn')
                  : getTranslation(lang, 'branches.addBranchBtn')}
              </span>
            </Button>
          )}
        </div>
      </div>

      {/* Plan Limit Reached Banner */}
      {isLimitReached && quota && (
        <div className="bg-amber-500/10 border border-amber-500/30 rounded-xl p-4 flex flex-wrap items-center justify-between gap-3">
          <div className="flex items-center gap-2.5 text-xs font-semibold text-amber-800 dark:text-amber-200">
            <Crown size={18} className="text-amber-600 dark:text-amber-400 shrink-0" />
            <span>
              {getTranslation(lang, 'branches.planLimitBanner')
                .replace('{plan}', quota.currentPlan)
                .replace('{max}', String(quota.maxAllowed ?? 1))}
            </span>
          </div>
          <Button
            type="button"
            variant="outline"
            onClick={() =>
              openUpgradeModal(
                (quota.requiredPlan as any) || 'Enterprise',
                'ERR_PLAN_BRANCH_LIMIT_REACHED',
                { current: quota.currentCount, max: quota.maxAllowed ?? undefined }
              )
            }
            className="h-8 px-3 text-xs font-bold border-amber-500/40 text-amber-700 dark:text-amber-300"
          >
            {getTranslation(lang, 'branches.upgradeNowBtn')}
          </Button>
        </div>
      )}

      {/* Load Error */}
      {loadError && (
        <div className="bg-destructive/10 border border-destructive/30 text-destructive rounded-xl p-4 flex items-center gap-2 text-xs font-semibold">
          <ShieldAlert size={16} className="shrink-0" />
          <span>{loadError}</span>
        </div>
      )}

      {/* Branches Grid */}
      {isLoading ? (
        <div className="bg-card border border-border rounded-xl p-10 flex items-center justify-center gap-2 text-xs text-muted-foreground">
          <Loader2 size={18} className="animate-spin text-primary" />
          <span>{getTranslation(lang, 'branches.loadingLabel')}</span>
        </div>
      ) : branches.length === 0 ? (
        <div className="bg-card border border-border rounded-xl p-10 text-center text-xs text-muted-foreground">
          {getTranslation(lang, 'branches.emptyState')}
        </div>
      ) : (
        <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
          {branches.map((branch) => (
            <div
              key={branch.id}
              className={`bg-card border rounded-xl p-5 shadow-sm flex flex-col justify-between gap-4 transition-colors ${
                branch.isActive ? 'border-border' : 'border-border/60 opacity-75'
              }`}
            >
              <div className="space-y-3">
                <div className="flex items-start justify-between gap-2">
                  <div className="flex items-center gap-2.5 min-w-0">
                    <span
                      className="px-2 py-1 rounded-lg bg-primary/10 text-primary font-mono text-xs font-extrabold shrink-0"
                      dir="ltr"
                    >
                      {branch.code}
                    </span>
                    <div className="min-w-0">
                      <h4 className="text-sm font-bold text-foreground truncate m-0" dir="auto">
                        {branch.name}
                      </h4>
                      <div className="flex flex-wrap items-center gap-2 mt-1 text-[11px] text-muted-foreground">
                        {branch.city && (
                          <span className="inline-flex items-center gap-1">
                            <MapPin size={11} />
                            <span>{branch.city}</span>
                          </span>
                        )}
                        {branch.phone && (
                          <span className="inline-flex items-center gap-1" dir="ltr">
                            <Phone size={11} />
                            <span>{branch.phone}</span>
                          </span>
                        )}
                      </div>
                    </div>
                  </div>

                  <div className="flex items-center gap-1.5 shrink-0">
                    {branch.isMainBranch && (
                      <span className="px-2 py-0.5 rounded-full bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 border border-emerald-500/20 text-[10px] font-bold">
                        {getTranslation(lang, 'branches.mainBadge')}
                      </span>
                    )}
                    <span
                      className={`px-2 py-0.5 rounded-full text-[10px] font-bold border ${
                        branch.isActive
                          ? 'bg-sky-500/10 text-sky-700 dark:text-sky-300 border-sky-500/20'
                          : 'bg-muted text-muted-foreground border-border'
                      }`}
                    >
                      {branch.isActive
                        ? getTranslation(lang, 'branches.statusActive')
                        : getTranslation(lang, 'branches.statusInactive')}
                    </span>
                  </div>
                </div>

                {branch.address && (
                  <p className="text-xs text-muted-foreground m-0 truncate" dir="auto">
                    {branch.address}
                  </p>
                )}

                <div className="grid grid-cols-1 sm:grid-cols-3 gap-2 pt-2 border-t border-border/60 text-xs">
                  <div className="p-2 rounded-lg bg-muted/40 border border-border/50">
                    <div className="text-[10px] text-muted-foreground flex items-center gap-1">
                      <WarehouseIcon size={11} />
                      <span>{getTranslation(lang, 'branches.internalStoreLabel')}</span>
                    </div>
                    <div className="font-semibold text-foreground truncate mt-0.5" dir="auto">
                      {branch.internalWarehouseName || branch.defaultWarehouseName || getTranslation(lang, 'branches.notLinked')}
                    </div>
                    <div className="text-[10px] text-muted-foreground mt-0.5 flex flex-wrap items-center gap-1">
                      <span>{getTranslation(lang, 'branches.linkedCountLabel')}: {formatLatinNumber(branch.linkedWarehouseIds?.length || 0)}</span>
                      {branch.allowLinkedWarehouseSales && (
                        <span className="px-1.5 py-0.2 rounded bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 font-bold">
                          {getTranslation(lang, 'branches.posLinkedSalesOnBadge')}
                        </span>
                      )}
                    </div>
                  </div>

                  <div className="p-2 rounded-lg bg-muted/40 border border-border/50">
                    <div className="text-[10px] text-muted-foreground flex items-center gap-1">
                      <Vault size={11} />
                      <span>{getTranslation(lang, 'branches.defaultCashBoxLabel')}</span>
                    </div>
                    <div className="font-semibold text-foreground truncate mt-0.5" dir="auto">
                      {branch.defaultCashBoxName || getTranslation(lang, 'branches.notLinked')}
                    </div>
                  </div>

                  <div className="p-2 rounded-lg bg-muted/40 border border-border/50">
                    <div className="text-[10px] text-muted-foreground flex items-center gap-1">
                      <Users size={11} />
                      <span>{getTranslation(lang, 'branches.assignedStaffLabel')}</span>
                    </div>
                    <div className="font-semibold text-foreground tabular-nums mt-0.5">
                      {formatLatinNumber(branch.assignedUsersCount)}
                    </div>
                  </div>
                </div>
              </div>

              {canEditBranches && (
                <div className="flex flex-wrap items-center justify-end gap-2 pt-2 border-t border-border/60">
                  <button
                    type="button"
                    onClick={() => void openAssignUsersModal(branch)}
                    className="inline-flex items-center gap-1.5 h-8 px-2.5 rounded-lg border border-border bg-background hover:bg-muted text-xs font-semibold text-foreground transition-colors"
                  >
                    <Users size={13} />
                    <span>{getTranslation(lang, 'branches.assignUsersBtn')}</span>
                  </button>

                  <button
                    type="button"
                    onClick={() => setPaymentAccountsBranch(branch)}
                    className="inline-flex items-center gap-1.5 h-8 px-2.5 rounded-lg border border-border bg-background hover:bg-muted text-xs font-semibold text-foreground transition-colors"
                  >
                    <Wallet size={13} />
                    <span>{getTranslation(lang, 'branches.paymentAccountsBtn')}</span>
                    {(() => {
                      const linked = [
                        branch.cardAccountId,
                        branch.bankTransferAccountId,
                        branch.zainCashAccountId,
                        branch.qiCardAccountId,
                      ].filter(Boolean).length;
                      return (
                        <span
                          className={`inline-flex items-center px-1.5 rounded-full text-[10px] font-bold tabular-nums border ${
                            linked === 0
                              ? 'bg-amber-500/10 text-amber-600 dark:text-amber-400 border-amber-500/20'
                              : 'bg-primary/10 text-primary border-primary/20'
                          }`}
                          title={getTranslation(lang, 'branches.paymentAccountsConfiguredCount')
                            .replace('{count}', formatLatinNumber(linked))
                            .replace('{total}', formatLatinNumber(4))}
                        >
                          {formatLatinNumber(linked)}/{formatLatinNumber(4)}
                        </span>
                      );
                    })()}
                  </button>

                  <button
                    type="button"
                    onClick={() => openEditModal(branch)}
                    className="inline-flex items-center gap-1.5 h-8 px-2.5 rounded-lg border border-border bg-background hover:bg-muted text-xs font-semibold text-foreground transition-colors"
                  >
                    <Edit3 size={13} />
                    <span>{getTranslation(lang, 'branches.editBtn')}</span>
                  </button>

                  {!branch.isMainBranch && (
                    <button
                      type="button"
                      disabled={togglingId === branch.id}
                      onClick={() => void handleToggleStatus(branch)}
                      className={`inline-flex items-center gap-1.5 h-8 px-2.5 rounded-lg border text-xs font-semibold transition-colors ${
                        branch.isActive
                          ? 'border-destructive/30 text-destructive hover:bg-destructive/10'
                          : 'border-emerald-500/30 text-emerald-700 dark:text-emerald-300 hover:bg-emerald-500/10'
                      }`}
                    >
                      {togglingId === branch.id ? (
                        <Loader2 size={13} className="animate-spin" />
                      ) : (
                        <Power size={13} />
                      )}
                      <span>
                        {branch.isActive
                          ? getTranslation(lang, 'branches.deactivateBtn')
                          : getTranslation(lang, 'branches.activateBtn')}
                      </span>
                    </button>
                  )}
                </div>
              )}
            </div>
          ))}
        </div>
      )}

      {/* Standalone Real Warehouses & Multi-Branch Linking */}
      {!isLoading && (
        <div className="bg-card border border-border rounded-xl p-5 shadow-sm space-y-4">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div className="flex items-start gap-3">
              <div className="w-9 h-9 rounded-xl bg-sky-500/10 text-sky-600 dark:text-sky-400 flex items-center justify-center shrink-0">
                <WarehouseIcon size={18} />
              </div>
              <div>
                <h4 className="text-sm font-bold text-foreground m-0">
                  {getTranslation(lang, 'branches.realWarehousesSectionTitle')}
                </h4>
                <p className="text-xs text-muted-foreground mt-0.5 m-0">
                  {getTranslation(lang, 'branches.realWarehousesSectionSubtitle')}
                </p>
              </div>
            </div>

            {canEditBranches && (
              <Button
                type="button"
                variant="outline"
                onClick={openCreateRealWhModal}
                className="h-9 px-3.5 text-xs font-bold gap-1.5"
              >
                <Plus size={14} />
                <span>{getTranslation(lang, 'branches.addRealWarehouseBtn')}</span>
              </Button>
            )}
          </div>

          {realWarehouses.length === 0 ? (
            <div className="p-6 rounded-xl bg-muted/30 border border-dashed border-border text-center text-xs text-muted-foreground">
              {getTranslation(lang, 'branches.noRealWarehousesHint')}
            </div>
          ) : (
            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              {realWarehouses.map((wh) => {
                const draftBranchIds = whLinksDraft[wh.id] || [];
                const origIds = wh.linkedBranchIds || [];
                const isDirty =
                  draftBranchIds.length !== origIds.length ||
                  draftBranchIds.some((id) => !origIds.includes(id));

                return (
                  <div key={wh.id} className="rounded-xl border border-border bg-muted/20 p-4 space-y-3">
                    <div className="flex items-start justify-between gap-2">
                      <div className="flex items-center gap-2 min-w-0">
                        <span className="px-2 py-0.5 rounded-md bg-sky-500/10 text-sky-700 dark:text-sky-300 font-mono text-[11px] font-bold" dir="ltr">
                          {wh.code}
                        </span>
                        <div className="min-w-0">
                          <div className="text-sm font-bold text-foreground truncate" dir="auto">{wh.name}</div>
                          {wh.location && (
                            <div className="text-[11px] text-muted-foreground flex items-center gap-1 mt-0.5">
                              <MapPin size={10} />
                              <span>{wh.location}</span>
                            </div>
                          )}
                        </div>
                      </div>
                      <span className="px-2 py-0.5 rounded-full bg-slate-500/10 text-slate-700 dark:text-slate-300 text-[10px] font-bold shrink-0">
                        {getTranslation(lang, 'branches.realWarehouseBadge')}
                      </span>
                    </div>

                    <div className="space-y-1.5 pt-2 border-t border-border/60">
                      <div className="text-[11px] font-bold text-muted-foreground">
                        {getTranslation(lang, 'branches.linkedBranchesCheckLabel')}
                      </div>
                      <div className="flex flex-wrap gap-2">
                        {branches.filter((b) => b.isActive).map((b) => {
                          const checked = draftBranchIds.includes(b.id);
                          return (
                            <label
                              key={b.id}
                              className={`inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded-lg border text-xs font-semibold cursor-pointer transition-colors ${
                                checked
                                  ? 'bg-primary/10 border-primary/40 text-primary'
                                  : 'bg-background border-border text-foreground hover:bg-muted/40'
                              }`}
                            >
                              <input
                                type="checkbox"
                                checked={checked}
                                disabled={!canEditBranches}
                                onChange={() => handleToggleRealWhBranchDraft(wh.id, b.id)}
                                className="rounded border-border"
                              />
                              <span dir="ltr" className="font-mono text-[10px] opacity-80">{b.code}</span>
                              <span>{b.name}</span>
                            </label>
                          );
                        })}
                      </div>
                    </div>

                    {canEditBranches && (
                      <div className="flex justify-end pt-1">
                        <Button
                          type="button"
                          size="sm"
                          disabled={!isDirty || savingWhLinksId === wh.id}
                          onClick={() => void handleSaveRealWhLinks(wh.id)}
                          className="h-8 px-3 text-xs font-bold gap-1.5"
                        >
                          {savingWhLinksId === wh.id && <Loader2 size={12} className="animate-spin" />}
                          <span>{getTranslation(lang, 'branches.saveLinksBtn')}</span>
                        </Button>
                      </div>
                    )}
                  </div>
                );
              })}
            </div>
          )}
        </div>
      )}

      {/* Branch Payment Accounts Dialog */}
      {paymentAccountsBranch && (
        <BranchPaymentAccountsDialog
          lang={lang}
          branch={paymentAccountsBranch}
          accounts={cashBoxes}
          onClose={() => setPaymentAccountsBranch(null)}
          onSaved={(saved) => {
            setBranches((prev) =>
              prev.map((b) =>
                b.id === saved.branchId
                  ? {
                      ...b,
                      cardAccountId: saved.cardAccountId,
                      bankTransferAccountId: saved.bankTransferAccountId,
                      zainCashAccountId: saved.zainCashAccountId,
                      qiCardAccountId: saved.qiCardAccountId,
                    }
                  : b
              )
            );
            setPaymentAccountsBranch(null);
          }}
        />
      )}

      {/* Create / Edit Branch Modal */}
      {isFormOpen && (
        <ModalBackdropPortal>
          <div className="bg-card border border-border rounded-2xl shadow-2xl w-full max-w-lg overflow-hidden animate-in fade-in zoom-in-95 duration-150">
            <div className="px-5 py-4 border-b border-border flex items-center justify-between">
              <div className="flex items-center gap-2">
                <Building2 size={18} className="text-primary" />
                <h4 className="text-sm font-bold text-foreground m-0">
                  {editingBranch
                    ? getTranslation(lang, 'branches.editModalTitle')
                    : getTranslation(lang, 'branches.createModalTitle')}
                </h4>
              </div>
              <button
                type="button"
                onClick={() => setIsFormOpen(false)}
                className="p-1 rounded-lg text-muted-foreground hover:bg-muted"
              >
                <X size={16} />
              </button>
            </div>

            <form onSubmit={handleSaveBranch} className="p-5 space-y-4">
              {formError && (
                <div className="p-3 rounded-lg bg-destructive/10 border border-destructive/30 text-destructive text-xs font-semibold flex items-center gap-2">
                  <ShieldAlert size={15} className="shrink-0" />
                  <span>{formError}</span>
                </div>
              )}

              <div className="space-y-1.5">
                <Label className="text-xs font-semibold">{getTranslation(lang, 'branches.nameLabel')}</Label>
                <Input
                  value={name}
                  onChange={(e) => setName(e.target.value)}
                  placeholder={getTranslation(lang, 'branches.namePlaceholder')}
                  required
                />
              </div>

              <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                <div className="space-y-1.5">
                  <Label className="text-xs font-semibold">{getTranslation(lang, 'branches.cityLabel')}</Label>
                  <Input
                    value={city}
                    onChange={(e) => setCity(e.target.value)}
                    placeholder={getTranslation(lang, 'branches.cityPlaceholder')}
                  />
                </div>
                <div className="space-y-1.5">
                  <Label className="text-xs font-semibold">{getTranslation(lang, 'branches.phoneLabel')}</Label>
                  <Input
                    value={phone}
                    onChange={(e) => setPhone(e.target.value)}
                    dir="ltr"
                    placeholder="07XXXXXXXXX"
                  />
                </div>
              </div>

              <div className="space-y-1.5">
                <Label className="text-xs font-semibold">{getTranslation(lang, 'branches.addressLabel')}</Label>
                <Input
                  value={address}
                  onChange={(e) => setAddress(e.target.value)}
                  placeholder={getTranslation(lang, 'branches.addressPlaceholder')}
                />
              </div>

              <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                <div className="space-y-1.5">
                  <Label className="text-xs font-semibold">{getTranslation(lang, 'branches.defaultWarehouseLabel')}</Label>
                  <select
                    value={defaultWarehouseId}
                    onChange={(e) => setDefaultWarehouseId(e.target.value)}
                    className="w-full h-10 rounded-lg border border-border bg-background px-3 text-xs font-semibold text-foreground"
                  >
                    <option value="">{getTranslation(lang, 'branches.autoOrNoneOption')}</option>
                    {warehouses.map((w) => (
                      <option key={w.id} value={w.id}>
                        {w.code} — {w.name}
                      </option>
                    ))}
                  </select>
                </div>

                <div className="space-y-1.5">
                  <Label className="text-xs font-semibold">{getTranslation(lang, 'branches.defaultCashBoxLabel')}</Label>
                  <select
                    value={defaultCashBoxId}
                    onChange={(e) => setDefaultCashBoxId(e.target.value)}
                    className="w-full h-10 rounded-lg border border-border bg-background px-3 text-xs font-semibold text-foreground"
                  >
                    <option value="">{getTranslation(lang, 'branches.autoOrNoneOption')}</option>
                    {cashBoxes.map((cb) => (
                      <option key={cb.id} value={cb.id}>
                        {cb.code} — {cb.name} ({cb.currency})
                      </option>
                    ))}
                  </select>
                </div>
              </div>

              <div className="space-y-2.5 p-3 rounded-lg bg-muted/30 border border-border/60 text-xs">
                <label className="flex items-center gap-2 cursor-pointer font-semibold text-foreground">
                  <input
                    type="checkbox"
                    checked={allowLinkedWarehouseSales}
                    onChange={(e) => setAllowLinkedWarehouseSales(e.target.checked)}
                    className="rounded border-border"
                  />
                  <span>{getTranslation(lang, 'branches.allowLinkedSalesLabel')}</span>
                </label>

                {realWarehouses.length > 0 && (
                  <div className="space-y-1.5 pt-2 border-t border-border/50">
                    <div className="font-semibold text-muted-foreground">
                      {getTranslation(lang, 'branches.linkedWarehousesLabel')}
                    </div>
                    <div className="flex flex-wrap gap-2">
                      {realWarehouses.map((rw) => {
                        const checked = linkedWarehouseIds.includes(rw.id);
                        return (
                          <label
                            key={rw.id}
                            className={`inline-flex items-center gap-1.5 px-2.5 py-1 rounded-lg border cursor-pointer ${
                              checked
                                ? 'bg-primary/10 border-primary/40 text-primary font-bold'
                                : 'bg-background border-border text-foreground'
                            }`}
                          >
                            <input
                              type="checkbox"
                              checked={checked}
                              onChange={() =>
                                setLinkedWarehouseIds((prev) =>
                                  prev.includes(rw.id) ? prev.filter((id) => id !== rw.id) : [...prev, rw.id]
                                )
                              }
                              className="rounded border-border"
                            />
                            <span dir="ltr" className="font-mono text-[10px]">{rw.code}</span>
                            <span>{rw.name}</span>
                          </label>
                        );
                      })}
                    </div>
                  </div>
                )}
              </div>

              {!editingBranch && (
                <div className="space-y-2 p-3 rounded-lg bg-muted/40 border border-border/60 text-xs">
                  {!defaultWarehouseId && (
                    <label className="flex items-center gap-2 cursor-pointer font-semibold text-foreground">
                      <input
                        type="checkbox"
                        checked={createDefaultWarehouse}
                        onChange={(e) => setCreateDefaultWarehouse(e.target.checked)}
                        className="rounded border-border"
                      />
                      <span>{getTranslation(lang, 'branches.autoCreateWarehouseCheck')}</span>
                    </label>
                  )}
                  {!defaultCashBoxId && (
                    <label className="flex items-center gap-2 cursor-pointer font-semibold text-foreground">
                      <input
                        type="checkbox"
                        checked={createDefaultCashBox}
                        onChange={(e) => setCreateDefaultCashBox(e.target.checked)}
                        className="rounded border-border"
                      />
                      <span>{getTranslation(lang, 'branches.autoCreateCashBoxCheck')}</span>
                    </label>
                  )}
                </div>
              )}

              <div className="flex items-center justify-end gap-2 pt-3 border-t border-border">
                <Button type="button" variant="outline" onClick={() => setIsFormOpen(false)}>
                  {getTranslation(lang, 'branches.cancelBtn')}
                </Button>
                <Button type="submit" disabled={isSaving} className="gap-1.5">
                  {isSaving && <Loader2 size={14} className="animate-spin" />}
                  <span>
                    {editingBranch
                      ? getTranslation(lang, 'branches.saveChangesBtn')
                      : getTranslation(lang, 'branches.createBtn')}
                  </span>
                </Button>
              </div>
            </form>
          </div>
        </ModalBackdropPortal>
      )}

      {/* Assign Employees Modal */}
      {assigningBranch && (
        <ModalBackdropPortal>
          <div className="bg-card border border-border rounded-2xl shadow-2xl w-full max-w-md overflow-hidden animate-in fade-in zoom-in-95 duration-150">
            <div className="px-5 py-4 border-b border-border flex items-center justify-between">
              <div className="flex items-center gap-2 min-w-0">
                <Users size={18} className="text-primary shrink-0" />
                <h4 className="text-sm font-bold text-foreground truncate m-0" dir="auto">
                  {getTranslation(lang, 'branches.assignModalTitle')} — {assigningBranch.code}
                </h4>
              </div>
              <button
                type="button"
                onClick={() => setAssigningBranch(null)}
                className="p-1 rounded-lg text-muted-foreground hover:bg-muted"
              >
                <X size={16} />
              </button>
            </div>

            <div className="p-5 space-y-3">
              {assignError && (
                <div className="p-3 rounded-lg bg-destructive/10 border border-destructive/30 text-destructive text-xs font-semibold">
                  {assignError}
                </div>
              )}

              {isLoadingUsers ? (
                <div className="py-8 flex items-center justify-center gap-2 text-xs text-muted-foreground">
                  <Loader2 size={16} className="animate-spin text-primary" />
                  <span>{getTranslation(lang, 'branches.loadingLabel')}</span>
                </div>
              ) : staffList.length === 0 ? (
                <p className="text-xs text-muted-foreground text-center py-6 m-0">
                  {getTranslation(lang, 'branches.noStaffFound')}
                </p>
              ) : (
                <div className="max-h-[300px] overflow-y-auto space-y-1.5">
                  {staffList.map((u) => {
                    const isAllBranchesUser = u.role === 'SuperAdmin' || Boolean(u.allBranches);
                    const checked = isAllBranchesUser || selectedUserIds.includes(u.id);
                    return (
                      <label
                        key={u.id}
                        className={`flex items-center justify-between gap-2 p-2.5 rounded-lg border text-xs transition-colors ${
                          isAllBranchesUser
                            ? 'bg-muted/40 border-border/60 opacity-80 cursor-default'
                            : 'bg-background border-border hover:bg-muted/40 cursor-pointer'
                        }`}
                      >
                        <div className="flex items-center gap-2.5 min-w-0">
                          <input
                            type="checkbox"
                            checked={checked}
                            disabled={isAllBranchesUser}
                            onChange={() => handleToggleUser(u.id)}
                            className="rounded border-border"
                          />
                          <div className="min-w-0">
                            <div className="font-bold text-foreground truncate">{u.fullName}</div>
                            <div className="text-[11px] text-muted-foreground truncate" dir="ltr">
                              @{u.username} • {u.role}
                            </div>
                          </div>
                        </div>
                        {isAllBranchesUser && (
                          <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded-full bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 text-[10px] font-bold shrink-0">
                            <CheckCircle2 size={10} />
                            <span>{getTranslation(lang, 'branches.allBranchesBadge')}</span>
                          </span>
                        )}
                      </label>
                    );
                  })}
                </div>
              )}

              <div className="flex items-center justify-end gap-2 pt-3 border-t border-border">
                <Button type="button" variant="outline" onClick={() => setAssigningBranch(null)}>
                  {getTranslation(lang, 'branches.cancelBtn')}
                </Button>
                <Button
                  type="button"
                  disabled={isSavingUsers || isLoadingUsers}
                  onClick={() => void handleSaveUsers()}
                  className="gap-1.5"
                >
                  {isSavingUsers && <Loader2 size={14} className="animate-spin" />}
                  <span>{getTranslation(lang, 'branches.saveUsersBtn')}</span>
                </Button>
              </div>
            </div>
          </div>
        </ModalBackdropPortal>
      )}

      {/* Create Standalone Real Warehouse Modal */}
      {isRealWhModalOpen && (
        <ModalBackdropPortal>
          <div className="bg-card border border-border rounded-2xl shadow-2xl w-full max-w-md overflow-hidden animate-in fade-in zoom-in-95 duration-150">
            <div className="px-5 py-4 border-b border-border flex items-center justify-between">
              <div className="flex items-center gap-2">
                <WarehouseIcon size={18} className="text-sky-600 dark:text-sky-400" />
                <h4 className="text-sm font-bold text-foreground m-0">
                  {getTranslation(lang, 'branches.addRealWarehouseModalTitle')}
                </h4>
              </div>
              <button
                type="button"
                onClick={() => setIsRealWhModalOpen(false)}
                className="p-1 rounded-lg text-muted-foreground hover:bg-muted"
              >
                <X size={16} />
              </button>
            </div>

            <form onSubmit={handleCreateRealWhSubmit} className="p-5 space-y-4">
              {realWhError && (
                <div className="p-3 rounded-lg bg-destructive/10 border border-destructive/30 text-destructive text-xs font-semibold flex items-center gap-2">
                  <ShieldAlert size={15} className="shrink-0" />
                  <span>{realWhError}</span>
                </div>
              )}

              <div className="space-y-1.5">
                <Label className="text-xs font-semibold">{getTranslation(lang, 'branches.realWarehouseNameLabel')}</Label>
                <Input
                  value={realWhName}
                  onChange={(e) => setRealWhName(e.target.value)}
                  placeholder={getTranslation(lang, 'branches.realWarehouseNamePlaceholder')}
                  required
                />
              </div>

              <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                <div className="space-y-1.5">
                  <Label className="text-xs font-semibold">{getTranslation(lang, 'branches.realWarehouseCodeLabel')}</Label>
                  <Input
                    value={realWhCode}
                    onChange={(e) => setRealWhCode(e.target.value)}
                    dir="ltr"
                    placeholder="WH-MAIN-01"
                  />
                </div>
                <div className="space-y-1.5">
                  <Label className="text-xs font-semibold">{getTranslation(lang, 'branches.cityLabel')}</Label>
                  <Input
                    value={realWhLocation}
                    onChange={(e) => setRealWhLocation(e.target.value)}
                    placeholder={getTranslation(lang, 'branches.cityPlaceholder')}
                  />
                </div>
              </div>

              <div className="space-y-1.5">
                <Label className="text-xs font-semibold">{getTranslation(lang, 'branches.linkedBranchesCheckLabel')}</Label>
                <div className="flex flex-wrap gap-2 p-2.5 rounded-lg border border-border bg-muted/20">
                  {branches.filter((b) => b.isActive).map((b) => {
                    const checked = realWhLinkedBranchIds.includes(b.id);
                    return (
                      <label
                        key={b.id}
                        className={`inline-flex items-center gap-1.5 px-2.5 py-1 rounded-lg border text-xs font-semibold cursor-pointer ${
                          checked
                            ? 'bg-primary/10 border-primary/40 text-primary'
                            : 'bg-background border-border text-foreground'
                        }`}
                      >
                        <input
                          type="checkbox"
                          checked={checked}
                          onChange={() =>
                            setRealWhLinkedBranchIds((prev) =>
                              prev.includes(b.id) ? prev.filter((id) => id !== b.id) : [...prev, b.id]
                            )
                          }
                          className="rounded border-border"
                        />
                        <span dir="ltr" className="font-mono text-[10px]">{b.code}</span>
                        <span>{b.name}</span>
                      </label>
                    );
                  })}
                </div>
              </div>

              <div className="flex items-center justify-end gap-2 pt-3 border-t border-border">
                <Button type="button" variant="outline" onClick={() => setIsRealWhModalOpen(false)}>
                  {getTranslation(lang, 'branches.cancelBtn')}
                </Button>
                <Button type="submit" disabled={isSavingRealWh} className="gap-1.5">
                  {isSavingRealWh && <Loader2 size={14} className="animate-spin" />}
                  <span>{getTranslation(lang, 'branches.createBtn')}</span>
                </Button>
              </div>
            </form>
          </div>
        </ModalBackdropPortal>
      )}
    </div>
  );
}
