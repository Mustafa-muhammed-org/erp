import React, { useState, useEffect, useMemo, useCallback } from 'react';
import { createPortal } from 'react-dom';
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
  ShieldAlert,
  FileText,
  Building2,
  X
} from '@/components/shared/icons';
import { Warehouse } from '../../types/warehouse';
import type { BatchSplitInput } from '../../types/batches';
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
  hasExpiryDate?: boolean;
  batchSplits?: BatchSplitInput[] | null;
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

interface WarehouseShelfOption {
  id: string;
  name: string;
  code?: string | null;
  zone?: string | null;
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
  batchNumber?: string;
  expiryDate?: string;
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
  const [activeOrderId, setActiveOrderId] = useState<string | null>(null);

  const [lineEdits, setLineEdits] = useState<Record<string, LineEditState>>({});
  const [orderNotes, setOrderNotes] = useState<Record<string, string>>({});
  const [shelvesByWarehouse, setShelvesByWarehouse] = useState<Record<string, WarehouseShelfOption[]>>({});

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

  const fetchShelvesForWarehouse = useCallback(async (warehouseId: string) => {
    const token = getStoredJwtToken();
    if (!token || !warehouseId) return;
    try {
      const res = await fetch(`/api/warehouses/${encodeURIComponent(warehouseId)}/shelves`, {
        headers: getTenantAuthHeaders()
      });
      if (!res.ok) return;
      const body = await res.json().catch(() => null);
      const list = Array.isArray(body) ? body : (Array.isArray(body?.data) ? body.data : []);
      const mapped: WarehouseShelfOption[] = list
        .filter((s: { id?: string; name?: string; code?: string }) => s && (s.code || s.name))
        .map((s: { id: string; name: string; code?: string | null; zone?: string | null }) => ({
          id: String(s.id),
          name: String(s.name || s.code || ''),
          code: s.code ? String(s.code) : null,
          zone: s.zone ? String(s.zone) : null
        }));
      setShelvesByWarehouse(prev => ({ ...prev, [warehouseId]: mapped }));
    } catch {
      // keep existing cached shelf options if transient failure occurs
    }
  }, []);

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

  const activeOrder = useMemo(
    () => orders.find(o => o.id === activeOrderId) || null,
    [orders, activeOrderId]
  );

  useEffect(() => {
    if (!activeOrder?.warehouseId) return;
    const timer = setTimeout(() => {
      void fetchShelvesForWarehouse(activeOrder.warehouseId);
    }, 0);
    const handleKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        setActiveOrderId(null);
      }
    };
    window.addEventListener('keydown', handleKey);
    return () => {
      clearTimeout(timer);
      window.removeEventListener('keydown', handleKey);
    };
  }, [activeOrder?.warehouseId, fetchShelvesForWarehouse]);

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
        (o.receivedByName && o.receivedByName.toLowerCase().includes(q)) ||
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

  const lockedWarehouse = useMemo(() => {
    if (warehouses.length === 0) return null;
    return warehouses.find(w => w.id === effectiveWarehouseId) || warehouses[0];
  }, [warehouses, effectiveWarehouseId]);

  const activeWarehouseShelves = useMemo(
    () => (activeOrder ? (shelvesByWarehouse[activeOrder.warehouseId] || []) : []),
    [activeOrder, shelvesByWarehouse]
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

      const existingSplits = Array.isArray(item.batchSplits) ? item.batchSplits : [];
      const customExpiry = draft?.expiryDate?.trim();
      const customBatch = draft?.batchNumber?.trim();
      let resolvedBatchSplits: BatchSplitInput[] | undefined;
      if (item.hasExpiryDate && parsedQty > 0) {
        if (existingSplits.length > 1) {
          resolvedBatchSplits = existingSplits;
        } else if (customExpiry) {
          resolvedBatchSplits = [
            {
              batchNumber: customBatch || existingSplits[0]?.batchNumber || undefined,
              expiryDate: customExpiry,
              productionDate: existingSplits[0]?.productionDate ?? null,
              quantity: parsedQty
            }
          ];
        } else if (existingSplits.length === 1) {
          resolvedBatchSplits = [
            {
              ...existingSplits[0],
              batchNumber: customBatch || existingSplits[0].batchNumber || undefined,
              quantity: parsedQty
            }
          ];
        }
      }

      return {
        itemId: item.id,
        receivedQuantity: parsedQty,
        shelfLocation: (draft?.shelfLocation || item.shelfLocation || 'A-01-01').trim(),
        serialNumbers: serials.length > 0 ? serials : undefined,
        batchSplits: resolvedBatchSplits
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
      setActiveOrderId(null);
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

      {/* Tabs, Search & Warehouse Filter / Read-Only Badge */}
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
            isSingleScopeLocked && lockedWarehouse ? (
              <div className="h-9 px-3 rounded-lg border border-border bg-muted/70 text-foreground text-xs font-bold inline-flex items-center gap-1.5 select-none">
                <Building2 className="w-3.5 h-3.5 text-primary shrink-0" />
                <bdi dir="auto">{isAr ? lockedWarehouse.nameAr : (lockedWarehouse.nameEn || lockedWarehouse.nameAr)}</bdi>
              </div>
            ) : (
              <select
                value={effectiveWarehouseId}
                onChange={(e) => setSelectedWarehouseId(e.target.value)}
                className="h-9 px-3 rounded-lg border border-border bg-background text-foreground text-xs font-semibold outline-none focus:border-primary"
              >
                <option value="ALL">{tr('allWarehouses')}</option>
                {warehouses.map(wh => (
                  <option key={wh.id} value={wh.id}>
                    {isAr ? wh.nameAr : (wh.nameEn || wh.nameAr)}
                  </option>
                ))}
              </select>
            )
          )}
        </div>
      </div>

      {/* Invoices-Only List (No Inline Product Rows) */}
      {filteredOrders.length === 0 ? (
        <div className="bg-card border border-border rounded-2xl p-10 text-center space-y-2">
          <PackageCheck className="w-10 h-10 mx-auto text-muted-foreground opacity-40" />
          <p className="text-sm font-bold text-foreground m-0">
            {activeTab === 'PENDING_RECEIPT' ? tr('emptyPending') : tr('emptyReceived')}
          </p>
          <p className="text-xs text-muted-foreground m-0">{tr('emptyHint')}</p>
        </div>
      ) : (
        <div className="bg-card border border-border rounded-2xl overflow-hidden shadow-2xs">
          <div className="overflow-x-auto">
            <table className="w-full text-xs text-start border-collapse min-w-[780px]">
              <thead>
                <tr className="border-b border-border bg-muted/40 text-muted-foreground font-bold">
                  <th className="py-3 px-4 text-start">{tr('colReceiptRef')}</th>
                  <th className="py-3 px-4 text-start">{tr('supplierLabel')}</th>
                  <th className="py-3 px-4 text-start">{tr('warehouseLabel')}</th>
                  <th className="py-3 px-4 text-start">{tr('dateLabel')}</th>
                  <th className="py-3 px-4 text-start">{tr('colSummary')}</th>
                  <th className="py-3 px-4 text-start">{tr('colInvoiceStatus')}</th>
                  <th className="py-3 px-4 text-end">{tr('colAction')}</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border/70">
                {filteredOrders.map(order => {
                  const isPending = order.status === 'PENDING_RECEIPT';
                  const itemsCount = order.items.length;
                  const totalUnits = order.items.reduce(
                    (sum, it) => sum + Number(isPending ? it.orderedQuantity : (it.receivedQuantity ?? it.orderedQuantity) || 0),
                    0
                  );
                  const summaryLabel = tr('summaryCountText')
                    .replace('{items}', formatLatinNumber(itemsCount))
                    .replace('{units}', formatLatinNumber(totalUnits));

                  return (
                    <tr
                      key={order.id}
                      onClick={() => setActiveOrderId(order.id)}
                      className="hover:bg-muted/35 transition-colors cursor-pointer"
                    >
                      <td className="py-3.5 px-4">
                        <div className="flex flex-wrap items-center gap-2">
                          <span dir="ltr" className="px-2 py-0.5 rounded-lg bg-primary text-primary-foreground font-bold tabular-nums">
                            {order.receiptNumber}
                          </span>
                          <span dir="ltr" className="text-muted-foreground font-semibold tabular-nums">
                            • {order.sourceReference}
                          </span>
                        </div>
                      </td>

                      <td className="py-3.5 px-4 font-bold text-foreground">
                        <bdi dir="auto">{order.supplierName}</bdi>
                      </td>

                      <td className="py-3.5 px-4 text-foreground font-semibold">
                        <bdi dir="auto">{order.warehouseName}</bdi>
                      </td>

                      <td className="py-3.5 px-4">
                        <span dir="ltr" className="tabular-nums text-muted-foreground font-medium">
                          {formatLatinDateTime(order.createdAtUtc, isAr ? 'ar' : 'en')}
                        </span>
                      </td>

                      <td className="py-3.5 px-4 font-bold text-foreground tabular-nums">
                        {summaryLabel}
                      </td>

                      <td className="py-3.5 px-4">
                        <div className="flex flex-col items-start gap-1">
                          <div className="flex flex-wrap items-center gap-1.5">
                            <span
                              className={`inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full text-[11px] font-bold border ${
                                isPending
                                  ? 'bg-amber-500/10 border-amber-500/25 text-amber-700 dark:text-amber-300'
                                  : 'bg-emerald-500/10 border-emerald-500/25 text-emerald-700 dark:text-emerald-300'
                              }`}
                            >
                              {isPending ? <Clock className="w-3 h-3" /> : <CheckCircle2 className="w-3 h-3" />}
                              <span>{isPending ? tr('tabPending') : tr('confirmedStatusBadge')}</span>
                            </span>
                            {order.hasDiscrepancy && (
                              <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-bold bg-rose-500/10 border border-rose-500/25 text-rose-600 dark:text-rose-400">
                                <ShieldAlert className="w-3 h-3" />
                                <span>{tr('discrepancyFlagBadge')}</span>
                              </span>
                            )}
                          </div>
                          {!isPending && order.receivedByName && (
                            <span className="text-[11px] text-muted-foreground">
                              {tr('receivedByLabel')}: <strong className="text-foreground"><bdi dir="auto">{order.receivedByName}</bdi></strong>
                            </span>
                          )}
                        </div>
                      </td>

                      <td className="py-3.5 px-4 text-end" onClick={(e) => e.stopPropagation()}>
                        <button
                          type="button"
                          onClick={() => setActiveOrderId(order.id)}
                          className="h-8 px-3 rounded-xl border border-primary/30 bg-primary/10 hover:bg-primary hover:text-primary-foreground text-primary text-xs font-bold inline-flex items-center gap-1.5 transition-colors cursor-pointer"
                        >
                          <FileText className="w-3.5 h-3.5" />
                          <span>{tr('openInvoiceBtn')}</span>
                        </button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* Invoice Details Modal (Blind Line Items + Shelf Picker + Confirm Button) */}
      {activeOrder && typeof document !== 'undefined' && createPortal(
        <div
          className="fixed inset-0 z-[9999] bg-black/60 backdrop-blur-xs flex items-center justify-center p-3 sm:p-5"
          dir={isAr ? 'rtl' : 'ltr'}
          onClick={() => setActiveOrderId(null)}
        >
          <div
            role="dialog"
            aria-modal="true"
            onClick={(e) => e.stopPropagation()}
            className="w-full max-w-5xl max-h-[90vh] bg-card border border-border rounded-2xl shadow-2xl flex flex-col overflow-hidden"
          >
            {/* Modal Header */}
            <div className="px-5 py-4 border-b border-border bg-muted/40 flex flex-wrap items-center justify-between gap-3 shrink-0">
              <div className="space-y-1">
                <div className="flex flex-wrap items-center gap-2">
                  <h3 className="text-base font-extrabold text-foreground m-0">
                    {tr('modalTitle')}
                  </h3>
                  <span dir="ltr" className="px-2.5 py-0.5 rounded-lg bg-primary text-primary-foreground text-xs font-bold tabular-nums">
                    {activeOrder.receiptNumber}
                  </span>
                  <span dir="ltr" className="text-xs font-semibold text-muted-foreground tabular-nums">
                    • {activeOrder.sourceReference}
                  </span>
                  {activeOrder.hasDiscrepancy && (
                    <span className="inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full text-[11px] font-bold bg-rose-500/10 border border-rose-500/25 text-rose-600 dark:text-rose-400">
                      <ShieldAlert className="w-3 h-3" />
                      <span>{tr('discrepancyFlagBadge')}</span>
                    </span>
                  )}
                </div>

                <div className="flex flex-wrap items-center gap-3 text-xs text-muted-foreground">
                  <span>
                    {tr('supplierLabel')}: <strong className="text-foreground"><bdi dir="auto">{activeOrder.supplierName}</bdi></strong>
                  </span>
                  <span>
                    {tr('warehouseLabel')}: <strong className="text-foreground"><bdi dir="auto">{activeOrder.warehouseName}</bdi></strong>
                  </span>
                  <span>
                    {tr('dateLabel')}: <span dir="ltr" className="tabular-nums text-foreground">{formatLatinDateTime(activeOrder.createdAtUtc, isAr ? 'ar' : 'en')}</span>
                  </span>
                  <span>
                    {tr('createdByLabel')}: <strong className="text-foreground"><bdi dir="auto">{activeOrder.createdByName}</bdi></strong>
                  </span>
                  {activeOrder.status !== 'PENDING_RECEIPT' && activeOrder.receivedByName && (
                    <span>
                      {tr('receivedByLabel')}: <strong className="text-foreground"><bdi dir="auto">{activeOrder.receivedByName}</bdi></strong>
                    </span>
                  )}
                </div>
              </div>

              <button
                type="button"
                aria-label={tr('closeBtn')}
                onClick={() => setActiveOrderId(null)}
                className="w-8 h-8 rounded-lg border border-border bg-card hover:bg-muted text-muted-foreground hover:text-foreground inline-flex items-center justify-center cursor-pointer"
              >
                <X className="w-4 h-4" />
              </button>
            </div>

            {/* Modal Items Table (Zero Financial / Cost Prices) */}
            <div className="flex-1 overflow-y-auto p-4 sm:p-5">
              <div className="border border-border rounded-xl overflow-hidden">
                <div className="overflow-x-auto">
                  <table className="w-full text-xs text-start border-collapse min-w-[780px]">
                    <thead>
                      <tr className="border-b border-border bg-muted/35 text-muted-foreground font-bold">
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
                      {activeOrder.items.map(item => {
                        const isPending = activeOrder.status === 'PENDING_RECEIPT';
                        const draft = lineEdits[item.id];
                        const currentShelf = draft?.shelfLocation ?? (item.shelfLocation || 'A-01-01');
                        const matchingShelfCode = activeWarehouseShelves.some(
                          s => (s.code || s.name).toLowerCase() === currentShelf.trim().toLowerCase()
                        );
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
                              {item.hasExpiryDate && (
                                <div className="mt-1.5 space-y-1">
                                  {Array.isArray(item.batchSplits) && item.batchSplits.length > 1 ? (
                                    <div className="flex flex-wrap gap-1" dir="ltr">
                                      {item.batchSplits.map((sp, spIdx) => (
                                        <span
                                          key={`${item.id}_sp_${spIdx}`}
                                          className="inline-flex items-center gap-1 px-1.5 py-0.5 rounded text-[10px] font-mono bg-amber-500/10 text-amber-800 dark:text-amber-300 border border-amber-500/25 tabular-nums"
                                        >
                                          {sp.batchNumber || 'AUTO'} · EXP {sp.expiryDate} ({formatLatinNumber(sp.quantity)})
                                        </span>
                                      ))}
                                    </div>
                                  ) : isPending ? (
                                    <div className="flex flex-wrap items-center gap-1.5" dir="ltr">
                                      <input
                                        type="text"
                                        value={draft?.batchNumber ?? item.batchSplits?.[0]?.batchNumber ?? ''}
                                        onChange={(e) => updateLineField(item.id, { batchNumber: e.target.value }, item)}
                                        placeholder={getTranslation(lang, 'inventory.expiry.batchNumberLabel')}
                                        className="w-28 h-7 px-2 rounded border border-border bg-background text-[11px] text-foreground outline-none focus:border-primary"
                                      />
                                      <input
                                        type="date"
                                        value={draft?.expiryDate ?? item.batchSplits?.[0]?.expiryDate ?? ''}
                                        onChange={(e) => updateLineField(item.id, { expiryDate: e.target.value }, item)}
                                        aria-label={getTranslation(lang, 'inventory.expiry.expiryDateLabel')}
                                        className="h-7 px-2 rounded border border-border bg-background text-[11px] text-foreground tabular-nums outline-none focus:border-primary"
                                      />
                                    </div>
                                  ) : (
                                    item.batchSplits?.[0]?.expiryDate && (
                                      <span
                                        dir="ltr"
                                        className="inline-flex items-center gap-1 px-1.5 py-0.5 rounded text-[10px] font-mono bg-muted text-muted-foreground border border-border tabular-nums"
                                      >
                                        {item.batchSplits[0].batchNumber || 'LOT'} · EXP {item.batchSplits[0].expiryDate}
                                      </span>
                                    )
                                  )}
                                </div>
                              )}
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
                                <div className="space-y-1">
                                  {activeWarehouseShelves.length > 0 && (
                                    <select
                                      value={matchingShelfCode ? currentShelf : '__CUSTOM__'}
                                      onChange={(e) => {
                                        if (e.target.value !== '__CUSTOM__') {
                                          updateLineField(item.id, { shelfLocation: e.target.value }, item);
                                        }
                                      }}
                                      className="w-36 h-8 px-2 rounded-lg border border-border bg-background text-xs font-semibold text-foreground outline-none focus:border-primary"
                                    >
                                      {activeWarehouseShelves.map(s => {
                                        const codeVal = (s.code || s.name).trim();
                                        const display = s.code && s.name && s.code !== s.name
                                          ? `${s.code} — ${s.name}`
                                          : codeVal;
                                        return (
                                          <option key={s.id} value={codeVal}>
                                            {display}
                                          </option>
                                        );
                                      })}
                                      <option value="__CUSTOM__">{tr('customShelfOption')}</option>
                                    </select>
                                  )}
                                  {(activeWarehouseShelves.length === 0 || !matchingShelfCode) && (
                                    <div className="inline-flex items-center gap-1.5">
                                      <MapPin className="w-3.5 h-3.5 text-amber-500 shrink-0" />
                                      <input
                                        type="text"
                                        dir="ltr"
                                        value={currentShelf}
                                        onChange={(e) => updateLineField(item.id, { shelfLocation: e.target.value }, item)}
                                        className="w-28 h-8 px-2 rounded-lg border border-border bg-background text-xs font-semibold text-foreground outline-none focus:border-primary"
                                      />
                                    </div>
                                  )}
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
              </div>
            </div>

            {/* Modal Footer Actions */}
            <div className="px-5 py-3.5 border-t border-border bg-muted/30 flex flex-wrap items-center justify-between gap-3 shrink-0">
              {activeOrder.status === 'PENDING_RECEIPT' ? (
                <>
                  <input
                    type="text"
                    value={orderNotes[activeOrder.id] ?? ''}
                    onChange={(e) => setOrderNotes(prev => ({ ...prev, [activeOrder.id]: e.target.value }))}
                    placeholder={tr('notesPlaceholder')}
                    className="h-9 flex-1 min-w-[220px] px-3 rounded-lg border border-border bg-background text-xs text-foreground outline-none focus:border-primary"
                  />
                  <div className="flex items-center gap-2">
                    <button
                      type="button"
                      onClick={() => setActiveOrderId(null)}
                      className="h-9 px-3.5 rounded-xl border border-border bg-card hover:bg-muted text-foreground text-xs font-bold cursor-pointer"
                    >
                      {tr('closeBtn')}
                    </button>
                    <button
                      type="button"
                      disabled={confirmingOrderId === activeOrder.id}
                      onClick={() => void handleConfirmReceipt(activeOrder)}
                      className="h-9 px-4 rounded-xl bg-primary hover:bg-primary/90 text-primary-foreground text-xs font-bold inline-flex items-center gap-2 cursor-pointer disabled:opacity-50 transition-colors"
                    >
                      <PackageCheck className="w-4 h-4" />
                      <span>{confirmingOrderId === activeOrder.id ? tr('confirmingBtn') : tr('confirmBtn')}</span>
                    </button>
                  </div>
                </>
              ) : (
                <div className="w-full flex flex-wrap items-center justify-between gap-3">
                  <div className="text-xs text-muted-foreground flex items-center gap-2">
                    <CheckCircle2 className="w-4 h-4 text-emerald-600" />
                    <span>
                      {tr('receivedByLabel')}: <strong className="text-foreground"><bdi dir="auto">{activeOrder.receivedByName || '—'}</bdi></strong>
                      {activeOrder.receivedAtUtc && (
                        <span dir="ltr" className="ms-2 tabular-nums">
                          ({formatLatinDateTime(activeOrder.receivedAtUtc, isAr ? 'ar' : 'en')})
                        </span>
                      )}
                    </span>
                  </div>
                  <button
                    type="button"
                    onClick={() => setActiveOrderId(null)}
                    className="h-9 px-3.5 rounded-xl border border-border bg-card hover:bg-muted text-foreground text-xs font-bold cursor-pointer"
                  >
                    {tr('closeBtn')}
                  </button>
                </div>
              )}
            </div>
          </div>
        </div>,
        document.body
      )}
    </div>
  );
}
