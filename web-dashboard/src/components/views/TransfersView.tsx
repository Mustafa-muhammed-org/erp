import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  AlertCircle,
  ArrowLeft,
  ArrowRight,
  ArrowLeftRight,
  Building2,
  CheckCircle2,
  Clock,
  Loader2,
  Package,
  Plus,
  Printer,
  RefreshCw,
  Search,
  Truck,
  XCircle,
} from '@/components/shared/icons';
import { formatLatinDateTime, formatLatinNumber } from '../../lib/formatters';
import { getTranslation } from '../../lib/i18n';
import { Product, Warehouse } from '../../types/warehouse';
import {
  StockTransferDto,
  cancelStockTransfer,
  fetchStockTransfers,
  formatBranchErrorMessage,
  receiveStockTransfer,
} from '../../services/branchService';
import { useBranch } from '../../context/BranchContext';
import CreateTransferModal from '../modals/CreateTransferModal';
import TransferManifestModal from '../modals/TransferManifestModal';
import { toast } from 'sonner';

export interface TransferItem {
  productId?: string;
  sku: string;
  name: string;
  qty: number;
  unit?: string;
}

export interface TransferRecord {
  id: string;
  transferNumber: string;
  fromWarehouse: string;
  toWarehouse: string;
  status: 'In-Transit' | 'Received' | 'Pending';
  dispatchDate: string;
  estimatedArrival: string;
  driverName: string;
  driverPhone?: string;
  truckPlate: string;
  items: TransferItem[];
  notes?: string;
  receivedDate?: string;
  receivedBy?: string;
}

export interface TransfersViewProps {
  lang: 'en' | 'ar';
  products?: Product[];
  warehouses?: Warehouse[];
  onUpdateProducts?: (products: Product[]) => void;
  onInventoryMutated?: () => void;
}

type StatusTab = 'ALL' | 'InTransit' | 'Completed' | 'Cancelled';

function mapDtoToManifestRecord(dto: StockTransferDto): TransferRecord {
  return {
    id: dto.id,
    transferNumber: dto.transferNumber,
    fromWarehouse: `${dto.fromBranchCode} — ${dto.fromWarehouseName}`,
    toWarehouse: `${dto.toBranchCode} — ${dto.toWarehouseName}`,
    status: dto.status === 'Completed' ? 'Received' : 'In-Transit',
    dispatchDate: formatLatinDateTime(dto.dispatchedAtUtc),
    estimatedArrival: formatLatinDateTime(dto.dispatchedAtUtc),
    driverName: dto.dispatchedBy || '-',
    truckPlate: dto.transferNumber,
    items: (dto.items || []).map((i) => ({
      productId: i.productId,
      sku: i.sku,
      name: i.productName,
      qty: i.quantity,
    })),
    notes: dto.notes || undefined,
    receivedDate: dto.receivedAtUtc ? formatLatinDateTime(dto.receivedAtUtc) : undefined,
    receivedBy: dto.receivedBy || undefined,
  };
}

export default function TransfersView({
  lang,
  products = [],
  warehouses = [],
  onInventoryMutated,
}: TransfersViewProps) {
  const isAr = lang === 'ar';
  const { activeBranchId, isAllBranchesMode, allBranchesAllowed, branches } = useBranch();

  const [transfers, setTransfers] = useState<StockTransferDto[]>([]);
  const [statusFilter, setStatusFilter] = useState<StatusTab>('ALL');
  const [searchQuery, setSearchQuery] = useState('');
  const [isLoading, setIsLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [actingTransferId, setActingTransferId] = useState<string | null>(null);
  const [isNewTransferOpen, setIsNewTransferOpen] = useState(false);
  const [manifestTransfer, setManifestTransfer] = useState<TransferRecord | null>(null);

  const loadTransfers = useCallback(async () => {
    setIsLoading(true);
    setLoadError(null);
    try {
      const res = await fetchStockTransfers({
        branchId: isAllBranchesMode ? null : activeBranchId || null,
        pageSize: 100,
      });
      setTransfers(Array.isArray(res?.transfers) ? res.transfers : []);
    } catch (err) {
      setLoadError(formatBranchErrorMessage(err, lang));
    } finally {
      setIsLoading(false);
    }
  }, [activeBranchId, isAllBranchesMode, lang]);

  useEffect(() => {
    void loadTransfers();
  }, [loadTransfers]);

  const counts = useMemo(() => {
    return {
      ALL: transfers.length,
      InTransit: transfers.filter((t) => t.status === 'InTransit').length,
      Completed: transfers.filter((t) => t.status === 'Completed').length,
      Cancelled: transfers.filter((t) => t.status === 'Cancelled').length,
    };
  }, [transfers]);

  const filteredTransfers = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    return transfers.filter((t) => {
      if (statusFilter !== 'ALL' && t.status !== statusFilter) return false;
      if (!q) return true;
      return (
        t.transferNumber.toLowerCase().includes(q) ||
        t.fromBranchName.toLowerCase().includes(q) ||
        t.toBranchName.toLowerCase().includes(q) ||
        t.fromWarehouseName.toLowerCase().includes(q) ||
        t.toWarehouseName.toLowerCase().includes(q) ||
        (t.items || []).some(
          (i) => i.productName.toLowerCase().includes(q) || i.sku.toLowerCase().includes(q)
        )
      );
    });
  }, [transfers, statusFilter, searchQuery]);

  const canActOnBranch = (branchId: string) =>
    allBranchesAllowed || branches.some((b) => b.id === branchId);

  const handleConfirmReceipt = async (transfer: StockTransferDto) => {
    setActingTransferId(transfer.id);
    try {
      const updated = await receiveStockTransfer(transfer.id);
      toast.success(
        getTranslation(lang, 'stockTransfers.receivedToast').replace('{number}', updated.transferNumber)
      );
      await loadTransfers();
      onInventoryMutated?.();
    } catch (err) {
      toast.error(formatBranchErrorMessage(err, lang));
    } finally {
      setActingTransferId(null);
    }
  };

  const handleCancelTransfer = async (transfer: StockTransferDto) => {
    setActingTransferId(transfer.id);
    try {
      const updated = await cancelStockTransfer(transfer.id);
      toast.success(
        getTranslation(lang, 'stockTransfers.cancelledToast').replace('{number}', updated.transferNumber)
      );
      await loadTransfers();
      onInventoryMutated?.();
    } catch (err) {
      toast.error(formatBranchErrorMessage(err, lang));
    } finally {
      setActingTransferId(null);
    }
  };

  const getStatusBadge = (status: string) => {
    switch (status) {
      case 'InTransit':
        return (
          <span className="inline-flex items-center gap-1 px-2.5 py-1 rounded-full text-[11px] font-bold bg-amber-500/10 text-amber-700 dark:text-amber-300 border border-amber-500/25">
            <Truck size={12} />
            <span>{getTranslation(lang, 'stockTransfers.tabInTransit')}</span>
          </span>
        );
      case 'Completed':
        return (
          <span className="inline-flex items-center gap-1 px-2.5 py-1 rounded-full text-[11px] font-bold bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 border border-emerald-500/25">
            <CheckCircle2 size={12} />
            <span>{getTranslation(lang, 'stockTransfers.tabCompleted')}</span>
          </span>
        );
      case 'Cancelled':
      default:
        return (
          <span className="inline-flex items-center gap-1 px-2.5 py-1 rounded-full text-[11px] font-bold bg-destructive/10 text-destructive border border-destructive/25">
            <XCircle size={12} />
            <span>{getTranslation(lang, 'stockTransfers.tabCancelled')}</span>
          </span>
        );
    }
  };

  const TABS: Array<{ key: StatusTab; labelKey: string }> = [
    { key: 'ALL', labelKey: 'stockTransfers.tabAll' },
    { key: 'InTransit', labelKey: 'stockTransfers.tabInTransit' },
    { key: 'Completed', labelKey: 'stockTransfers.tabCompleted' },
    { key: 'Cancelled', labelKey: 'stockTransfers.tabCancelled' },
  ];

  return (
    <div className="space-y-5">
      {/* Top Action Header */}
      <div className="bg-card border border-border rounded-2xl p-5 shadow-sm flex flex-wrap items-center justify-between gap-4">
        <div className="flex items-start gap-3">
          <div className="w-10 h-10 rounded-xl bg-primary/10 text-primary flex items-center justify-center shrink-0">
            <ArrowLeftRight size={20} />
          </div>
          <div>
            <h2 className="text-base font-bold text-foreground m-0">
              {getTranslation(lang, 'stockTransfers.pageTitle')}
            </h2>
            <p className="text-xs text-muted-foreground mt-1 m-0">
              {getTranslation(lang, 'stockTransfers.pageSubtitle')}
            </p>
          </div>
        </div>

        <div className="flex items-center gap-2.5">
          <button
            type="button"
            onClick={() => void loadTransfers()}
            disabled={isLoading}
            className="inline-flex items-center gap-1.5 h-9 px-3 rounded-lg border border-border bg-background hover:bg-muted text-xs font-semibold text-foreground transition-colors"
          >
            <RefreshCw size={14} className={isLoading ? 'animate-spin' : ''} />
            <span>{getTranslation(lang, 'branches.refreshBtn')}</span>
          </button>

          <button
            type="button"
            onClick={() => setIsNewTransferOpen(true)}
            className="inline-flex items-center gap-1.5 h-9 px-4 rounded-lg bg-primary text-primary-foreground hover:bg-primary/90 text-xs font-bold transition-colors"
          >
            <Plus size={14} />
            <span>{getTranslation(lang, 'stockTransfers.newTransferBtn')}</span>
          </button>
        </div>
      </div>

      {/* Status Filter Tabs & Search */}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap items-center gap-1.5 p-1 rounded-xl bg-muted/60 border border-border">
          {TABS.map((tab) => {
            const active = statusFilter === tab.key;
            return (
              <button
                key={tab.key}
                type="button"
                onClick={() => setStatusFilter(tab.key)}
                className={`inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg text-xs font-bold transition-colors ${
                  active
                    ? 'bg-card text-primary shadow-sm border border-border'
                    : 'text-muted-foreground hover:text-foreground'
                }`}
              >
                <span>{getTranslation(lang, tab.labelKey)}</span>
                <span className="px-1.5 py-0.2 rounded-full bg-muted text-[10px] tabular-nums">
                  {formatLatinNumber(counts[tab.key])}
                </span>
              </button>
            );
          })}
        </div>

        <div className="relative w-full sm:w-72">
          <Search
            size={14}
            className="absolute top-1/2 -translate-y-1/2 start-3 text-muted-foreground pointer-events-none"
          />
          <input
            type="text"
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
            placeholder={getTranslation(lang, 'stockTransfers.searchPlaceholder')}
            className="w-full h-9 ps-9 pe-3 rounded-lg border border-border bg-card text-xs font-medium text-foreground focus:outline-none focus:ring-2 focus:ring-ring/30"
          />
        </div>
      </div>

      {loadError && (
        <div className="p-4 rounded-xl bg-destructive/10 border border-destructive/30 text-destructive text-xs font-semibold flex items-center gap-2">
          <AlertCircle size={16} />
          <span>{loadError}</span>
        </div>
      )}

      {isLoading ? (
        <div className="bg-card border border-border rounded-2xl p-12 flex items-center justify-center gap-2 text-xs text-muted-foreground">
          <Loader2 size={18} className="animate-spin text-primary" />
          <span>{getTranslation(lang, 'stockTransfers.loadingLabel')}</span>
        </div>
      ) : filteredTransfers.length === 0 ? (
        <div className="bg-card border border-border rounded-2xl p-12 text-center space-y-2">
          <Truck size={28} className="mx-auto text-muted-foreground/60" />
          <p className="text-xs font-semibold text-muted-foreground m-0">
            {getTranslation(lang, 'stockTransfers.emptyState')}
          </p>
        </div>
      ) : (
        <div className="space-y-3">
          {filteredTransfers.map((tr) => {
            const isBusy = actingTransferId === tr.id;
            const totalQty = (tr.items || []).reduce((sum, item) => sum + item.quantity, 0);
            const allowReceive = tr.status === 'InTransit' && canActOnBranch(tr.toBranchId);
            const allowCancel =
              tr.status === 'InTransit' &&
              (canActOnBranch(tr.fromBranchId) || canActOnBranch(tr.toBranchId));

            return (
              <div
                key={tr.id}
                className="bg-card border border-border rounded-2xl p-5 shadow-sm space-y-4"
              >
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <div className="flex flex-wrap items-center gap-2.5">
                    <span
                      className="px-2.5 py-1 rounded-lg bg-primary/10 text-primary font-mono text-xs font-extrabold"
                      dir="ltr"
                    >
                      {tr.transferNumber}
                    </span>
                    {getStatusBadge(tr.status)}
                    <span className="inline-flex items-center gap-1 text-[11px] text-muted-foreground tabular-nums">
                      <Clock size={12} />
                      <span>{formatLatinDateTime(tr.dispatchedAtUtc)}</span>
                    </span>
                  </div>

                  <div className="flex flex-wrap items-center gap-2">
                    <button
                      type="button"
                      onClick={() => setManifestTransfer(mapDtoToManifestRecord(tr))}
                      className="inline-flex items-center gap-1.5 h-8 px-2.5 rounded-lg border border-border bg-background hover:bg-muted text-xs font-semibold text-foreground"
                    >
                      <Printer size={13} />
                      <span>{getTranslation(lang, 'stockTransfers.printManifestBtn')}</span>
                    </button>

                    {allowCancel && (
                      <button
                        type="button"
                        disabled={isBusy}
                        onClick={() => void handleCancelTransfer(tr)}
                        className="inline-flex items-center gap-1.5 h-8 px-3 rounded-lg border border-destructive/30 text-destructive hover:bg-destructive/10 text-xs font-bold"
                      >
                        {isBusy ? <Loader2 size={13} className="animate-spin" /> : <XCircle size={13} />}
                        <span>{getTranslation(lang, 'stockTransfers.cancelRestoreBtn')}</span>
                      </button>
                    )}

                    {allowReceive && (
                      <button
                        type="button"
                        disabled={isBusy}
                        onClick={() => void handleConfirmReceipt(tr)}
                        className="inline-flex items-center gap-1.5 h-8 px-3.5 rounded-lg bg-emerald-600 hover:bg-emerald-700 text-white text-xs font-bold transition-colors"
                      >
                        {isBusy ? (
                          <Loader2 size={13} className="animate-spin" />
                        ) : (
                          <CheckCircle2 size={13} />
                        )}
                        <span>{getTranslation(lang, 'stockTransfers.confirmReceiptBtn')}</span>
                      </button>
                    )}
                  </div>
                </div>

                {/* Route Strip */}
                <div className="grid grid-cols-1 md:grid-cols-11 gap-3 items-center p-3 rounded-xl bg-muted/40 border border-border/60 text-xs">
                  <div className="md:col-span-5 flex items-center gap-2 min-w-0">
                    <Building2 size={15} className="text-primary shrink-0" />
                    <div className="min-w-0">
                      <div className="font-bold text-foreground truncate" dir="auto">
                        {tr.fromBranchCode} — {tr.fromBranchName}
                      </div>
                      <div className="text-[11px] text-muted-foreground truncate" dir="auto">
                        {tr.fromWarehouseName}
                      </div>
                    </div>
                  </div>

                  <div className="md:col-span-1 flex justify-center text-muted-foreground">
                    {isAr ? <ArrowLeft size={16} /> : <ArrowRight size={16} />}
                  </div>

                  <div className="md:col-span-5 flex items-center gap-2 min-w-0">
                    <Building2 size={15} className="text-emerald-600 dark:text-emerald-400 shrink-0" />
                    <div className="min-w-0">
                      <div className="font-bold text-foreground truncate" dir="auto">
                        {tr.toBranchCode} — {tr.toBranchName}
                      </div>
                      <div className="text-[11px] text-muted-foreground truncate" dir="auto">
                        {tr.toWarehouseName}
                      </div>
                    </div>
                  </div>
                </div>

                {/* Items List */}
                <div className="space-y-1.5">
                  <div className="text-[11px] font-bold text-muted-foreground flex items-center justify-between">
                    <span className="flex items-center gap-1.5">
                      <Package size={12} />
                      <span>{getTranslation(lang, 'stockTransfers.itemsManifestLabel')}</span>
                    </span>
                    <span className="tabular-nums">
                      {formatLatinNumber(totalQty)} {getTranslation(lang, 'stockTransfers.unitsLabel')}
                    </span>
                  </div>
                  <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-2">
                    {(tr.items || []).map((item) => (
                      <div
                        key={item.id}
                        className="px-3 py-2 rounded-lg border border-border/60 bg-background flex items-center justify-between gap-2 text-xs"
                      >
                        <div className="min-w-0">
                          <div className="font-semibold text-foreground truncate" dir="auto">
                            {item.productName}
                          </div>
                          <div className="font-mono text-[10px] text-muted-foreground" dir="ltr">
                            {item.sku}
                          </div>
                        </div>
                        <span className="px-2 py-0.5 rounded bg-muted font-bold tabular-nums shrink-0">
                          ×{formatLatinNumber(item.quantity)}
                        </span>
                      </div>
                    ))}
                  </div>
                </div>

                {tr.notes && (
                  <p className="text-xs text-muted-foreground m-0 pt-2 border-t border-border/50" dir="auto">
                    {tr.notes}
                  </p>
                )}
              </div>
            );
          })}
        </div>
      )}

      <CreateTransferModal
        isOpen={isNewTransferOpen}
        onClose={() => setIsNewTransferOpen(false)}
        lang={lang}
        warehouses={warehouses}
        products={products}
        onCreated={(created) => {
          toast.success(
            getTranslation(lang, 'stockTransfers.dispatchedToast').replace(
              '{number}',
              created.transferNumber
            )
          );
          void loadTransfers();
          onInventoryMutated?.();
        }}
      />

      {manifestTransfer && (
        <TransferManifestModal
          isOpen={true}
          transfer={manifestTransfer}
          onClose={() => setManifestTransfer(null)}
          lang={lang}
        />
      )}
    </div>
  );
}
