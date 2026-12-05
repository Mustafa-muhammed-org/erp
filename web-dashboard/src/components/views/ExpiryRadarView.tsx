import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  AlertTriangle,
  Ban,
  CalendarClock,
  CheckCircle2,
  Printer,
  RefreshCw,
  RotateCcw,
  Search,
  ShieldAlert,
  Tag,
  Trash2,
  X,
} from 'lucide-react';
import { toast } from 'sonner';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { ModalBackdropPortal } from '../ui/dialog';
import EmptyState from '../ui/EmptyState';
import TableSkeleton from '../ui/TableSkeleton';
import { useSettings } from '../../context/settings-context';
import { useBranch } from '../../context/BranchContext';
import { usePermissions } from '../../hooks/usePermissions';
import { getTranslation } from '../../lib/i18n';
import { formatLatinDate, formatLatinNumber, toLatinDigits } from '../../lib/formatters';
import {
  BatchApiError,
  createExpiryClearancePromo,
  disposeExpiredBatch,
  fetchExpiryRadarSummary,
  fetchInventoryBatches,
  returnBatchToSupplier,
  setBatchQuarantine,
  triggerExpiryScan,
} from '../../services/batchService';
import { fetchSuppliers, fetchTreasuryAccounts, TreasuryCashBoxOption } from '../../services/purchasesService';
import type { ExpiryRadarSummary, InventoryBatchItem } from '../../types/batches';
import type { Warehouse } from '../../types/warehouse';

interface ExpiryRadarViewProps {
  warehouses?: Warehouse[];
  lang?: 'ar' | 'en';
}

type AlertFilter = 'ALL' | 'Critical' | 'Warning' | 'Expired' | 'Safe' | 'Quarantined';

function escapeHtml(text: string): string {
  return text
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;')
    .replaceAll("'", '&#39;');
}

function printBatchLabels(
  batches: InventoryBatchItem[],
  formatPrice: (amount: number) => string,
  title: string,
): void {
  if (batches.length === 0) return;
  const frame = document.createElement('iframe');
  frame.style.position = 'fixed';
  frame.style.right = '0';
  frame.style.bottom = '0';
  frame.style.width = '0';
  frame.style.height = '0';
  frame.style.border = '0';
  document.body.appendChild(frame);

  const doc = frame.contentWindow?.document;
  if (!doc) {
    document.body.removeChild(frame);
    return;
  }

  const cardsHtml = batches
    .map((b) => {
      const code = toLatinDigits(b.barcode || b.productBarcode || b.batchNumber || b.productSku);
      const expStr = toLatinDigits(b.expiryDate);
      const lotStr = toLatinDigits(b.batchNumber);
      const priceStr = toLatinDigits(formatPrice(b.productSellingPrice));
      return `
        <div class="sticker-card">
          <div class="store-brand">ZILOX ERP • BATCH LOT</div>
          <div class="product-title" dir="auto">${escapeHtml(b.productName)}</div>
          <div class="lot-row" dir="ltr">LOT: <strong>${escapeHtml(lotStr)}</strong></div>
          <div class="exp-row" dir="ltr">EXP: <strong>${escapeHtml(expStr)}</strong></div>
          <div class="barcode-number" dir="ltr">${escapeHtml(code)}</div>
          <div class="price-row" dir="ltr">${escapeHtml(priceStr)}</div>
        </div>
      `;
    })
    .join('');

  doc.open();
  doc.write(`<!DOCTYPE html>
<html>
<head>
  <title>${escapeHtml(title)}</title>
  <style>
    @page { size: A4 portrait; margin: 8mm; }
    body { font-family: system-ui, -apple-system, sans-serif; margin: 0; padding: 0; background: #fff; color: #000; }
    .sheet-grid { display: grid; grid-template-columns: repeat(3, 1fr); gap: 6mm; padding: 4mm; }
    .sticker-card { border: 1px dashed #64748b; border-radius: 6px; padding: 8px; text-align: center; page-break-inside: avoid; }
    .store-brand { font-size: 8px; font-weight: 700; color: #475569; margin-bottom: 3px; }
    .product-title { font-size: 11px; font-weight: 800; margin-bottom: 3px; }
    .lot-row, .exp-row { font-size: 10px; margin: 2px 0; }
    .exp-row { color: #b91c1c; font-weight: 700; }
    .barcode-number { font-size: 10px; font-weight: 700; letter-spacing: 1px; margin-top: 4px; }
    .price-row { font-size: 11px; font-weight: 800; color: #047857; margin-top: 3px; }
  </style>
</head>
<body>
  <div class="sheet-grid">${cardsHtml}</div>
</body>
</html>`);
  doc.close();

  setTimeout(() => {
    frame.contentWindow?.focus();
    frame.contentWindow?.print();
    setTimeout(() => {
      if (document.body.contains(frame)) {
        document.body.removeChild(frame);
      }
    }, 1000);
  }, 300);
}

export default function ExpiryRadarView({ warehouses = [], lang = 'ar' }: ExpiryRadarViewProps) {
  const { effectiveLanguage, formatMoney } = useSettings();
  const locale: 'ar' | 'en' = effectiveLanguage === 'en' || lang === 'en' ? 'en' : 'ar';
  const t = useCallback(
    (key: string, params?: Record<string, string | number>) => {
      let val = getTranslation(locale, key);
      if (params) {
        Object.entries(params).forEach(([k, v]) => {
          val = val.replaceAll(`{${k}}`, String(v));
        });
      }
      return val;
    },
    [locale],
  );

  const { activeBranchId, isAllBranchesMode } = useBranch();
  const { hasPermission, canViewCostPrice } = usePermissions();
  const canManageBatches = hasPermission('inventory.batches.manage');

  const [batches, setBatches] = useState<InventoryBatchItem[]>([]);
  const [summary, setSummary] = useState<ExpiryRadarSummary | null>(null);
  const [loading, setLoading] = useState(true);
  const [scanning, setScanning] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const [searchQuery, setSearchQuery] = useState('');
  const [warehouseFilter, setWarehouseFilter] = useState('ALL');
  const [alertFilter, setAlertFilter] = useState<AlertFilter>('ALL');
  const [includeDepleted, setIncludeDepleted] = useState(false);

  // Action Modals
  const [promoTarget, setPromoTarget] = useState<InventoryBatchItem | null>(null);
  const [promoDiscount, setPromoDiscount] = useState('25');
  const [promoTag, setPromoTag] = useState('NEAR_EXPIRY_CLEARANCE');

  const [disposeTarget, setDisposeTarget] = useState<InventoryBatchItem | null>(null);
  const [disposeReason, setDisposeReason] = useState('');
  const [disposeNotes, setDisposeNotes] = useState('');

  const [returnTarget, setReturnTarget] = useState<InventoryBatchItem | null>(null);
  const [returnQty, setReturnQty] = useState('');
  const [returnSupplierId, setReturnSupplierId] = useState('');
  const [returnRefundMethod, setReturnRefundMethod] = useState<'SUPPLIER_CREDIT' | 'CASH_REFUND'>('SUPPLIER_CREDIT');
  const [returnCashBoxId, setReturnCashBoxId] = useState('');
  const [returnReason, setReturnReason] = useState('');
  const [suppliers, setSuppliers] = useState<Array<{ id: string; company: string }>>([]);
  const [cashBoxes, setCashBoxes] = useState<TreasuryCashBoxOption[]>([]);

  const [submitting, setSubmitting] = useState(false);

  const translateApiError = useCallback(
    (err: unknown) => {
      if (err instanceof BatchApiError) {
        return getTranslation(
          locale,
          `errors.ERR.${err.domain}.${err.errorCode}`,
          getTranslation(locale, 'errors.ERR.COMMON.ERR_UNKNOWN'),
        );
      }
      return getTranslation(locale, 'errors.ERR.COMMON.ERR_NETWORK');
    },
    [locale],
  );

  const loadData = useCallback(async () => {
    setLoading(true);
    setErrorMsg(null);
    try {
      const branchParam = isAllBranchesMode ? null : activeBranchId;
      const whParam = warehouseFilter === 'ALL' ? null : warehouseFilter;
      const [rows, radar] = await Promise.all([
        fetchInventoryBatches({
          branchId: branchParam,
          warehouseId: whParam,
          alertLevel: alertFilter === 'Quarantined' || alertFilter === 'ALL' ? null : alertFilter,
          status: alertFilter === 'Quarantined' ? 'Quarantined' : null,
          includeDepleted,
        }),
        fetchExpiryRadarSummary({
          branchId: branchParam,
          warehouseId: whParam,
        }),
      ]);
      setBatches(rows);
      setSummary(radar);
    } catch (err) {
      setErrorMsg(translateApiError(err));
    } finally {
      setLoading(false);
    }
  }, [activeBranchId, isAllBranchesMode, warehouseFilter, alertFilter, includeDepleted, translateApiError]);

  useEffect(() => {
    void Promise.resolve().then(() => loadData());
  }, [loadData]);

  useEffect(() => {
    const handler = () => {
      void loadData();
    };
    window.addEventListener('zilox_realtime_expiry', handler);
    window.addEventListener('zilox_realtime_inventory', handler);
    return () => {
      window.removeEventListener('zilox_realtime_expiry', handler);
      window.removeEventListener('zilox_realtime_inventory', handler);
    };
  }, [loadData]);

  const filteredBatches = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    if (!q) return batches;
    return batches.filter(
      (b) =>
        b.batchNumber.toLowerCase().includes(q) ||
        b.productName.toLowerCase().includes(q) ||
        b.productSku.toLowerCase().includes(q) ||
        (b.productBarcode && b.productBarcode.toLowerCase().includes(q)) ||
        (b.barcode && b.barcode.toLowerCase().includes(q)),
    );
  }, [batches, searchQuery]);

  async function handleScanNow() {
    if (scanning) return;
    setScanning(true);
    try {
      const res = await triggerExpiryScan();
      setSummary(res.summary);
      toast.success(t('inventory.expiry.scanCompleted', { count: res.scannedBatches }));
      await loadData();
    } catch (err) {
      toast.error(translateApiError(err));
    } finally {
      setScanning(false);
    }
  }

  async function handleApplyPromo(e: React.FormEvent) {
    e.preventDefault();
    if (!promoTarget || submitting) return;
    const pct = Number(promoDiscount);
    setSubmitting(true);
    try {
      await createExpiryClearancePromo(promoTarget.id, {
        clearanceDiscountPercent: pct,
        clearanceBundleTag: promoTag.trim() || undefined,
      });
      toast.success(t('inventory.expiry.promoApplied'));
      setPromoTarget(null);
      await loadData();
    } catch (err) {
      toast.error(translateApiError(err));
    } finally {
      setSubmitting(false);
    }
  }

  async function handleDisposeBatch(e: React.FormEvent) {
    e.preventDefault();
    if (!disposeTarget || submitting) return;
    setSubmitting(true);
    try {
      await disposeExpiredBatch(disposeTarget.id, {
        reason: disposeReason.trim() || t('inventory.expiry.disposeReasonDefault'),
        notes: disposeNotes.trim() || undefined,
      });
      toast.success(t('inventory.expiry.disposeSuccess'));
      setDisposeTarget(null);
      setDisposeReason('');
      setDisposeNotes('');
      await loadData();
    } catch (err) {
      toast.error(translateApiError(err));
    } finally {
      setSubmitting(false);
    }
  }

  async function openReturnModal(batch: InventoryBatchItem) {
    setReturnTarget(batch);
    setReturnQty(String(batch.availableQuantity));
    setReturnSupplierId(batch.supplierId || '');
    setReturnRefundMethod('SUPPLIER_CREDIT');
    setReturnReason('');
    try {
      const [supList, boxList] = await Promise.all([fetchSuppliers(), fetchTreasuryAccounts()]);
      setSuppliers(supList.map((s) => ({ id: s.id, company: s.companyName })));
      setCashBoxes(boxList);
      if (!batch.supplierId && supList.length > 0) {
        setReturnSupplierId(supList[0].id);
      }
      if (boxList.length > 0) {
        setReturnCashBoxId(boxList[0].id);
      }
    } catch {
      toast.error(t('errors.ERR.COMMON.ERR_NETWORK'));
    }
  }

  async function handleReturnToSupplier(e: React.FormEvent) {
    e.preventDefault();
    if (!returnTarget || submitting) return;
    const qty = Number(returnQty);
    setSubmitting(true);
    try {
      await returnBatchToSupplier(returnTarget.id, {
        supplierId: returnSupplierId || undefined,
        quantity: qty,
        refundMethod: returnRefundMethod,
        cashBoxId: returnRefundMethod === 'CASH_REFUND' ? returnCashBoxId || undefined : undefined,
        reason: returnReason.trim() || undefined,
      });
      toast.success(t('inventory.expiry.returnSuccess'));
      setReturnTarget(null);
      await loadData();
    } catch (err) {
      toast.error(translateApiError(err));
    } finally {
      setSubmitting(false);
    }
  }

  async function handleToggleQuarantine(batch: InventoryBatchItem) {
    if (submitting) return;
    setSubmitting(true);
    try {
      const nextQ = batch.status !== 'Quarantined';
      await setBatchQuarantine(batch.id, { quarantined: nextQ });
      toast.success(t('inventory.expiry.quarantineUpdated'));
      await loadData();
    } catch (err) {
      toast.error(translateApiError(err));
    } finally {
      setSubmitting(false);
    }
  }

  function renderCountdownBadge(batch: InventoryBatchItem) {
    if (batch.status === 'WrittenOff') {
      return (
        <span className="inline-flex items-center gap-1 rounded-full border border-border bg-muted px-2.5 py-0.5 text-[11px] font-bold text-muted-foreground">
          {t('inventory.expiry.badgeWrittenOff')}
        </span>
      );
    }
    if (batch.status === 'Depleted' || batch.remainingQuantity <= 0) {
      return (
        <span className="inline-flex items-center gap-1 rounded-full border border-border bg-muted px-2.5 py-0.5 text-[11px] font-bold text-muted-foreground">
          {t('inventory.expiry.badgeDepleted')}
        </span>
      );
    }
    if (batch.status === 'Quarantined') {
      return (
        <span className="inline-flex items-center gap-1 rounded-full border border-purple-500/20 bg-purple-500/10 px-2.5 py-0.5 text-[11px] font-bold text-purple-600 dark:text-purple-400">
          {t('inventory.expiry.badgeQuarantined')}
        </span>
      );
    }
    if (batch.daysRemaining <= 0 || batch.alertLevel === 'Expired') {
      return (
        <span className="inline-flex items-center gap-1 rounded-full border border-rose-500/20 bg-rose-500/10 px-2.5 py-0.5 text-[11px] font-bold text-rose-600 dark:text-rose-400">
          <Ban className="h-3 w-3" />
          {batch.daysRemaining === 0
            ? t('inventory.expiry.expiresToday')
            : t('inventory.expiry.expiredDaysAgo', { days: Math.abs(batch.daysRemaining) })}
        </span>
      );
    }
    if (batch.alertLevel === 'Critical') {
      return (
        <span className="inline-flex items-center gap-1 rounded-full border border-rose-500/20 bg-rose-500/10 px-2.5 py-0.5 text-[11px] font-bold text-rose-600 dark:text-rose-400">
          <AlertTriangle className="h-3 w-3" />
          {t('inventory.expiry.daysLeft', { days: batch.daysRemaining })}
        </span>
      );
    }
    if (batch.alertLevel === 'Warning') {
      return (
        <span className="inline-flex items-center gap-1 rounded-full border border-amber-500/20 bg-amber-500/10 px-2.5 py-0.5 text-[11px] font-bold text-amber-600 dark:text-amber-400">
          <CalendarClock className="h-3 w-3" />
          {t('inventory.expiry.daysLeft', { days: batch.daysRemaining })}
        </span>
      );
    }
    return (
      <span className="inline-flex items-center gap-1 rounded-full border border-emerald-500/20 bg-emerald-500/10 px-2.5 py-0.5 text-[11px] font-bold text-emerald-600 dark:text-emerald-400">
        <CheckCircle2 className="h-3 w-3" />
        {t('inventory.expiry.daysLeft', { days: batch.daysRemaining })}
      </span>
    );
  }

  return (
    <div className="space-y-5 p-4 md:p-6">
      {/* Header */}
      <div className="flex flex-col gap-3 rounded-2xl border border-border bg-card p-5 shadow-2xs sm:flex-row sm:items-center sm:justify-between">
        <div className="flex items-start gap-3">
          <div className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl border border-primary/20 bg-primary/10 text-primary">
            <CalendarClock className="h-5 w-5" />
          </div>
          <div>
            <h1 className="text-lg font-bold text-foreground">{t('inventory.expiry.radarTitle')}</h1>
            <p className="text-xs text-muted-foreground">{t('inventory.expiry.radarSubtitle')}</p>
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          {filteredBatches.length > 0 && (
            <Button
              type="button"
              variant="outline"
              size="sm"
              onClick={() => printBatchLabels(filteredBatches, formatMoney, t('inventory.expiry.printBatchLabels'))}
            >
              <Printer className="h-4 w-4 me-1.5" />
              {t('inventory.expiry.printBatchLabels')}
            </Button>
          )}
          {canManageBatches && (
            <Button type="button" size="sm" onClick={handleScanNow} disabled={scanning}>
              <RefreshCw className={`h-4 w-4 me-1.5 ${scanning ? 'animate-spin' : ''}`} />
              {scanning ? t('inventory.expiry.scanning') : t('inventory.expiry.scanNow')}
            </Button>
          )}
        </div>
      </div>

      {/* KPI Summary Cards */}
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-4">
        <div className="rounded-2xl border border-amber-500/20 bg-card p-4 shadow-2xs">
          <p className="text-xs font-semibold text-muted-foreground">{t('inventory.expiry.kpiWarning')}</p>
          <p className="mt-2 text-2xl font-extrabold text-amber-600 dark:text-amber-400" dir="ltr">
            {formatLatinNumber(summary?.expiringWarningCount ?? 0)}
          </p>
          {canViewCostPrice && (
            <p className="mt-1 text-[11px] text-muted-foreground" dir="ltr">
              {formatMoney(summary?.warningValueAtRisk ?? 0)}
            </p>
          )}
        </div>

        <div className="rounded-2xl border border-rose-500/20 bg-card p-4 shadow-2xs">
          <p className="text-xs font-semibold text-muted-foreground">{t('inventory.expiry.kpiCritical')}</p>
          <p className="mt-2 text-2xl font-extrabold text-rose-600 dark:text-rose-400" dir="ltr">
            {formatLatinNumber(summary?.criticalCount ?? 0)}
          </p>
          {canViewCostPrice && (
            <p className="mt-1 text-[11px] text-muted-foreground" dir="ltr">
              {formatMoney(summary?.criticalValueAtRisk ?? 0)}
            </p>
          )}
        </div>

        <div className="rounded-2xl border border-destructive/30 bg-card p-4 shadow-2xs">
          <p className="text-xs font-semibold text-muted-foreground">{t('inventory.expiry.kpiExpired')}</p>
          <p className="mt-2 text-2xl font-extrabold text-destructive" dir="ltr">
            {formatLatinNumber(summary?.expiredCount ?? 0)}
          </p>
          {canViewCostPrice && (
            <p className="mt-1 text-[11px] text-muted-foreground" dir="ltr">
              {formatMoney(summary?.expiredLossValue ?? 0)}
            </p>
          )}
        </div>

        <div className="rounded-2xl border border-primary/20 bg-card p-4 shadow-2xs">
          <p className="text-xs font-semibold text-muted-foreground">{t('inventory.expiry.kpiValueAtRisk')}</p>
          <p className="mt-2 text-2xl font-extrabold text-primary" dir="ltr">
            {canViewCostPrice ? formatMoney(summary?.totalValueAtRisk ?? 0) : formatLatinNumber(summary?.quarantinedCount ?? 0)}
          </p>
          <p className="mt-1 text-[11px] text-muted-foreground">
            {t('inventory.expiry.filterQuarantined')}: {formatLatinNumber(summary?.quarantinedCount ?? 0)}
          </p>
        </div>
      </div>

      {/* Filters Toolbar */}
      <div className="flex flex-col gap-3 rounded-2xl border border-border bg-card p-4 shadow-2xs lg:flex-row lg:items-center lg:justify-between">
        <div className="flex flex-1 flex-wrap items-center gap-2">
          <div className="relative min-w-[240px] flex-1 max-w-md">
            <Search className="pointer-events-none absolute top-1/2 start-3 h-4 w-4 -translate-y-1/2 text-muted-foreground" />
            <Input
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
              placeholder={t('inventory.expiry.searchPlaceholder')}
              className="ps-9 rounded-xl text-xs"
            />
          </div>

          <select
            value={warehouseFilter}
            onChange={(e) => setWarehouseFilter(e.target.value)}
            className="h-9 rounded-xl border border-input bg-background px-3 text-xs text-foreground"
          >
            <option value="ALL">{t('inventory.expiry.allWarehouses')}</option>
            {warehouses.map((w) => (
              <option key={w.id} value={w.id}>
                {locale === 'ar' ? w.nameAr : w.nameEn || w.nameAr}
              </option>
            ))}
          </select>

          <label className="inline-flex items-center gap-2 text-xs text-muted-foreground cursor-pointer select-none px-2">
            <input
              type="checkbox"
              checked={includeDepleted}
              onChange={(e) => setIncludeDepleted(e.target.checked)}
              className="rounded border-input"
            />
            {t('inventory.expiry.includeDepleted')}
          </label>
        </div>

        <div className="flex flex-wrap items-center gap-1 rounded-xl bg-muted p-1">
          {(['ALL', 'Critical', 'Warning', 'Expired', 'Safe', 'Quarantined'] as AlertFilter[]).map((f) => {
            const labelKey =
              f === 'ALL'
                ? 'inventory.expiry.filterAll'
                : f === 'Critical'
                  ? 'inventory.expiry.filterCritical'
                  : f === 'Warning'
                    ? 'inventory.expiry.filterWarning'
                    : f === 'Expired'
                      ? 'inventory.expiry.filterExpired'
                      : f === 'Safe'
                        ? 'inventory.expiry.filterSafe'
                        : 'inventory.expiry.filterQuarantined';
            const active = alertFilter === f;
            return (
              <button
                key={f}
                type="button"
                onClick={() => setAlertFilter(f)}
                className={`rounded-lg px-3 py-1.5 text-xs font-semibold transition-colors ${
                  active ? 'bg-card text-primary shadow-2xs' : 'text-muted-foreground hover:text-foreground'
                }`}
              >
                {t(labelKey)}
              </button>
            );
          })}
        </div>
      </div>

      {/* Error Banner */}
      {errorMsg && (
        <div className="flex items-center justify-between rounded-2xl border border-rose-500/20 bg-rose-500/10 p-3.5 text-xs font-semibold text-rose-600 dark:text-rose-400">
          <span>{errorMsg}</span>
          <Button type="button" variant="outline" size="sm" onClick={() => void loadData()}>
            <RefreshCw className="h-3.5 w-3.5 me-1" />
            {t('inventory.expiry.scanNow')}
          </Button>
        </div>
      )}

      {/* Table */}
      <div className="overflow-hidden rounded-2xl border border-border bg-card shadow-2xs">
        {loading ? (
          <div className="p-4">
            <table className="w-full">
              <tbody>
                <TableSkeleton rows={6} columns={8} />
              </tbody>
            </table>
          </div>
        ) : filteredBatches.length === 0 ? (
          <div className="p-8">
            <EmptyState
              lang={lang}
              icon={<CalendarClock className="w-10 h-10" />}
              title={t('inventory.expiry.emptyTitle')}
              subtitle={t('inventory.expiry.emptyHint')}
            />
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-start text-xs">
              <thead className="border-b border-border bg-muted/50 text-muted-foreground">
                <tr>
                  <th className="px-4 py-3 text-start font-semibold">{t('inventory.expiry.colBatch')}</th>
                  <th className="px-4 py-3 text-start font-semibold">{t('inventory.expiry.colProduct')}</th>
                  <th className="px-4 py-3 text-start font-semibold">{t('inventory.expiry.colWarehouse')}</th>
                  <th className="px-4 py-3 text-start font-semibold">{t('inventory.expiry.colExpiry')}</th>
                  <th className="px-4 py-3 text-start font-semibold">{t('inventory.expiry.colQty')}</th>
                  {canViewCostPrice && (
                    <th className="px-4 py-3 text-start font-semibold">{t('inventory.expiry.colCostValue')}</th>
                  )}
                  <th className="px-4 py-3 text-start font-semibold">{t('inventory.expiry.colStatus')}</th>
                  <th className="px-4 py-3 text-end font-semibold">{t('inventory.expiry.colActions')}</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border">
                {filteredBatches.map((batch) => {
                  const isActiveLot = batch.remainingQuantity > 0 && batch.status !== 'WrittenOff';
                  const canPromo =
                    canManageBatches &&
                    isActiveLot &&
                    batch.daysRemaining > 0 &&
                    batch.status !== 'Expired' &&
                    batch.status !== 'Quarantined';
                  const canReturn = canManageBatches && isActiveLot && batch.availableQuantity > 0;
                  const canDispose = canManageBatches && isActiveLot && batch.reservedQuantity === 0;

                  return (
                    <tr key={batch.id} className="hover:bg-muted/30 transition-colors">
                      <td className="px-4 py-3 font-semibold text-foreground">
                        <span dir="ltr" className="inline-block rounded-lg border border-border bg-muted/60 px-2 py-0.5 font-bold">
                          {toLatinDigits(batch.batchNumber)}
                        </span>
                        {batch.clearanceDiscountPercent && batch.clearanceDiscountPercent > 0 ? (
                          <span className="ms-1.5 inline-flex items-center gap-1 rounded-full border border-emerald-500/20 bg-emerald-500/10 px-2 py-0.5 text-[10px] font-bold text-emerald-600 dark:text-emerald-400">
                            <Tag className="h-2.5 w-2.5" />
                            {t('inventory.expiry.clearanceTag', { pct: batch.clearanceDiscountPercent })}
                          </span>
                        ) : null}
                      </td>
                      <td className="px-4 py-3">
                        <div className="font-semibold text-foreground" dir="auto">
                          {batch.productName}
                        </div>
                        <div className="text-[11px] text-muted-foreground" dir="ltr">
                          {toLatinDigits(batch.productSku)}
                        </div>
                      </td>
                      <td className="px-4 py-3 text-foreground" dir="auto">
                        {batch.warehouseName}
                      </td>
                      <td className="px-4 py-3">
                        <div className="font-semibold text-foreground" dir="ltr">
                          {formatLatinDate(batch.expiryDate)}
                        </div>
                        {batch.productionDate && (
                          <div className="text-[10px] text-muted-foreground" dir="ltr">
                            MFG: {formatLatinDate(batch.productionDate)}
                          </div>
                        )}
                      </td>
                      <td className="px-4 py-3" dir="ltr">
                        <span className="font-bold text-foreground">
                          {formatLatinNumber(batch.remainingQuantity)}
                        </span>
                        {batch.reservedQuantity > 0 && (
                          <span className="ms-1 text-[11px] text-amber-600 dark:text-amber-400">
                            ({formatLatinNumber(batch.reservedQuantity)} rsv)
                          </span>
                        )}
                      </td>
                      {canViewCostPrice && (
                        <td className="px-4 py-3 font-semibold text-foreground tabular-nums" dir="ltr">
                          {formatMoney(batch.costValueAtRisk)}
                        </td>
                      )}
                      <td className="px-4 py-3">{renderCountdownBadge(batch)}</td>
                      <td className="px-4 py-3">
                        <div className="flex items-center justify-end gap-1.5">
                          <Button
                            type="button"
                            variant="ghost"
                            size="sm"
                            title={t('inventory.expiry.printBatchLabels')}
                            onClick={() =>
                              printBatchLabels([batch], formatMoney, batch.batchNumber)
                            }
                          >
                            <Printer className="h-3.5 w-3.5" />
                          </Button>

                          {canPromo && (
                            <Button
                              type="button"
                              variant="outline"
                              size="sm"
                              onClick={() => {
                                setPromoTarget(batch);
                                setPromoDiscount(String(batch.clearanceDiscountPercent ?? 25));
                                setPromoTag(batch.clearanceBundleTag || 'NEAR_EXPIRY_CLEARANCE');
                              }}
                            >
                              <Tag className="h-3.5 w-3.5 me-1" />
                              {t('inventory.expiry.actionPromo')}
                            </Button>
                          )}

                          {canReturn && (
                            <Button
                              type="button"
                              variant="outline"
                              size="sm"
                              onClick={() => void openReturnModal(batch)}
                            >
                              <RotateCcw className="h-3.5 w-3.5 me-1" />
                              {t('inventory.expiry.actionReturnSupplier')}
                            </Button>
                          )}

                          {canManageBatches && isActiveLot && (
                            <Button
                              type="button"
                              variant="outline"
                              size="sm"
                              onClick={() => void handleToggleQuarantine(batch)}
                            >
                              <ShieldAlert className="h-3.5 w-3.5 me-1" />
                              {batch.status === 'Quarantined'
                                ? t('inventory.expiry.actionReleaseQuarantine')
                                : t('inventory.expiry.actionQuarantine')}
                            </Button>
                          )}

                          {canDispose && (
                            <Button
                              type="button"
                              variant="destructive"
                              size="sm"
                              onClick={() => {
                                setDisposeTarget(batch);
                                setDisposeReason(t('inventory.expiry.disposeReasonDefault'));
                                setDisposeNotes('');
                              }}
                            >
                              <Trash2 className="h-3.5 w-3.5 me-1" />
                              {t('inventory.expiry.actionDispose')}
                            </Button>
                          )}
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {/* Clearance Promo Modal */}
      {promoTarget && (
        <ModalBackdropPortal onClose={() => setPromoTarget(null)}>
          <form
            onSubmit={handleApplyPromo}
            onClick={(e) => e.stopPropagation()}
            className="w-full max-w-md rounded-2xl border border-border bg-card p-5 shadow-2xl space-y-4"
          >
            <div className="flex items-center justify-between">
              <h3 className="text-sm font-bold text-foreground">{t('inventory.expiry.promoModalTitle')}</h3>
              <button type="button" onClick={() => setPromoTarget(null)} className="text-muted-foreground hover:text-foreground">
                <X className="h-4 w-4" />
              </button>
            </div>
            <div className="rounded-xl border border-border bg-muted/40 p-3 text-xs">
              <div className="font-bold text-foreground" dir="auto">{promoTarget.productName}</div>
              <div className="text-muted-foreground mt-0.5" dir="ltr">
                {promoTarget.batchNumber} • EXP {promoTarget.expiryDate}
              </div>
            </div>
            <div className="space-y-3">
              <div>
                <label className="mb-1 block text-xs font-semibold text-foreground">
                  {t('inventory.expiry.promoDiscountPercent')}
                </label>
                <Input
                  type="number"
                  min={1}
                  max={95}
                  step="0.5"
                  required
                  value={promoDiscount}
                  onChange={(e) => setPromoDiscount(e.target.value)}
                />
              </div>
              <div>
                <label className="mb-1 block text-xs font-semibold text-foreground">
                  {t('inventory.expiry.promoBundleTag')}
                </label>
                <Input
                  type="text"
                  value={promoTag}
                  onChange={(e) => setPromoTag(e.target.value)}
                />
              </div>
            </div>
            <div className="flex items-center justify-end gap-2 pt-2">
              <Button type="button" variant="outline" size="sm" onClick={() => setPromoTarget(null)}>
                {t('inventory.expiry.cancel')}
              </Button>
              <Button type="submit" size="sm" disabled={submitting}>
                {t('inventory.expiry.confirm')}
              </Button>
            </div>
          </form>
        </ModalBackdropPortal>
      )}

      {/* Dispose / Write-Off Modal */}
      {disposeTarget && (
        <ModalBackdropPortal onClose={() => setDisposeTarget(null)}>
          <form
            onSubmit={handleDisposeBatch}
            onClick={(e) => e.stopPropagation()}
            className="w-full max-w-md rounded-2xl border border-border bg-card p-5 shadow-2xl space-y-4"
          >
            <div className="flex items-center justify-between">
              <h3 className="text-sm font-bold text-destructive">{t('inventory.expiry.disposeModalTitle')}</h3>
              <button type="button" onClick={() => setDisposeTarget(null)} className="text-muted-foreground hover:text-foreground">
                <X className="h-4 w-4" />
              </button>
            </div>
            <div className="rounded-xl border border-rose-500/20 bg-rose-500/10 p-3 text-xs text-rose-600 dark:text-rose-400">
              {t('inventory.expiry.disposeWarning')}
            </div>
            <div className="space-y-3">
              <div>
                <label className="mb-1 block text-xs font-semibold text-foreground">
                  {t('inventory.expiry.disposeReason')}
                </label>
                <Input
                  type="text"
                  required
                  value={disposeReason}
                  onChange={(e) => setDisposeReason(e.target.value)}
                />
              </div>
              <div>
                <label className="mb-1 block text-xs font-semibold text-foreground">
                  {t('inventory.expiry.notes')}
                </label>
                <Input
                  type="text"
                  value={disposeNotes}
                  onChange={(e) => setDisposeNotes(e.target.value)}
                />
              </div>
            </div>
            <div className="flex items-center justify-end gap-2 pt-2">
              <Button type="button" variant="outline" size="sm" onClick={() => setDisposeTarget(null)}>
                {t('inventory.expiry.cancel')}
              </Button>
              <Button type="submit" variant="destructive" size="sm" disabled={submitting}>
                {t('inventory.expiry.confirm')}
              </Button>
            </div>
          </form>
        </ModalBackdropPortal>
      )}

      {/* Return to Supplier Modal */}
      {returnTarget && (
        <ModalBackdropPortal onClose={() => setReturnTarget(null)}>
          <form
            onSubmit={handleReturnToSupplier}
            onClick={(e) => e.stopPropagation()}
            className="w-full max-w-md rounded-2xl border border-border bg-card p-5 shadow-2xl space-y-4"
          >
            <div className="flex items-center justify-between">
              <h3 className="text-sm font-bold text-foreground">{t('inventory.expiry.returnModalTitle')}</h3>
              <button type="button" onClick={() => setReturnTarget(null)} className="text-muted-foreground hover:text-foreground">
                <X className="h-4 w-4" />
              </button>
            </div>
            <div className="space-y-3">
              <div>
                <label className="mb-1 block text-xs font-semibold text-foreground">
                  {t('inventory.expiry.returnQty')}
                </label>
                <Input
                  type="number"
                  min={1}
                  max={returnTarget.availableQuantity}
                  step="1"
                  required
                  value={returnQty}
                  onChange={(e) => setReturnQty(e.target.value)}
                />
              </div>
              <div>
                <label className="mb-1 block text-xs font-semibold text-foreground">
                  {t('inventory.expiry.returnSupplier')}
                </label>
                <select
                  value={returnSupplierId}
                  onChange={(e) => setReturnSupplierId(e.target.value)}
                  required
                  className="h-9 w-full rounded-xl border border-input bg-background px-3 text-xs text-foreground"
                >
                  {suppliers.map((s) => (
                    <option key={s.id} value={s.id}>
                      {s.company}
                    </option>
                  ))}
                </select>
              </div>
              <div>
                <label className="mb-1 block text-xs font-semibold text-foreground">
                  {t('inventory.expiry.returnRefundMethod')}
                </label>
                <select
                  value={returnRefundMethod}
                  onChange={(e) => setReturnRefundMethod(e.target.value as 'SUPPLIER_CREDIT' | 'CASH_REFUND')}
                  className="h-9 w-full rounded-xl border border-input bg-background px-3 text-xs text-foreground"
                >
                  <option value="SUPPLIER_CREDIT">{t('inventory.expiry.refundSupplierCredit')}</option>
                  <option value="CASH_REFUND">{t('inventory.expiry.refundCash')}</option>
                </select>
              </div>
              {returnRefundMethod === 'CASH_REFUND' && cashBoxes.length > 0 && (
                <div>
                  <select
                    value={returnCashBoxId}
                    onChange={(e) => setReturnCashBoxId(e.target.value)}
                    className="h-9 w-full rounded-xl border border-input bg-background px-3 text-xs text-foreground"
                  >
                    {cashBoxes.map((cb) => (
                      <option key={cb.id} value={cb.id}>
                        {cb.name}
                      </option>
                    ))}
                  </select>
                </div>
              )}
              <div>
                <label className="mb-1 block text-xs font-semibold text-foreground">
                  {t('inventory.expiry.notes')}
                </label>
                <Input
                  type="text"
                  value={returnReason}
                  onChange={(e) => setReturnReason(e.target.value)}
                />
              </div>
            </div>
            <div className="flex items-center justify-end gap-2 pt-2">
              <Button type="button" variant="outline" size="sm" onClick={() => setReturnTarget(null)}>
                {t('inventory.expiry.cancel')}
              </Button>
              <Button type="submit" size="sm" disabled={submitting}>
                {t('inventory.expiry.confirm')}
              </Button>
            </div>
          </form>
        </ModalBackdropPortal>
      )}
    </div>
  );
}
