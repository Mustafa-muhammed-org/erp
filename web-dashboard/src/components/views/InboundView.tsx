import React, { useState, useEffect, useMemo, useCallback } from 'react';
import {
  CheckCircle2,
  Clock,
  Truck,
  PackageCheck,
  Search,
  RefreshCw,
  AlertCircle,
  MapPin,
  Barcode as BarcodeIcon,
  ShieldAlert
} from 'lucide-react';
import { Warehouse } from '../../types/warehouse';
import { usePermissions } from '../../hooks/usePermissions';
import { getTranslation } from '../../lib/i18n';
import { getStoredJwtToken, getTenantAuthHeaders, silentRefreshSession } from '../../lib/api-client';
import { formatLatinDateTime, formatLatinNumber } from '../../lib/formatters';
import { toast } from 'sonner';

interface BlindGoodsReceiptItem {
  id: string;
  purchaseBillItemId?: string | null;
  productId: string;
  sku: string;
  barcode?: string | null;
  productName: string;
  unitOfMeasure: string;
  orderedQuantity: number;
  receivedQuantity?: number | null;
  discrepancyQuantity: number;
  shelfLocation?: string | null;
  requiresSerialNumber: boolean;
  warrantyMonths: number;
  serialNumbers: string[];
  notes?: string | null;
}

interface BlindGoodsReceiptOrder {
  id: string;
  receiptNumber: string;
  purchaseBillId?: string | null;
  sourceType: string;
  sourceReference: string;
  supplierName: string;
  warehouseId: string;
  warehouseName: string;
  status: 'PENDING_RECEIPT' | 'RECEIVED' | 'CANCELLED';
  hasDiscrepancy: boolean;
  notes?: string | null;
  createdByName: string;
  receivedByName?: string | null;
  receivedAtUtc?: string | null;
  createdAtUtc: string;
  items: BlindGoodsReceiptItem[];
}

interface InboundViewProps {
  lang: 'en' | 'ar';
  warehouses?: Warehouse[];
  onReceiveShipment: (shipmentId: string) => void;
  onOpenNewInbound?: () => void;
}

interface LineEditState {
  receivedQty: string;
  shelfLocation: string;
  serialsText: string;
}

export default function InboundView({
  lang,
  warehouses = [],
  onReceiveShipment
}: InboundViewProps) {
  const isAr = lang === 'ar';
  const tr = useCallback((k: string) => getTranslation(lang, `ui.inboundGoods.${k}`), [lang]);
  const { role, currentUser } = usePermissions();
  const isSingleScopeLocked = (role === 'Storekeeper' && !currentUser?.allBranches) || warehouses.length <= 1;

  const [orders, setOrders] = useState<BlindGoodsReceiptOrder[]>([]);
  const [activeTab, setActiveTab] = useState<'PENDING_RECEIPT' | 'RECEIVED'>('PENDING_RECEIPT');
  const [selectedWarehouseId, setSelectedWarehouseId] = useState<string>('ALL');
  const effectiveWarehouseId = (isSingleScopeLocked && warehouses.length > 0)
    ? warehouses[0].id
    : selectedWarehouseId;
  const [searchQuery, setSearchQuery] = useState('');
  const [isLoading, setIsLoading] = useState<boolean>(() => Boolean(getStoredJwtToken()));
  const [loadError, setLoadError] = useState<string | null>(null);
  const [confirmingOrderId, setConfirmingOrderId] = useState<string | null>(null);

  const [lineEdits, setLineEdits] = useState<Record<string, LineEditState>>({});
  const [orderNotes, setOrderNotes] = useState<Record<string, string>>({});

  const fetchReceipts = useCallback(async () => {
    const token = getStoredJwtToken();
    if (!token) {
      setOrders([]);
      setIsLoading(false);
      setLoadError(null);
      return;
    }

    setIsLoading(true);
    try {
      const qs = effectiveWarehouseId && effectiveWarehouseId !== 'ALL'
        ? `?status=ALL&warehouseId=${encodeURIComponent(effectiveWarehouseId)}`
        : '?status=ALL';
      const url = `/api/goods-receipts${qs}`;
      let res = await fetch(url, {
        headers: getTenantAuthHeaders()
      });
      let body = await res.json().catch(() => null);
      if (res.status === 401 || (res.status === 403 && body?.errorCode === 'ERR_FORBIDDEN_PERMISSION_DENIED')) {
        const refreshed = await silentRefreshSession();
        if (refreshed) {
          res = await fetch(url, {
            headers: getTenantAuthHeaders()
          });
          body = await res.json().catch(() => null);
        }
      }
      if (!res.ok) {
        const code = body?.errorCode || 'ERR_UNKNOWN';
        const domain = body?.domain || 'INVENTORY';
        const msg = getTranslation(
          lang,
          `errors.ERR.${domain}.${code}`,
          getTranslation(lang, `errors.${code}`, getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN'))
        );
        setLoadError(msg);
        return;
      }

      const list: BlindGoodsReceiptOrder[] = Array.isArray(body?.data)
        ? body.data
        : (Array.isArray(body) ? body : []);

      setOrders(list);
      setLoadError(null);

      setLineEdits(prev => {
        const next: Record<string, LineEditState> = { ...prev };
        for (const order of list) {
          for (const item of order.items || []) {
            if (!next[item.id]) {
              const initialQty = item.receivedQuantity ?? item.orderedQuantity;
              next[item.id] = {
                receivedQty: String(initialQty),
                shelfLocation: item.shelfLocation || 'A-01-01',
                serialsText: Array.isArray(item.serialNumbers) ? item.serialNumbers.join('\n') : ''
              };
            }
          }
        }
        return next;
      });
    } catch {
      setLoadError(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
    } finally {
      setIsLoading(false);
    }
  }, [lang, effectiveWarehouseId]);

  useEffect(() => {
    const initialTimer = setTimeout(() => {
      void fetchReceipts();
    }, 0);
    const onInvEvent = () => {
      void fetchReceipts();
    };
    window.addEventListener('zilox_realtime_inventory', onInvEvent);
    window.addEventListener('erp_purchases_updated', onInvEvent);
    window.addEventListener('zilox_auth_changed', onInvEvent);
    return () => {
      clearTimeout(initialTimer);
      window.removeEventListener('zilox_realtime_inventory', onInvEvent);
      window.removeEventListener('erp_purchases_updated', onInvEvent);
      window.removeEventListener('zilox_auth_changed', onInvEvent);
    };
  }, [fetchReceipts]);

  const pendingOrders = useMemo(
    () => orders.filter(o => o.status === 'PENDING_RECEIPT'),
    [orders]
  );

  const receivedOrders = useMemo(
    () => orders.filter(o => o.status === 'RECEIVED'),
    [orders]
  );

  const filteredOrders = useMemo(() => {
    const sourceList = activeTab === 'PENDING_RECEIPT' ? pendingOrders : receivedOrders;
    const q = searchQuery.trim().toLowerCase();
    return sourceList.filter(o => {
      const matchesWh = effectiveWarehouseId === 'ALL' || o.warehouseId === effectiveWarehouseId;
      if (!matchesWh) return false;
      if (!q) return true;
      return (
        o.receiptNumber.toLowerCase().includes(q) ||
        o.sourceReference.toLowerCase().includes(q) ||
        o.supplierName.toLowerCase().includes(q) ||
        o.warehouseName.toLowerCase().includes(q) ||
        o.items.some(it =>
          it.productName.toLowerCase().includes(q) ||
          it.sku.toLowerCase().includes(q) ||
          (it.barcode && it.barcode.toLowerCase().includes(q))
        )
      );
    });
  }, [activeTab, pendingOrders, receivedOrders, effectiveWarehouseId, searchQuery]);

  const totalPendingUnits = useMemo(
    () => pendingOrders.reduce((acc, o) => acc + o.items.reduce((s, it) => s + Number(it.orderedQuantity || 0), 0), 0),
    [pendingOrders]
  );

  const discrepancyCount = useMemo(
    () => receivedOrders.filter(o => o.hasDiscrepancy).length,
    [receivedOrders]
  );

  const updateLineField = (itemId: string, patch: Partial<LineEditState>, fallback: BlindGoodsReceiptItem) => {
    setLineEdits(prev => {
      const existing = prev[itemId] || {
        receivedQty: String(fallback.receivedQuantity ?? fallback.orderedQuantity),
        shelfLocation: fallback.shelfLocation || 'A-01-01',
        serialsText: Array.isArray(fallback.serialNumbers) ? fallback.serialNumbers.join('\n') : ''
      };
      return {
        ...prev,
        [itemId]: { ...existing, ...patch }
      };
    });
  };

  const handleConfirmReceipt = async (order: BlindGoodsReceiptOrder) => {
    if (confirmingOrderId || order.status !== 'PENDING_RECEIPT') return;

    const payloadItems = order.items.map(item => {
      const draft = lineEdits[item.id];
      const rawQty = draft ? Number(draft.receivedQty) : Number(item.orderedQuantity);
      const parsedQty = Number.isFinite(rawQty) ? rawQty : -1;
      const serials = (draft?.serialsText || '')
        .split(/[\n,;]+/)
        .map(s => s.trim())
        .filter(Boolean);

      return {
        itemId: item.id,
        receivedQuantity: parsedQty,
        shelfLocation: (draft?.shelfLocation || item.shelfLocation || 'A-01-01').trim(),
        serialNumbers: serials.length > 0 ? serials : undefined
      };
    });

    if (payloadItems.some(it => it.receivedQuantity < 0)) {
      toast.error(getTranslation(lang, 'errors.ERR.INVENTORY.ERR_INVALID_QUANTITY'));
      return;
    }

    setConfirmingOrderId(order.id);
    try {
      const res = await fetch(`/api/goods-receipts/${encodeURIComponent(order.id)}/confirm`, {
        method: 'POST',
        headers: getTenantAuthHeaders(),
        body: JSON.stringify({
          items: payloadItems,
          notes: orderNotes[order.id]?.trim() || undefined
        })
      });
      const body = await res.json().catch(() => null);
      if (!res.ok) {
        const code = body?.errorCode || 'ERR_GOODS_RECEIPT_CONFIRM_FAILED';
        const domain = body?.domain || 'INVENTORY';
        const errMsg = getTranslation(
          lang,
          `errors.ERR.${domain}.${code}`,
          getTranslation(lang, `errors.${code}`, getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN'))
        );
        toast.error(errMsg);
        return;
      }

      const confirmed: BlindGoodsReceiptOrder | undefined = body?.data;
      const hasDiscrepancy = Boolean(confirmed?.hasDiscrepancy);
      const msg = hasDiscrepancy
        ? tr('discrepancySuccessToast').replace('{number}', order.receiptNumber)
        : tr('successToast').replace('{number}', order.receiptNumber);

      toast.success(msg);
      onReceiveShipment(order.receiptNumber);
      window.dispatchEvent(new CustomEvent('zilox_realtime_inventory'));
      window.dispatchEvent(new CustomEvent('erp_purchases_updated'));
      await fetchReceipts();
    } catch {
      toast.error(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
    } finally {
      setConfirmingOrderId(null);
    }
  };

  return (
    <div className="w-full px-4 sm:px-6 py-4 space-y-5" dir={isAr ? 'rtl' : 'ltr'}>
      {/* Header */}
      <div className="flex flex-wrap items-center justify-between gap-4 pb-3 border-b border-border">
        <div className="flex items-center gap-3">
          <div className="w-10 h-10 rounded-xl bg-primary/10 border border-primary/20 text-primary flex items-center justify-center shrink-0">
            <PackageCheck className="w-5 h-5" />
          </div>
          <div>
            <h2 className="text-lg font-extrabold text-foreground m-0">{tr('title')}</h2>
            <p className="text-xs text-muted-foreground m-0 mt-0.5">{tr('subtitle')}</p>
          </div>
        </div>

        <button
          type="button"
          onClick={() => void fetchReceipts()}
          disabled={isLoading}
          className="h-9 px-3.5 rounded-xl border border-border bg-card hover:bg-muted text-foreground text-xs font-semibold inline-flex items-center gap-2 cursor-pointer transition-colors disabled:opacity-50"
        >
          <RefreshCw className={`w-3.5 h-3.5 ${isLoading ? 'animate-spin' : ''}`} />
          <span>{tr('refreshBtn')}</span>
        </button>
      </div>

      {loadError && (
        <div className="p-3.5 rounded-xl bg-destructive/10 border border-destructive/25 text-destructive text-xs font-semibold flex items-center gap-2">
          <AlertCircle className="w-4 h-4 shrink-0" />
          <span>{loadError}</span>
        </div>
      )}

      {/* KPI Cards */}
      <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3.5">
        <div className="bg-card border border-border rounded-xl p-4 flex items-center justify-between">
          <div>
            <span className="text-xs font-semibold text-muted-foreground">{tr('kpiPendingCount')}</span>
            <div dir="ltr" className="text-xl font-extrabold text-amber-600 dark:text-amber-400 mt-1 tabular-nums">
              {formatLatinNumber(pendingOrders.length)}
            </div>
          </div>
          <div className="w-9 h-9 rounded-lg bg-amber-500/10 text-amber-600 dark:text-amber-400 flex items-center justify-center">
            <Clock className="w-4 h-4" />
          </div>
        </div>

        <div className="bg-card border border-border rounded-xl p-4 flex items-center justify-between">
          <div>
            <span className="text-xs font-semibold text-muted-foreground">{tr('kpiPendingUnits')}</span>
            <div dir="ltr" className="text-xl font-extrabold text-foreground mt-1 tabular-nums">
              {formatLatinNumber(totalPendingUnits)}
            </div>
          </div>
          <div className="w-9 h-9 rounded-lg bg-primary/10 text-primary flex items-center justify-center">
            <Truck className="w-4 h-4" />
          </div>
        </div>

        <div className="bg-card border border-border rounded-xl p-4 flex items-center justify-between">
          <div>
            <span className="text-xs font-semibold text-muted-foreground">{tr('kpiReceivedCount')}</span>
            <div dir="ltr" className="text-xl font-extrabold text-emerald-600 dark:text-emerald-400 mt-1 tabular-nums">
              {formatLatinNumber(receivedOrders.length)}
            </div>
          </div>
          <div className="w-9 h-9 rounded-lg bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 flex items-center justify-center">
            <CheckCircle2 className="w-4 h-4" />
          </div>
        </div>

        <div className="bg-card border border-border rounded-xl p-4 flex items-center justify-between">
          <div>
            <span className="text-xs font-semibold text-muted-foreground">{tr('kpiDiscrepancies')}</span>
            <div dir="ltr" className="text-xl font-extrabold text-rose-600 dark:text-rose-400 mt-1 tabular-nums">
              {formatLatinNumber(discrepancyCount)}
            </div>
          </div>
          <div className="w-9 h-9 rounded-lg bg-rose-500/10 text-rose-600 dark:text-rose-400 flex items-center justify-center">
            <ShieldAlert className="w-4 h-4" />
          </div>
        </div>
      </div>

      {/* Tabs, Search & Warehouse Filter */}
      <div className="bg-card border border-border rounded-xl p-3 flex flex-wrap items-center justify-between gap-3">
        <div className="inline-flex p-1 rounded-xl bg-muted border border-border">
          <button
            type="button"
            onClick={() => setActiveTab('PENDING_RECEIPT')}
            className={`px-3.5 py-1.5 rounded-lg text-xs font-bold inline-flex items-center gap-2 cursor-pointer transition-colors ${
              activeTab === 'PENDING_RECEIPT'
                ? 'bg-card text-foreground shadow-2xs'
                : 'text-muted-foreground hover:text-foreground'
            }`}
          >
            <Clock className="w-3.5 h-3.5 text-amber-600" />
            <span>{tr('tabPending')}</span>
            <span dir="ltr" className="px-1.5 py-0.5 rounded-full text-[10px] bg-amber-500/15 text-amber-700 dark:text-amber-300 tabular-nums">
              {formatLatinNumber(pendingOrders.length)}
            </span>
          </button>

          <button
            type="button"
            onClick={() => setActiveTab('RECEIVED')}
            className={`px-3.5 py-1.5 rounded-lg text-xs font-bold inline-flex items-center gap-2 cursor-pointer transition-colors ${
              activeTab === 'RECEIVED'
                ? 'bg-card text-foreground shadow-2xs'
                : 'text-muted-foreground hover:text-foreground'
            }`}
          >
            <CheckCircle2 className="w-3.5 h-3.5 text-emerald-600" />
            <span>{tr('tabReceived')}</span>
            <span dir="ltr" className="px-1.5 py-0.5 rounded-full text-[10px] bg-emerald-500/15 text-emerald-700 dark:text-emerald-300 tabular-nums">
              {formatLatinNumber(receivedOrders.length)}
            </span>
          </button>
        </div>

        <div className="flex flex-wrap items-center gap-2.5 flex-1 justify-end min-w-[260px]">
          <div className="relative flex-1 max-w-xs min-w-[200px]">
            <Search className="w-3.5 h-3.5 text-muted-foreground absolute start-3 top-1/2 -translate-y-1/2" />
            <input
              type="text"
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
              placeholder={tr('searchPlaceholder')}
              className="h-9 w-full ps-8 pe-3 rounded-lg border border-border bg-background text-foreground text-xs outline-none focus:border-primary"
            />
          </div>

          {warehouses.length > 0 && (
            <select
              value={effectiveWarehouseId}
              onChange={(e) => setSelectedWarehouseId(e.target.value)}
              disabled={isSingleScopeLocked}
              className="h-9 px-3 rounded-lg border border-border bg-background text-foreground text-xs font-semibold outline-none focus:border-primary disabled:opacity-80"
            >
              {!isSingleScopeLocked && (
                <option value="ALL">{tr('allWarehouses')}</option>
              )}
              {warehouses.map(wh => (
                <option key={wh.id} value={wh.id}>
                  <bdi dir="auto">{isAr ? wh.nameAr : (wh.nameEn || wh.nameAr)}</bdi>
                </option>
              ))}
            </select>
          )}
        </div>
      </div>

      {/* Orders Queue */}
      {filteredOrders.length === 0 ? (
        <div className="bg-card border border-border rounded-2xl p-10 text-center space-y-2">
          <PackageCheck className="w-10 h-10 mx-auto text-muted-foreground opacity-40" />
          <p className="text-sm font-bold text-foreground m-0">
            {activeTab === 'PENDING_RECEIPT' ? tr('emptyPending') : tr('emptyReceived')}
          </p>
          <p className="text-xs text-muted-foreground m-0">{tr('emptyHint')}</p>
        </div>
      ) : (
        <div className="space-y-4">
          {filteredOrders.map(order => {
            const isPending = order.status === 'PENDING_RECEIPT';
            const isBusy = confirmingOrderId === order.id;

            return (
              <div
                key={order.id}
                className="bg-card border border-border rounded-2xl overflow-hidden shadow-2xs"
              >
                {/* Order Header */}
                <div className="px-4 py-3 border-b border-border bg-muted/40 flex flex-wrap items-center justify-between gap-3">
                  <div className="flex flex-wrap items-center gap-3 text-xs">
                    <span dir="ltr" className="px-2.5 py-1 rounded-lg bg-primary text-primary-foreground font-bold tabular-nums">
                      {order.receiptNumber}
                    </span>
                    <span className="text-muted-foreground">
                      {tr('refLabel')}: <strong dir="ltr" className="text-foreground">{order.sourceReference}</strong>
                    </span>
                    <span className="text-muted-foreground">
                      {tr('supplierLabel')}: <strong className="text-foreground"><bdi dir="auto">{order.supplierName}</bdi></strong>
                    </span>
                    <span className="text-muted-foreground">
                      {tr('warehouseLabel')}: <strong className="text-foreground"><bdi dir="auto">{order.warehouseName}</bdi></strong>
                    </span>
                    <span className="text-muted-foreground">
                      {tr('dateLabel')}: <span dir="ltr" className="tabular-nums text-foreground">{formatLatinDateTime(order.createdAtUtc, isAr ? 'ar' : 'en')}</span>
                    </span>
                  </div>

                  <div className="flex items-center gap-2 flex-wrap">
                    {order.hasDiscrepancy && (
                      <span className="inline-flex items-center gap-1 px-2.5 py-1 rounded-full text-[11px] font-bold bg-rose-500/10 border border-rose-500/25 text-rose-600 dark:text-rose-400">
                        <ShieldAlert className="w-3.5 h-3.5" />
                        <span>{tr('discrepancyFlagBadge')}</span>
                      </span>
                    )}
                    <span
                      className={`inline-flex items-center gap-1 px-2.5 py-1 rounded-full text-[11px] font-bold border ${
                        isPending
                          ? 'bg-amber-500/10 border-amber-500/25 text-amber-700 dark:text-amber-300'
                          : 'bg-emerald-500/10 border-emerald-500/25 text-emerald-700 dark:text-emerald-300'
                      }`}
                    >
                      {isPending ? <Clock className="w-3 h-3" /> : <CheckCircle2 className="w-3 h-3" />}
                      <span>{isPending ? tr('tabPending') : tr('confirmedStatusBadge')}</span>
                    </span>
                  </div>
                </div>

                {/* Items Grid (Blind Receiving - Zero Cost/Price Fields) */}
                <div className="overflow-x-auto">
                  <table className="w-full text-xs text-start border-collapse min-w-[820px]">
                    <thead>
                      <tr className="border-b border-border bg-muted/30 text-muted-foreground font-bold">
                        <th className="py-2.5 px-3 text-start">{tr('colSkuBarcode')}</th>
                        <th className="py-2.5 px-3 text-start">{tr('colItem')}</th>
                        <th className="py-2.5 px-3 text-center">{tr('colOrderedQty')}</th>
                        <th className="py-2.5 px-3 text-center">{tr('colReceivedQty')}</th>
                        <th className="py-2.5 px-3 text-start">{tr('colShelf')}</th>
                        <th className="py-2.5 px-3 text-start">{tr('colSerials')}</th>
                        <th className="py-2.5 px-3 text-center">{tr('colStatus')}</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-border/60">
                      {order.items.map(item => {
                        const draft = lineEdits[item.id];
                        const liveQty = isPending
                          ? Number(draft?.receivedQty ?? item.orderedQuantity)
                          : Number(item.receivedQuantity ?? item.orderedQuantity);
                        const diff = (Number.isFinite(liveQty) ? liveQty : 0) - Number(item.orderedQuantity);
                        const parsedSerialCount = (draft?.serialsText || '')
                          .split(/[\n,;]+/)
                          .map(s => s.trim())
                          .filter(Boolean).length;

                        return (
                          <tr key={item.id} className="hover:bg-muted/20">
                            <td className="py-3 px-3">
                              <div dir="ltr" className="font-bold text-primary tabular-nums">{item.sku}</div>
                              {item.barcode && (
                                <div dir="ltr" className="text-[11px] text-muted-foreground inline-flex items-center gap-1 mt-0.5 tabular-nums">
                                  <BarcodeIcon className="w-3 h-3" />
                                  <span>{item.barcode}</span>
                                </div>
                              )}
                            </td>

                            <td className="py-3 px-3">
                              <div className="font-bold text-foreground">
                                <bdi dir="auto">{item.productName}</bdi>
                              </div>
                              <div className="text-[11px] text-muted-foreground">{item.unitOfMeasure}</div>
                            </td>

                            <td className="py-3 px-3 text-center">
                              <span dir="ltr" className="font-bold text-foreground tabular-nums">
                                {formatLatinNumber(item.orderedQuantity)}
                              </span>
                            </td>

                            <td className="py-3 px-3 text-center">
                              {isPending ? (
                                <input
                                  type="number"
                                  min="0"
                                  step="1"
                                  dir="ltr"
                                  value={draft?.receivedQty ?? String(item.orderedQuantity)}
                                  onChange={(e) => updateLineField(item.id, { receivedQty: e.target.value }, item)}
                                  className="w-24 h-8 px-2 rounded-lg border border-border bg-background text-center font-bold text-foreground tabular-nums outline-none focus:border-primary"
                                />
                              ) : (
                                <span dir="ltr" className="font-bold text-foreground tabular-nums">
                                  {formatLatinNumber(item.receivedQuantity ?? item.orderedQuantity)}
                                </span>
                              )}
                            </td>

                            <td className="py-3 px-3">
                              {isPending ? (
                                <div className="inline-flex items-center gap-1.5">
                                  <MapPin className="w-3.5 h-3.5 text-amber-500 shrink-0" />
                                  <input
                                    type="text"
                                    dir="ltr"
                                    value={draft?.shelfLocation ?? (item.shelfLocation || 'A-01-01')}
                                    onChange={(e) => updateLineField(item.id, { shelfLocation: e.target.value }, item)}
                                    className="w-28 h-8 px-2 rounded-lg border border-border bg-background text-xs font-semibold text-foreground outline-none focus:border-primary"
                                  />
                                </div>
                              ) : (
                                <span dir="ltr" className="px-2 py-0.5 rounded bg-muted border border-border text-[11px] font-semibold">
                                  {item.shelfLocation || 'A-01-01'}
                                </span>
                              )}
                            </td>

                            <td className="py-3 px-3">
                              {isPending ? (
                                <div className="space-y-1">
                                  <textarea
                                    rows={1}
                                    dir="ltr"
                                    value={draft?.serialsText ?? ''}
                                    onChange={(e) => updateLineField(item.id, { serialsText: e.target.value }, item)}
                                    placeholder={tr('serialsPlaceholder')}
                                    className="w-44 min-h-8 px-2 py-1 rounded-lg border border-border bg-background text-[11px] text-foreground outline-none focus:border-primary resize-y"
                                  />
                                  {item.requiresSerialNumber && liveQty > 0 && (
                                    <div className="text-[10px] font-semibold text-amber-600 dark:text-amber-400">
                                      {tr('serialRequiredHint').replace('{count}', String(liveQty))} ({parsedSerialCount}/{liveQty})
                                    </div>
                                  )}
                                </div>
                              ) : (
                                <span dir="ltr" className="text-[11px] text-muted-foreground">
                                  {item.serialNumbers.length > 0 ? item.serialNumbers.join(', ') : '—'}
                                </span>
                              )}
                            </td>

                            <td className="py-3 px-3 text-center">
                              {diff === 0 ? (
                                <span className="px-2 py-0.5 rounded-full text-[11px] font-bold bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 border border-emerald-500/20">
                                  {tr('matchedBadge')}
                                </span>
                              ) : diff < 0 ? (
                                <span dir="ltr" className="px-2 py-0.5 rounded-full text-[11px] font-bold bg-rose-500/10 text-rose-700 dark:text-rose-300 border border-rose-500/20 tabular-nums">
                                  {tr('shortageBadge')} ({diff})
                                </span>
                              ) : (
                                <span dir="ltr" className="px-2 py-0.5 rounded-full text-[11px] font-bold bg-amber-500/10 text-amber-700 dark:text-amber-300 border border-amber-500/20 tabular-nums">
                                  {tr('surplusBadge')} (+{diff})
                                </span>
                              )}
                            </td>
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                </div>

                {/* Order Footer Actions */}
                <div className="px-4 py-3 border-t border-border bg-muted/20 flex flex-wrap items-center justify-between gap-3">
                  {isPending ? (
                    <>
                      <input
                        type="text"
                        value={orderNotes[order.id] ?? ''}
                        onChange={(e) => setOrderNotes(prev => ({ ...prev, [order.id]: e.target.value }))}
                        placeholder={tr('notesPlaceholder')}
                        className="h-9 flex-1 min-w-[220px] px-3 rounded-lg border border-border bg-background text-xs text-foreground outline-none focus:border-primary"
                      />
                      <button
                        type="button"
                        disabled={isBusy}
                        onClick={() => void handleConfirmReceipt(order)}
                        className="h-9 px-4 rounded-xl bg-primary hover:bg-primary/90 text-primary-foreground text-xs font-bold inline-flex items-center gap-2 cursor-pointer disabled:opacity-50 transition-colors"
                      >
                        <PackageCheck className="w-4 h-4" />
                        <span>{isBusy ? tr('confirmingBtn') : tr('confirmBtn')}</span>
                      </button>
                    </>
                  ) : (
                    <div className="text-xs text-muted-foreground flex items-center gap-2">
                      <CheckCircle2 className="w-4 h-4 text-emerald-600" />
                      <span>
                        {tr('receivedByLabel')}: <strong className="text-foreground">{order.receivedByName || '—'}</strong>
                        {order.receivedAtUtc && (
                          <span dir="ltr" className="ms-2 tabular-nums">
                            ({formatLatinDateTime(order.receivedAtUtc, isAr ? 'ar' : 'en')})
                          </span>
                        )}
                      </span>
                    </div>
                  )}
                </div>
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
}
