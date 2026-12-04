import React, { useState, useEffect, useMemo, useCallback, useRef } from 'react';
import {
  Package,
  CheckCircle2,
  Clock,
  Search,
  Boxes,
  User,
  Building2,
  FileText,
  RefreshCw,
  MapPin,
  Check,
  AlertCircle,
  BellRing,
  Truck,
  Ban,
  RotateCcw,
  ShieldAlert,
  X
} from '@/components/shared/icons';
import { Volume2, VolumeX, ClipboardCheck } from 'lucide-react';
import {
  WarehouseDispatchOrder,
  WarehouseDispatchOrderItem,
  Product,
  TransactionDetail,
  SalesInvoice,
  Warehouse
} from '../../types/warehouse';
import {
  getStoredDispatchOrders,
  approveDispatchOrder
} from '../../services/storageService';
import {
  formatLatinDateTime,
  formatLatinNumber,
  formatLatinTime,
  toLatinDigits
} from '../../lib/formatters';
import { getStoredJwtToken, getTenantAuthHeaders, silentRefreshSession } from '../../lib/api-client';
import { usePermissions } from '../../hooks/usePermissions';
import { getTranslation } from '../../lib/i18n';
import { ZiloxRealtimeEventPayload } from '../../context/ZiloxRealtimeContext';
import {
  WarehouseAudioAlertType,
  getWarehouseAudioUnlockState,
  isWarehouseSoundEnabled,
  playWarehouseAlertSound,
  registerWarehouseAudioUnlockListeners,
  setWarehouseSoundEnabled,
  unlockWarehouseAudio
} from '../../services/warehouseAudioService';
import { ModalBackdropPortal } from '../ui/dialog';
import { Button } from '../ui/button';
import { toast } from 'sonner';

interface WarehouseDispatchQueueViewProps {
  lang: 'ar' | 'en';
  currentUser?: any;
  warehouses?: Warehouse[];
  setProducts?: React.Dispatch<React.SetStateAction<Product[]>>;
  setTransactions?: React.Dispatch<React.SetStateAction<TransactionDetail[]>>;
  setInvoices?: React.Dispatch<React.SetStateAction<SalesInvoice[]>>;
  showToast: (msg: string) => void;
}

interface HandoverDriverOption {
  id: string;
  fullName: string;
  phone?: string;
}

interface WarehouseReturnReceipt {
  rmaId: string;
  rmaNumber: string;
  invoiceNumber: string;
  productId: string;
  productName: string;
  sku: string;
  serialNumber?: string;
  customerName?: string;
  customerPhone?: string;
  returnQuantity: number;
  refundAmount: number;
  currency: string;
  warrantyStatus: string;
  decision: string;
  warehouseId?: string;
  warehouseName?: string;
  returnReason?: string;
  conditionGrade?: string;
  sellableQuantity?: number;
  damagedQuantity?: number;
  inspectionNotes?: string;
  inspectedAt?: string;
  inspectedBy?: string;
  createdAt: string;
}

interface LiveBannerAlert {
  id: string;
  type: WarehouseAudioAlertType;
  message: string;
}

type QueueTab = 'PENDING' | 'PREPARED' | 'CANCELLED' | 'RETURNS' | 'FULFILLED';

function mapOrderStatus(raw: unknown): WarehouseDispatchOrder['status'] {
  const s = String(raw || 'PENDING').toUpperCase();
  if (s === 'PREPARED') return 'PREPARED';
  if (s === 'FULFILLED') return 'FULFILLED';
  if (s === 'CANCELLED') return 'CANCELLED';
  return 'PENDING';
}

export default function WarehouseDispatchQueueView({
  lang,
  currentUser,
  warehouses = [],
  setProducts,
  setTransactions,
  setInvoices,
  showToast
}: WarehouseDispatchQueueViewProps) {
  const isAr = lang === 'ar';
  const dt = useCallback(
    (key: string, fallback?: string) => getTranslation(lang, `dispatchQueue.${key}`, fallback),
    [lang]
  );

  const resolveApiError = useCallback(
    (code?: string, serverMessage?: string) => {
      if (code) {
        const inv = getTranslation(lang, `errors.ERR.INVENTORY.${code}`, '');
        if (inv) return inv;
        const sales = getTranslation(lang, `errors.ERR.SALES.${code}`, '');
        if (sales) return sales;
        const treasury = getTranslation(lang, `errors.ERR.TREASURY.${code}`, '');
        if (treasury) return treasury;
        const direct = getTranslation(lang, `errors.${code}`, '');
        if (direct) return direct;
      }
      return serverMessage || getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN');
    },
    [lang]
  );

  const { role, currentUser: authUser } = usePermissions();
  const userIdKey = authUser?.id || currentUser?.id || 'default';
  const isSingleScopeLocked = (role === 'Storekeeper' && !authUser?.allBranches) || warehouses.length <= 1;

  const [orders, setOrders] = useState<WarehouseDispatchOrder[]>(() => (
    getStoredJwtToken() ? [] : getStoredDispatchOrders()
  ));
  const [returnsQueue, setReturnsQueue] = useState<WarehouseReturnReceipt[]>([]);
  const [drivers, setDrivers] = useState<HandoverDriverOption[]>([]);

  const [activeTab, setActiveTab] = useState<QueueTab>('PENDING');
  const [searchQuery, setSearchQuery] = useState('');
  const [selectedWarehouseFilter, setSelectedWarehouseFilter] = useState<string>('ALL');
  const effectiveWarehouseFilter = (isSingleScopeLocked && warehouses.length > 0)
    ? warehouses[0].id
    : selectedWarehouseFilter;

  const [processingId, setProcessingId] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState<boolean>(() => Boolean(getStoredJwtToken()));
  const [loadError, setLoadError] = useState<string | null>(null);

  // Audio alert state
  const [soundEnabled, setSoundEnabled] = useState<boolean>(() => isWarehouseSoundEnabled(userIdKey));
  const [audioUnlockState, setAudioUnlockState] = useState<'running' | 'suspended' | 'unavailable'>(() => (
    getWarehouseAudioUnlockState()
  ));
  const [liveAlerts, setLiveAlerts] = useState<LiveBannerAlert[]>([]);

  // Handover modal state
  const [handoverModalOrder, setHandoverModalOrder] = useState<WarehouseDispatchOrder | null>(null);
  const [handoverDriverId, setHandoverDriverId] = useState<string>('');
  const [handoverDriverName, setHandoverDriverName] = useState<string>('');
  const [handoverReference, setHandoverReference] = useState<string>('');
  const [handoverNotes, setHandoverNotes] = useState<string>('');
  const [isSubmittingHandover, setIsSubmittingHandover] = useState<boolean>(false);

  // Return inspection modal state
  const [receiveModalReturn, setReceiveModalReturn] = useState<WarehouseReturnReceipt | null>(null);
  const [conditionGrade, setConditionGrade] = useState<'SELLABLE' | 'DAMAGED' | 'PARTIAL'>('SELLABLE');
  const [sellableQtyInput, setSellableQtyInput] = useState<string>('0');
  const [damagedQtyInput, setDamagedQtyInput] = useState<string>('0');
  const [inspectionNotes, setInspectionNotes] = useState<string>('');
  const [isSubmittingReturn, setIsSubmittingReturn] = useState<boolean>(false);

  // Refs for alert de-duplication across SignalR + 5s polling fallback
  const hasOrderBaselineRef = useRef<boolean>(false);
  const hasReturnBaselineRef = useRef<boolean>(false);
  const prevOrdersMapRef = useRef<Map<string, { status: string; rev: number }>>(new Map());
  const prevPendingReturnIdsRef = useRef<Set<string>>(new Set());
  const seenAlertKeysRef = useRef<Set<string>>(new Set());

  const pushAlert = useCallback(
    (dedupKey: string, type: WarehouseAudioAlertType, message: string) => {
      if (seenAlertKeysRef.current.has(dedupKey)) return;
      seenAlertKeysRef.current.add(dedupKey);
      if (seenAlertKeysRef.current.size > 250) {
        const first = seenAlertKeysRef.current.values().next().value;
        if (first) seenAlertKeysRef.current.delete(first);
      }

      setLiveAlerts(prev => [{ id: `${dedupKey}_${Date.now()}`, type, message }, ...prev].slice(0, 4));
      void playWarehouseAlertSound(type, { userId: userIdKey }).then((played) => {
        if (!played) {
          setAudioUnlockState(getWarehouseAudioUnlockState());
        } else {
          setAudioUnlockState('running');
        }
      });
    },
    [userIdKey]
  );

  useEffect(() => {
    setSoundEnabled(isWarehouseSoundEnabled(userIdKey));
  }, [userIdKey]);

  useEffect(() => {
    const cleanup = registerWarehouseAudioUnlockListeners(() => {
      setAudioUnlockState('running');
    });
    return cleanup;
  }, []);

  useEffect(() => {
    const handleEscape = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return;
      if (handoverModalOrder && !isSubmittingHandover) {
        setHandoverModalOrder(null);
      }
      if (receiveModalReturn && !isSubmittingReturn) {
        setReceiveModalReturn(null);
      }
    };
    window.addEventListener('keydown', handleEscape);
    return () => window.removeEventListener('keydown', handleEscape);
  }, [handoverModalOrder, isSubmittingHandover, receiveModalReturn, isSubmittingReturn]);

  const parseSnapshotItems = useCallback((rawSnapshot: unknown): WarehouseDispatchOrderItem[] => {
    let arr: any[] = [];
    if (Array.isArray(rawSnapshot)) {
      arr = rawSnapshot;
    } else if (typeof rawSnapshot === 'string' && rawSnapshot.trim()) {
      try {
        const parsed = JSON.parse(rawSnapshot);
        if (Array.isArray(parsed)) arr = parsed;
      } catch {
        return [];
      }
    }
    return arr.map((it: any) => ({
      productId: String(it?.productId ?? it?.ProductId ?? ''),
      productName: String(it?.productName ?? it?.ProductName ?? ''),
      sku: String(it?.sku ?? it?.Sku ?? ''),
      quantity: Number(it?.quantity ?? it?.Quantity ?? 0),
      unitPrice: 0,
      totalPrice: 0,
      shelfLocation: String(it?.shelfLocation ?? it?.ShelfLocation ?? 'A-01'),
      batchAllocations: Array.isArray(it?.batchAllocations ?? it?.BatchAllocations)
        ? (it?.batchAllocations ?? it?.BatchAllocations).map((b: any) => ({
            batchId: String(b?.batchId ?? b?.BatchId ?? ''),
            batchNumber: String(b?.batchNumber ?? b?.BatchNumber ?? ''),
            expiryDate: String(b?.expiryDate ?? b?.ExpiryDate ?? ''),
            quantity: Number(b?.quantity ?? b?.Quantity ?? 0),
            daysRemaining: Number(b?.daysRemaining ?? b?.DaysRemaining ?? 0),
            alertLevel: b?.alertLevel ?? b?.AlertLevel ?? undefined
          }))
        : undefined
    }));
  }, []);

  const fetchWithAuthRetry = useCallback(async (url: string, init?: RequestInit) => {
    let res = await fetch(url, {
      ...init,
      headers: {
        ...getTenantAuthHeaders(),
        ...(init?.headers || {})
      }
    });
    let body = await res.json().catch(() => null);
    if (res.status === 401 || (res.status === 403 && body?.errorCode === 'ERR_FORBIDDEN_PERMISSION_DENIED')) {
      const refreshed = await silentRefreshSession();
      if (refreshed) {
        res = await fetch(url, {
          ...init,
          headers: {
            ...getTenantAuthHeaders(),
            ...(init?.headers || {})
          }
        });
        body = await res.json().catch(() => null);
      }
    }
    return { res, body };
  }, []);

  const refreshDrivers = useCallback(async () => {
    if (!getStoredJwtToken()) return;
    try {
      const { res, body } = await fetchWithAuthRetry('/api/warehouse/dispatches/drivers');
      if (res.ok && Array.isArray(body)) {
        setDrivers(body.map((d: any) => ({
          id: String(d.id),
          fullName: String(d.fullName || ''),
          phone: d.phone ? String(d.phone) : undefined
        })));
      }
    } catch {
      // Non-critical lookup failure; manual driver entry still works
    }
  }, [fetchWithAuthRetry]);

  const refreshReturns = useCallback(async () => {
    if (!getStoredJwtToken()) {
      setReturnsQueue([]);
      return;
    }
    try {
      const qs = effectiveWarehouseFilter && effectiveWarehouseFilter !== 'ALL'
        ? `?decision=ALL&warehouseId=${encodeURIComponent(effectiveWarehouseFilter)}`
        : '?decision=ALL';
      const { res, body } = await fetchWithAuthRetry(`/api/warehouse/dispatches/returns${qs}`);
      if (!res.ok) return;
      const list = Array.isArray(body) ? body : (Array.isArray(body?.data) ? body.data : []);
      const mapped: WarehouseReturnReceipt[] = list.map((r: any) => ({
        rmaId: String(r.rmaId || r.id),
        rmaNumber: String(r.rmaNumber || ''),
        invoiceNumber: String(r.invoiceNumber || ''),
        productId: String(r.productId || ''),
        productName: String(r.productName || ''),
        sku: String(r.sku || ''),
        serialNumber: r.serialNumber ? String(r.serialNumber) : undefined,
        customerName: r.customerName ? String(r.customerName) : undefined,
        customerPhone: r.customerPhone ? String(r.customerPhone) : undefined,
        returnQuantity: Number(r.returnQuantity ?? 1),
        refundAmount: Number(r.refundAmount ?? 0),
        currency: String(r.currency || 'IQD'),
        warrantyStatus: String(r.warrantyStatus || ''),
        decision: String(r.decision || 'PENDING_INSPECTION'),
        warehouseId: r.warehouseId ? String(r.warehouseId) : undefined,
        warehouseName: r.warehouseName ? String(r.warehouseName) : undefined,
        returnReason: r.returnReason ? String(r.returnReason) : undefined,
        conditionGrade: r.conditionGrade ? String(r.conditionGrade) : undefined,
        sellableQuantity: r.sellableQuantity !== undefined && r.sellableQuantity !== null ? Number(r.sellableQuantity) : undefined,
        damagedQuantity: r.damagedQuantity !== undefined && r.damagedQuantity !== null ? Number(r.damagedQuantity) : undefined,
        inspectionNotes: r.inspectionNotes ? String(r.inspectionNotes) : undefined,
        inspectedAt: r.inspectedAt ? String(r.inspectedAt) : undefined,
        inspectedBy: r.inspectedBy ? String(r.inspectedBy) : undefined,
        createdAt: String(r.createdAt || new Date().toISOString())
      }));

      const nextPendingSet = new Set(
        mapped.filter(m => m.decision === 'PENDING_INSPECTION').map(m => m.rmaId)
      );
      if (hasReturnBaselineRef.current) {
        for (const item of mapped) {
          if (item.decision === 'PENDING_INSPECTION' && !prevPendingReturnIdsRef.current.has(item.rmaId)) {
            const msg = dt('bannerReturnArrived')
              .replace('{ref}', item.rmaNumber || item.invoiceNumber)
              .replace('{count}', formatLatinNumber(item.returnQuantity));
            pushAlert(`RETURN_ARRIVED:${item.rmaNumber || item.rmaId}`, 'RETURN_ARRIVED', msg);
          }
        }
      }
      prevPendingReturnIdsRef.current = nextPendingSet;
      hasReturnBaselineRef.current = true;
      setReturnsQueue(mapped);
    } catch {
      // Surface primary queue errors cleanly via loadError
    }
  }, [dt, effectiveWarehouseFilter, fetchWithAuthRetry, pushAlert]);

  const refreshOrders = useCallback(async () => {
    const token = getStoredJwtToken();
    if (!token) {
      setOrders(getStoredDispatchOrders());
      setIsLoading(false);
      setLoadError(null);
      return;
    }

    try {
      const qs = effectiveWarehouseFilter && effectiveWarehouseFilter !== 'ALL'
        ? `?status=ALL&warehouseId=${encodeURIComponent(effectiveWarehouseFilter)}`
        : '?status=ALL';
      const { res, body } = await fetchWithAuthRetry(`/api/warehouse/dispatches/queue${qs}`);
      if (!res.ok) {
        setLoadError(resolveApiError(body?.errorCode || 'ERR_DISPATCH_QUEUE_FORBIDDEN', body?.message));
        return;
      }
      const list = Array.isArray(body) ? body : (Array.isArray(body?.data) ? body.data : []);
      const mapped: WarehouseDispatchOrder[] = list.map((o: any) => ({
        id: String(o.id),
        invoiceId: String(o.invoiceId),
        invoiceNumber: String(o.invoiceNumber || ''),
        warehouseId: String(o.warehouseId || ''),
        warehouseName: String(o.warehouseName || ''),
        customerName: String(o.customerName || ''),
        cashierName: String(o.cashierName || ''),
        items: parseSnapshotItems(o.itemsSnapshot ?? o.items),
        previousItems: o.previousItemsSnapshot ? parseSnapshotItems(o.previousItemsSnapshot) : undefined,
        revisionNumber: Number(o.revisionNumber ?? 1),
        lastEditedAt: o.lastEditedAt ? String(o.lastEditedAt) : undefined,
        totalQuantity: Number(o.totalQuantity ?? 0),
        status: mapOrderStatus(o.status),
        notes: o.notes ? String(o.notes) : undefined,
        createdAt: String(o.createdAt || new Date().toISOString()),
        preparedAt: o.preparedAt ? String(o.preparedAt) : undefined,
        preparedBy: o.preparedBy ? String(o.preparedBy) : undefined,
        fulfilledAt: o.fulfilledAt ? String(o.fulfilledAt) : undefined,
        fulfilledBy: o.fulfilledBy ? String(o.fulfilledBy) : undefined,
        handedOverAt: o.handedOverAt ? String(o.handedOverAt) : undefined,
        handedOverBy: o.handedOverBy ? String(o.handedOverBy) : undefined,
        handoverDriverId: o.handoverDriverId ? String(o.handoverDriverId) : undefined,
        handoverDriverName: o.handoverDriverName ? String(o.handoverDriverName) : undefined,
        handoverReference: o.handoverReference ? String(o.handoverReference) : undefined,
        handoverNotes: o.handoverNotes ? String(o.handoverNotes) : undefined,
        cancelledAt: o.cancelledAt ? String(o.cancelledAt) : undefined,
        cancelledBy: o.cancelledBy ? String(o.cancelledBy) : undefined,
        cancelReason: o.cancelReason ? String(o.cancelReason) : undefined
      }));

      // Polling transition fallback (if SignalR frame was delayed or missed)
      if (hasOrderBaselineRef.current) {
        for (const order of mapped) {
          const prev = prevOrdersMapRef.current.get(order.id);
          if (!prev && order.status === 'PENDING') {
            const msg = dt('bannerNewOrder')
              .replace('{ref}', order.invoiceNumber)
              .replace('{count}', formatLatinNumber(order.totalQuantity));
            pushAlert(`PREP_ORDER_CREATED:${order.invoiceNumber}`, 'PREP_ORDER_CREATED', msg);
          } else if (prev && prev.status !== 'CANCELLED' && order.status === 'CANCELLED') {
            const msg = dt('bannerCancelledOrder')
              .replace('{ref}', order.invoiceNumber)
              .replace('{reason}', order.cancelReason || '—');
            pushAlert(`PREP_ORDER_CANCELLED:${order.invoiceNumber}`, 'PREP_ORDER_CANCELLED', msg);
          } else if (prev && (order.revisionNumber ?? 1) > prev.rev && order.status === 'PENDING') {
            const msg = dt('bannerUpdatedOrder').replace('{ref}', order.invoiceNumber);
            pushAlert(`PREP_ORDER_UPDATED:${order.invoiceNumber}:rev${order.revisionNumber}`, 'PREP_ORDER_UPDATED', msg);
          }
        }
      }

      const nextMap = new Map<string, { status: string; rev: number }>();
      for (const order of mapped) {
        nextMap.set(order.id, { status: order.status, rev: order.revisionNumber ?? 1 });
      }
      prevOrdersMapRef.current = nextMap;
      hasOrderBaselineRef.current = true;

      setOrders(mapped);
      setLoadError(null);
    } catch {
      setLoadError(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
    } finally {
      setIsLoading(false);
    }
  }, [dt, effectiveWarehouseFilter, fetchWithAuthRetry, lang, parseSnapshotItems, pushAlert, resolveApiError]);

  const refreshAll = useCallback(async () => {
    await Promise.all([refreshOrders(), refreshReturns()]);
  }, [refreshOrders, refreshReturns]);

  useEffect(() => {
    hasOrderBaselineRef.current = false;
    hasReturnBaselineRef.current = false;
    prevOrdersMapRef.current = new Map();
    prevPendingReturnIdsRef.current = new Set();
    void refreshAll();
    void refreshDrivers();
  }, [effectiveWarehouseFilter, refreshAll, refreshDrivers]);

  useEffect(() => {
    const timer = setInterval(() => {
      void refreshAll();
    }, 5000);

    const onWarehouseEvent = (evt: Event) => {
      const payload = (evt as CustomEvent<ZiloxRealtimeEventPayload>).detail;
      if (!payload?.eventType) {
        void refreshAll();
        return;
      }

      if (
        effectiveWarehouseFilter !== 'ALL' &&
        payload.warehouseId &&
        payload.warehouseId.toLowerCase() !== effectiveWarehouseFilter.toLowerCase()
      ) {
        return;
      }

      const ref = payload.referenceNumber || payload.entityId || '';
      if (payload.eventType === 'PREP_ORDER_CREATED') {
        const msg = dt('bannerNewOrder')
          .replace('{ref}', ref)
          .replace('{count}', formatLatinNumber(payload.itemCount ?? 0));
        pushAlert(`PREP_ORDER_CREATED:${ref}`, 'PREP_ORDER_CREATED', msg);
      } else if (payload.eventType === 'PREP_ORDER_CANCELLED') {
        const msg = dt('bannerCancelledOrder')
          .replace('{ref}', ref)
          .replace('{reason}', payload.reason || '—');
        pushAlert(`PREP_ORDER_CANCELLED:${ref}`, 'PREP_ORDER_CANCELLED', msg);
      } else if (payload.eventType === 'PREP_ORDER_UPDATED') {
        const msg = dt('bannerUpdatedOrder').replace('{ref}', ref);
        pushAlert(`PREP_ORDER_UPDATED:${ref}:${payload.timestamp}`, 'PREP_ORDER_UPDATED', msg);
      } else if (payload.eventType === 'RETURN_ARRIVED') {
        const msg = dt('bannerReturnArrived')
          .replace('{ref}', ref)
          .replace('{count}', formatLatinNumber(payload.itemCount ?? 1));
        pushAlert(`RETURN_ARRIVED:${ref}`, 'RETURN_ARRIVED', msg);
      }

      void refreshAll();
    };

    const onInventoryEvent = () => {
      void refreshAll();
    };

    window.addEventListener('zilox_realtime_warehouse', onWarehouseEvent);
    window.addEventListener('zilox_realtime_inventory', onInventoryEvent);
    window.addEventListener('zilox_auth_changed', onInventoryEvent);
    return () => {
      clearInterval(timer);
      window.removeEventListener('zilox_realtime_warehouse', onWarehouseEvent);
      window.removeEventListener('zilox_realtime_inventory', onInventoryEvent);
      window.removeEventListener('zilox_auth_changed', onInventoryEvent);
    };
  }, [dt, effectiveWarehouseFilter, pushAlert, refreshAll]);

  const pendingOrders = useMemo(() => orders.filter(o => o.status === 'PENDING'), [orders]);
  const preparedOrders = useMemo(() => orders.filter(o => o.status === 'PREPARED'), [orders]);
  const cancelledOrders = useMemo(() => orders.filter(o => o.status === 'CANCELLED'), [orders]);
  const fulfilledOrders = useMemo(() => orders.filter(o => o.status === 'FULFILLED'), [orders]);
  const pendingReturns = useMemo(
    () => returnsQueue.filter(r => r.decision === 'PENDING_INSPECTION'),
    [returnsQueue]
  );

  const filteredOrders = useMemo(() => {
    const list =
      activeTab === 'PENDING'
        ? pendingOrders
        : activeTab === 'PREPARED'
        ? preparedOrders
        : activeTab === 'CANCELLED'
        ? cancelledOrders
        : fulfilledOrders;
    const term = searchQuery.trim().toLowerCase();
    return list.filter(o => {
      const matchesSearch =
        !term ||
        o.invoiceNumber.toLowerCase().includes(term) ||
        o.id.toLowerCase().includes(term) ||
        (o.customerName && o.customerName.toLowerCase().includes(term)) ||
        (o.handoverDriverName && o.handoverDriverName.toLowerCase().includes(term)) ||
        o.items.some(it => it.productName.toLowerCase().includes(term) || it.sku.toLowerCase().includes(term));

      const matchesWh = effectiveWarehouseFilter === 'ALL' || o.warehouseId === effectiveWarehouseFilter;
      return matchesSearch && matchesWh;
    });
  }, [activeTab, cancelledOrders, effectiveWarehouseFilter, fulfilledOrders, pendingOrders, preparedOrders, searchQuery]);

  const filteredReturns = useMemo(() => {
    const term = searchQuery.trim().toLowerCase();
    const list = returnsQueue.filter(r => {
      const matchesSearch =
        !term ||
        r.rmaNumber.toLowerCase().includes(term) ||
        r.invoiceNumber.toLowerCase().includes(term) ||
        r.productName.toLowerCase().includes(term) ||
        r.sku.toLowerCase().includes(term) ||
        (r.customerName && r.customerName.toLowerCase().includes(term));
      const matchesWh = effectiveWarehouseFilter === 'ALL' || !r.warehouseId || r.warehouseId === effectiveWarehouseFilter;
      return matchesSearch && matchesWh;
    });
    return [...list].sort((a, b) => {
      if (a.decision === 'PENDING_INSPECTION' && b.decision !== 'PENDING_INSPECTION') return -1;
      if (a.decision !== 'PENDING_INSPECTION' && b.decision === 'PENDING_INSPECTION') return 1;
      return new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime();
    });
  }, [effectiveWarehouseFilter, returnsQueue, searchQuery]);

  const handleToggleSound = () => {
    const next = !soundEnabled;
    setSoundEnabled(next);
    setWarehouseSoundEnabled(next, userIdKey);
    if (next) {
      void unlockWarehouseAudio().then((ok) => {
        if (ok) setAudioUnlockState('running');
      });
    }
  };

  const handleTestSound = async () => {
    await unlockWarehouseAudio();
    const ok = await playWarehouseAlertSound('PREP_ORDER_CREATED', { force: true, userId: userIdKey });
    setAudioUnlockState(ok ? 'running' : getWarehouseAudioUnlockState());
    if (ok) {
      toast.success(dt('testPrepSoundToast'));
    }
  };

  const handleMarkPrepared = async (order: WarehouseDispatchOrder) => {
    if (processingId) return;
    const token = getStoredJwtToken();
    if (!token) return;

    setProcessingId(order.id);
    try {
      const { res, body } = await fetchWithAuthRetry(
        `/api/warehouse/dispatches/${encodeURIComponent(order.id)}/prepare`,
        {
          method: 'POST',
          body: JSON.stringify({
            preparedBy: currentUser?.fullName || currentUser?.username || undefined
          })
        }
      );
      if (!res.ok) {
        const errMsg = resolveApiError(body?.errorCode, body?.message);
        toast.error(errMsg);
        showToast(errMsg);
        return;
      }

      await refreshOrders();
      const okMsg = dt('preparedSuccessToast').replace('{invoice}', order.invoiceNumber);
      toast.success(okMsg);
      showToast(okMsg);
    } catch {
      const msg = getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK');
      toast.error(msg);
      showToast(msg);
    } finally {
      setProcessingId(null);
    }
  };

  const openHandoverModal = (order: WarehouseDispatchOrder) => {
    setHandoverModalOrder(order);
    setHandoverDriverId('');
    setHandoverDriverName('');
    setHandoverReference('');
    setHandoverNotes('');
  };

  const handleDriverSelect = (driverId: string) => {
    setHandoverDriverId(driverId);
    const found = drivers.find(d => d.id === driverId);
    if (found) {
      setHandoverDriverName(found.fullName);
    }
  };

  const handleSubmitHandover = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!handoverModalOrder || isSubmittingHandover) return;
    const targetOrder = handoverModalOrder;
    const keeperName = currentUser?.fullName || currentUser?.username || 'Warehouse Keeper';
    const token = getStoredJwtToken();

    setIsSubmittingHandover(true);
    setProcessingId(targetOrder.id);
    try {
      if (token) {
        const { res, body } = await fetchWithAuthRetry(
          `/api/warehouse/dispatches/${encodeURIComponent(targetOrder.id)}/approve`,
          {
            method: 'POST',
            body: JSON.stringify({
              fulfilledBy: keeperName,
              driverUserId: handoverDriverId || null,
              driverName: handoverDriverName.trim() || undefined,
              handoverReference: handoverReference.trim() || undefined,
              notes: handoverNotes.trim() || undefined
            })
          }
        );
        if (!res.ok) {
          const errMsg = resolveApiError(body?.errorCode, body?.message);
          toast.error(errMsg);
          showToast(errMsg);
          return;
        }
        await refreshOrders();
        setHandoverModalOrder(null);
        const okMsg = dt('handoverSuccessToast').replace('{invoice}', targetOrder.invoiceNumber);
        toast.success(okMsg);
        showToast(okMsg);
        return;
      }

      const result = approveDispatchOrder(targetOrder.id, keeperName);
      if (setProducts) setProducts(result.updatedProducts);
      if (setTransactions) setTransactions(prev => [...result.createdTransactions, ...prev]);
      if (setInvoices && result.invoice) {
        setInvoices(prev => prev.map(inv => (inv.id === result.invoice?.id ? result.invoice : inv)));
      }
      await refreshOrders();
      setHandoverModalOrder(null);
      const okMsg = dt('handoverSuccessToast').replace('{invoice}', targetOrder.invoiceNumber);
      toast.success(okMsg);
      showToast(okMsg);
    } catch {
      const msg = getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK');
      toast.error(msg);
      showToast(msg);
    } finally {
      setIsSubmittingHandover(false);
      setProcessingId(null);
    }
  };

  const openReceiveReturnModal = (ret: WarehouseReturnReceipt) => {
    setReceiveModalReturn(ret);
    setConditionGrade('SELLABLE');
    setSellableQtyInput(String(ret.returnQuantity));
    setDamagedQtyInput('0');
    setInspectionNotes('');
  };

  const handleConditionChange = (nextGrade: 'SELLABLE' | 'DAMAGED' | 'PARTIAL') => {
    setConditionGrade(nextGrade);
    const total = receiveModalReturn?.returnQuantity ?? 1;
    if (nextGrade === 'SELLABLE') {
      setSellableQtyInput(String(total));
      setDamagedQtyInput('0');
    } else if (nextGrade === 'DAMAGED') {
      setSellableQtyInput('0');
      setDamagedQtyInput(String(total));
    } else {
      const halfSellable = Math.floor(total / 2);
      setSellableQtyInput(String(halfSellable));
      setDamagedQtyInput(String(total - halfSellable));
    }
  };

  const handleSubmitReceiveReturn = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!receiveModalReturn || isSubmittingReturn) return;
    const total = receiveModalReturn.returnQuantity;
    const parsedSellable = Math.max(0, Number(toLatinDigits(sellableQtyInput)) || 0);
    const parsedDamaged = Math.max(0, Number(toLatinDigits(damagedQtyInput)) || 0);

    if (conditionGrade === 'PARTIAL' && parsedSellable + parsedDamaged !== total) {
      toast.error(resolveApiError('ERR_INVALID_RETURN_CONDITION'));
      return;
    }

    setIsSubmittingReturn(true);
    try {
      const payload = {
        warehouseId: receiveModalReturn.warehouseId || null,
        conditionGrade,
        sellableQuantity: conditionGrade === 'SELLABLE' ? total : conditionGrade === 'DAMAGED' ? 0 : parsedSellable,
        damagedQuantity: conditionGrade === 'DAMAGED' ? total : conditionGrade === 'SELLABLE' ? 0 : parsedDamaged,
        inspectionNotes: inspectionNotes.trim() || undefined
      };
      const { res, body } = await fetchWithAuthRetry(
        `/api/warehouse/dispatches/returns/${encodeURIComponent(receiveModalReturn.rmaId)}/receive`,
        {
          method: 'POST',
          body: JSON.stringify(payload)
        }
      );
      if (!res.ok) {
        const errMsg = resolveApiError(body?.errorCode, body?.message);
        toast.error(errMsg);
        showToast(errMsg);
        return;
      }

      const targetRma = receiveModalReturn.rmaNumber;
      setReceiveModalReturn(null);
      await refreshReturns();
      window.dispatchEvent(new CustomEvent('zilox_realtime_inventory'));
      const okMsg = dt('receiveSuccessToast').replace('{rma}', targetRma);
      toast.success(okMsg);
      showToast(okMsg);
    } catch {
      const msg = getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK');
      toast.error(msg);
      showToast(msg);
    } finally {
      setIsSubmittingReturn(false);
    }
  };

  const renderOrderDiffDetails = (order: WarehouseDispatchOrder) => {
    const prevMap = new Map<string, WarehouseDispatchOrderItem>();
    if (order.previousItems && order.previousItems.length > 0) {
      for (const prev of order.previousItems) {
        prevMap.set(prev.productId || prev.sku, prev);
      }
    }
    const currIds = new Set(order.items.map(it => it.productId || it.sku));
    const removedItems = (order.previousItems || []).filter(p => !currIds.has(p.productId || p.sku));
    return { prevMap, removedItems };
  };

  return (
    <div className="view-content-wrapper fade-in space-y-5" dir={isAr ? 'rtl' : 'ltr'}>
      {/* Header */}
      <div className="flex items-center justify-between flex-wrap gap-3">
        <div className="flex items-center gap-3">
          <div className="w-10 h-10 rounded-xl bg-primary text-primary-foreground flex items-center justify-center shadow-sm shrink-0">
            <Package size={21} />
          </div>
          <div>
            <h2 className="text-xl font-bold text-foreground m-0">{dt('title')}</h2>
            <p className="text-xs text-muted-foreground m-0 mt-0.5">{dt('subtitle')}</p>
          </div>
        </div>

        <div className="flex items-center gap-2 flex-wrap">
          <Button
            type="button"
            variant="outline"
            size="sm"
            onClick={handleToggleSound}
            className={`h-9 gap-1.5 text-xs font-semibold ${
              soundEnabled
                ? 'border-emerald-500/40 bg-emerald-500/10 text-emerald-700 dark:text-emerald-300'
                : 'border-border bg-muted text-muted-foreground'
            }`}
          >
            {soundEnabled ? <Volume2 size={14} /> : <VolumeX size={14} />}
            <span>{soundEnabled ? dt('soundOn') : dt('soundMuted')}</span>
          </Button>

          <Button
            type="button"
            variant="outline"
            size="sm"
            onClick={() => void handleTestSound()}
            className="h-9 gap-1.5 text-xs font-semibold"
          >
            <BellRing size={14} />
            <span>{dt('testSoundBtn')}</span>
          </Button>

          <Button
            type="button"
            variant="outline"
            size="sm"
            onClick={() => void refreshAll()}
            className="h-9 gap-1.5 text-xs font-semibold"
          >
            <RefreshCw size={14} className={isLoading ? 'animate-spin' : ''} />
            <span>{dt('refreshBtn')}</span>
          </Button>
        </div>
      </div>

      {/* Browser Audio Autoplay Unlock Prompt */}
      {soundEnabled && audioUnlockState === 'suspended' && (
        <button
          type="button"
          onClick={() => void handleTestSound()}
          className="w-full text-start px-4 py-2.5 rounded-xl border border-amber-500/40 bg-amber-500/10 text-amber-800 dark:text-amber-200 text-xs font-semibold flex items-center justify-between gap-2 hover:bg-amber-500/15 transition-colors"
        >
          <span className="flex items-center gap-2">
            <Volume2 size={15} className="shrink-0" />
            <span>{dt('unlockAudioBanner')}</span>
          </span>
          <span className="underline shrink-0">{dt('testSoundBtn')}</span>
        </button>
      )}

      {/* Real-time Urgent Alert Banners */}
      {liveAlerts.length > 0 && (
        <div className="space-y-2">
          {liveAlerts.map(alert => {
            const isCancel = alert.type === 'PREP_ORDER_CANCELLED';
            const isEdit = alert.type === 'PREP_ORDER_UPDATED';
            const isReturn = alert.type === 'RETURN_ARRIVED';
            const bannerClass = isCancel
              ? 'border-rose-500/50 bg-rose-500/15 text-rose-800 dark:text-rose-200'
              : isEdit
              ? 'border-amber-500/50 bg-amber-500/15 text-amber-800 dark:text-amber-200'
              : isReturn
              ? 'border-indigo-500/40 bg-indigo-500/10 text-indigo-800 dark:text-indigo-200'
              : 'border-emerald-500/40 bg-emerald-500/10 text-emerald-800 dark:text-emerald-200';
            return (
              <div
                key={alert.id}
                className={`px-4 py-3 rounded-xl border text-xs font-bold flex items-center justify-between gap-3 ${bannerClass}`}
              >
                <div className="flex items-center gap-2 min-w-0">
                  {isCancel ? <Ban size={16} className="shrink-0" /> : <BellRing size={16} className="shrink-0" />}
                  <span>{alert.message}</span>
                </div>
                <button
                  type="button"
                  onClick={() => setLiveAlerts(prev => prev.filter(a => a.id !== alert.id))}
                  aria-label={dt('dismissAlert')}
                  className="p-1 rounded-md hover:bg-black/10 dark:hover:bg-white/10 shrink-0"
                >
                  <X size={14} />
                </button>
              </div>
            );
          })}
        </div>
      )}

      {loadError && (
        <div className="px-4 py-3 rounded-xl border border-destructive/30 bg-destructive/10 text-destructive text-xs font-semibold flex items-center gap-2">
          <AlertCircle size={15} className="shrink-0" />
          <span>{loadError}</span>
        </div>
      )}

      {/* KPI Cards */}
      <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-5 gap-3">
        <div className="p-4 rounded-xl bg-card border border-border">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-muted-foreground">{dt('kpiPending')}</span>
            <Clock size={16} className="text-blue-500" />
          </div>
          <div className="text-xl font-extrabold text-blue-600 dark:text-blue-400 mt-2 tabular-nums">
            {formatLatinNumber(pendingOrders.length)} {dt('ordersUnit')}
          </div>
        </div>

        <div className="p-4 rounded-xl bg-card border border-border">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-muted-foreground">{dt('kpiPrepared')}</span>
            <Boxes size={16} className="text-amber-500" />
          </div>
          <div className="text-xl font-extrabold text-amber-600 dark:text-amber-400 mt-2 tabular-nums">
            {formatLatinNumber(preparedOrders.length)} {dt('ordersUnit')}
          </div>
        </div>

        <div className="p-4 rounded-xl bg-card border border-border">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-muted-foreground">{dt('kpiCancelled')}</span>
            <Ban size={16} className="text-rose-500" />
          </div>
          <div className="text-xl font-extrabold text-rose-600 dark:text-rose-400 mt-2 tabular-nums">
            {formatLatinNumber(cancelledOrders.length)} {dt('ordersUnit')}
          </div>
        </div>

        <div className="p-4 rounded-xl bg-card border border-border">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-muted-foreground">{dt('kpiReturnsPending')}</span>
            <RotateCcw size={16} className="text-indigo-500" />
          </div>
          <div className="text-xl font-extrabold text-indigo-600 dark:text-indigo-400 mt-2 tabular-nums">
            {formatLatinNumber(pendingReturns.length)} {dt('ordersUnit')}
          </div>
        </div>

        <div className="p-4 rounded-xl bg-card border border-border">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold text-muted-foreground">{dt('kpiFulfilled')}</span>
            <CheckCircle2 size={16} className="text-emerald-500" />
          </div>
          <div className="text-xl font-extrabold text-emerald-600 dark:text-emerald-400 mt-2 tabular-nums">
            {formatLatinNumber(fulfilledOrders.length)} {dt('ordersUnit')}
          </div>
        </div>
      </div>

      {/* Tabs & Filters */}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap items-center gap-1 bg-muted p-1 rounded-xl border border-border">
          {(
            [
              { id: 'PENDING', label: dt('tabPending'), count: pendingOrders.length, badge: 'bg-blue-600 text-white' },
              { id: 'PREPARED', label: dt('tabPrepared'), count: preparedOrders.length, badge: 'bg-amber-600 text-white' },
              { id: 'CANCELLED', label: dt('tabCancelled'), count: cancelledOrders.length, badge: 'bg-rose-600 text-white' },
              { id: 'RETURNS', label: dt('tabReturns'), count: pendingReturns.length, badge: 'bg-indigo-600 text-white' },
              { id: 'FULFILLED', label: dt('tabFulfilled'), count: fulfilledOrders.length, badge: 'bg-emerald-600 text-white' }
            ] as const
          ).map(tab => (
            <button
              key={tab.id}
              type="button"
              onClick={() => setActiveTab(tab.id)}
              className={`px-3 py-1.5 rounded-lg text-xs flex items-center gap-2 transition-colors ${
                activeTab === tab.id
                  ? 'bg-card text-foreground font-bold shadow-xs'
                  : 'text-muted-foreground font-medium hover:text-foreground'
              }`}
            >
              <span>{tab.label}</span>
              <span className={`text-[10px] px-1.5 py-0.5 rounded-full font-bold tabular-nums ${tab.badge}`}>
                {formatLatinNumber(tab.count)}
              </span>
            </button>
          ))}
        </div>

        <div className="flex items-center gap-2 flex-wrap">
          {!isSingleScopeLocked && warehouses.length > 0 && (
            <select
              value={selectedWarehouseFilter}
              onChange={(e) => setSelectedWarehouseFilter(e.target.value)}
              className="h-9 px-3 rounded-lg border border-border bg-card text-foreground text-xs font-semibold"
            >
              <option value="ALL">{dt('allWarehouses')}</option>
              {warehouses.map(wh => (
                <option key={wh.id} value={wh.id}>{isAr ? wh.nameAr : (wh.nameEn || wh.nameAr)}</option>
              ))}
            </select>
          )}

          <div className="relative">
            <Search size={14} className="absolute top-1/2 -translate-y-1/2 start-3 text-muted-foreground pointer-events-none" />
            <input
              type="text"
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
              placeholder={dt('searchPlaceholder')}
              className="h-9 ps-8 pe-3 rounded-lg border border-border bg-card text-foreground text-xs w-64"
            />
          </div>
        </div>
      </div>

      {/* Tab Content */}
      {activeTab === 'RETURNS' ? (
        filteredReturns.length === 0 ? (
          <div className="text-center py-12 px-6 bg-card rounded-2xl border border-dashed border-border">
            <RotateCcw size={42} className="mx-auto mb-3 text-muted-foreground opacity-40" />
            <h3 className="text-base font-bold text-foreground m-0">{dt('emptyReturnsTitle')}</h3>
            <p className="text-xs text-muted-foreground mt-1.5 m-0">{dt('emptyReturnsSubtitle')}</p>
          </div>
        ) : (
          <div className="grid grid-cols-1 gap-3.5">
            {filteredReturns.map(ret => {
              const isPendingReturn = ret.decision === 'PENDING_INSPECTION';
              const grade = (ret.conditionGrade || '').toUpperCase();
              return (
                <div
                  key={ret.rmaId}
                  className={`rounded-xl border bg-card p-4 shadow-xs ${
                    isPendingReturn ? 'border-indigo-500/40' : 'border-border'
                  }`}
                >
                  <div className="flex flex-wrap items-center justify-between gap-3 pb-3 border-b border-border">
                    <div className="flex flex-wrap items-center gap-2.5">
                      <span className="font-mono text-xs font-extrabold text-primary px-2.5 py-1 rounded-md bg-muted border border-border" dir="ltr">
                        {ret.rmaNumber}
                      </span>
                      <span className="text-xs text-muted-foreground">
                        {dt('returnInvoiceLabel')}{' '}
                        <strong className="font-mono text-foreground" dir="ltr">{ret.invoiceNumber}</strong>
                      </span>
                      {ret.customerName && (
                        <span className="text-xs text-foreground font-semibold flex items-center gap-1">
                          <User size={13} className="text-muted-foreground" />
                          <span>{ret.customerName}</span>
                        </span>
                      )}
                      {ret.warehouseName && (
                        <span className="text-xs font-semibold text-primary px-2 py-0.5 rounded-md bg-muted border border-border flex items-center gap-1">
                          <Building2 size={12} />
                          <span>{ret.warehouseName}</span>
                        </span>
                      )}
                    </div>

                    <div className="flex items-center gap-2">
                      {isPendingReturn ? (
                        <span className="px-2.5 py-1 rounded-full text-[11px] font-bold bg-indigo-500/15 text-indigo-700 dark:text-indigo-300 border border-indigo-500/30">
                          {dt('returnPendingBadge')}
                        </span>
                      ) : grade === 'DAMAGED' ? (
                        <span className="px-2.5 py-1 rounded-full text-[11px] font-bold bg-rose-500/15 text-rose-700 dark:text-rose-300 border border-rose-500/30">
                          {dt('returnDamagedBadge')}
                        </span>
                      ) : grade === 'PARTIAL' ? (
                        <span className="px-2.5 py-1 rounded-full text-[11px] font-bold bg-amber-500/15 text-amber-700 dark:text-amber-300 border border-amber-500/30">
                          {dt('returnPartialBadge')}
                        </span>
                      ) : (
                        <span className="px-2.5 py-1 rounded-full text-[11px] font-bold bg-emerald-500/15 text-emerald-700 dark:text-emerald-300 border border-emerald-500/30">
                          {dt('returnSellableBadge')}
                        </span>
                      )}
                    </div>
                  </div>

                  <div className="flex flex-wrap items-center justify-between gap-4 pt-3">
                    <div className="space-y-1 text-xs">
                      <div className="flex items-center gap-2 flex-wrap">
                        <span className="font-bold text-sm text-foreground">{ret.productName}</span>
                        <span className="font-mono text-[11px] text-muted-foreground" dir="ltr">({ret.sku})</span>
                        <span className="px-2 py-0.5 rounded-md bg-primary/10 text-primary font-bold tabular-nums">
                          {formatLatinNumber(ret.returnQuantity)} {dt('pcsUnit')}
                        </span>
                        {ret.sellableQuantity !== undefined && ret.damagedQuantity !== undefined && !isPendingReturn && (
                          <span className="text-[11px] text-muted-foreground tabular-nums">
                            ({dt('sellableQtyLabel')}: {formatLatinNumber(ret.sellableQuantity)} | {dt('damagedQtyLabel')}: {formatLatinNumber(ret.damagedQuantity)})
                          </span>
                        )}
                      </div>
                      {ret.returnReason && (
                        <p className="text-muted-foreground m-0">
                          {dt('returnReasonLabel')} <span className="text-foreground">{ret.returnReason}</span>
                        </p>
                      )}
                      {ret.inspectionNotes && (
                        <p className="text-muted-foreground m-0">
                          {dt('inspectionNotesLabel')}: <span className="text-foreground">{ret.inspectionNotes}</span>
                        </p>
                      )}
                    </div>

                    {isPendingReturn && (
                      <Button
                        type="button"
                        onClick={() => openReceiveReturnModal(ret)}
                        className="h-9 px-4 text-xs font-bold gap-1.5 bg-indigo-600 hover:bg-indigo-700 text-white"
                      >
                        <ClipboardCheck size={15} />
                        <span>{dt('receiveReturnBtn')}</span>
                      </Button>
                    )}
                  </div>
                </div>
              );
            })}
          </div>
        )
      ) : filteredOrders.length === 0 ? (
        <div className="text-center py-12 px-6 bg-card rounded-2xl border border-dashed border-border">
          <Package size={44} className="mx-auto mb-3 text-muted-foreground opacity-40" />
          <h3 className="text-base font-bold text-foreground m-0">{dt('emptyQueueTitle')}</h3>
          <p className="text-xs text-muted-foreground mt-1.5 m-0">{dt('emptyQueueSubtitle')}</p>
        </div>
      ) : (
        <div className="grid grid-cols-1 gap-4">
          {filteredOrders.map(order => {
            const isPending = order.status === 'PENDING';
            const isPrepared = order.status === 'PREPARED';
            const isCancelled = order.status === 'CANCELLED';
            const isProcessing = processingId === order.id;
            const isEdited = (order.revisionNumber ?? 1) > 1 && Boolean(order.previousItems?.length);
            const { prevMap, removedItems } = isEdited
              ? renderOrderDiffDetails(order)
              : { prevMap: new Map<string, WarehouseDispatchOrderItem>(), removedItems: [] as WarehouseDispatchOrderItem[] };

            const cardBorder = isCancelled
              ? 'border-rose-500/40 bg-rose-500/5'
              : isPrepared
              ? 'border-amber-500/40'
              : isPending
              ? 'border-blue-500/40'
              : 'border-border';

            return (
              <div
                key={order.id}
                className={`rounded-xl border bg-card overflow-hidden shadow-xs ${cardBorder}`}
              >
                {/* Card Header */}
                <div className="px-4 py-3 bg-muted/60 border-b border-border flex flex-wrap items-center justify-between gap-3">
                  <div className="flex flex-wrap items-center gap-2.5">
                    <span className="font-mono text-xs font-extrabold px-2.5 py-1 rounded-md bg-card border border-border text-primary tabular-nums" dir="ltr">
                      #{order.invoiceNumber}
                    </span>

                    <span className="flex items-center gap-1 text-xs font-semibold text-foreground">
                      <User size={13} className="text-muted-foreground" />
                      <span>{order.customerName}</span>
                    </span>

                    <span className="flex items-center gap-1 text-xs font-bold px-2.5 py-1 rounded-md bg-card border border-border text-primary">
                      <Building2 size={13} />
                      <span>{order.warehouseName}</span>
                    </span>

                    {isEdited && (
                      <span className="px-2.5 py-1 rounded-full text-[11px] font-bold bg-amber-500/15 text-amber-700 dark:text-amber-300 border border-amber-500/30">
                        {dt('editedBadge').replace('{rev}', formatLatinNumber(order.revisionNumber ?? 2))}
                      </span>
                    )}
                  </div>

                  <div className="flex items-center gap-2.5">
                    <span className="text-[11px] text-muted-foreground font-mono tabular-nums" dir="ltr">
                      {formatLatinTime(order.createdAt)}
                    </span>
                    <span
                      className={`px-2.5 py-1 rounded-full text-[11px] font-bold border ${
                        isCancelled
                          ? 'bg-rose-500/15 text-rose-700 dark:text-rose-300 border-rose-500/30'
                          : isPrepared
                          ? 'bg-amber-500/15 text-amber-700 dark:text-amber-300 border-amber-500/30'
                          : isPending
                          ? 'bg-blue-500/15 text-blue-700 dark:text-blue-300 border-blue-500/30'
                          : 'bg-emerald-500/15 text-emerald-700 dark:text-emerald-300 border-emerald-500/30'
                      }`}
                    >
                      {isCancelled
                        ? dt('statusCancelled')
                        : isPrepared
                        ? dt('statusPrepared')
                        : isPending
                        ? dt('statusPending')
                        : dt('statusFulfilled')}
                    </span>
                  </div>
                </div>

                {/* Pick List Table */}
                <div className="p-4 space-y-3">
                  <div className="flex items-center justify-between flex-wrap gap-2">
                    <div className="text-xs font-bold text-muted-foreground flex items-center gap-1.5">
                      <Boxes size={14} className="text-amber-500" />
                      <span>{dt('itemsSectionTitle')}</span>
                    </div>

                    {removedItems.length > 0 && (
                      <div className="text-[11px] font-semibold text-rose-700 dark:text-rose-300 bg-rose-500/10 border border-rose-500/30 px-2.5 py-1 rounded-md">
                        {dt('removedItemsNotice')}{' '}
                        {removedItems.map(r => `${r.productName} (×${formatLatinNumber(r.quantity)})`).join('، ')}
                      </div>
                    )}
                  </div>

                  <div className="overflow-x-auto rounded-lg border border-border">
                    <table className="w-full text-xs border-collapse">
                      <thead>
                        <tr className="bg-muted/60 border-b border-border text-muted-foreground font-bold">
                          <th className="py-2 px-3 text-start">{dt('colSku')}</th>
                          <th className="py-2 px-3 text-start">{dt('colProduct')}</th>
                          <th className="py-2 px-3 text-start">{dt('colShelf')}</th>
                          <th className="py-2 px-3 text-center">{dt('colQty')}</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-border/70">
                        {order.items.map((item, idx) => {
                          const prevItem = isEdited ? prevMap.get(item.productId || item.sku) : undefined;
                          const isAdded = isEdited && !prevItem;
                          const isQtyChanged = isEdited && prevItem && prevItem.quantity !== item.quantity;
                          return (
                            <tr
                              key={`${item.productId}_${idx}`}
                              className={isAdded || isQtyChanged ? 'bg-amber-500/10' : ''}
                            >
                              <td className="py-2.5 px-3 font-mono font-bold text-primary" dir="ltr">
                                {item.sku}
                              </td>
                              <td className="py-2.5 px-3 font-semibold text-foreground">
                                <div className="flex items-center gap-2 flex-wrap">
                                  <span>{item.productName}</span>
                                  {isAdded && (
                                    <span className="text-[10px] font-bold px-1.5 py-0.5 rounded bg-emerald-500/15 text-emerald-700 dark:text-emerald-300 border border-emerald-500/30">
                                      {dt('newItemBadge')}
                                    </span>
                                  )}
                                  {isQtyChanged && prevItem && (
                                    <span className="text-[10px] font-bold px-1.5 py-0.5 rounded bg-amber-500/20 text-amber-800 dark:text-amber-200 border border-amber-500/30 tabular-nums">
                                      {dt('qtyChangedLabel')
                                        .replace('{old}', formatLatinNumber(prevItem.quantity))
                                        .replace('{new}', formatLatinNumber(item.quantity))}
                                    </span>
                                  )}
                                </div>
                                {item.batchAllocations && item.batchAllocations.length > 0 && (
                                  <div className="mt-1 flex flex-wrap gap-1" dir="ltr">
                                    {item.batchAllocations.map((alloc) => (
                                      <span
                                        key={`${alloc.batchId || alloc.batchNumber}_${alloc.expiryDate}`}
                                        className="inline-flex items-center gap-1 px-1.5 py-0.5 rounded text-[10px] font-mono font-semibold bg-sky-500/10 text-sky-700 dark:text-sky-300 border border-sky-500/25 tabular-nums"
                                      >
                                        <span>{alloc.batchNumber}</span>
                                        <span>·</span>
                                        <span>EXP {alloc.expiryDate}</span>
                                        <span>({formatLatinNumber(alloc.quantity)})</span>
                                      </span>
                                    ))}
                                  </div>
                                )}
                              </td>
                              <td className="py-2.5 px-3">
                                <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded bg-muted border border-border text-[11px] font-semibold">
                                  <MapPin size={11} className="text-amber-500" />
                                  <span>{item.shelfLocation || 'A-01'}</span>
                                </span>
                              </td>
                              <td className="py-2.5 px-3 text-center">
                                <span className="inline-flex items-center px-2.5 py-0.5 rounded-md bg-blue-500/15 text-blue-700 dark:text-blue-300 border border-blue-500/30 font-extrabold text-xs tabular-nums">
                                  {formatLatinNumber(item.quantity)} {dt('pcsUnit')}
                                </span>
                              </td>
                            </tr>
                          );
                        })}
                      </tbody>
                    </table>
                  </div>

                  {/* Metadata & Actions Footer */}
                  <div className="pt-3 border-t border-dashed border-border flex flex-wrap items-center justify-between gap-3">
                    <div className="text-[11px] text-muted-foreground flex flex-wrap items-center gap-3">
                      <span className="flex items-center gap-1">
                        <FileText size={13} />
                        <span>{dt('cashierLabel')} <strong className="text-foreground">{order.cashierName}</strong></span>
                      </span>
                      {order.preparedBy && (
                        <span>
                          • {dt('preparedByLabel')} <strong className="text-foreground">{order.preparedBy}</strong>
                          {order.preparedAt ? ` (${formatLatinDateTime(order.preparedAt)})` : ''}
                        </span>
                      )}
                      {order.handoverDriverName && (
                        <span>
                          • {dt('handedOverToLabel')} <strong className="text-foreground">{order.handoverDriverName}</strong>
                        </span>
                      )}
                      {order.handoverReference && (
                        <span>
                          • {dt('handoverRefLabel')} <strong className="font-mono text-foreground" dir="ltr">{order.handoverReference}</strong>
                        </span>
                      )}
                      {isCancelled && (
                        <>
                          {order.cancelledBy && (
                            <span className="text-rose-700 dark:text-rose-300 font-semibold">
                              • {dt('cancelledByLabel')} {order.cancelledBy}
                            </span>
                          )}
                          {order.cancelReason && (
                            <span className="text-rose-700 dark:text-rose-300 font-semibold">
                              • {dt('cancelReasonLabel')} {order.cancelReason}
                            </span>
                          )}
                        </>
                      )}
                    </div>

                    <div className="flex items-center gap-2 flex-wrap">
                      {isPending && (
                        <>
                          {Boolean(getStoredJwtToken()) && (
                            <Button
                              type="button"
                              disabled={isProcessing}
                              onClick={() => void handleMarkPrepared(order)}
                              className="h-9 px-4 text-xs font-bold gap-1.5 bg-amber-600 hover:bg-amber-700 text-white"
                            >
                              <ClipboardCheck size={15} />
                              <span>{isProcessing ? dt('markingPreparedBtn') : dt('markPreparedBtn')}</span>
                            </Button>
                          )}
                          <Button
                            type="button"
                            disabled={isProcessing}
                            onClick={() => openHandoverModal(order)}
                            className="h-9 px-4 text-xs font-bold gap-1.5 bg-emerald-600 hover:bg-emerald-700 text-white"
                          >
                            <Truck size={15} />
                            <span>{dt('handoverBtn')}</span>
                          </Button>
                        </>
                      )}

                      {isPrepared && (
                        <Button
                          type="button"
                          disabled={isProcessing}
                          onClick={() => openHandoverModal(order)}
                          className="h-9 px-4 text-xs font-bold gap-1.5 bg-emerald-600 hover:bg-emerald-700 text-white"
                        >
                          <Truck size={15} />
                          <span>{dt('handoverBtn')}</span>
                        </Button>
                      )}

                      {order.status === 'FULFILLED' && (
                        <div className="flex items-center gap-1.5 text-emerald-600 dark:text-emerald-400 text-xs font-bold">
                          <CheckCircle2 size={15} />
                          <span>{dt('statusFulfilled')}</span>
                        </div>
                      )}
                    </div>
                  </div>
                </div>
              </div>
            );
          })}
        </div>
      )}

      {/* Handover Confirmation Modal */}
      {handoverModalOrder && (
        <ModalBackdropPortal
          onClose={() => !isSubmittingHandover && setHandoverModalOrder(null)}
          dir={isAr ? 'rtl' : 'ltr'}
        >
          <form
            onSubmit={handleSubmitHandover}
            className="w-full max-w-md bg-card border border-border rounded-2xl shadow-2xl p-5 space-y-4 text-foreground"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between pb-3 border-b border-border">
              <div className="flex items-center gap-2">
                <Truck size={18} className="text-emerald-600" />
                <h3 className="text-base font-bold m-0">
                  {dt('handoverModalTitle')} — <span className="font-mono" dir="ltr">#{handoverModalOrder.invoiceNumber}</span>
                </h3>
              </div>
              <button
                type="button"
                disabled={isSubmittingHandover}
                onClick={() => setHandoverModalOrder(null)}
                className="p-1 rounded-md text-muted-foreground hover:text-foreground"
              >
                <X size={16} />
              </button>
            </div>

            {drivers.length > 0 && (
              <div>
                <label className="block text-xs font-semibold mb-1.5">{dt('driverSelectLabel')}</label>
                <select
                  value={handoverDriverId}
                  onChange={(e) => handleDriverSelect(e.target.value)}
                  className="w-full h-9 rounded-lg border border-border bg-background px-3 text-xs font-medium"
                >
                  <option value="">{dt('driverManualPlaceholder')}</option>
                  {drivers.map(d => (
                    <option key={d.id} value={d.id}>
                      {d.fullName}{d.phone ? ` (${d.phone})` : ''}
                    </option>
                  ))}
                </select>
              </div>
            )}

            <div>
              <label className="block text-xs font-semibold mb-1.5">{dt('driverManualLabel')}</label>
              <input
                type="text"
                value={handoverDriverName}
                onChange={(e) => setHandoverDriverName(e.target.value)}
                placeholder={dt('driverManualPlaceholder')}
                className="w-full h-9 rounded-lg border border-border bg-background px-3 text-xs"
              />
            </div>

            <div>
              <label className="block text-xs font-semibold mb-1.5">{dt('handoverReferenceInputLabel')}</label>
              <input
                type="text"
                dir="ltr"
                value={handoverReference}
                onChange={(e) => setHandoverReference(e.target.value)}
                className="w-full h-9 rounded-lg border border-border bg-background px-3 text-xs font-mono"
              />
            </div>

            <div>
              <label className="block text-xs font-semibold mb-1.5">{dt('handoverNotesLabel')}</label>
              <input
                type="text"
                value={handoverNotes}
                onChange={(e) => setHandoverNotes(e.target.value)}
                className="w-full h-9 rounded-lg border border-border bg-background px-3 text-xs"
              />
            </div>

            <div className="flex items-center justify-end gap-2 pt-3 border-t border-border">
              <Button
                type="button"
                variant="outline"
                disabled={isSubmittingHandover}
                onClick={() => setHandoverModalOrder(null)}
              >
                {dt('cancel')}
              </Button>
              <Button
                type="submit"
                disabled={isSubmittingHandover}
                className="bg-emerald-600 hover:bg-emerald-700 text-white font-bold gap-1.5"
              >
                <Check size={15} />
                <span>{isSubmittingHandover ? dt('handoverSubmittingBtn') : dt('confirmHandoverBtn')}</span>
              </Button>
            </div>
          </form>
        </ModalBackdropPortal>
      )}

      {/* Return Inspection & Condition Grading Modal */}
      {receiveModalReturn && (
        <ModalBackdropPortal
          onClose={() => !isSubmittingReturn && setReceiveModalReturn(null)}
          dir={isAr ? 'rtl' : 'ltr'}
        >
          <form
            onSubmit={handleSubmitReceiveReturn}
            className="w-full max-w-lg bg-card border border-border rounded-2xl shadow-2xl p-5 space-y-4 text-foreground"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between pb-3 border-b border-border">
              <div className="flex items-center gap-2">
                <ShieldAlert size={18} className="text-indigo-600" />
                <div>
                  <h3 className="text-base font-bold m-0">{dt('receiveModalTitle')}</h3>
                  <p className="text-xs text-muted-foreground m-0 mt-0.5">
                    <span className="font-mono font-semibold" dir="ltr">{receiveModalReturn.rmaNumber}</span> — {receiveModalReturn.productName} ({formatLatinNumber(receiveModalReturn.returnQuantity)} {dt('pcsUnit')})
                  </p>
                </div>
              </div>
              <button
                type="button"
                disabled={isSubmittingReturn}
                onClick={() => setReceiveModalReturn(null)}
                className="p-1 rounded-md text-muted-foreground hover:text-foreground"
              >
                <X size={16} />
              </button>
            </div>

            <div className="space-y-2">
              <label className="block text-xs font-bold">{dt('conditionGradeLabel')}</label>
              <div className="grid grid-cols-1 gap-2">
                {(
                  [
                    { id: 'SELLABLE', title: dt('conditionSellable'), hint: dt('conditionSellableHint'), tone: 'emerald' },
                    { id: 'DAMAGED', title: dt('conditionDamaged'), hint: dt('conditionDamagedHint'), tone: 'rose' },
                    { id: 'PARTIAL', title: dt('conditionPartial'), hint: dt('conditionPartialHint'), tone: 'amber' }
                  ] as const
                ).map(opt => (
                  <button
                    key={opt.id}
                    type="button"
                    onClick={() => handleConditionChange(opt.id)}
                    className={`w-full text-start p-3 rounded-xl border transition-colors ${
                      conditionGrade === opt.id
                        ? 'border-primary bg-primary/10'
                        : 'border-border bg-background hover:bg-muted/60'
                    }`}
                  >
                    <div className="text-xs font-bold text-foreground">{opt.title}</div>
                    <div className="text-[11px] text-muted-foreground mt-0.5">{opt.hint}</div>
                  </button>
                ))}
              </div>
            </div>

            {conditionGrade === 'PARTIAL' && (
              <div className="grid grid-cols-2 gap-3 p-3 rounded-xl bg-muted/60 border border-border">
                <div>
                  <label className="block text-xs font-semibold mb-1">{dt('sellableQtyLabel')}</label>
                  <input
                    type="text"
                    inputMode="numeric"
                    dir="ltr"
                    value={sellableQtyInput}
                    onChange={(e) => {
                      const val = toLatinDigits(e.target.value).replace(/\D/g, '');
                      setSellableQtyInput(val);
                      const num = Math.min(receiveModalReturn.returnQuantity, Number(val) || 0);
                      setDamagedQtyInput(String(Math.max(0, receiveModalReturn.returnQuantity - num)));
                    }}
                    className="w-full h-9 rounded-lg border border-border bg-background px-3 text-xs font-mono tabular-nums"
                  />
                </div>
                <div>
                  <label className="block text-xs font-semibold mb-1">{dt('damagedQtyLabel')}</label>
                  <input
                    type="text"
                    inputMode="numeric"
                    dir="ltr"
                    value={damagedQtyInput}
                    onChange={(e) => {
                      const val = toLatinDigits(e.target.value).replace(/\D/g, '');
                      setDamagedQtyInput(val);
                      const num = Math.min(receiveModalReturn.returnQuantity, Number(val) || 0);
                      setSellableQtyInput(String(Math.max(0, receiveModalReturn.returnQuantity - num)));
                    }}
                    className="w-full h-9 rounded-lg border border-border bg-background px-3 text-xs font-mono tabular-nums"
                  />
                </div>
              </div>
            )}

            <div>
              <label className="block text-xs font-semibold mb-1.5">{dt('inspectionNotesLabel')}</label>
              <input
                type="text"
                value={inspectionNotes}
                onChange={(e) => setInspectionNotes(e.target.value)}
                className="w-full h-9 rounded-lg border border-border bg-background px-3 text-xs"
              />
            </div>

            <div className="flex items-center justify-end gap-2 pt-3 border-t border-border">
              <Button
                type="button"
                variant="outline"
                disabled={isSubmittingReturn}
                onClick={() => setReceiveModalReturn(null)}
              >
                {dt('cancel')}
              </Button>
              <Button
                type="submit"
                disabled={isSubmittingReturn}
                className="bg-indigo-600 hover:bg-indigo-700 text-white font-bold gap-1.5"
              >
                <Check size={15} />
                <span>{isSubmittingReturn ? dt('receivingBtn') : dt('confirmReceiveBtn')}</span>
              </Button>
            </div>
          </form>
        </ModalBackdropPortal>
      )}
    </div>
  );
}
