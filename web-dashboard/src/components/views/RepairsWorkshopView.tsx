import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { Wrench, Plus, Search, RefreshCw, AlertTriangle } from '@/components/shared/icons';
import { toast } from 'sonner';
import { useSettings } from '../../context/settings-context';
import { useBranch } from '../../context/BranchContext';
import { getTranslation } from '../../lib/i18n';
import { formatDueDateDDMMYYYY, formatLatinNumber } from '../../lib/formatters';
import { buildCurrencyConfig, formatCurrencyAmount } from '../../lib/currencyUtils';
import { fetchTreasuryAccountsList, TreasuryAccountRecord } from '../../services/treasuryService';
import { fetchCurrentActiveShiftIdApi } from '../../services/profitabilityService';
import { usePermissions } from '../../hooks/usePermissions';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { StatusBadge, StatusTone } from '../ui/StatusBadge';
import { EmptyState } from '../ui/EmptyState';
import { BranchRequiredNotice } from '../layout/BranchRequiredNotice';
import {
  addRepairPartApi,
  cancelRepairTicketApi,
  createRepairTicketApi,
  deliverRepairTicketApi,
  fetchRepairCustomersApi,
  fetchRepairProductsApi,
  fetchRepairSummaryApi,
  fetchRepairTicketsApi,
  fetchRepairWarehousesApi,
  reverseRepairPartApi,
  translateRepairApiError,
  updateRepairStatusApi,
  updateRepairTicketApi,
} from '../../services/repairService';
import {
  AddRepairPartPayload,
  CreateRepairTicketPayload,
  DeliverRepairTicketPayload,
  RepairCustomerOption,
  RepairProductOption,
  RepairTicket,
  RepairTicketStatus,
  RepairWarehouseOption,
  RepairWorkshopSummary,
  UpdateRepairTicketPayload,
} from '../../types/repair';
import {
  DeliverRepairTicketModal,
  NewRepairTicketModal,
  RepairReasonModal,
} from '../repairs/RepairModals';
import { RepairTicketDetailPanel } from '../repairs/RepairTicketDetailPanel';

interface RepairsWorkshopViewProps {
  lang: 'en' | 'ar';
}

type StatusFilter = 'ALL' | RepairTicketStatus;

const STATUS_FILTERS: StatusFilter[] = [
  'ALL',
  'Received',
  'InProgress',
  'AwaitingApproval',
  'ReadyForPickup',
  'Delivered',
  'Cancelled',
];

const STATUS_TONE_MAP: Record<RepairTicketStatus, StatusTone> = {
  Received: 'slate',
  InProgress: 'indigo',
  AwaitingApproval: 'amber',
  ReadyForPickup: 'purple',
  Delivered: 'emerald',
  Cancelled: 'rose',
};

export const RepairsWorkshopView: React.FC<RepairsWorkshopViewProps> = ({ lang }) => {
  const { financialSettings } = useSettings();
  const { activeBranchId } = useBranch();
  const { hasPermission } = usePermissions();
  const tr = useCallback((k: string) => getTranslation(lang, `repairs.${k}`), [lang]);

  const canCreate = hasPermission('repairs.tickets.create');
  const canManage = hasPermission('repairs.tickets.manage');
  const canDeliver = hasPermission('repairs.tickets.deliver');
  const canCancel = hasPermission('repairs.tickets.cancel');

  const [tickets, setTickets] = useState<RepairTicket[]>([]);
  const [summary, setSummary] = useState<RepairWorkshopSummary | null>(null);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [statusFilter, setStatusFilter] = useState<StatusFilter>('ALL');
  const [searchQuery, setSearchQuery] = useState('');
  const [reloadNonce, setReloadNonce] = useState(0);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  const [warehouses, setWarehouses] = useState<RepairWarehouseOption[]>([]);
  const [products, setProducts] = useState<RepairProductOption[]>([]);
  const [customers, setCustomers] = useState<RepairCustomerOption[]>([]);
  const [accounts, setAccounts] = useState<TreasuryAccountRecord[]>([]);
  const [activeShiftId, setActiveShiftId] = useState<string | null>(null);

  const [showNewModal, setShowNewModal] = useState(false);
  const [showDeliverModal, setShowDeliverModal] = useState(false);
  const [showCancelModal, setShowCancelModal] = useState(false);
  const [partToReverseId, setPartToReverseId] = useState<string | null>(null);
  const [showBranchHintForCreate, setShowBranchHintForCreate] = useState(false);

  const baseCurrency = financialSettings?.baseCurrency ?? buildCurrencyConfig('IQD', lang === 'ar');

  useEffect(() => {
    let active = true;
    Promise.all([
      fetchRepairTicketsApi({
        status: statusFilter,
        branchId: activeBranchId,
        search: searchQuery,
        page: 1,
        pageSize: 50,
      }),
      fetchRepairSummaryApi(activeBranchId),
    ])
      .then(([listRes, summaryRes]) => {
        if (!active) return;
        setTickets(listRes.items);
        setSummary(summaryRes);
        setLoadError(null);
        setSelectedId(prev => (prev && listRes.items.some(t => t.id === prev) ? prev : listRes.items[0]?.id ?? null));
      })
      .catch(err => {
        if (!active) return;
        setLoadError(translateRepairApiError(lang, err));
      })
      .finally(() => {
        if (active) setLoading(false);
      });

    return () => {
      active = false;
    };
  }, [activeBranchId, lang, reloadNonce, searchQuery, statusFilter]);

  useEffect(() => {
    let active = true;
    Promise.all([
      fetchRepairWarehousesApi(activeBranchId),
      fetchRepairProductsApi(),
      fetchRepairCustomersApi(),
      fetchTreasuryAccountsList(false),
      fetchCurrentActiveShiftIdApi(),
    ])
      .then(([whList, prodList, custList, acctList, shiftCode]) => {
        if (!active) return;
        setWarehouses(whList);
        setProducts(prodList);
        setCustomers(custList);
        setAccounts(acctList);
        setActiveShiftId(shiftCode);
      })
      .catch(err => {
        if (active) {
          toast.error(translateRepairApiError(lang, err));
        }
      });
    return () => {
      active = false;
    };
  }, [activeBranchId, lang]);

  const selectedTicket = useMemo(
    () => tickets.find(t => t.id === selectedId) ?? null,
    [selectedId, tickets]
  );

  const triggerReload = () => {
    setLoading(true);
    setReloadNonce(n => n + 1);
  };

  const refreshSummary = useCallback(async () => {
    try {
      const nextSummary = await fetchRepairSummaryApi(activeBranchId);
      setSummary(nextSummary);
    } catch (summaryErr) {
      toast.error(translateRepairApiError(lang, summaryErr));
    }
  }, [activeBranchId, lang]);

  const applyServerTicketUpdate = (updated: RepairTicket) => {
    setTickets(prev => prev.map(t => (t.id === updated.id ? updated : t)));
    setSelectedId(updated.id);
    void refreshSummary();
  };

  const handleCreateTicket = async (payload: CreateRepairTicketPayload) => {
    if (saving) return;
    setSaving(true);
    try {
      const created = await createRepairTicketApi(payload);
      setTickets(prev => [created, ...prev]);
      setSelectedId(created.id);
      setShowNewModal(false);
      setShowBranchHintForCreate(false);
      toast.success(tr('createdSuccess'));
      void refreshSummary();
    } catch (err) {
      toast.error(translateRepairApiError(lang, err));
    } finally {
      setSaving(false);
    }
  };

  const handleSaveDetails = async (id: string, payload: UpdateRepairTicketPayload) => {
    if (saving) return;
    setSaving(true);
    try {
      const updated = await updateRepairTicketApi(id, payload);
      applyServerTicketUpdate(updated);
      toast.success(tr('updatedSuccess'));
    } catch (err) {
      toast.error(translateRepairApiError(lang, err));
    } finally {
      setSaving(false);
    }
  };

  const handleTransitionStatus = async (
    id: string,
    targetStatus: RepairTicketStatus,
    diagnosisNotes: string | null,
    technicianName: string | null
  ) => {
    if (saving) return;
    setSaving(true);
    try {
      const updated = await updateRepairStatusApi(id, targetStatus, diagnosisNotes, technicianName);
      applyServerTicketUpdate(updated);
      toast.success(tr('statusUpdatedSuccess'));
    } catch (err) {
      toast.error(translateRepairApiError(lang, err));
    } finally {
      setSaving(false);
    }
  };

  const handleAddPart = async (id: string, payload: AddRepairPartPayload) => {
    if (saving) return;
    setSaving(true);
    try {
      const updated = await addRepairPartApi(id, payload);
      applyServerTicketUpdate(updated);
      toast.success(tr('partAddedSuccess'));
    } catch (err) {
      toast.error(translateRepairApiError(lang, err));
    } finally {
      setSaving(false);
    }
  };

  const handleReversePart = async (reason: string) => {
    if (!selectedTicket || !partToReverseId || saving) return;
    setSaving(true);
    try {
      const updated = await reverseRepairPartApi(selectedTicket.id, partToReverseId, reason);
      applyServerTicketUpdate(updated);
      setPartToReverseId(null);
      toast.success(tr('partReversedSuccess'));
    } catch (err) {
      toast.error(translateRepairApiError(lang, err));
    } finally {
      setSaving(false);
    }
  };

  const handleDeliverTicket = async (payload: DeliverRepairTicketPayload) => {
    if (!selectedTicket || saving) return;
    setSaving(true);
    try {
      const updated = await deliverRepairTicketApi(selectedTicket.id, payload);
      applyServerTicketUpdate(updated);
      setShowDeliverModal(false);
      toast.success(tr('deliveredSuccess'));
    } catch (err) {
      toast.error(translateRepairApiError(lang, err));
    } finally {
      setSaving(false);
    }
  };

  const handleCancelTicket = async (reason: string) => {
    if (!selectedTicket || saving) return;
    setSaving(true);
    try {
      const updated = await cancelRepairTicketApi(selectedTicket.id, reason);
      applyServerTicketUpdate(updated);
      setShowCancelModal(false);
      toast.success(tr('cancelledSuccess'));
    } catch (err) {
      toast.error(translateRepairApiError(lang, err));
    } finally {
      setSaving(false);
    }
  };

  const handleOpenNewModal = () => {
    if (!activeBranchId) {
      setShowBranchHintForCreate(true);
      return;
    }
    setShowBranchHintForCreate(false);
    setShowNewModal(true);
  };

  return (
    <div className="space-y-4">
      {/* Header */}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-3">
          <div className="flex h-10 w-10 items-center justify-center rounded-xl bg-primary/10 text-primary border border-primary/20">
            <Wrench size={20} />
          </div>
          <div>
            <h1 className="text-lg font-bold text-foreground">{tr('pageTitle')}</h1>
            <p className="text-xs text-muted-foreground">{tr('pageSubtitle')}</p>
          </div>
        </div>

        <div className="flex items-center gap-2">
          <Button type="button" variant="outline" size="sm" onClick={triggerReload} disabled={loading}>
            <RefreshCw size={15} className="me-1.5" />
            <span>{tr('refreshBtn')}</span>
          </Button>
          {canCreate && (
            <Button type="button" size="sm" onClick={handleOpenNewModal}>
              <Plus size={15} className="me-1.5" />
              <span>{tr('newTicketBtn')}</span>
            </Button>
          )}
        </div>
      </div>

      {showBranchHintForCreate && !activeBranchId && (
        <BranchRequiredNotice lang={lang} />
      )}

      {/* Summary KPIs */}
      {summary && (
        <div className="grid grid-cols-2 lg:grid-cols-5 gap-3">
          <div className="rounded-2xl border border-border bg-card p-3.5">
            <div className="text-[11px] font-semibold text-muted-foreground">{tr('kpiOpenTickets')}</div>
            <div className="mt-1 text-lg font-bold text-foreground tabular-nums" dir="ltr">
              {formatLatinNumber(summary.openCount)}
            </div>
          </div>
          <div className="rounded-2xl border border-border bg-card p-3.5">
            <div className="text-[11px] font-semibold text-muted-foreground">{tr('kpiReadyPickup')}</div>
            <div className="mt-1 text-lg font-bold text-primary tabular-nums" dir="ltr">
              {formatLatinNumber(summary.readyForPickupCount)}
            </div>
          </div>
          <div className="rounded-2xl border border-border bg-card p-3.5">
            <div className="text-[11px] font-semibold text-muted-foreground">{tr('kpiRepairRevenue')}</div>
            <div className="mt-1 text-base font-bold text-emerald-600 dark:text-emerald-400 tabular-nums" dir="ltr">
              {formatCurrencyAmount(summary.totalRevenue, baseCurrency)} {baseCurrency.symbol}
            </div>
          </div>
          <div className="rounded-2xl border border-border bg-card p-3.5">
            <div className="text-[11px] font-semibold text-muted-foreground">{tr('kpiPartsCost')}</div>
            <div className="mt-1 text-base font-bold text-rose-600 dark:text-rose-400 tabular-nums" dir="ltr">
              {formatCurrencyAmount(summary.totalPartsCost, baseCurrency)} {baseCurrency.symbol}
            </div>
          </div>
          <div className="rounded-2xl border border-border bg-card p-3.5 col-span-2 lg:col-span-1">
            <div className="text-[11px] font-semibold text-muted-foreground">{tr('kpiNetMargin')}</div>
            <div className="mt-1 text-base font-bold text-foreground tabular-nums" dir="ltr">
              {formatCurrencyAmount(summary.netWorkshopMargin, baseCurrency)} {baseCurrency.symbol}
            </div>
          </div>
        </div>
      )}

      {/* Filter bar */}
      <div className="rounded-2xl border border-border bg-card p-3.5 flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap items-center gap-1.5">
          {STATUS_FILTERS.map(status => {
            const active = statusFilter === status;
            return (
              <button
                key={status}
                type="button"
                onClick={() => {
                  setLoading(true);
                  setStatusFilter(status);
                }}
                className={`rounded-full px-3 py-1.5 text-xs font-semibold transition-colors ${
                  active
                    ? 'bg-primary text-primary-foreground'
                    : 'bg-muted text-muted-foreground hover:text-foreground'
                }`}
              >
                {tr(`status.${status}`)}
              </button>
            );
          })}
        </div>

        <div className="relative w-full sm:w-64">
          <Search size={15} className="absolute start-3 top-1/2 -translate-y-1/2 text-muted-foreground pointer-events-none" />
          <Input
            value={searchQuery}
            onChange={e => setSearchQuery(e.target.value)}
            placeholder={tr('searchPlaceholder')}
            className="ps-9"
            dir="auto"
          />
        </div>
      </div>

      {/* Inline API error banner */}
      {loadError && (
        <div className="rounded-2xl border border-rose-500/25 bg-rose-500/10 p-3.5 flex items-center justify-between gap-3 text-xs font-semibold text-rose-700 dark:text-rose-300">
          <div className="flex items-center gap-2">
            <AlertTriangle size={16} className="shrink-0" />
            <span>{loadError}</span>
          </div>
          <Button type="button" variant="outline" size="sm" onClick={triggerReload}>
            {tr('retryBtn')}
          </Button>
        </div>
      )}

      {/* Main workspace split */}
      <div className="grid grid-cols-1 xl:grid-cols-12 gap-4 items-start">
        <div className="xl:col-span-5 rounded-2xl border border-border bg-card overflow-hidden">
          <div className="border-b border-border bg-muted/40 px-4 py-3 flex items-center justify-between">
            <span className="text-xs font-bold text-foreground">{tr('ticketsListTitle')}</span>
            <span className="text-[11px] font-semibold text-muted-foreground tabular-nums" dir="ltr">
              {formatLatinNumber(tickets.length)}
            </span>
          </div>

          {loading ? (
            <div className="p-6 text-center text-xs text-muted-foreground">{tr('loadingTickets')}</div>
          ) : tickets.length === 0 ? (
            <div className="p-6">
              <EmptyState
                lang={lang}
                icon={<Wrench size={24} className="opacity-60" />}
                title={tr('emptyTitle')}
                subtitle={tr('emptyDesc')}
                action={
                  canCreate ? (
                    <Button type="button" size="sm" onClick={handleOpenNewModal}>
                      <Plus size={14} className="me-1" />
                      <span>{tr('newTicketBtn')}</span>
                    </Button>
                  ) : undefined
                }
              />
            </div>
          ) : (
            <div className="divide-y divide-border/70 max-h-[680px] overflow-y-auto">
              {tickets.map(ticket => {
                const isSelected = ticket.id === selectedId;
                const tCur = buildCurrencyConfig(ticket.currency || 'IQD', lang === 'ar');
                return (
                  <button
                    key={ticket.id}
                    type="button"
                    onClick={() => setSelectedId(ticket.id)}
                    className={`w-full text-start p-3.5 transition-colors hover:bg-muted/40 ${
                      isSelected ? 'bg-primary/5 border-s-2 border-primary' : ''
                    }`}
                  >
                    <div className="flex items-center justify-between gap-2">
                      <span className="text-xs font-bold text-primary" dir="ltr">
                        {ticket.ticketNumber}
                      </span>
                      <StatusBadge tone={STATUS_TONE_MAP[ticket.status]} label={tr(`status.${ticket.status}`)} dot />
                    </div>
                    <div className="mt-1.5 text-xs font-bold text-foreground truncate" dir="auto">
                      {ticket.deviceName} {ticket.deviceModel ? `· ${ticket.deviceModel}` : ''}
                    </div>
                    <div className="mt-1 flex items-center justify-between gap-2 text-[11px] text-muted-foreground">
                      <span className="truncate" dir="auto">{ticket.customerName}</span>
                      <span className="font-semibold text-foreground tabular-nums shrink-0" dir="ltr">
                        {formatCurrencyAmount(ticket.totalAmount, tCur)} {tCur.symbol}
                      </span>
                    </div>
                    <div className="mt-1 flex items-center justify-between gap-2 text-[10px] text-muted-foreground">
                      <span>{ticket.branchName}</span>
                      <span dir="ltr">{formatDueDateDDMMYYYY(ticket.receivedAtUtc)}</span>
                    </div>
                  </button>
                );
              })}
            </div>
          )}
        </div>

        <div className="xl:col-span-7 rounded-2xl border border-border bg-card overflow-hidden">
          {!selectedTicket ? (
            <div className="p-10 text-center text-xs text-muted-foreground">{tr('selectTicketHint')}</div>
          ) : (
            <RepairTicketDetailPanel
              key={selectedTicket.id}
              lang={lang}
              ticket={selectedTicket}
              warehouses={warehouses}
              products={products}
              saving={saving}
              canManage={canManage}
              canDeliver={canDeliver}
              canCancel={canCancel}
              onSaveDetails={handleSaveDetails}
              onTransitionStatus={handleTransitionStatus}
              onAddPart={handleAddPart}
              onRequestReversePart={partId => setPartToReverseId(partId)}
              onOpenDeliver={() => setShowDeliverModal(true)}
              onOpenCancel={() => setShowCancelModal(true)}
            />
          )}
        </div>
      </div>

      {/* Modals */}
      {showNewModal && activeBranchId && (
        <NewRepairTicketModal
          lang={lang}
          branchId={activeBranchId}
          customers={customers}
          saving={saving}
          onClose={() => setShowNewModal(false)}
          onSubmit={handleCreateTicket}
        />
      )}

      {showDeliverModal && selectedTicket && (
        <DeliverRepairTicketModal
          lang={lang}
          ticket={selectedTicket}
          accounts={accounts}
          activeShiftId={activeShiftId}
          saving={saving}
          onClose={() => setShowDeliverModal(false)}
          onSubmit={handleDeliverTicket}
        />
      )}

      {showCancelModal && selectedTicket && (
        <RepairReasonModal
          lang={lang}
          title={tr('cancelModalTitle')}
          description={tr('cancelModalDesc')}
          confirmLabel={tr('confirmCancelBtn')}
          saving={saving}
          onClose={() => setShowCancelModal(false)}
          onConfirm={handleCancelTicket}
        />
      )}

      {partToReverseId && (
        <RepairReasonModal
          lang={lang}
          title={tr('reversePartModalTitle')}
          description={tr('reversePartModalDesc')}
          confirmLabel={tr('confirmReversePartBtn')}
          saving={saving}
          onClose={() => setPartToReverseId(null)}
          onConfirm={handleReversePart}
        />
      )}
    </div>
  );
};

export default RepairsWorkshopView;
