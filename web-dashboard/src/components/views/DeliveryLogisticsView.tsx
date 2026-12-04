import React, { useState, useEffect, useCallback, useMemo } from 'react';
import {
  Truck,
  MapPin,
  Phone,
  CheckCircle2,
  Search,
  UserCheck,
  Plus,
  Wallet,
  RotateCcw,
  Copy,
  RefreshCw,
  Settings,
  PauseCircle,
  Loader2,
  X,
  Package,
  ChevronDown,
  ChevronUp
} from '@/components/shared/icons';
import { ModalBackdropPortal } from '../ui/dialog';
import { useSettings } from '../../context/settings-context';
import { usePermissions } from '../../hooks/usePermissions';
import { UserProfile } from '../../types/rbac';
import { getTranslation } from '../../lib/i18n';
import { getTenantAuthHeaders } from '../../lib/api-client';
import { toLatinDigits, formatLatinDateTime } from '../../lib/formatters';
import {
  fetchDeliveryOverview,
  createDeliveryShipment,
  assignDeliveryShipment,
  updateDeliveryStatus,
  fetchDeliveryDrivers,
  fetchDeliveryProviders,
  upsertDeliveryProvider,
  fetchCodSettlements,
  settleDriverCod,
  type DeliveryOverviewResponseDto,
  type DeliveryShipmentDto,
  type DeliveryStatus,
  type DeliveryMode,
  type DeliveryFeeBearer,
  type DeliverySourceChannel,
  type DriverSummaryDto,
  type DeliveryProviderDto,
  type DriverCodSettlementDto
} from '../../services/deliveryService';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { Label } from '../ui/label';

interface DeliveryLogisticsViewProps {
  lang: 'en' | 'ar';
  currentUser?: UserProfile | null;
  showToast?: (msg: string) => void;
}

interface SimpleWarehouse {
  id: string;
  name: string;
}

interface SimpleCashBox {
  id: string;
  name: string;
  currency: string;
  currentBalance: number;
}

export default function DeliveryLogisticsView({ lang, currentUser, showToast }: DeliveryLogisticsViewProps) {
  const isAr = lang === 'ar';
  const { formatMoney } = useSettings();
  const { hasPermission } = usePermissions(currentUser);

  const canViewAll = hasPermission('delivery.orders.view_all');
  const canAssign = hasPermission('delivery.orders.assign');
  const canUpdateStatus = hasPermission('delivery.orders.update_status');
  const canSettleCod = hasPermission('delivery.cod.settle');
  const canManageProviders = hasPermission('delivery.providers.manage');

  const [overview, setOverview] = useState<DeliveryOverviewResponseDto | null>(null);
  const [drivers, setDrivers] = useState<DriverSummaryDto[]>([]);
  const [providers, setProviders] = useState<DeliveryProviderDto[]>([]);
  const [settlements, setSettlements] = useState<DriverCodSettlementDto[]>([]);
  const [warehouses, setWarehouses] = useState<SimpleWarehouse[]>([]);
  const [cashBoxes, setCashBoxes] = useState<SimpleCashBox[]>([]);

  const [isLoading, setIsLoading] = useState<boolean>(true);
  const [isMutating, setIsMutating] = useState<boolean>(false);
  const [errorBanner, setErrorBanner] = useState<string>('');
  const [localToast, setLocalToast] = useState<string>('');

  const [activeTab, setActiveTab] = useState<'shipments' | 'settlements'>('shipments');
  const [statusFilter, setStatusFilter] = useState<string>('ALL');
  const [modeFilter, setModeFilter] = useState<string>('ALL');
  const [searchQuery, setSearchQuery] = useState<string>('');

  // Modal states
  const [showCreateModal, setShowCreateModal] = useState<boolean>(false);
  const [assignTarget, setAssignTarget] = useState<DeliveryShipmentDto | null>(null);
  const [reasonModal, setReasonModal] = useState<{ shipment: DeliveryShipmentDto; targetStatus: 'postponed' | 'returned' } | null>(null);
  const [showSettleModal, setShowSettleModal] = useState<boolean>(false);
  const [showProvidersModal, setShowProvidersModal] = useState<boolean>(false);

  // Create shipment form state
  const [newWarehouseId, setNewWarehouseId] = useState<string>('');
  const [newChannel, setNewChannel] = useState<DeliverySourceChannel>('ONLINE_STORE');
  const [newOrderRef, setNewOrderRef] = useState<string>('');
  const [newMode, setNewMode] = useState<DeliveryMode>('INTERNAL_DRIVER');
  const [newDriverId, setNewDriverId] = useState<string>('');
  const [newProviderId, setNewProviderId] = useState<string>('');
  const [newCustomerName, setNewCustomerName] = useState<string>('');
  const [newPhone1, setNewPhone1] = useState<string>('');
  const [newPhone2, setNewPhone2] = useState<string>('');
  const [newGov, setNewGov] = useState<string>(() => getTranslation(lang, 'deliveryModule.defaultGovernorate'));
  const [newDistrict, setNewDistrict] = useState<string>('');
  const [newAddress, setNewAddress] = useState<string>('');
  const [newLandmark, setNewLandmark] = useState<string>('');
  const [newNotes, setNewNotes] = useState<string>('');
  const [newFee, setNewFee] = useState<string>('5000');
  const [newBearer, setNewBearer] = useState<DeliveryFeeBearer>('CUSTOMER');
  const [newCod, setNewCod] = useState<string>('0');
  const [newItemName, setNewItemName] = useState<string>('');
  const [newItemQty, setNewItemQty] = useState<string>('1');
  const [newItemPrice, setNewItemPrice] = useState<string>('0');

  // Assign modal state
  const [assignMode, setAssignMode] = useState<DeliveryMode>('INTERNAL_DRIVER');
  const [assignDriverId, setAssignDriverId] = useState<string>('');
  const [assignProviderId, setAssignProviderId] = useState<string>('');
  const [assignNotes, setAssignNotes] = useState<string>('');

  // Reason modal state
  const [reasonInput, setReasonInput] = useState<string>('');
  const [returnWhId, setReturnWhId] = useState<string>('');

  // Settlement modal state
  const [settleDriverId, setSettleDriverId] = useState<string>('');
  const [settleCashBoxId, setSettleCashBoxId] = useState<string>('');
  const [settleFeeDeducted, setSettleFeeDeducted] = useState<string>('0');
  const [settleNotes, setSettleNotes] = useState<string>('');

  // Provider config form state
  const [provPreset, setProvPreset] = useState<'AL_WASEET' | 'PRIME' | 'CUSTOM'>('AL_WASEET');
  const [provCode, setProvCode] = useState<string>('AL_WASEET');
  const [provName, setProvName] = useState<string>(() => getTranslation(lang, 'deliveryModule.presets.alWaseet'));
  const [provBaseUrl, setProvBaseUrl] = useState<string>('');
  const [provApiKey, setProvApiKey] = useState<string>('');
  const [provMerchantId, setProvMerchantId] = useState<string>('');
  const [provWebhookSecret, setProvWebhookSecret] = useState<string>('');
  const [provDefaultFee, setProvDefaultFee] = useState<string>('5000');
  const [provSandbox, setProvSandbox] = useState<boolean>(true);
  const [provActive, setProvActive] = useState<boolean>(true);
  const [provHasExistingKey, setProvHasExistingKey] = useState<boolean>(false);
  const [provHasExistingWebhook, setProvHasExistingWebhook] = useState<boolean>(false);
  const [showAdvancedProviderSettings, setShowAdvancedProviderSettings] = useState<boolean>(false);

  const notify = useCallback((msg: string) => {
    if (showToast) {
      showToast(msg);
      return;
    }
    setLocalToast(msg);
    setTimeout(() => setLocalToast(''), 3500);
  }, [showToast]);

  const loadData = useCallback(async () => {
    setIsLoading(true);
    setErrorBanner('');
    try {
      const overviewData = await fetchDeliveryOverview(lang, {
        status: statusFilter,
        deliveryMode: modeFilter,
        search: searchQuery
      });
      setOverview(overviewData);

      const tasks: Promise<void>[] = [];
      if (canAssign) {
        tasks.push(
          fetchDeliveryDrivers(lang).then(setDrivers),
          fetchDeliveryProviders(lang).then(setProviders),
          fetch('/api/warehouses', { headers: getTenantAuthHeaders() })
            .then(async (r) => {
              if (!r.ok) {
                throw new Error(getTranslation(lang, 'errors.COMMON.ERR_NETWORK'));
              }
              return r.json();
            })
            .then((rows) => {
              const list = Array.isArray(rows) ? rows : Array.isArray(rows?.data) ? rows.data : [];
              const mapped = list.map((w: any) => ({ id: String(w.id), name: String(w.name || w.nameAr || '') }));
              setWarehouses(mapped);
              if (mapped.length > 0) {
                setNewWarehouseId((prev) => prev || mapped[0].id);
              }
            })
        );
      }

      if (canSettleCod) {
        tasks.push(
          fetchCodSettlements(lang).then(setSettlements),
          fetch('/api/treasury/accounts?includeInactive=false', { headers: getTenantAuthHeaders() })
            .then(async (r) => {
              if (!r.ok) {
                throw new Error(getTranslation(lang, 'errors.COMMON.ERR_NETWORK'));
              }
              return r.json();
            })
            .then((rows) => {
              const list = Array.isArray(rows) ? rows : Array.isArray(rows?.data) ? rows.data : [];
              const mapped: SimpleCashBox[] = list.map((cb: any) => ({
                id: String(cb.id),
                name: String(cb.name || cb.code || ''),
                currency: String(cb.currency || 'IQD'),
                currentBalance: Number(cb.currentBalance || 0)
              }));
              setCashBoxes(mapped);
              if (mapped.length > 0) {
                setSettleCashBoxId((prev) => prev || mapped[0].id);
              }
            })
        );
      }

      const settledResults = await Promise.allSettled(tasks);
      const firstRejected = settledResults.find((r): r is PromiseRejectedResult => r.status === 'rejected');
      if (firstRejected) {
        const msg = firstRejected.reason instanceof Error
          ? firstRejected.reason.message
          : getTranslation(lang, 'errors.COMMON.ERR_NETWORK');
        setErrorBanner(msg);
      }
    } catch (err: any) {
      setErrorBanner(err?.message || getTranslation(lang, 'errors.COMMON.ERR_NETWORK'));
    } finally {
      setIsLoading(false);
    }
  }, [lang, statusFilter, modeFilter, searchQuery, canAssign, canSettleCod]);

  useEffect(() => {
    void loadData();
  }, [loadData]);

  useEffect(() => {
    const hasOpenModal = showCreateModal || Boolean(assignTarget) || Boolean(reasonModal) || showSettleModal || showProvidersModal;
    if (!hasOpenModal) return;
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return;
      setShowCreateModal(false);
      setAssignTarget(null);
      setReasonModal(null);
      setShowSettleModal(false);
      setShowProvidersModal(false);
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [showCreateModal, assignTarget, reasonModal, showSettleModal, showProvidersModal]);

  const shipments = useMemo(() => overview?.shipments || [], [overview?.shipments]);
  const isDriverOnly = overview?.isDriverView || !canViewAll;

  const unsettledForSelectedDriver = useMemo(() => {
    return shipments.filter(
      (s) =>
        s.status === 'delivered_collected' &&
        !s.codSettled &&
        (!settleDriverId || s.driverUserId === settleDriverId)
    );
  }, [shipments, settleDriverId]);

  const settleGrossTotal = useMemo(() => {
    return unsettledForSelectedDriver.reduce((sum, s) => sum + (s.codCollectedAmount > 0 ? s.codCollectedAmount : s.codAmount), 0);
  }, [unsettledForSelectedDriver]);

  const settleNetTotal = useMemo(() => {
    const fee = Math.max(0, Number(toLatinDigits(settleFeeDeducted || '0')) || 0);
    return Math.max(0, settleGrossTotal - fee);
  }, [settleGrossTotal, settleFeeDeducted]);

  const handleStatusTransition = async (shipmentId: string, nextStatus: DeliveryStatus, reason?: string, retWhId?: string) => {
    setIsMutating(true);
    setErrorBanner('');
    try {
      await updateDeliveryStatus(lang, shipmentId, {
        status: nextStatus,
        reason,
        notes: reason,
        returnWarehouseId: retWhId || undefined
      });
      notify(getTranslation(lang, `deliveryModule.statuses.${nextStatus}`));
      setReasonModal(null);
      setReasonInput('');
      await loadData();
    } catch (err: any) {
      setErrorBanner(err?.message || getTranslation(lang, 'errors.COMMON.ERR_UNKNOWN'));
    } finally {
      setIsMutating(false);
    }
  };

  const handleCopyTracking = async (code: string) => {
    try {
      await navigator.clipboard.writeText(code);
      notify(getTranslation(lang, 'deliveryModule.trackingCopied'));
    } catch {
      notify(code);
    }
  };

  const handleCreateShipment = async (e: React.FormEvent) => {
    e.preventDefault();
    setIsMutating(true);
    setErrorBanner('');
    try {
      const qty = Math.max(1, parseInt(toLatinDigits(newItemQty || '1'), 10) || 1);
      const price = Math.max(0, Number(toLatinDigits(newItemPrice || '0')) || 0);
      const fee = Math.max(0, Number(toLatinDigits(newFee || '0')) || 0);
      const cod = Math.max(0, Number(toLatinDigits(newCod || '0')) || 0);

      await createDeliveryShipment(lang, {
        warehouseId: newWarehouseId,
        sourceChannel: newChannel,
        sourceOrderReference: newOrderRef.trim() || undefined,
        deliveryMode: newMode,
        driverUserId: newMode === 'INTERNAL_DRIVER' && newDriverId ? newDriverId : null,
        providerId: newMode === 'EXTERNAL_PROVIDER' && newProviderId ? newProviderId : null,
        customerName: newCustomerName.trim(),
        primaryPhone: toLatinDigits(newPhone1.trim()),
        secondaryPhone: newPhone2.trim() ? toLatinDigits(newPhone2.trim()) : undefined,
        governorate: newGov.trim(),
        district: newDistrict.trim() || undefined,
        address: newAddress.trim(),
        nearestLandmark: newLandmark.trim() || undefined,
        deliveryNotes: newNotes.trim() || undefined,
        deliveryFee: fee,
        feeBearer: newBearer,
        codAmount: cod,
        items: newItemName.trim()
          ? [{ productName: newItemName.trim(), quantity: qty, unitPrice: price }]
          : [{ productName: getTranslation(lang, 'deliveryModule.defaultPackageName'), quantity: qty, unitPrice: price }]
      });

      setShowCreateModal(false);
      setNewCustomerName('');
      setNewPhone1('');
      setNewPhone2('');
      setNewAddress('');
      setNewLandmark('');
      setNewNotes('');
      setNewOrderRef('');
      setNewItemName('');
      notify(getTranslation(lang, 'deliveryModule.newShipment'));
      await loadData();
    } catch (err: any) {
      setErrorBanner(err?.message || getTranslation(lang, 'errors.DELIVERY.ERR_DELIVERY_CREATE_FAILED'));
    } finally {
      setIsMutating(false);
    }
  };

  const handleAssignSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!assignTarget) return;
    setIsMutating(true);
    setErrorBanner('');
    try {
      await assignDeliveryShipment(lang, assignTarget.id, {
        deliveryMode: assignMode,
        driverUserId: assignMode === 'INTERNAL_DRIVER' ? assignDriverId || null : null,
        providerId: assignMode === 'EXTERNAL_PROVIDER' ? assignProviderId || null : null,
        autoDispatch: true,
        notes: assignNotes.trim() || undefined
      });
      setAssignTarget(null);
      setAssignNotes('');
      notify(getTranslation(lang, 'deliveryModule.assignBtn'));
      await loadData();
    } catch (err: any) {
      setErrorBanner(err?.message || getTranslation(lang, 'errors.DELIVERY.ERR_DELIVERY_ASSIGN_FAILED'));
    } finally {
      setIsMutating(false);
    }
  };

  const handleSettleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (unsettledForSelectedDriver.length === 0) return;
    setIsMutating(true);
    setErrorBanner('');
    try {
      const feeDeducted = Math.max(0, Number(toLatinDigits(settleFeeDeducted || '0')) || 0);
      await settleDriverCod(lang, {
        driverUserId: settleDriverId || null,
        cashBoxId: settleCashBoxId,
        deliveryFeeDeducted: feeDeducted,
        notes: settleNotes.trim() || undefined,
        shipmentIds: unsettledForSelectedDriver.map((s) => s.id)
      });
      setShowSettleModal(false);
      setSettleFeeDeducted('0');
      setSettleNotes('');
      notify(getTranslation(lang, 'deliveryModule.settledBadge'));
      await loadData();
    } catch (err: any) {
      setErrorBanner(err?.message || getTranslation(lang, 'errors.DELIVERY.ERR_COD_SETTLEMENT_FAILED'));
    } finally {
      setIsMutating(false);
    }
  };

  const handleSaveProvider = async (e: React.FormEvent) => {
    e.preventDefault();
    setIsMutating(true);
    setErrorBanner('');
    try {
      await upsertDeliveryProvider(lang, {
        code: provCode.trim().toUpperCase(),
        name: provName.trim(),
        providerType: 'EXTERNAL',
        apiBaseUrl: provBaseUrl.trim() || null,
        apiKey: provApiKey.trim() || null,
        merchantId: provMerchantId.trim() || null,
        webhookSecret: provWebhookSecret.trim() || null,
        defaultFee: Math.max(0, Number(toLatinDigits(provDefaultFee || '0')) || 0),
        isSandbox: provSandbox,
        isActive: provActive
      });
      setProvApiKey('');
      setProvWebhookSecret('');
      setShowProvidersModal(false);
      notify(getTranslation(lang, 'deliveryModule.save'));
      await loadData();
    } catch (err: any) {
      setErrorBanner(err?.message || getTranslation(lang, 'errors.DELIVERY.ERR_DELIVERY_PROVIDER_INVALID'));
    } finally {
      setIsMutating(false);
    }
  };

  const getStatusBadgeStyle = (status: DeliveryStatus) => {
    switch (status) {
      case 'dispatched':
        return 'bg-amber-500/10 text-amber-700 dark:text-amber-300 border-amber-500/30';
      case 'delivered_collected':
        return 'bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 border-emerald-500/30';
      case 'postponed':
        return 'bg-blue-500/10 text-blue-700 dark:text-blue-300 border-blue-500/30';
      case 'returned':
        return 'bg-destructive/10 text-destructive border-destructive/30';
      default:
        return 'bg-muted text-muted-foreground border-border';
    }
  };

  return (
    <div className="view-content-wrapper fade-in space-y-5" dir={isAr ? 'rtl' : 'ltr'}>
      {localToast && (
        <div className="fixed bottom-6 start-6 z-50 flex items-center gap-2 rounded-xl border border-emerald-500/30 bg-card px-4 py-2.5 text-xs font-bold text-foreground shadow-lg">
          <CheckCircle2 size={16} className="text-emerald-600" />
          <span>{localToast}</span>
        </div>
      )}

      {errorBanner && (
        <div className="flex items-center justify-between gap-3 rounded-xl border border-destructive/40 bg-destructive/10 px-4 py-3 text-xs font-semibold text-destructive">
          <span>{errorBanner}</span>
          <button type="button" onClick={() => setErrorBanner('')} className="cursor-pointer opacity-70 hover:opacity-100">
            <X size={15} />
          </button>
        </div>
      )}

      {/* Header */}
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3 bg-card border border-border rounded-2xl p-4 shadow-xs">
        <div className="space-y-0.5">
          <h2 className="text-base font-extrabold text-foreground flex items-center gap-2 m-0">
            <Truck size={18} className="text-primary" />
            <span>{isDriverOnly ? getTranslation(lang, 'deliveryModule.driverTitle') : getTranslation(lang, 'deliveryModule.title')}</span>
          </h2>
          <p className="text-xs text-muted-foreground m-0">
            {isDriverOnly ? getTranslation(lang, 'deliveryModule.driverSubtitle') : getTranslation(lang, 'deliveryModule.subtitle')}
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Button type="button" variant="outline" size="sm" onClick={() => void loadData()} className="h-9 gap-1.5 text-xs">
            <RefreshCw size={14} className={isLoading ? 'animate-spin' : ''} />
            <span>{getTranslation(lang, 'deliveryModule.refresh')}</span>
          </Button>

          {canManageProviders && (
            <Button
              type="button"
              variant="outline"
              size="sm"
              onClick={() => {
                const defaultProv = providers.find((p) => p.code === 'AL_WASEET') || providers[0];
                if (defaultProv) {
                  setProvPreset(defaultProv.code === 'AL_WASEET' ? 'AL_WASEET' : defaultProv.code === 'PRIME' ? 'PRIME' : 'CUSTOM');
                  setProvCode(defaultProv.code);
                  setProvName(defaultProv.name);
                  setProvBaseUrl(defaultProv.apiBaseUrl || '');
                  setProvMerchantId(defaultProv.merchantId || '');
                  setProvDefaultFee(String(defaultProv.defaultFee || 0));
                  setProvSandbox(defaultProv.isSandbox);
                  setProvActive(defaultProv.isActive);
                  setProvHasExistingKey(Boolean(defaultProv.hasApiKey));
                  setProvHasExistingWebhook(Boolean(defaultProv.hasWebhookSecret));
                }
                setShowAdvancedProviderSettings(false);
                setShowProvidersModal(true);
              }}
              className="h-9 gap-1.5 text-xs"
            >
              <Settings size={14} />
              <span>{getTranslation(lang, 'deliveryModule.providersSettings')}</span>
            </Button>
          )}

          {canSettleCod && (
            <Button
              type="button"
              variant="outline"
              size="sm"
              onClick={() => {
                const firstUnsettledDriver = drivers.find((d) => d.unsettledCount > 0)?.userId || '';
                setSettleDriverId(firstUnsettledDriver);
                setShowSettleModal(true);
              }}
              className="h-9 gap-1.5 text-xs border-emerald-500/40 text-emerald-700 dark:text-emerald-300 hover:bg-emerald-500/10"
            >
              <Wallet size={14} />
              <span>{getTranslation(lang, 'deliveryModule.settleCod')}</span>
            </Button>
          )}

          {canAssign && (
            <Button type="button" size="sm" onClick={() => setShowCreateModal(true)} className="h-9 gap-1.5 text-xs font-bold bg-primary text-primary-foreground">
              <Plus size={14} />
              <span>{getTranslation(lang, 'deliveryModule.newShipment')}</span>
            </Button>
          )}
        </div>
      </div>

      {/* KPI Strip */}
      <div className="grid grid-cols-2 lg:grid-cols-5 gap-3">
        <div className="rounded-xl bg-card border border-border p-3.5 shadow-xs">
          <span className="text-[11px] font-semibold text-muted-foreground block">{getTranslation(lang, 'deliveryModule.kpiPending')}</span>
          <div className="text-xl font-black text-foreground mt-1 tabular-nums" dir="ltr">{overview?.pendingCount ?? 0}</div>
        </div>
        <div className="rounded-xl bg-card border border-border p-3.5 shadow-xs">
          <span className="text-[11px] font-semibold text-muted-foreground block">{getTranslation(lang, 'deliveryModule.kpiDispatched')}</span>
          <div className="text-xl font-black text-amber-600 mt-1 tabular-nums" dir="ltr">{overview?.dispatchedCount ?? 0}</div>
        </div>
        <div className="rounded-xl bg-card border border-border p-3.5 shadow-xs">
          <span className="text-[11px] font-semibold text-muted-foreground block">{getTranslation(lang, 'deliveryModule.kpiDelivered')}</span>
          <div className="text-xl font-black text-emerald-600 mt-1 tabular-nums" dir="ltr">{overview?.deliveredCollectedCount ?? 0}</div>
        </div>
        <div className="rounded-xl bg-card border border-border p-3.5 shadow-xs">
          <span className="text-[11px] font-semibold text-muted-foreground block">{getTranslation(lang, 'deliveryModule.kpiReturned')}</span>
          <div className="text-xl font-black text-destructive mt-1 tabular-nums" dir="ltr">{overview?.returnedCount ?? 0}</div>
        </div>
        <div className="col-span-2 lg:col-span-1 rounded-xl bg-card border border-border p-3.5 shadow-xs">
          <span className="text-[11px] font-semibold text-muted-foreground block">{getTranslation(lang, 'deliveryModule.kpiUnsettledCod')}</span>
          <div className="text-lg font-black text-primary font-mono mt-1 tabular-nums" dir="ltr">
            {formatMoney(overview?.unsettledDriverCodTotal ?? 0)}
          </div>
        </div>
      </div>

      {/* Tab Switcher + Toolbar */}
      <div className="flex flex-col md:flex-row md:items-center justify-between gap-3 bg-card border border-border rounded-2xl p-3.5">
        <div className="flex flex-wrap items-center gap-2">
          {canSettleCod && (
            <div className="inline-flex rounded-lg bg-muted p-0.5 border border-border/60 me-2">
              <button
                type="button"
                onClick={() => setActiveTab('shipments')}
                className={`px-3 py-1.5 rounded-md text-xs font-bold cursor-pointer ${activeTab === 'shipments' ? 'bg-background text-foreground shadow-2xs' : 'text-muted-foreground'}`}
              >
                {getTranslation(lang, 'deliveryModule.shipmentsTab')}
              </button>
              <button
                type="button"
                onClick={() => setActiveTab('settlements')}
                className={`px-3 py-1.5 rounded-md text-xs font-bold cursor-pointer ${activeTab === 'settlements' ? 'bg-background text-foreground shadow-2xs' : 'text-muted-foreground'}`}
              >
                {getTranslation(lang, 'deliveryModule.settlementsTab')}
              </button>
            </div>
          )}

          {activeTab === 'shipments' && (
            <div className="flex flex-wrap items-center gap-1.5">
              {(['ALL', 'pending_preparation', 'dispatched', 'delivered_collected', 'postponed', 'returned'] as const).map((st) => (
                <button
                  key={st}
                  type="button"
                  onClick={() => setStatusFilter(st)}
                  className={`px-3 py-1.5 rounded-full text-xs font-semibold border cursor-pointer transition-colors ${
                    statusFilter === st
                      ? 'bg-primary text-primary-foreground border-primary'
                      : 'bg-background text-muted-foreground border-border hover:text-foreground'
                  }`}
                >
                  {st === 'ALL' ? getTranslation(lang, 'deliveryModule.all') : getTranslation(lang, `deliveryModule.statuses.${st}`)}
                </button>
              ))}
            </div>
          )}
        </div>

        {activeTab === 'shipments' && (
          <div className="flex flex-wrap items-center gap-2">
            {!isDriverOnly && (
              <select
                value={modeFilter}
                onChange={(e) => setModeFilter(e.target.value)}
                className="h-9 rounded-lg border border-border bg-background px-2.5 text-xs text-foreground"
              >
                <option value="ALL">{getTranslation(lang, 'deliveryModule.allModes')}</option>
                <option value="INTERNAL_DRIVER">{getTranslation(lang, 'deliveryModule.internalDriver')}</option>
                <option value="EXTERNAL_PROVIDER">{getTranslation(lang, 'deliveryModule.externalProvider')}</option>
              </select>
            )}

            <div className="relative min-w-[230px]">
              <Search size={14} className="absolute top-1/2 -translate-y-1/2 start-3 text-muted-foreground pointer-events-none" />
              <Input
                value={searchQuery}
                onChange={(e) => setSearchQuery(toLatinDigits(e.target.value))}
                placeholder={getTranslation(lang, 'deliveryModule.searchPlaceholder')}
                className="h-9 ps-8 text-xs"
              />
            </div>
          </div>
        )}
      </div>

      {/* Main Content */}
      {isLoading && !overview ? (
        <div className="flex items-center justify-center py-16 bg-card border border-border rounded-2xl text-muted-foreground gap-2 text-xs">
          <Loader2 size={18} className="animate-spin text-primary" />
          <span>{getTranslation(lang, 'deliveryModule.loadingShipments')}</span>
        </div>
      ) : activeTab === 'settlements' ? (
        <div className="bg-card border border-border rounded-2xl overflow-hidden shadow-xs">
          <div className="overflow-x-auto">
            <table className="w-full text-xs border-collapse">
              <thead>
                <tr className="bg-muted/40 border-b border-border text-muted-foreground font-bold">
                  <th className="py-3 px-4 text-start">#</th>
                  <th className="py-3 px-4 text-start">{getTranslation(lang, 'deliveryModule.selectDriver')}</th>
                  <th className="py-3 px-4 text-start">{getTranslation(lang, 'deliveryModule.selectCashBox')}</th>
                  <th className="py-3 px-4 text-end">{getTranslation(lang, 'deliveryModule.codAmount')}</th>
                  <th className="py-3 px-4 text-end">{getTranslation(lang, 'deliveryModule.feeDeducted')}</th>
                  <th className="py-3 px-4 text-end">{getTranslation(lang, 'deliveryModule.netToCashBox')}</th>
                  <th className="py-3 px-4 text-end">{getTranslation(lang, 'deliveryModule.dateLabel')}</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border/60">
                {settlements.length === 0 ? (
                  <tr>
                    <td colSpan={7} className="py-12 text-center text-muted-foreground">
                      {getTranslation(lang, 'deliveryModule.emptyTitle')}
                    </td>
                  </tr>
                ) : (
                  settlements.map((stl) => (
                    <tr key={stl.id} className="hover:bg-muted/20">
                      <td className="py-3 px-4 font-mono font-bold text-primary" dir="ltr">{stl.settlementNumber}</td>
                      <td className="py-3 px-4 font-semibold text-foreground">{stl.driverName || stl.providerName || '—'}</td>
                      <td className="py-3 px-4 text-muted-foreground">{stl.cashBoxName || '—'}</td>
                      <td className="py-3 px-4 text-end font-mono tabular-nums" dir="ltr">{formatMoney(stl.grossCodAmount)}</td>
                      <td className="py-3 px-4 text-end font-mono tabular-nums text-amber-600" dir="ltr">{formatMoney(stl.deliveryFeeDeducted)}</td>
                      <td className="py-3 px-4 text-end font-mono font-bold text-emerald-600 tabular-nums" dir="ltr">{formatMoney(stl.netSettledAmount)}</td>
                      <td className="py-3 px-4 text-end font-mono text-muted-foreground tabular-nums" dir="ltr">
                        {formatLatinDateTime(stl.settledAtUtc)}
                      </td>
                    </tr>
                  ))
                )}
              </tbody>
            </table>
          </div>
        </div>
      ) : shipments.length === 0 ? (
        <div className="text-center py-16 px-4 bg-card border border-dashed border-border rounded-2xl text-muted-foreground">
          <Truck size={36} className="mx-auto mb-3 opacity-60" />
          <h4 className="text-sm font-bold text-foreground mb-1">{getTranslation(lang, 'deliveryModule.emptyTitle')}</h4>
          <p className="text-xs m-0">{getTranslation(lang, 'deliveryModule.emptySubtitle')}</p>
        </div>
      ) : (
        <div className="grid grid-cols-1 md:grid-cols-2 xl:grid-cols-3 gap-4">
          {shipments.map((s) => (
            <div key={s.id} className="bg-card border border-border rounded-2xl p-4 shadow-xs flex flex-col justify-between gap-3">
              {/* Top Row */}
              <div className="flex items-start justify-between gap-2">
                <div>
                  <div className="flex items-center gap-2">
                    <span className="font-mono text-xs font-extrabold text-primary" dir="ltr">{s.shipmentNumber}</span>
                    {s.invoiceNumber && (
                      <span className="font-mono text-[11px] px-1.5 py-0.5 rounded bg-muted text-muted-foreground" dir="ltr">
                        {s.invoiceNumber}
                      </span>
                    )}
                  </div>
                  <div className="text-[11px] text-muted-foreground mt-0.5 flex items-center gap-1.5">
                    <span>{getTranslation(lang, `deliveryModule.channels.${s.sourceChannel}`, s.sourceChannel)}</span>
                    <span>•</span>
                    <span>{s.deliveryMode === 'EXTERNAL_PROVIDER' ? (s.providerName || s.providerCode || getTranslation(lang, 'deliveryModule.externalProvider')) : (s.driverName || getTranslation(lang, 'deliveryModule.internalDriver'))}</span>
                  </div>
                </div>

                <span className={`px-2.5 py-1 rounded-full text-[11px] font-bold border whitespace-nowrap ${getStatusBadgeStyle(s.status)}`}>
                  {getTranslation(lang, `deliveryModule.statuses.${s.status}`)}
                </span>
              </div>

              {/* Tracking Number if External */}
              {s.externalTrackingNumber && (
                <div className="flex items-center justify-between gap-2 rounded-lg bg-muted/40 border border-border/60 px-2.5 py-1.5 text-xs">
                  <span className="text-muted-foreground">{getTranslation(lang, 'deliveryModule.trackingNumber')}:</span>
                  <div className="flex items-center gap-1.5">
                    <span className="font-mono font-bold text-foreground" dir="ltr">{s.externalTrackingNumber}</span>
                    <button
                      type="button"
                      onClick={() => void handleCopyTracking(s.externalTrackingNumber!)}
                      title={getTranslation(lang, 'deliveryModule.copyTracking')}
                      className="text-primary hover:opacity-80 cursor-pointer"
                    >
                      <Copy size={13} />
                    </button>
                  </div>
                </div>
              )}

              {/* Recipient & Address */}
              <div className="space-y-1.5 text-xs">
                <div className="font-bold text-foreground text-sm">{s.customerName}</div>
                <div className="flex items-center gap-2 text-muted-foreground">
                  <Phone size={13} className="shrink-0 text-primary" />
                  <span className="font-mono font-semibold text-foreground" dir="ltr">{s.primaryPhone}</span>
                  {s.secondaryPhone && (
                    <span className="font-mono text-[11px]" dir="ltr">/ {s.secondaryPhone}</span>
                  )}
                </div>
                <div className="flex items-start gap-2 text-muted-foreground">
                  <MapPin size={13} className="shrink-0 mt-0.5 text-amber-600" />
                  <span>
                    {s.governorate}{s.district ? ` — ${s.district}` : ''}: {s.address}
                    {s.nearestLandmark ? ` (${s.nearestLandmark})` : ''}
                  </span>
                </div>
                {s.items.length > 0 && (
                  <div className="flex items-start gap-2 text-muted-foreground pt-1">
                    <Package size={13} className="shrink-0 mt-0.5" />
                    <span className="line-clamp-2">
                      {s.items.map((it) => `${it.productName} × ${it.quantity}`).join(' • ')}
                    </span>
                  </div>
                )}
              </div>

              {/* COD & Fee Summary */}
              <div className="rounded-xl bg-muted/40 border border-border/70 p-2.5 flex items-center justify-between gap-2 text-xs">
                <div>
                  <span className="text-[11px] text-muted-foreground block">
                    {getTranslation(lang, 'deliveryModule.deliveryFee')} ({getTranslation(lang, `deliveryModule.feeBearers.${s.feeBearer}`)})
                  </span>
                  <span className="font-mono font-bold text-foreground tabular-nums" dir="ltr">
                    {formatMoney(s.deliveryFee)}
                  </span>
                </div>

                <div className="text-end">
                  <span className="text-[11px] text-muted-foreground block">{getTranslation(lang, 'deliveryModule.codAmount')}</span>
                  <span className="font-mono text-sm font-black text-emerald-600 tabular-nums" dir="ltr">
                    {formatMoney(s.codAmount)}
                  </span>
                </div>
              </div>

              {/* Custody / Return Badges */}
              {(s.status === 'delivered_collected' || s.stockReturned) && (
                <div className="flex flex-wrap items-center gap-1.5 text-[11px]">
                  {s.status === 'delivered_collected' && (
                    <span className={`px-2 py-0.5 rounded-full font-bold border ${s.codSettled ? 'bg-emerald-500/10 text-emerald-700 border-emerald-500/30' : 'bg-amber-500/10 text-amber-700 border-amber-500/30'}`}>
                      {s.codSettled ? getTranslation(lang, 'deliveryModule.settledBadge') : getTranslation(lang, 'deliveryModule.unsettledBadge')}
                    </span>
                  )}
                  {s.stockReturned && (
                    <span className="px-2 py-0.5 rounded-full font-bold border bg-blue-500/10 text-blue-700 border-blue-500/30">
                      {getTranslation(lang, 'deliveryModule.stockReturnedBadge')}
                    </span>
                  )}
                </div>
              )}

              {/* Actions */}
              {s.status !== 'delivered_collected' && s.status !== 'returned' && (
                <div className="flex flex-wrap gap-1.5 pt-1 border-t border-border/60">
                  {canAssign && s.status === 'pending_preparation' && (
                    <Button
                      type="button"
                      variant="outline"
                      size="sm"
                      onClick={() => {
                        setAssignTarget(s);
                        setAssignMode(s.deliveryMode);
                        setAssignDriverId(s.driverUserId || '');
                        setAssignProviderId(s.providerId || '');
                      }}
                      className="h-8 text-[11px] gap-1 flex-1"
                    >
                      <UserCheck size={13} />
                      <span>{getTranslation(lang, 'deliveryModule.assignBtn')}</span>
                    </Button>
                  )}

                  {canUpdateStatus && (s.status === 'pending_preparation' || s.status === 'postponed') && (
                    <Button
                      type="button"
                      size="sm"
                      disabled={isMutating}
                      onClick={() => void handleStatusTransition(s.id, 'dispatched')}
                      className="h-8 text-[11px] gap-1 flex-1 bg-amber-600 hover:bg-amber-700 text-white"
                    >
                      <Truck size={13} />
                      <span>{getTranslation(lang, 'deliveryModule.startDeliveryBtn')}</span>
                    </Button>
                  )}

                  {canUpdateStatus && (
                    <Button
                      type="button"
                      size="sm"
                      disabled={isMutating}
                      onClick={() => void handleStatusTransition(s.id, 'delivered_collected')}
                      className="h-8 text-[11px] gap-1 flex-1 bg-emerald-600 hover:bg-emerald-700 text-white"
                    >
                      <CheckCircle2 size={13} />
                      <span>{getTranslation(lang, 'deliveryModule.confirmDeliveredBtn')}</span>
                    </Button>
                  )}

                  {canUpdateStatus && (
                    <>
                      <Button
                        type="button"
                        variant="outline"
                        size="sm"
                        disabled={isMutating}
                        onClick={() => {
                          setReasonInput('');
                          setReasonModal({ shipment: s, targetStatus: 'postponed' });
                        }}
                        className="h-8 text-[11px] gap-1"
                      >
                        <PauseCircle size={13} />
                        <span>{getTranslation(lang, 'deliveryModule.postponeBtn')}</span>
                      </Button>

                      <Button
                        type="button"
                        variant="outline"
                        size="sm"
                        disabled={isMutating}
                        onClick={() => {
                          setReasonInput('');
                          setReturnWhId(s.returnWarehouseId || s.warehouseId);
                          setReasonModal({ shipment: s, targetStatus: 'returned' });
                        }}
                        className="h-8 text-[11px] gap-1 text-destructive border-destructive/30 hover:bg-destructive/10"
                      >
                        <RotateCcw size={13} />
                        <span>{getTranslation(lang, 'deliveryModule.returnStockBtn')}</span>
                      </Button>
                    </>
                  )}
                </div>
              )}
            </div>
          ))}
        </div>
      )}

      {/* Create Standalone Delivery Modal */}
      {showCreateModal && (
        <ModalBackdropPortal
          onClose={() => setShowCreateModal(false)}
          dir={isAr ? 'rtl' : 'ltr'}
          className="!bg-slate-950/50 dark:!bg-slate-950/70 backdrop-blur-sm !p-4 sm:!p-6"
        >
          <form onSubmit={handleCreateShipment} className="w-full max-w-2xl max-h-[90vh] flex flex-col overflow-hidden rounded-2xl bg-card border border-border shadow-2xl">
            <div className="shrink-0 flex items-center justify-between border-b border-border px-5 py-3.5 bg-muted/30">
              <h3 className="text-sm font-extrabold text-foreground m-0">{getTranslation(lang, 'deliveryModule.newShipment')}</h3>
              <button
                type="button"
                onClick={() => setShowCreateModal(false)}
                aria-label={getTranslation(lang, 'deliveryModule.close')}
                className="w-8 h-8 rounded-lg flex items-center justify-center text-muted-foreground hover:text-foreground hover:bg-muted/60 cursor-pointer transition-colors"
              >
                <X size={16} />
              </button>
            </div>

            <div className="overflow-y-auto flex-1 p-5 grid grid-cols-1 sm:grid-cols-2 gap-3.5 text-xs">
              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.warehouseLabel')}</Label>
                <select value={newWarehouseId} onChange={(e) => setNewWarehouseId(e.target.value)} className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs">
                  {warehouses.map((w) => (
                    <option key={w.id} value={w.id}>{w.name}</option>
                  ))}
                </select>
              </div>
              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.sourceChannelLabel')}</Label>
                <select value={newChannel} onChange={(e) => setNewChannel(e.target.value as DeliverySourceChannel)} className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs">
                  <option value="ONLINE_STORE">{getTranslation(lang, 'deliveryModule.channels.ONLINE_STORE')}</option>
                  <option value="INVOICE">{getTranslation(lang, 'deliveryModule.channels.INVOICE')}</option>
                  <option value="POS">{getTranslation(lang, 'deliveryModule.channels.POS')}</option>
                </select>
              </div>
              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.customerName')} *</Label>
                <Input required value={newCustomerName} onChange={(e) => setNewCustomerName(e.target.value)} className="h-9 text-xs" />
              </div>
              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.primaryPhone')} *</Label>
                <Input required dir="ltr" value={newPhone1} onChange={(e) => setNewPhone1(toLatinDigits(e.target.value))} className="h-9 text-xs font-mono tabular-nums" />
              </div>
              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.governorate')} *</Label>
                <Input required value={newGov} onChange={(e) => setNewGov(e.target.value)} className="h-9 text-xs" />
              </div>
              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.district')}</Label>
                <Input value={newDistrict} onChange={(e) => setNewDistrict(e.target.value)} className="h-9 text-xs" />
              </div>
              <div className="sm:col-span-2">
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.address')} *</Label>
                <Input required value={newAddress} onChange={(e) => setNewAddress(e.target.value)} className="h-9 text-xs" />
              </div>
              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.deliveryModeLabel')}</Label>
                <select value={newMode} onChange={(e) => setNewMode(e.target.value as DeliveryMode)} className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs">
                  <option value="INTERNAL_DRIVER">{getTranslation(lang, 'deliveryModule.internalDriver')}</option>
                  <option value="EXTERNAL_PROVIDER">{getTranslation(lang, 'deliveryModule.externalProvider')}</option>
                </select>
              </div>
              <div>
                {newMode === 'INTERNAL_DRIVER' ? (
                  <>
                    <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.selectDriver')}</Label>
                    <select value={newDriverId} onChange={(e) => setNewDriverId(e.target.value)} className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs">
                      <option value="">{getTranslation(lang, 'deliveryModule.statuses.pending_preparation')}</option>
                      {drivers.map((d) => (
                        <option key={d.userId} value={d.userId}>{d.fullName}</option>
                      ))}
                    </select>
                  </>
                ) : (
                  <>
                    <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.selectProvider')} *</Label>
                    <select required value={newProviderId} onChange={(e) => setNewProviderId(e.target.value)} className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs">
                      <option value="">{getTranslation(lang, 'deliveryModule.selectProvider')}</option>
                      {providers.filter((p) => p.isActive).map((p) => (
                        <option key={p.id} value={p.id}>{p.name}</option>
                      ))}
                    </select>
                  </>
                )}
              </div>
              <div className="grid grid-cols-2 gap-2.5">
                <div>
                  <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.deliveryFee')}</Label>
                  <Input type="number" min={0} dir="ltr" value={newFee} onChange={(e) => setNewFee(toLatinDigits(e.target.value))} className="h-9 text-xs font-mono tabular-nums" />
                </div>
                <div>
                  <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.feeBearer')}</Label>
                  <select value={newBearer} onChange={(e) => setNewBearer(e.target.value as DeliveryFeeBearer)} className="w-full h-9 rounded-lg border border-border bg-background px-2 text-xs">
                    <option value="CUSTOMER">{getTranslation(lang, 'deliveryModule.feeBearers.CUSTOMER')}</option>
                    <option value="FREE">{getTranslation(lang, 'deliveryModule.feeBearers.FREE')}</option>
                    <option value="MERCHANT">{getTranslation(lang, 'deliveryModule.feeBearers.MERCHANT')}</option>
                  </select>
                </div>
              </div>
              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.codAmount')}</Label>
                <Input type="number" min={0} dir="ltr" value={newCod} onChange={(e) => setNewCod(toLatinDigits(e.target.value))} className="h-9 text-xs font-mono tabular-nums" />
              </div>

              <div className="sm:col-span-2 grid grid-cols-1 sm:grid-cols-12 gap-3 items-end pt-1 border-t border-border/60">
                <div className="sm:col-span-6">
                  <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.itemDescription')}</Label>
                  <Input value={newItemName} onChange={(e) => setNewItemName(e.target.value)} className="h-9 text-xs" />
                </div>
                <div className="sm:col-span-3">
                  <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.itemQty')}</Label>
                  <Input type="number" min={1} dir="ltr" value={newItemQty} onChange={(e) => setNewItemQty(toLatinDigits(e.target.value))} className="h-9 text-xs font-mono tabular-nums" />
                </div>
                <div className="sm:col-span-3">
                  <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.itemValue')}</Label>
                  <Input type="number" min={0} dir="ltr" value={newItemPrice} onChange={(e) => setNewItemPrice(toLatinDigits(e.target.value))} className="h-9 text-xs font-mono tabular-nums" />
                </div>
              </div>
            </div>

            <div className="shrink-0 flex justify-end gap-2 px-5 py-3.5 border-t border-border bg-muted/20">
              <Button type="button" variant="outline" size="sm" onClick={() => setShowCreateModal(false)}>
                {getTranslation(lang, 'deliveryModule.cancel')}
              </Button>
              <Button type="submit" size="sm" disabled={isMutating} className="bg-primary text-primary-foreground">
                {getTranslation(lang, 'deliveryModule.save')}
              </Button>
            </div>
          </form>
        </ModalBackdropPortal>
      )}

      {/* Assign Driver / External Provider Modal */}
      {assignTarget && (
        <ModalBackdropPortal
          onClose={() => setAssignTarget(null)}
          dir={isAr ? 'rtl' : 'ltr'}
          className="!bg-slate-950/50 dark:!bg-slate-950/70 backdrop-blur-sm !p-4 sm:!p-6"
        >
          <form onSubmit={handleAssignSubmit} className="w-full max-w-md max-h-[90vh] flex flex-col overflow-hidden rounded-2xl bg-card border border-border shadow-2xl">
            <div className="shrink-0 flex items-center justify-between border-b border-border px-5 py-3.5 bg-muted/30">
              <h3 className="text-sm font-extrabold text-foreground m-0">
                {getTranslation(lang, 'deliveryModule.assignBtn')} — <span className="font-mono" dir="ltr">{assignTarget.shipmentNumber}</span>
              </h3>
              <button
                type="button"
                onClick={() => setAssignTarget(null)}
                aria-label={getTranslation(lang, 'deliveryModule.close')}
                className="w-8 h-8 rounded-lg flex items-center justify-center text-muted-foreground hover:text-foreground hover:bg-muted/60 cursor-pointer transition-colors"
              >
                <X size={16} />
              </button>
            </div>

            <div className="overflow-y-auto flex-1 p-5 space-y-3 text-xs">
              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.deliveryHandlerLabel')}</Label>
                <select value={assignMode} onChange={(e) => setAssignMode(e.target.value as DeliveryMode)} className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs">
                  <option value="INTERNAL_DRIVER">{getTranslation(lang, 'deliveryModule.internalDriver')}</option>
                  <option value="EXTERNAL_PROVIDER">{getTranslation(lang, 'deliveryModule.externalProvider')}</option>
                </select>
              </div>

              {assignMode === 'INTERNAL_DRIVER' ? (
                <div>
                  <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.selectDriver')} *</Label>
                  <select required value={assignDriverId} onChange={(e) => setAssignDriverId(e.target.value)} className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs">
                    <option value="">{getTranslation(lang, 'deliveryModule.selectDriver')}</option>
                    {drivers.map((d) => (
                      <option key={d.userId} value={d.userId}>{d.fullName}</option>
                    ))}
                  </select>
                </div>
              ) : (
                <div>
                  <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.selectProvider')} *</Label>
                  <select required value={assignProviderId} onChange={(e) => setAssignProviderId(e.target.value)} className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs">
                    <option value="">{getTranslation(lang, 'deliveryModule.selectProvider')}</option>
                    {providers.filter((p) => p.isActive).map((p) => (
                      <option key={p.id} value={p.id}>{p.name}</option>
                    ))}
                  </select>
                </div>
              )}

              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.deliveryNotes')}</Label>
                <Input value={assignNotes} onChange={(e) => setAssignNotes(e.target.value)} className="h-9 text-xs" />
              </div>
            </div>

            <div className="shrink-0 flex justify-end gap-2 px-5 py-3.5 border-t border-border bg-muted/20">
              <Button type="button" variant="outline" size="sm" onClick={() => setAssignTarget(null)}>
                {getTranslation(lang, 'deliveryModule.cancel')}
              </Button>
              <Button type="submit" size="sm" disabled={isMutating} className="bg-primary text-primary-foreground">
                {getTranslation(lang, 'deliveryModule.save')}
              </Button>
            </div>
          </form>
        </ModalBackdropPortal>
      )}

      {/* Postpone / Return Stock Reason Modal */}
      {reasonModal && (
        <ModalBackdropPortal
          onClose={() => setReasonModal(null)}
          dir={isAr ? 'rtl' : 'ltr'}
          className="!bg-slate-950/50 dark:!bg-slate-950/70 backdrop-blur-sm !p-4 sm:!p-6"
        >
          <div className="w-full max-w-md max-h-[90vh] flex flex-col overflow-hidden rounded-2xl bg-card border border-border shadow-2xl">
            <div className="shrink-0 flex items-center justify-between border-b border-border px-5 py-3.5 bg-muted/30">
              <h3 className="text-sm font-extrabold text-foreground m-0">
                {getTranslation(lang, `deliveryModule.statuses.${reasonModal.targetStatus}`)}
              </h3>
              <button
                type="button"
                onClick={() => setReasonModal(null)}
                aria-label={getTranslation(lang, 'deliveryModule.close')}
                className="w-8 h-8 rounded-lg flex items-center justify-center text-muted-foreground hover:text-foreground hover:bg-muted/60 cursor-pointer transition-colors"
              >
                <X size={16} />
              </button>
            </div>

            <div className="overflow-y-auto flex-1 p-5 space-y-3 text-xs">
              {reasonModal.targetStatus === 'returned' && warehouses.length > 0 && (
                <div>
                  <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.returnWarehouseLabel')}</Label>
                  <select value={returnWhId} onChange={(e) => setReturnWhId(e.target.value)} className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs">
                    {warehouses.map((w) => (
                      <option key={w.id} value={w.id}>{w.name}</option>
                    ))}
                  </select>
                </div>
              )}

              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.reasonPrompt')}</Label>
                <Input value={reasonInput} onChange={(e) => setReasonInput(e.target.value)} className="h-9 text-xs" />
              </div>
            </div>

            <div className="shrink-0 flex justify-end gap-2 px-5 py-3.5 border-t border-border bg-muted/20">
              <Button type="button" variant="outline" size="sm" onClick={() => setReasonModal(null)}>
                {getTranslation(lang, 'deliveryModule.cancel')}
              </Button>
              <Button
                type="button"
                size="sm"
                disabled={isMutating}
                onClick={() => void handleStatusTransition(reasonModal.shipment.id, reasonModal.targetStatus, reasonInput.trim(), returnWhId)}
                className={reasonModal.targetStatus === 'returned' ? 'bg-destructive text-destructive-foreground' : 'bg-primary text-primary-foreground'}
              >
                {getTranslation(lang, 'deliveryModule.save')}
              </Button>
            </div>
          </div>
        </ModalBackdropPortal>
      )}

      {/* Settle Driver COD Modal */}
      {showSettleModal && (
        <ModalBackdropPortal
          onClose={() => setShowSettleModal(false)}
          dir={isAr ? 'rtl' : 'ltr'}
          className="!bg-slate-950/50 dark:!bg-slate-950/70 backdrop-blur-sm !p-4 sm:!p-6"
        >
          <form onSubmit={handleSettleSubmit} className="w-full max-w-md max-h-[90vh] flex flex-col overflow-hidden rounded-2xl bg-card border border-border shadow-2xl">
            <div className="shrink-0 flex items-center justify-between border-b border-border px-5 py-3.5 bg-muted/30">
              <h3 className="text-sm font-extrabold text-foreground m-0">{getTranslation(lang, 'deliveryModule.settleCod')}</h3>
              <button
                type="button"
                onClick={() => setShowSettleModal(false)}
                aria-label={getTranslation(lang, 'deliveryModule.close')}
                className="w-8 h-8 rounded-lg flex items-center justify-center text-muted-foreground hover:text-foreground hover:bg-muted/60 cursor-pointer transition-colors"
              >
                <X size={16} />
              </button>
            </div>

            <div className="overflow-y-auto flex-1 p-5 space-y-3 text-xs">
              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.selectDriver')}</Label>
                <select value={settleDriverId} onChange={(e) => setSettleDriverId(e.target.value)} className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs">
                  <option value="">{getTranslation(lang, 'deliveryModule.all')}</option>
                  {drivers.map((d) => (
                    <option key={d.userId} value={d.userId}>
                      {d.fullName} ({d.unsettledCount} — {formatMoney(d.unsettledCodAmount)})
                    </option>
                  ))}
                </select>
              </div>

              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.selectCashBox')} *</Label>
                <select required value={settleCashBoxId} onChange={(e) => setSettleCashBoxId(e.target.value)} className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs">
                  {cashBoxes.map((cb) => (
                    <option key={cb.id} value={cb.id}>{cb.name} ({formatMoney(cb.currentBalance)})</option>
                  ))}
                </select>
              </div>

              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.feeDeducted')}</Label>
                <Input type="number" min={0} dir="ltr" value={settleFeeDeducted} onChange={(e) => setSettleFeeDeducted(toLatinDigits(e.target.value))} className="h-9 text-xs font-mono tabular-nums" />
              </div>

              <div className="rounded-xl bg-muted/50 border border-border p-3 space-y-1">
                <div className="flex justify-between">
                  <span className="text-muted-foreground">{getTranslation(lang, 'deliveryModule.shipmentsTab')}:</span>
                  <span className="font-mono font-bold tabular-nums" dir="ltr">{unsettledForSelectedDriver.length}</span>
                </div>
                <div className="flex justify-between">
                  <span className="text-muted-foreground">{getTranslation(lang, 'deliveryModule.codAmount')}:</span>
                  <span className="font-mono font-bold tabular-nums" dir="ltr">{formatMoney(settleGrossTotal)}</span>
                </div>
                <div className="flex justify-between text-emerald-600 font-extrabold pt-1 border-t border-border/60">
                  <span>{getTranslation(lang, 'deliveryModule.netToCashBox')}:</span>
                  <span className="font-mono tabular-nums" dir="ltr">{formatMoney(settleNetTotal)}</span>
                </div>
              </div>

              <Input value={settleNotes} onChange={(e) => setSettleNotes(e.target.value)} placeholder={getTranslation(lang, 'deliveryModule.deliveryNotes')} className="h-9 text-xs" />
            </div>

            <div className="shrink-0 flex justify-end gap-2 px-5 py-3.5 border-t border-border bg-muted/20">
              <Button type="button" variant="outline" size="sm" onClick={() => setShowSettleModal(false)}>
                {getTranslation(lang, 'deliveryModule.cancel')}
              </Button>
              <Button type="submit" size="sm" disabled={isMutating || unsettledForSelectedDriver.length === 0} className="bg-emerald-600 hover:bg-emerald-700 text-white">
                {getTranslation(lang, 'deliveryModule.confirmSettle')}
              </Button>
            </div>
          </form>
        </ModalBackdropPortal>
      )}

      {/* External Providers Setup Modal — Manager-First Design */}
      {showProvidersModal && (
        <ModalBackdropPortal
          onClose={() => setShowProvidersModal(false)}
          dir={isAr ? 'rtl' : 'ltr'}
          className="!bg-slate-950/50 dark:!bg-slate-950/70 backdrop-blur-sm !p-4 sm:!p-6"
        >
          <div className="w-full max-w-lg max-h-[90vh] flex flex-col overflow-hidden rounded-2xl bg-card border border-border shadow-2xl">
            <div className="shrink-0 flex items-center justify-between border-b border-border px-5 py-3.5 bg-muted/30">
              <div className="flex items-center gap-2">
                <span className="w-8 h-8 rounded-xl bg-primary/10 text-primary flex items-center justify-center shrink-0">
                  <Truck size={16} />
                </span>
                <h3 className="text-sm font-extrabold text-foreground m-0">{getTranslation(lang, 'deliveryModule.providersSettings')}</h3>
              </div>
              <button
                type="button"
                onClick={() => setShowProvidersModal(false)}
                aria-label={getTranslation(lang, 'deliveryModule.close')}
                className="w-8 h-8 rounded-lg flex items-center justify-center text-muted-foreground hover:text-foreground hover:bg-muted/60 cursor-pointer transition-colors"
              >
                <X size={16} />
              </button>
            </div>

            <form onSubmit={handleSaveProvider} className="flex flex-col flex-1 min-h-0 text-xs">
              <div className="overflow-y-auto flex-1 p-5 space-y-3.5">
                {providers.length > 0 && (
                  <div className="space-y-1.5">
                    <Label className="text-[11px] font-semibold text-muted-foreground block">
                      {getTranslation(lang, 'deliveryModule.savedProvidersList')}
                    </Label>
                    <div className="grid grid-cols-1 sm:grid-cols-2 gap-1.5">
                      {providers.map((p) => {
                        const isSelected = provCode === p.code;
                        return (
                          <button
                            key={p.id}
                            type="button"
                            onClick={() => {
                              setProvPreset(p.code === 'AL_WASEET' ? 'AL_WASEET' : p.code === 'PRIME' ? 'PRIME' : 'CUSTOM');
                              setProvCode(p.code);
                              setProvName(p.name);
                              setProvBaseUrl(p.apiBaseUrl || '');
                              setProvMerchantId(p.merchantId || '');
                              setProvDefaultFee(String(p.defaultFee || 0));
                              setProvSandbox(p.isSandbox);
                              setProvActive(p.isActive);
                              setProvHasExistingKey(Boolean(p.hasApiKey));
                              setProvHasExistingWebhook(Boolean(p.hasWebhookSecret));
                            }}
                            className={`flex items-center justify-between rounded-xl border px-3 py-2 text-xs cursor-pointer text-start transition-colors ${
                              isSelected
                                ? 'border-primary bg-primary/5 ring-1 ring-primary/30'
                                : 'border-border bg-background hover:bg-muted/40'
                            }`}
                          >
                            <div className="min-w-0">
                              <span className="font-bold text-foreground block truncate">{p.name}</span>
                              <span className="font-mono text-[10px] text-muted-foreground" dir="ltr">{p.code}</span>
                            </div>
                            <span className="font-mono font-bold text-primary shrink-0 ms-2 tabular-nums" dir="ltr">
                              {formatMoney(p.defaultFee)}
                            </span>
                          </button>
                        );
                      })}
                    </div>
                  </div>
                )}

                {/* Quick Provider Preset Selector */}
              <div className="space-y-1.5">
                <Label className="text-xs font-semibold block">{getTranslation(lang, 'deliveryModule.providerPresetLabel')}</Label>
                <div className="grid grid-cols-3 gap-2">
                  {([
                    { key: 'AL_WASEET', labelKey: 'deliveryModule.presets.alWaseet' },
                    { key: 'PRIME', labelKey: 'deliveryModule.presets.prime' },
                    { key: 'CUSTOM', labelKey: 'deliveryModule.presets.custom' }
                  ] as const).map((preset) => {
                    const active = provPreset === preset.key;
                    return (
                      <button
                        key={preset.key}
                        type="button"
                        onClick={() => {
                          setProvPreset(preset.key);
                          if (preset.key !== 'CUSTOM') {
                            const existing = providers.find((p) => p.code === preset.key);
                            if (existing) {
                              setProvCode(existing.code);
                              setProvName(existing.name);
                              setProvBaseUrl(existing.apiBaseUrl || '');
                              setProvMerchantId(existing.merchantId || '');
                              setProvDefaultFee(String(existing.defaultFee || 0));
                              setProvSandbox(existing.isSandbox);
                              setProvActive(existing.isActive);
                              setProvHasExistingKey(Boolean(existing.hasApiKey));
                              setProvHasExistingWebhook(Boolean(existing.hasWebhookSecret));
                            } else {
                              setProvCode(preset.key);
                              setProvName(getTranslation(lang, preset.labelKey));
                              setProvBaseUrl('');
                              setProvMerchantId('');
                              setProvDefaultFee('5000');
                              setProvSandbox(true);
                              setProvActive(true);
                              setProvHasExistingKey(false);
                              setProvHasExistingWebhook(false);
                            }
                          } else {
                            setProvCode('');
                            setProvName('');
                            setProvBaseUrl('');
                            setProvMerchantId('');
                            setProvDefaultFee('5000');
                            setProvSandbox(true);
                            setProvActive(true);
                            setProvHasExistingKey(false);
                            setProvHasExistingWebhook(false);
                            setShowAdvancedProviderSettings(true);
                          }
                        }}
                        className={`px-2.5 py-2 rounded-xl border font-bold text-center cursor-pointer transition-all ${
                          active
                            ? 'bg-primary text-primary-foreground border-primary shadow-xs'
                            : 'bg-background text-muted-foreground border-border hover:text-foreground hover:bg-muted/40'
                        }`}
                      >
                        {getTranslation(lang, preset.labelKey)}
                      </button>
                    );
                  })}
                </div>
              </div>

              {provPreset === 'CUSTOM' && (
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
                  <div>
                    <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.providerCode')} *</Label>
                    <Input required dir="ltr" value={provCode} onChange={(e) => setProvCode(e.target.value.toUpperCase())} className="h-9 text-xs font-mono" />
                  </div>
                  <div>
                    <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.providerName')} *</Label>
                    <Input required value={provName} onChange={(e) => setProvName(e.target.value)} className="h-9 text-xs" />
                  </div>
                </div>
              )}

              {/* Primary Manager Fields */}
              <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                <div>
                  <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.merchantId')}</Label>
                  <Input dir="ltr" value={provMerchantId} onChange={(e) => setProvMerchantId(toLatinDigits(e.target.value))} className="h-9 text-xs font-mono" />
                </div>
                <div>
                  <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.defaultFee')}</Label>
                  <Input type="number" min={0} dir="ltr" value={provDefaultFee} onChange={(e) => setProvDefaultFee(toLatinDigits(e.target.value))} className="h-9 text-xs font-mono tabular-nums" />
                </div>
              </div>

              <div>
                <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.apiKey')}</Label>
                <Input
                  type="password"
                  dir="ltr"
                  value={provApiKey}
                  onChange={(e) => setProvApiKey(e.target.value)}
                  placeholder={provHasExistingKey ? getTranslation(lang, 'deliveryModule.keyConfiguredHint') : ''}
                  className="h-9 text-xs font-mono"
                />
              </div>

              {/* Status Toggles */}
              <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5 pt-1">
                <label className="flex items-start gap-2.5 rounded-xl border border-border bg-muted/25 p-2.5 cursor-pointer">
                  <input type="checkbox" checked={provActive} onChange={(e) => setProvActive(e.target.checked)} className="h-4 w-4 mt-0.5 accent-primary shrink-0" />
                  <span className="space-y-0.5">
                    <span className="font-bold text-foreground block">{getTranslation(lang, 'deliveryModule.activeStatus')}</span>
                    <span className="text-[11px] text-muted-foreground block leading-snug">{getTranslation(lang, 'deliveryModule.providerActiveHint')}</span>
                  </span>
                </label>

                <label className="flex items-start gap-2.5 rounded-xl border border-border bg-muted/25 p-2.5 cursor-pointer">
                  <input type="checkbox" checked={provSandbox} onChange={(e) => setProvSandbox(e.target.checked)} className="h-4 w-4 mt-0.5 accent-primary shrink-0" />
                  <span className="space-y-0.5">
                    <span className="font-bold text-foreground block">{getTranslation(lang, 'deliveryModule.sandboxMode')}</span>
                    <span className="text-[11px] text-muted-foreground block leading-snug">{getTranslation(lang, 'deliveryModule.sandboxModeHint')}</span>
                  </span>
                </label>
              </div>

              {/* Collapsible Technical Advanced Settings */}
              <div className="rounded-xl border border-border/80 bg-muted/15 overflow-hidden">
                <button
                  type="button"
                  onClick={() => setShowAdvancedProviderSettings((prev) => !prev)}
                  className="w-full flex items-center justify-between px-3 py-2 text-xs font-bold text-muted-foreground hover:text-foreground cursor-pointer transition-colors"
                >
                  <span>{getTranslation(lang, 'deliveryModule.advancedSettings')}</span>
                  {showAdvancedProviderSettings ? <ChevronUp size={15} /> : <ChevronDown size={15} />}
                </button>

                {showAdvancedProviderSettings && (
                  <div className="px-3 pb-3 pt-1.5 border-t border-border/60 space-y-2.5">
                    <div>
                      <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.apiBaseUrl')}</Label>
                      <Input dir="ltr" value={provBaseUrl} onChange={(e) => setProvBaseUrl(e.target.value)} placeholder="https://api.alwaseet-iq.net" className="h-9 text-xs font-mono" />
                    </div>
                    <div>
                      <Label className="text-xs mb-1 block">{getTranslation(lang, 'deliveryModule.webhookSecret')}</Label>
                      <Input
                        type="password"
                        dir="ltr"
                        value={provWebhookSecret}
                        onChange={(e) => setProvWebhookSecret(e.target.value)}
                        placeholder={provHasExistingWebhook ? getTranslation(lang, 'deliveryModule.keyConfiguredHint') : ''}
                        className="h-9 text-xs font-mono"
                      />
                    </div>
                    {provCode.trim() && (
                      <div className="space-y-1">
                        <Label className="text-[11px] text-muted-foreground block">{getTranslation(lang, 'deliveryModule.webhookUrlLabel')}</Label>
                        <div className="flex items-center justify-between gap-2 rounded-lg border border-border bg-background px-2.5 py-1.5">
                          <code className="text-[11px] font-mono text-foreground truncate" dir="ltr">
                            {`/api/v1/delivery/webhooks/${provCode.trim().toUpperCase()}`}
                          </code>
                          <button
                            type="button"
                            onClick={() => {
                              const url = `${window.location.origin}/api/v1/delivery/webhooks/${provCode.trim().toUpperCase()}`;
                              void navigator.clipboard.writeText(url).then(() => {
                                notify(getTranslation(lang, 'deliveryModule.webhookUrlCopied'));
                              });
                            }}
                            title={getTranslation(lang, 'deliveryModule.copyWebhookUrl')}
                            className="text-primary hover:opacity-80 cursor-pointer shrink-0"
                          >
                            <Copy size={13} />
                          </button>
                        </div>
                      </div>
                    )}
                  </div>
                )}
              </div>
              </div>

              <div className="shrink-0 flex justify-end gap-2 px-5 py-3.5 border-t border-border bg-muted/20">
                <Button type="button" variant="outline" size="sm" onClick={() => setShowProvidersModal(false)}>
                  {getTranslation(lang, 'deliveryModule.cancel')}
                </Button>
                <Button type="submit" size="sm" disabled={isMutating} className="bg-primary text-primary-foreground">
                  {getTranslation(lang, 'deliveryModule.save')}
                </Button>
              </div>
            </form>
          </div>
        </ModalBackdropPortal>
      )}
    </div>
  );
}
