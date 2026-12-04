"use client";

import React, { useState, useEffect, useMemo, useCallback } from 'react';
import {
  getStoredRMA,
  saveStoredRMA,
  getStoredProducts,
  getStoredWarehouses,
  executeSalesReturnRestock,
  updateLocalSerialStatus
} from '../../services/storageService';
import NewReturnModal, { ReturnRequestData } from '../modals/NewReturnModal';
import AddDefectiveItemModal, { DefectiveItemRecord } from '../modals/AddDefectiveItemModal';
import { useSettings } from '../../context/settings-context';
import { useBranch } from '../../context/BranchContext';
import { BranchRequiredNotice } from '../layout/BranchRequiredNotice';
import { getStoredJwtToken, getTenantAuthHeaders } from '../../lib/api-client';
import { getTranslation } from '../../lib/i18n';
import { formatLatinDateTime, formatLatinNumber, toLatinDigits } from '../../lib/formatters';
import { Product, Warehouse, TransactionDetail } from '../../types/warehouse';
import { ModalBackdropPortal } from '../ui/dialog';
import { Button } from '../ui/button';
import {
  RotateCcw,
  Search,
  CheckCircle2,
  Clock,
  AlertTriangle,
  DollarSign,
  Plus,
  Check,
  X,
  Wrench,
  Ban,
  ShieldAlert,
  Warehouse as WarehouseIcon
} from '@/components/shared/icons';

interface ReturnRequest {
  id: string;
  backendRmaId?: string;
  rmaNumber: string;
  originalInvoiceNo: string;
  customerName: string;
  customerPhone: string;
  productId?: string;
  productName: string;
  sku: string;
  serialNumber: string;
  warehouseId?: string;
  warehouseName?: string;
  returnReason: string;
  warrantyStatus: 'VALID_UNDER_WARRANTY' | 'EXPIRED' | 'VOID_PHYSICAL_DAMAGE';
  decision: 'PENDING_INSPECTION' | 'APPROVED_RESTOCKED' | 'SENT_TO_MAINTENANCE' | 'REJECTED';
  isRestocked?: boolean;
  returnQuantity?: number;
  conditionGrade?: string;
  sellableQuantity?: number;
  damagedQuantity?: number;
  inspectionNotes?: string;
  refundAmount: number;
  currency?: string;
  date: string;
}

interface ReturnsWarrantyViewProps {
  lang: 'en' | 'ar';
  products?: Product[];
  warehouses?: Warehouse[];
  setProducts?: React.Dispatch<React.SetStateAction<Product[]>>;
  setTransactions?: React.Dispatch<React.SetStateAction<TransactionDetail[]>>;
  currentUser?: any;
}

export default function ReturnsWarrantyView({
  lang,
  products: propProducts,
  warehouses: propWarehouses,
  setProducts,
  setTransactions,
  currentUser
}: ReturnsWarrantyViewProps) {
  const tr = (key: string, fallback?: string) => getTranslation(lang, `ui.rma.${key}`, fallback);
  const dt = (key: string, fallback?: string) => getTranslation(lang, `dispatchQueue.${key}`, fallback);
  const { formatMoney, settings } = useSettings();
  const { activeBranchId, isAllBranchesMode } = useBranch();
  const [activeTab, setActiveTab] = useState<'returns' | 'defective'>('returns');
  const [returnsList, setReturnsList] = useState<ReturnRequest[]>(() => {
    return getStoredRMA();
  });
  const [defectiveItems, setDefectiveItems] = useState<DefectiveItemRecord[]>([]);
  const [defectiveLoading, setDefectiveLoading] = useState(false);
  const [defectiveSearch, setDefectiveSearch] = useState('');
  const [defectiveStatusFilter, setDefectiveStatusFilter] = useState<string>('ALL');
  const [isAddDefectiveOpen, setIsAddDefectiveOpen] = useState(false);
  const [updatingDefectiveId, setUpdatingDefectiveId] = useState<string | null>(null);

  const products = useMemo(() => (propProducts && propProducts.length > 0 ? propProducts : getStoredProducts()), [propProducts]);
  const warehouses = useMemo(() => (propWarehouses && propWarehouses.length > 0 ? propWarehouses : getStoredWarehouses()), [propWarehouses]);

  const [searchQuery, setSearchQuery] = useState('');
  const [filterDecision, setFilterDecision] = useState<string>('ALL');
  const [toastMsg, setToastMsg] = useState('');
  const [errorToastMsg, setErrorToastMsg] = useState('');
  const [isReturnModalOpen, setIsReturnModalOpen] = useState(false);
  const [processingRmaId, setProcessingRmaId] = useState<string | null>(null);
  const [gradingTarget, setGradingTarget] = useState<ReturnRequest | null>(null);
  const [conditionGrade, setConditionGrade] = useState<'SELLABLE' | 'DAMAGED' | 'PARTIAL'>('SELLABLE');
  const [sellableQtyInput, setSellableQtyInput] = useState('0');
  const [damagedQtyInput, setDamagedQtyInput] = useState('0');
  const [inspectionNotes, setInspectionNotes] = useState('');

  useEffect(() => {
    const onEscape = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && gradingTarget && !processingRmaId) {
        setGradingTarget(null);
      }
    };
    window.addEventListener('keydown', onEscape);
    return () => window.removeEventListener('keydown', onEscape);
  }, [gradingTarget, processingRmaId]);

  const actorName = currentUser?.fullName || currentUser?.username || currentUser?.name || 'System';

  const getAuthHeaders = useCallback(() => {
    const headers = getTenantAuthHeaders();
    if (settings.tenantCountryCode) headers['X-Tenant-Country'] = settings.tenantCountryCode;
    return headers;
  }, [settings.tenantCountryCode, activeBranchId]);

  // Sync persisted backend RMAs strictly scoped to active branch (clear on branch switch)
  useEffect(() => {
    setReturnsList([]);
    if (isAllBranchesMode || !getStoredJwtToken()) {
      return;
    }

    let cancelled = false;
    fetch('/api/invoices/returns', { headers: getAuthHeaders() })
      .then(res => (res.ok ? res.json() : null))
      .then((remoteItems: any[] | null) => {
        if (cancelled || !Array.isArray(remoteItems)) return;
        const mapped: ReturnRequest[] = remoteItems.map((r: any) => ({
          id: String(r.rmaId),
          backendRmaId: String(r.rmaId),
          rmaNumber: r.rmaNumber,
          originalInvoiceNo: r.invoiceNumber,
          customerName: r.customerName || tr('cashCustomerFallback'),
          customerPhone: r.customerPhone || '—',
          productId: r.productId,
          productName: r.productName,
          sku: r.sku,
          serialNumber: r.serialNumber || '',
          warehouseId: r.warehouseId,
          warehouseName: r.warehouseName,
          returnReason: r.returnReason || '',
          warrantyStatus: (r.warrantyStatus as any) || 'VALID_UNDER_WARRANTY',
          decision: (r.decision as any) || 'PENDING_INSPECTION',
          isRestocked: Boolean(r.isRestocked || r.decision === 'APPROVED_RESTOCKED'),
          returnQuantity: Number(r.returnQuantity) || 1,
          conditionGrade: r.conditionGrade ? String(r.conditionGrade) : undefined,
          sellableQuantity: r.sellableQuantity !== undefined && r.sellableQuantity !== null ? Number(r.sellableQuantity) : undefined,
          damagedQuantity: r.damagedQuantity !== undefined && r.damagedQuantity !== null ? Number(r.damagedQuantity) : undefined,
          inspectionNotes: r.inspectionNotes ? String(r.inspectionNotes) : undefined,
          refundAmount: Number(r.refundAmount) || 0,
          currency: r.currency || 'IQD',
          date: r.createdAt ? String(r.createdAt).split('T')[0] : ''
        }));
        saveStoredRMA(mapped);
        setReturnsList(mapped);
      })
      .catch(() => {
        if (!cancelled) setReturnsList([]);
      });

    return () => {
      cancelled = true;
    };
  }, [activeBranchId, isAllBranchesMode, getAuthHeaders]);

  const fetchDefectiveItems = useCallback(async () => {
    setDefectiveItems([]);
    if (isAllBranchesMode || !getStoredJwtToken()) return;
    setDefectiveLoading(true);
    try {
      const res = await fetch('/api/defective-items', {
        headers: getAuthHeaders()
      });
      const body = await res.json().catch(() => null);
      if (!res.ok) {
        const code = body?.errorCode || 'ERR_UNKNOWN';
        const domain = body?.domain || 'INVENTORY';
        showErrorToast(getTranslation(lang, `errors.ERR.${domain}.${code}`, getTranslation(lang, `errors.${code}`, code)));
        return;
      }
      if (Array.isArray(body?.data)) {
        setDefectiveItems(body.data);
      }
    } catch {
      showErrorToast(getTranslation(lang, 'errors.ERR_NETWORK_ERROR'));
    } finally {
      setDefectiveLoading(false);
    }
  }, [lang, activeBranchId, isAllBranchesMode, getAuthHeaders]);

  useEffect(() => {
    void fetchDefectiveItems();
  }, [fetchDefectiveItems]);

  const handleUpdateDefectiveStatus = async (
    item: DefectiveItemRecord,
    nextStatus: 'IN_MAINTENANCE' | 'SCRAPPED' | 'REPAIRED_RESTOCKED'
  ) => {
    if (updatingDefectiveId === item.id) return;
    if (!getStoredJwtToken()) return;

    const fallbackWhId = warehouses.find((w) => (w as any).isActive !== false && w.status !== 'maintenance')?.id || null;
    setUpdatingDefectiveId(item.id);
    try {
      const res = await fetch(`/api/defective-items/${encodeURIComponent(item.id)}/status`, {
        method: 'PUT',
        headers: getAuthHeaders(),
        body: JSON.stringify({
          status: nextStatus,
          warehouseId: item.warehouseId || fallbackWhId
        })
      });
      const body = await res.json().catch(() => null);
      if (!res.ok || !body?.success || !body?.data) {
        const code = body?.errorCode || 'ERR_DEFECTIVE_UPDATE_FAILED';
        const domain = body?.domain || 'INVENTORY';
        showErrorToast(getTranslation(lang, `errors.ERR.${domain}.${code}`, getTranslation(lang, `errors.${code}`, code)));
        return;
      }
      const updated = body.data as DefectiveItemRecord;
      setDefectiveItems((prev) => prev.map((d) => (d.id === updated.id ? updated : d)));

      if (nextStatus === 'REPAIRED_RESTOCKED' && setProducts) {
        setProducts((prev) =>
          prev.map((p) =>
            p.id === updated.productId
              ? { ...p, currentStock: (Number(p.currentStock) || 0) + updated.quantity }
              : p
          )
        );
      }
      showToast(tr('defectiveUpdatedToast'));
    } catch {
      showErrorToast(getTranslation(lang, 'errors.ERR_NETWORK_ERROR'));
    } finally {
      setUpdatingDefectiveId(null);
    }
  };

  const showToast = (msg: string) => {
    setErrorToastMsg('');
    setToastMsg(msg);
    setTimeout(() => setToastMsg(''), 3500);
  };

  const showErrorToast = (msg: string) => {
    setToastMsg('');
    setErrorToastMsg(msg);
    setTimeout(() => setErrorToastMsg(''), 4500);
  };

  const applyLocalRestock = (rma: ReturnRequestData | ReturnRequest) => {
    const restockResult = executeSalesReturnRestock({
      rmaId: rma.id,
      rmaNumber: rma.rmaNumber,
      invoiceNo: rma.originalInvoiceNo,
      productId: rma.productId,
      sku: rma.sku,
      productName: rma.productName,
      returnQuantity: Number(rma.returnQuantity) || 1,
      warehouseId: rma.warehouseId,
      warehouseName: rma.warehouseName,
      customerName: rma.customerName,
      serialNumber: rma.serialNumber,
      operator: actorName
    });

    if (setProducts) {
      setProducts(restockResult.updatedProducts);
    }
    if (setTransactions && restockResult.createdTransactions.length > 0) {
      setTransactions(prev => [...restockResult.createdTransactions, ...prev]);
    }
    return {
      restockedWarehouseName: restockResult.restockedWarehouseName,
      reversedLoyaltyPoints: restockResult.reversedLoyaltyPoints
    };
  };

  const openGradingModal = (target: ReturnRequest) => {
    const qty = Number(target.returnQuantity) || 1;
    setGradingTarget(target);
    setConditionGrade('SELLABLE');
    setSellableQtyInput(String(qty));
    setDamagedQtyInput('0');
    setInspectionNotes('');
  };

  const handleGradingConditionChange = (next: 'SELLABLE' | 'DAMAGED' | 'PARTIAL') => {
    setConditionGrade(next);
    const total = Number(gradingTarget?.returnQuantity) || 1;
    if (next === 'SELLABLE') {
      setSellableQtyInput(String(total));
      setDamagedQtyInput('0');
    } else if (next === 'DAMAGED') {
      setSellableQtyInput('0');
      setDamagedQtyInput(String(total));
    } else {
      const half = Math.floor(total / 2);
      setSellableQtyInput(String(half));
      setDamagedQtyInput(String(total - half));
    }
  };

  const handleSubmitGrading = async (e: React.FormEvent) => {
    e.preventDefault();
    const target = gradingTarget;
    if (!target || processingRmaId === target.id) return;

    const totalQty = Number(target.returnQuantity) || 1;
    const sellableQty = conditionGrade === 'SELLABLE'
      ? totalQty
      : conditionGrade === 'DAMAGED'
      ? 0
      : Math.max(0, Number(toLatinDigits(sellableQtyInput)) || 0);
    const damagedQty = conditionGrade === 'DAMAGED'
      ? totalQty
      : conditionGrade === 'SELLABLE'
      ? 0
      : Math.max(0, Number(toLatinDigits(damagedQtyInput)) || 0);

    if (conditionGrade === 'PARTIAL' && sellableQty + damagedQty !== totalQty) {
      showErrorToast(getTranslation(lang, 'errors.ERR.INVENTORY.ERR_INVALID_RETURN_CONDITION'));
      return;
    }

    setProcessingRmaId(target.id);
    try {
      const uuidRegex = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
      const remoteId = target.backendRmaId || (uuidRegex.test(target.id) ? target.id : null);
      const token = getStoredJwtToken();

      if (token && remoteId) {
        const res = await fetch(`/api/invoices/returns/${encodeURIComponent(remoteId)}/approve`, {
          method: 'POST',
          headers: getAuthHeaders(),
          body: JSON.stringify({
            warehouseId: uuidRegex.test(target.warehouseId || '') ? target.warehouseId : null,
            conditionGrade,
            sellableQuantity: sellableQty,
            damagedQuantity: damagedQty,
            inspectionNotes: inspectionNotes.trim() || undefined
          })
        });
        const errBody = await res.json().catch(() => null);
        if (!res.ok) {
          const code = errBody?.errorCode;
          const localized = code
            ? (getTranslation(lang, `errors.ERR.INVENTORY.${code}`, '') ||
               getTranslation(lang, `errors.ERR.SALES.${code}`, '') ||
               getTranslation(lang, `errors.${code}`, ''))
            : '';
          showErrorToast(localized || errBody?.message || getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN'));
          return;
        }
        const nextDecision = String(errBody?.decision || (conditionGrade === 'DAMAGED' ? 'SENT_TO_MAINTENANCE' : 'APPROVED_RESTOCKED'));
        const updated = returnsList.map(r =>
          r.id === target.id
            ? {
                ...r,
                decision: nextDecision as ReturnRequest['decision'],
                isRestocked: sellableQty > 0,
                conditionGrade,
                sellableQuantity: sellableQty,
                damagedQuantity: damagedQty,
                inspectionNotes: inspectionNotes.trim() || undefined,
                warehouseName: errBody?.warehouseName || r.warehouseName
              }
            : r
        );
        setReturnsList(updated);
        saveStoredRMA(updated);
        setGradingTarget(null);
        void fetchDefectiveItems();
        window.dispatchEvent(new CustomEvent('zilox_realtime_inventory'));
        showToast(dt('receiveSuccessToast').replace('{rma}', target.rmaNumber));
        return;
      }

      const { restockedWarehouseName: resolvedWhName, reversedLoyaltyPoints } =
        sellableQty > 0
          ? applyLocalRestock({ ...target, returnQuantity: sellableQty })
          : { restockedWarehouseName: target.warehouseName, reversedLoyaltyPoints: 0 };
      const updated = returnsList.map(r =>
        r.id === target.id
          ? {
              ...r,
              decision: (conditionGrade === 'DAMAGED' ? 'SENT_TO_MAINTENANCE' : 'APPROVED_RESTOCKED') as ReturnRequest['decision'],
              isRestocked: sellableQty > 0,
              conditionGrade,
              sellableQuantity: sellableQty,
              damagedQuantity: damagedQty,
              inspectionNotes: inspectionNotes.trim() || undefined,
              warehouseName: r.warehouseName || resolvedWhName
            }
          : r
      );
      setReturnsList(updated);
      saveStoredRMA(updated);
      setGradingTarget(null);
      showToast(
        reversedLoyaltyPoints > 0
          ? `${tr('restockApprovedToast')} — ${getTranslation(lang, 'ui.loyalty.reversedOnReturnToast').replace('{points}', reversedLoyaltyPoints.toLocaleString('en-US'))}`
          : dt('receiveSuccessToast').replace('{rma}', target.rmaNumber)
      );
    } catch {
      showErrorToast(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
    } finally {
      setProcessingRmaId(null);
    }
  };

  const handleCreateReturn = async (newReturn: ReturnRequestData) => {
    const uuidRegex = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
    let backendRmaId: string | undefined;

    try {
      const res = await fetch(`/api/invoices/${encodeURIComponent(newReturn.originalInvoiceNo)}/returns`, {
        method: 'POST',
        headers: getAuthHeaders(),
        body: JSON.stringify({
          rmaNumber: newReturn.rmaNumber,
          productId: uuidRegex.test(newReturn.productId || '') ? newReturn.productId : '00000000-0000-0000-0000-000000000000',
          sku: newReturn.sku,
          serialNumber: newReturn.serialNumber,
          customerName: newReturn.customerName,
          customerPhone: newReturn.customerPhone,
          returnQuantity: newReturn.returnQuantity,
          warehouseId: uuidRegex.test(newReturn.warehouseId || '') ? newReturn.warehouseId : null,
          returnReason: newReturn.returnReason,
          warrantyStatus: newReturn.warrantyStatus,
          decision: newReturn.decision,
          currency: newReturn.currency
        })
      });

      if (res.ok) {
        const created = await res.json().catch(() => null);
        if (created?.rmaId) {
          backendRmaId = String(created.rmaId);
        }
      } else if (res.status === 400 || res.status === 409) {
        const errBody = await res.json().catch(() => null);
        if (errBody?.errorCode === 'ERR_SERIAL_NOT_FOUND_FOR_RETURN') {
          showErrorToast(getTranslation(lang, 'errors.ERR_SERIAL_NOT_FOUND_FOR_RETURN'));
          return;
        }
        if (errBody?.errorCode === 'ERR_RETURN_QTY_EXCEEDS_SOLD') {
          showErrorToast(errBody.message);
          return;
        }
      }
    } catch {
      // Offline / local fallback mode remains atomic via executeSalesReturnRestock
    }

    const shouldRestockNow = newReturn.decision === 'APPROVED_RESTOCKED';
    let resolvedWhName = newReturn.warehouseName;
    let reversedLoyaltyPoints = 0;
    if (shouldRestockNow) {
      const resInfo = applyLocalRestock(newReturn);
      resolvedWhName = resInfo.restockedWarehouseName;
      reversedLoyaltyPoints = resInfo.reversedLoyaltyPoints;
    } else if (newReturn.serialNumber && newReturn.serialNumber !== 'N/A') {
      updateLocalSerialStatus(
        newReturn.serialNumber,
        newReturn.decision === 'SENT_TO_MAINTENANCE' ? 'Defective' : 'Returned'
      );
    }

    const savedRecord: ReturnRequest = {
      ...newReturn,
      backendRmaId,
      warehouseName: resolvedWhName,
      isRestocked: shouldRestockNow
    };

    const next = [savedRecord, ...returnsList];
    setReturnsList(next);
    saveStoredRMA(next);
    setIsReturnModalOpen(false);
    if (newReturn.decision === 'SENT_TO_MAINTENANCE') {
      void fetchDefectiveItems();
    }

    const baseToast = (shouldRestockNow ? tr('createdAndRestockedToast') : tr('createdPendingToast')).replace('{rma}', newReturn.rmaNumber);
    showToast(
      reversedLoyaltyPoints > 0
        ? `${baseToast} — ${getTranslation(lang, 'ui.loyalty.reversedOnReturnToast').replace('{points}', reversedLoyaltyPoints.toLocaleString('en-US'))}`
        : baseToast
    );
  };

  const filtered = returnsList.filter(r => {
    const matchesDecision = filterDecision === 'ALL' || r.decision === filterDecision;
    const q = searchQuery.toLowerCase();
    const matchesSearch =
      r.rmaNumber.toLowerCase().includes(q) ||
      r.originalInvoiceNo.toLowerCase().includes(q) ||
      r.serialNumber.toLowerCase().includes(q) ||
      r.customerName.toLowerCase().includes(q) ||
      (r.warehouseName || '').toLowerCase().includes(q);
    return matchesDecision && matchesSearch;
  });

  const pendingCount = returnsList.filter(r => r.decision === 'PENDING_INSPECTION').length;
  const approvedCount = returnsList.filter(r => r.decision === 'APPROVED_RESTOCKED').length;
  const rejectedCount = returnsList.filter(r => r.decision === 'REJECTED').length;
  const totalRefunded = returnsList
    .filter(r => r.decision === 'APPROVED_RESTOCKED')
    .reduce((sum, r) => sum + (Number(r.refundAmount) || 0), 0);

  if (isAllBranchesMode) {
    return (
      <div className="view-content-wrapper fade-in">
        <BranchRequiredNotice lang={lang} />
      </div>
    );
  }

  return (
    <div className="view-content-wrapper fade-in">
      {toastMsg && (
        <div className="toast-banner glass-panel" style={{ position: 'fixed', bottom: '24px', left: '24px', zIndex: 9999 }}>
          <CheckCircle2 size={16} className="green-text" />
          <span>{toastMsg}</span>
        </div>
      )}

      {errorToastMsg && (
        <div
          className="toast-banner glass-panel"
          style={{ position: 'fixed', bottom: '24px', left: '24px', zIndex: 9999, borderColor: '#ef4444', color: '#dc2626' }}
        >
          <AlertTriangle size={16} />
          <span>{errorToastMsg}</span>
        </div>
      )}

      {/* Module Context Header */}
      <div className="module-header-clean">
        <div className="module-context-box">
          <p className="module-context-subtitle">
            <RotateCcw size={15} style={{ color: 'var(--primary)' }} />
            <span>{tr('breadcrumb')}</span>
          </p>
        </div>

        <div className="module-actions-wrap" style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
          <button
            type="button"
            className="btn-clean-secondary"
            onClick={() => setIsAddDefectiveOpen(true)}
          >
            <Wrench size={15} />
            <span>{tr('addDefectiveBtn')}</span>
          </button>
          <button
            type="button"
            className="btn-clean-primary"
            onClick={() => setIsReturnModalOpen(true)}
          >
            <Plus size={15} />
            <span>{tr('newReturnBtn')}</span>
          </button>
        </div>
      </div>

      {/* Sub-tabs: Returns & Warranty vs Defective & Damaged Quarantine */}
      <div className="flex gap-1 border-b border-border mb-4">
        <button
          type="button"
          onClick={() => setActiveTab('returns')}
          className={`inline-flex items-center gap-2 px-4 py-2.5 text-sm font-semibold border-b-2 -mb-px transition-colors cursor-pointer ${
            activeTab === 'returns' ? 'border-primary text-primary' : 'border-transparent text-muted-foreground hover:text-foreground'
          }`}
        >
          <RotateCcw size={15} />
          <span>{tr('tabReturns')}</span>
        </button>
        <button
          type="button"
          onClick={() => setActiveTab('defective')}
          className={`inline-flex items-center gap-2 px-4 py-2.5 text-sm font-semibold border-b-2 -mb-px transition-colors cursor-pointer ${
            activeTab === 'defective' ? 'border-amber-500 text-amber-600 dark:text-amber-400' : 'border-transparent text-muted-foreground hover:text-foreground'
          }`}
        >
          <ShieldAlert size={15} />
          <span>{tr('tabDefective')}</span>
          {defectiveItems.filter((d) => d.status === 'DEFECTIVE' || d.status === 'IN_MAINTENANCE').length > 0 && (
            <span className="px-1.5 py-0.5 rounded-full text-[10px] font-mono tabular-nums bg-amber-500/15 text-amber-700 dark:text-amber-300">
              {formatLatinNumber(defectiveItems.filter((d) => d.status === 'DEFECTIVE' || d.status === 'IN_MAINTENANCE').length)}
            </span>
          )}
        </button>
      </div>

      {activeTab === 'returns' ? (
      <>
      {/* 4 KPI Cards */}
      <div className="module-kpi-grid">
        <div className="module-kpi-card">
          <div className="module-kpi-info">
            <span className="module-kpi-label">{tr('kpiPendingLabel')}</span>
            <div className="module-kpi-value">
              {pendingCount} <span className="kpi-sub-unit">{tr('kpiPendingUnit')}</span>
            </div>
          </div>
          <div className="module-kpi-icon amber">
            <Clock size={20} />
          </div>
        </div>

        <div className="module-kpi-card">
          <div className="module-kpi-info">
            <span className="module-kpi-label">{tr('kpiApprovedLabel')}</span>
            <div className="module-kpi-value">
              {approvedCount} <span className="kpi-sub-unit">{tr('kpiApprovedUnit')}</span>
            </div>
          </div>
          <div className="module-kpi-icon emerald">
            <CheckCircle2 size={20} />
          </div>
        </div>

        <div className="module-kpi-card">
          <div className="module-kpi-info">
            <span className="module-kpi-label">{tr('kpiRejectedLabel')}</span>
            <div className="module-kpi-value">
              {rejectedCount} <span className="kpi-sub-unit">{tr('kpiRejectedUnit')}</span>
            </div>
          </div>
          <div className="module-kpi-icon rose">
            <AlertTriangle size={20} />
          </div>
        </div>

        <div className="module-kpi-card">
          <div className="module-kpi-info">
            <span className="module-kpi-label">{tr('kpiRefundedLabel')}</span>
            <div className="module-kpi-value font-mono">
              {formatMoney(totalRefunded)}
            </div>
          </div>
          <div className="module-kpi-icon indigo">
            <DollarSign size={20} />
          </div>
        </div>
      </div>

      {/* Toolbar */}
      <div className="module-toolbar">
        <div className="module-search-box">
          <Search size={16} />
          <input
            type="text"
            placeholder={tr('searchPlaceholder')}
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
          />
        </div>

        <div className="module-filter-pills">
          {[
            { id: 'ALL', label: tr('filterAll') },
            { id: 'PENDING_INSPECTION', label: tr('filterPending') },
            { id: 'APPROVED_RESTOCKED', label: tr('filterApproved') },
            { id: 'SENT_TO_MAINTENANCE', label: tr('filterMaintenance') },
            { id: 'REJECTED', label: tr('filterRejected') }
          ].map(f => (
            <button
              key={f.id}
              className={`filter-pill ${filterDecision === f.id ? 'active' : ''}`}
              onClick={() => setFilterDecision(f.id)}
            >
              {f.label}
            </button>
          ))}
        </div>
      </div>

      {/* RMA Table */}
      <div className="transactions-table-card">
        <div className="table-responsive">
          <table className="custom-data-table">
            <thead>
              <tr>
                <th>{tr('colRmaNo')}</th>
                <th>{tr('colInvoice')}</th>
                <th>{tr('colCustomer')}</th>
                <th>{tr('colItemSerial')}</th>
                <th>{tr('colWarehouse')}</th>
                <th>{tr('colWarranty')}</th>
                <th>{tr('colReason')}</th>
                <th>{tr('colStatusAction')}</th>
              </tr>
            </thead>
            <tbody>
              {filtered.length === 0 ? (
                <tr>
                  <td colSpan={8} style={{ textAlign: 'center', padding: '40px 20px', color: '#64748b' }}>
                    {tr('emptyRegistry')}
                  </td>
                </tr>
              ) : (
                filtered.map(r => (
                  <tr key={r.id}>
                    <td style={{ fontFamily: 'monospace', fontWeight: 700, color: 'var(--primary)' }}>{r.rmaNumber}</td>
                    <td>
                      <span style={{ fontFamily: 'monospace', fontSize: '12px', color: 'var(--foreground)', fontWeight: 600 }}>
                        {r.originalInvoiceNo}
                      </span>
                    </td>
                    <td>
                      <strong style={{ display: 'block', fontSize: '13px', color: 'var(--foreground)', fontWeight: 700 }}>
                        {r.customerName}
                      </strong>
                      <small style={{ color: '#64748b' }}>{r.customerPhone}</small>
                    </td>
                    <td>
                      <div style={{ display: 'flex', alignItems: 'center', gap: '6px' }}>
                        <span style={{ fontWeight: 700, color: 'var(--foreground)', fontSize: '13px' }}>{r.productName}</span>
                        {r.returnQuantity && r.returnQuantity > 0 && (
                          <span style={{ fontSize: '11px', background: 'var(--primary-light)', color: 'var(--primary)', padding: '1px 6px', borderRadius: '4px', fontWeight: 700 }}>
                            ×{r.returnQuantity}
                          </span>
                        )}
                      </div>
                      <div style={{ display: 'flex', alignItems: 'center', gap: '8px', marginTop: '2px' }}>
                        <span style={{ fontSize: '11px', fontFamily: 'monospace', color: 'var(--primary)', fontWeight: 600 }} dir="ltr">
                          {r.serialNumber}
                        </span>
                        {r.refundAmount > 0 && (
                          <span style={{ fontSize: '11px', color: '#16a34a', fontWeight: 700 }}>
                            ({formatMoney(r.refundAmount)})
                          </span>
                        )}
                      </div>
                    </td>
                    <td>
                      <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded-md bg-muted border border-border text-[11px] font-semibold text-foreground">
                        <WarehouseIcon size={12} className="text-primary" />
                        <span>{r.warehouseName || tr('unassignedWarehouse')}</span>
                      </span>
                    </td>
                    <td>
                      <span style={{
                        padding: '3px 8px',
                        borderRadius: '12px',
                        fontSize: '11px',
                        fontWeight: 700,
                        background: r.warrantyStatus === 'VALID_UNDER_WARRANTY' ? '#ecfdf5' : '#fef2f2',
                        color: r.warrantyStatus === 'VALID_UNDER_WARRANTY' ? '#047857' : '#dc2626',
                        border: `1px solid ${r.warrantyStatus === 'VALID_UNDER_WARRANTY' ? '#a7f3d0' : '#fecaca'}`
                      }}>
                        {r.warrantyStatus === 'VALID_UNDER_WARRANTY' ? tr('warrantyValid') : tr('warrantyVoid')}
                      </span>
                    </td>
                    <td style={{ fontSize: '13px', color: '#64748b', fontWeight: 500, maxWidth: '200px' }}>
                      {r.returnReason}
                    </td>
                    <td>
                      {r.decision === 'PENDING_INSPECTION' ? (
                        <div className="flex flex-col items-start gap-1.5">
                          <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-semibold bg-amber-500/10 text-amber-600 dark:text-amber-400 border border-amber-500/20">
                            <Clock size={12} />
                            <span>{tr('statusPendingBadge')}</span>
                          </span>
                          <button
                            type="button"
                            className="btn-clean-success"
                            disabled={processingRmaId === r.id}
                            onClick={() => openGradingModal(r)}
                          >
                            <Check size={14} />
                            <span>{processingRmaId === r.id ? tr('processingBtn') : dt('receiveReturnBtn')}</span>
                          </button>
                        </div>
                      ) : r.decision === 'APPROVED_RESTOCKED' ? (
                        <div className="flex flex-col items-start gap-1">
                          <span className={`inline-flex items-center gap-1 px-2.5 py-1 rounded-full text-xs font-bold border ${
                            r.conditionGrade === 'PARTIAL'
                              ? 'bg-amber-500/10 text-amber-700 dark:text-amber-300 border-amber-500/25'
                              : 'bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border-emerald-500/20'
                          }`}>
                            <CheckCircle2 size={14} />
                            <span>{r.conditionGrade === 'PARTIAL' ? dt('returnPartialBadge') : tr('statusRestockedBadge')}</span>
                          </span>
                          {r.conditionGrade === 'PARTIAL' && (
                            <span className="text-[11px] text-muted-foreground tabular-nums">
                              {dt('sellableQtyLabel')}: {formatLatinNumber(r.sellableQuantity ?? 0)} | {dt('damagedQtyLabel')}: {formatLatinNumber(r.damagedQuantity ?? 0)}
                            </span>
                          )}
                        </div>
                      ) : r.decision === 'SENT_TO_MAINTENANCE' ? (
                        <span className="inline-flex items-center gap-1 px-2.5 py-1 rounded-full text-xs font-bold bg-amber-500/10 text-amber-700 dark:text-amber-300 border border-amber-500/25">
                          <Wrench size={14} />
                          <span>{r.conditionGrade === 'DAMAGED' ? dt('returnDamagedBadge') : tr('statusMaintenanceBadge')}</span>
                        </span>
                      ) : (
                        <span className="inline-flex items-center gap-1 px-2.5 py-1 rounded-full text-xs font-bold bg-red-500/10 text-red-600 dark:text-red-400 border border-red-500/20">
                          <X size={14} />
                          <span>{tr('statusRejectedBadge')}</span>
                        </span>
                      )}
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </div>
      </>
      ) : (
        <div className="space-y-4">
          {/* Quarantine Notice Banner */}
          <div className="rounded-xl border border-amber-500/30 bg-amber-500/10 px-4 py-3 text-xs font-semibold text-amber-800 dark:text-amber-200 flex items-center justify-between gap-3 flex-wrap">
            <div className="flex items-center gap-2">
              <ShieldAlert size={16} className="shrink-0" />
              <span>{tr('defectiveBanner')}</span>
            </div>
            <button
              type="button"
              className="btn-clean-primary"
              onClick={() => setIsAddDefectiveOpen(true)}
            >
              <Plus size={14} />
              <span>{tr('addDefectiveBtn')}</span>
            </button>
          </div>

          {/* Defective Toolbar */}
          <div className="module-toolbar">
            <div className="module-search-box">
              <Search size={16} />
              <input
                type="text"
                placeholder={tr('searchPlaceholder')}
                value={defectiveSearch}
                onChange={(e) => setDefectiveSearch(e.target.value)}
              />
            </div>

            <div className="module-filter-pills">
              {[
                { id: 'ALL', label: tr('defectiveFilterAll') },
                { id: 'DEFECTIVE', label: tr('defectiveStatusDefective') },
                { id: 'IN_MAINTENANCE', label: tr('defectiveStatusMaintenance') },
                { id: 'SCRAPPED', label: tr('defectiveStatusScrapped') },
                { id: 'REPAIRED_RESTOCKED', label: tr('defectiveStatusRepaired') }
              ].map((f) => (
                <button
                  key={f.id}
                  type="button"
                  className={`filter-pill ${defectiveStatusFilter === f.id ? 'active' : ''}`}
                  onClick={() => setDefectiveStatusFilter(f.id)}
                >
                  {f.label}
                </button>
              ))}
            </div>
          </div>

          {/* Defective Quarantine Table */}
          <div className="transactions-table-card">
            <div className="table-responsive">
              <table className="custom-data-table">
                <thead>
                  <tr>
                    <th>{tr('colItemSerial')}</th>
                    <th>{tr('defectiveColSource')}</th>
                    <th>{tr('defectiveColQty')}</th>
                    <th>{tr('colReason')}</th>
                    <th>{tr('defectiveColStatus')}</th>
                  </tr>
                </thead>
                <tbody>
                  {defectiveLoading && defectiveItems.length === 0 ? (
                    <tr>
                      <td colSpan={5} style={{ textAlign: 'center', padding: '40px 20px', color: '#64748b' }}>
                        ...
                      </td>
                    </tr>
                  ) : (() => {
                    const q = defectiveSearch.trim().toLowerCase();
                    const filteredDefective = defectiveItems.filter((d) => {
                      if (defectiveStatusFilter !== 'ALL' && d.status !== defectiveStatusFilter) return false;
                      if (!q) return true;
                      return (
                        d.productName.toLowerCase().includes(q) ||
                        d.sku.toLowerCase().includes(q) ||
                        (d.serialNumber || '').toLowerCase().includes(q) ||
                        d.reason.toLowerCase().includes(q) ||
                        (d.rmaNumber || '').toLowerCase().includes(q)
                      );
                    });

                    if (filteredDefective.length === 0) {
                      return (
                        <tr>
                          <td colSpan={5} style={{ textAlign: 'center', padding: '40px 20px', color: '#64748b' }}>
                            {tr('defectiveEmpty')}
                          </td>
                        </tr>
                      );
                    }

                    return filteredDefective.map((d) => {
                      const sourceLabel =
                        d.sourceType === 'RETURN_WARRANTY'
                          ? tr('defectiveSourceReturn')
                          : d.sourceType === 'WAREHOUSE_DAMAGE'
                            ? tr('defectiveSourceWarehouse')
                            : tr('defectiveSourceDirect');
                      const isOpen = d.status === 'DEFECTIVE' || d.status === 'IN_MAINTENANCE';
                      const busy = updatingDefectiveId === d.id;

                      return (
                        <tr key={d.id}>
                          <td>
                            <div className="font-bold text-sm text-foreground" dir="auto">{d.productName}</div>
                            <div className="flex items-center gap-2 mt-0.5 text-[11px] font-mono text-muted-foreground" dir="ltr">
                              <span>{d.sku}</span>
                              {d.serialNumber && <span className="text-primary font-semibold">• {d.serialNumber}</span>}
                              {d.rmaNumber && <span>• {d.rmaNumber}</span>}
                            </div>
                          </td>
                          <td>
                            <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded-md bg-muted border border-border text-[11px] font-semibold text-foreground">
                              {sourceLabel}
                            </span>
                            {d.warehouseName && (
                              <div className="text-[11px] text-muted-foreground mt-1 flex items-center gap-1">
                                <WarehouseIcon size={11} />
                                <span>{d.warehouseName}</span>
                              </div>
                            )}
                          </td>
                          <td>
                            <span className="font-mono font-bold text-sm tabular-nums">
                              {formatLatinNumber(d.quantity)}
                            </span>
                          </td>
                          <td className="text-xs text-muted-foreground max-w-[220px]">
                            <div dir="auto">{d.reason}</div>
                            {d.notes && <div className="text-[11px] opacity-80 mt-0.5" dir="auto">{d.notes}</div>}
                            <div className="text-[10px] opacity-70 mt-1" dir="ltr">{formatLatinDateTime(d.createdAt)}</div>
                          </td>
                          <td>
                            <div className="flex flex-col items-start gap-1.5">
                              {d.status === 'DEFECTIVE' && (
                                <span className="inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full text-xs font-bold bg-rose-500/10 text-rose-700 dark:text-rose-300 border border-rose-500/25">
                                  <ShieldAlert size={13} />
                                  <span>{tr('defectiveStatusDefective')}</span>
                                </span>
                              )}
                              {d.status === 'IN_MAINTENANCE' && (
                                <span className="inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full text-xs font-bold bg-amber-500/10 text-amber-700 dark:text-amber-300 border border-amber-500/25">
                                  <Wrench size={13} />
                                  <span>{tr('defectiveStatusMaintenance')}</span>
                                </span>
                              )}
                              {d.status === 'SCRAPPED' && (
                                <span className="inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full text-xs font-bold bg-muted text-muted-foreground border border-border">
                                  <Ban size={13} />
                                  <span>{tr('defectiveStatusScrapped')}</span>
                                </span>
                              )}
                              {d.status === 'REPAIRED_RESTOCKED' && (
                                <span className="inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full text-xs font-bold bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 border border-emerald-500/25">
                                  <CheckCircle2 size={13} />
                                  <span>{tr('defectiveStatusRepaired')}</span>
                                </span>
                              )}

                              {isOpen && (
                                <div className="flex flex-wrap gap-1.5 pt-0.5">
                                  {d.status === 'DEFECTIVE' && (
                                    <button
                                      type="button"
                                      disabled={busy}
                                      onClick={() => void handleUpdateDefectiveStatus(d, 'IN_MAINTENANCE')}
                                      className="px-2 py-1 rounded-lg border border-amber-500/30 bg-amber-500/10 text-amber-700 dark:text-amber-300 text-[11px] font-semibold hover:bg-amber-500/20 disabled:opacity-50 cursor-pointer"
                                    >
                                      {tr('defectiveActionMaintenance')}
                                    </button>
                                  )}
                                  <button
                                    type="button"
                                    disabled={busy}
                                    onClick={() => void handleUpdateDefectiveStatus(d, 'REPAIRED_RESTOCKED')}
                                    className="px-2 py-1 rounded-lg border border-emerald-500/30 bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 text-[11px] font-semibold hover:bg-emerald-500/20 disabled:opacity-50 cursor-pointer"
                                  >
                                    {tr('defectiveActionRestock')}
                                  </button>
                                  <button
                                    type="button"
                                    disabled={busy}
                                    onClick={() => void handleUpdateDefectiveStatus(d, 'SCRAPPED')}
                                    className="px-2 py-1 rounded-lg border border-border bg-muted text-muted-foreground text-[11px] font-semibold hover:bg-muted/80 disabled:opacity-50 cursor-pointer"
                                  >
                                    {tr('defectiveActionScrap')}
                                  </button>
                                </div>
                              )}
                            </div>
                          </td>
                        </tr>
                      );
                    });
                  })()}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}

      {/* New Return Request Modal */}
      <NewReturnModal
        isOpen={isReturnModalOpen}
        onClose={() => setIsReturnModalOpen(false)}
        lang={lang}
        warehouses={warehouses}
        onSubmit={handleCreateReturn}
      />

      {/* Add Defective / Damaged Item Modal */}
      <AddDefectiveItemModal
        isOpen={isAddDefectiveOpen}
        onClose={() => setIsAddDefectiveOpen(false)}
        lang={lang}
        products={products}
        warehouses={warehouses}
        onCreated={(createdItem, sourceType) => {
          setDefectiveItems((prev) => [createdItem, ...prev]);
          if (sourceType === 'WAREHOUSE_DAMAGE' && setProducts) {
            setProducts((prev) =>
              prev.map((p) =>
                p.id === createdItem.productId
                  ? { ...p, currentStock: Math.max(0, (Number(p.currentStock) || 0) - createdItem.quantity) }
                  : p
              )
            );
          }
          setActiveTab('defective');
          showToast(tr('defectiveCreatedToast'));
        }}
      />

      {/* Return Inspection & Condition Grading Modal */}
      {gradingTarget && (
        <ModalBackdropPortal
          onClose={() => !processingRmaId && setGradingTarget(null)}
          dir={lang === 'ar' ? 'rtl' : 'ltr'}
        >
          <form
            onSubmit={handleSubmitGrading}
            className="w-full max-w-lg bg-card border border-border rounded-2xl shadow-2xl p-5 space-y-4 text-foreground"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between pb-3 border-b border-border">
              <div>
                <h3 className="text-base font-bold m-0">{dt('receiveModalTitle')}</h3>
                <p className="text-xs text-muted-foreground m-0 mt-0.5">
                  <span className="font-mono font-semibold" dir="ltr">{gradingTarget.rmaNumber}</span> — {gradingTarget.productName} ({formatLatinNumber(gradingTarget.returnQuantity || 1)} {tr('pcsUnit')})
                </p>
              </div>
              <button
                type="button"
                disabled={Boolean(processingRmaId)}
                onClick={() => setGradingTarget(null)}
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
                    { id: 'SELLABLE', title: dt('conditionSellable'), hint: dt('conditionSellableHint') },
                    { id: 'DAMAGED', title: dt('conditionDamaged'), hint: dt('conditionDamagedHint') },
                    { id: 'PARTIAL', title: dt('conditionPartial'), hint: dt('conditionPartialHint') }
                  ] as const
                ).map(opt => (
                  <button
                    key={opt.id}
                    type="button"
                    onClick={() => handleGradingConditionChange(opt.id)}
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
                      const total = Number(gradingTarget.returnQuantity) || 1;
                      setSellableQtyInput(val);
                      const num = Math.min(total, Number(val) || 0);
                      setDamagedQtyInput(String(Math.max(0, total - num)));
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
                      const total = Number(gradingTarget.returnQuantity) || 1;
                      setDamagedQtyInput(val);
                      const num = Math.min(total, Number(val) || 0);
                      setSellableQtyInput(String(Math.max(0, total - num)));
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
                disabled={Boolean(processingRmaId)}
                onClick={() => setGradingTarget(null)}
              >
                {dt('cancel')}
              </Button>
              <Button
                type="submit"
                disabled={Boolean(processingRmaId)}
                className="bg-indigo-600 hover:bg-indigo-700 text-white font-bold gap-1.5"
              >
                <Check size={15} />
                <span>{processingRmaId ? dt('receivingBtn') : dt('confirmReceiveBtn')}</span>
              </Button>
            </div>
          </form>
        </ModalBackdropPortal>
      )}
    </div>
  );
}
