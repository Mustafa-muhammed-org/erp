import React, { useState, useEffect } from 'react';
import {
  FileText,
  Plus,
  Search,
  X,
  CheckCircle2,
  Clock,
  CreditCard,
  Eye,
  ShoppingBag,
  DollarSign,
  Layers,
  Lock,
  Unlock,
  AlertTriangle,
  MessageCircle,
  RotateCcw,
  Pencil,
  Ban
} from 'lucide-react';
import { SalesInvoice, Product } from '../../types/warehouse';
import { Button } from '../ui/button';
import { DialogPortal, DialogOverlay, DialogContent, ModalBackdropPortal } from '../ui/dialog';
import { usePermissions } from '../../hooks/usePermissions';
import { useSettings } from '../../context/settings-context';
import { useBranch } from '../../context/BranchContext';
import { localizeWarehouse } from '../../lib/localeHelpers';
import { getTranslation } from '../../lib/i18n';
import { apiClient } from '../../lib/api-client';
import { ActiveShift, getStoredActiveShift, getStoredAuthSession } from '../../services/storageService';
import { formatActiveShiftLabel } from '../../lib/salesWarehouseUtils';
import { formatInvoiceWhatsAppMessage, openWhatsAppShare } from '../../utils/whatsappUtils';
import { toast } from 'sonner';

interface ReturnableInvoiceItem {
  itemId: string;
  productId: string;
  productName: string;
  sku: string;
  soldQty: number;
  alreadyReturnedQty: number;
  remainingReturnableQty: number;
  unitPrice: number;
}

export interface SalesInvoicesViewProps {
  invoices: SalesInvoice[];
  products: Product[];
  lang: 'en' | 'ar';
  onOpenCreateModal?: () => void;
  onNavigateToCreate?: () => void;
  onNavigateToShifts?: () => void;
  onOpenInvoiceDetails: (invoice: SalesInvoice) => void;
  onEditInvoice?: (invoice: SalesInvoice) => void;
  onInvoiceReturned?: (invoiceId: string, returnStatus: string, returnedAmount: number) => void;
  onInvoiceCancelled?: (invoiceId: string, reason: string) => void;
}

export default function SalesInvoicesView({
  invoices,
  products,
  lang,
  onOpenCreateModal,
  onNavigateToCreate,
  onNavigateToShifts,
  onOpenInvoiceDetails,
  onEditInvoice,
  onInvoiceReturned,
  onInvoiceCancelled
}: SalesInvoicesViewProps) {
  const isAr = lang === 'ar';
  const { hasPermission } = usePermissions();
  const { settings, formatMoney } = useSettings();
  const { activeBranchId } = useBranch();
  const gt = (key: string, fallback?: string) => getTranslation(lang, `ui.invoiceShiftGate.${key}`, fallback);

  const handleShareInvoiceWhatsApp = (inv: SalesInvoice, e: React.MouseEvent) => {
    e.stopPropagation();
    const session = getStoredAuthSession();
    const storeName = session?.tenantName || settings.organizationName || 'ZiloX ERP';
    const total = Number(inv.total || 0);
    const paid = inv.status === 'paid' ? total : 0;
    const remaining = Math.max(0, total - paid);
    const itemsSummary = inv.items && inv.items.length > 0
      ? inv.items.slice(0, 4).map(it => `${isAr ? it.nameAr : (it.nameEn || it.nameAr)} x${it.quantity}`).join('، ')
      : undefined;

    const msg = formatInvoiceWhatsAppMessage({
      lang,
      storeName,
      invoiceNo: inv.invoiceNo,
      customerName: inv.customerName,
      itemsSummary,
      itemsCount: inv.itemsCount,
      totalAmountFormatted: formatMoney(total),
      paidAmountFormatted: formatMoney(paid),
      remainingAmountFormatted: formatMoney(remaining),
    });

    openWhatsAppShare(inv.customerPhone, msg);
    toast.success(getTranslation(lang, 'whatsapp.openedToast'));
  };

  const [activeShift, setActiveShift] = useState<ActiveShift | null>(() => getStoredActiveShift());
  const [showNoShiftModal, setShowNoShiftModal] = useState(false);

  useEffect(() => {
    setActiveShift(getStoredActiveShift());
    setReturnModalInvoice(null);
  }, [activeBranchId]);

  const [returnModalInvoice, setReturnModalInvoice] = useState<SalesInvoice | null>(null);
  const [returnableItems, setReturnableItems] = useState<ReturnableInvoiceItem[]>([]);
  const [returnQuantities, setReturnQuantities] = useState<Record<string, number>>({});
  const [returnSettlement, setReturnSettlement] = useState<'CashBoxRefund' | 'CreditOrInstallmentAdjustment'>('CashBoxRefund');
  const [returnNotes, setReturnNotes] = useState('');
  const [isLoadingReturnItems, setIsLoadingReturnItems] = useState(false);
  const [isSubmittingReturn, setIsSubmittingReturn] = useState(false);

  const [cancelModalInvoice, setCancelModalInvoice] = useState<SalesInvoice | null>(null);
  const [cancelReason, setCancelReason] = useState('');
  const [isSubmittingCancel, setIsSubmittingCancel] = useState(false);

  const resolveApiError = (err: any, fallbackKey: string) => {
    const code = err?.response?.data?.errorCode || err?.errorCode;
    if (code) {
      for (const domain of ['SALES', 'INVENTORY', 'TREASURY', 'COMMON']) {
        const msg = getTranslation(lang, `errors.ERR.${domain}.${code}`, '');
        if (msg) return msg;
      }
      const direct = getTranslation(lang, `errors.${code}`, '');
      if (direct) return direct;
    }
    return err?.response?.data?.message || err?.message || getTranslation(lang, fallbackKey);
  };

  useEffect(() => {
    const onEscape = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && cancelModalInvoice && !isSubmittingCancel) {
        setCancelModalInvoice(null);
      }
    };
    window.addEventListener('keydown', onEscape);
    return () => window.removeEventListener('keydown', onEscape);
  }, [cancelModalInvoice, isSubmittingCancel]);

  const openReturnModal = async (inv: SalesInvoice, e: React.MouseEvent) => {
    e.stopPropagation();
    setReturnModalInvoice(inv);
    setReturnNotes('');
    setReturnSettlement(
      inv.paymentMethod === 'credit' || inv.paymentMethod === 'installment' || inv.status === 'credit'
        ? 'CreditOrInstallmentAdjustment'
        : 'CashBoxRefund'
    );
    setIsLoadingReturnItems(true);
    try {
      const items = (await apiClient.get(`/api/invoices/${inv.id}/returnable-items`)) as ReturnableInvoiceItem[];
      const list = Array.isArray(items) ? items : [];
      setReturnableItems(list);
      const initial: Record<string, number> = {};
      list.forEach((it) => {
        initial[it.productId] = 0;
      });
      setReturnQuantities(initial);
    } catch {
      const fallbackItems: ReturnableInvoiceItem[] = (inv.items || []).map((it) => ({
        itemId: it.productId,
        productId: it.productId,
        productName: isAr ? it.nameAr : (it.nameEn || it.nameAr),
        sku: it.sku || '',
        soldQty: it.quantity,
        alreadyReturnedQty: 0,
        remainingReturnableQty: it.quantity,
        unitPrice: it.unitPrice,
      }));
      setReturnableItems(fallbackItems);
      const initial: Record<string, number> = {};
      fallbackItems.forEach((it) => { initial[it.productId] = 0; });
      setReturnQuantities(initial);
    } finally {
      setIsLoadingReturnItems(false);
    }
  };

  const handleReturnAll = () => {
    const next: Record<string, number> = {};
    returnableItems.forEach((it) => {
      next[it.productId] = it.remainingReturnableQty;
    });
    setReturnQuantities(next);
  };

  const handleSubmitReturn = async () => {
    if (!returnModalInvoice) return;
    const itemsPayload = returnableItems
      .map((it) => ({ productId: it.productId, quantity: Number(returnQuantities[it.productId] || 0) }))
      .filter((x) => x.quantity > 0);
    if (itemsPayload.length === 0) {
      toast.error(getTranslation(lang, 'invoices.returnNoItemsSelected'));
      return;
    }
    setIsSubmittingReturn(true);
    try {
      const res = (await apiClient.post(`/api/sales/invoices/${returnModalInvoice.id}/return`, {
        items: itemsPayload,
        refundSettlement: returnSettlement,
        notes: returnNotes.trim() || undefined,
      })) as {
        invoiceId: string;
        rmaNumber: string;
        returnedAmount: number;
        returnStatus: string;
      };
      toast.success(getTranslation(lang, 'invoices.returnSuccess').replace('{{rma}}', res.rmaNumber));
      onInvoiceReturned?.(returnModalInvoice.id, res.returnStatus, res.returnedAmount);
      setReturnModalInvoice(null);
    } catch (err: any) {
      toast.error(resolveApiError(err, 'invoices.returnFailed'));
    } finally {
      setIsSubmittingReturn(false);
    }
  };

  const openCancelModal = (inv: SalesInvoice, e: React.MouseEvent) => {
    e.stopPropagation();
    setCancelModalInvoice(inv);
    setCancelReason('');
  };

  const handleSubmitCancel = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!cancelModalInvoice || isSubmittingCancel) return;
    if (!cancelReason.trim()) {
      toast.error(getTranslation(lang, 'errors.ERR.SALES.ERR_CANCEL_REASON_REQUIRED'));
      return;
    }

    setIsSubmittingCancel(true);
    try {
      await apiClient.post(`/api/invoices/${encodeURIComponent(cancelModalInvoice.id)}/cancel`, {
        reason: cancelReason.trim(),
      });
      const cancelledNo = cancelModalInvoice.invoiceNo;
      const cancelledId = cancelModalInvoice.id;
      const reasonText = cancelReason.trim();
      setCancelModalInvoice(null);
      onInvoiceCancelled?.(cancelledId, reasonText);
      toast.success(getTranslation(lang, 'invoices.cancelSuccessToast').replace('{invoice}', cancelledNo));
    } catch (err: any) {
      toast.error(resolveApiError(err, 'errors.ERR.COMMON.ERR_UNKNOWN'));
    } finally {
      setIsSubmittingCancel(false);
    }
  };

  useEffect(() => {
    const syncShift = () => setActiveShift(getStoredActiveShift());
    window.addEventListener('erp_active_shift_updated', syncShift);
    window.addEventListener('storage', syncShift);
    return () => {
      window.removeEventListener('erp_active_shift_updated', syncShift);
      window.removeEventListener('storage', syncShift);
    };
  }, []);

  const isShiftActive = Boolean(activeShift && activeShift.status === 'ACTIVE');

  const [searchTerm, setSearchTerm] = useState('');
  const [statusFilter, setStatusFilter] = useState<'ALL' | 'PAID' | 'PENDING' | 'CREDIT'>('ALL');

  // KPI Calculations (exclude pre-dispatch cancelled invoices)
  const activeInvoices = invoices.filter(inv => inv.status !== 'cancelled' && inv.invoiceStatus !== 'CANCELLED');
  const totalRevenue = activeInvoices.reduce((sum, inv) => sum + (inv.total || 0), 0);
  const paidCount = activeInvoices.filter(inv => inv.status === 'paid').length;
  const paidAmount = activeInvoices.filter(inv => inv.status === 'paid').reduce((sum, inv) => sum + (inv.total || 0), 0);
  const pendingCount = activeInvoices.filter(inv => inv.status === 'pending').length;
  const creditCount = activeInvoices.filter(inv => inv.status === 'credit').length;
  const outstandingAmount = activeInvoices.filter(inv => inv.status !== 'paid').reduce((sum, inv) => sum + (inv.total || 0), 0);

  const filtered = invoices.filter(inv => {
    const term = searchTerm.toLowerCase().trim();
    const matchesSearch = 
      !term ||
      inv.invoiceNo.toLowerCase().includes(term) ||
      inv.customerName.toLowerCase().includes(term) ||
      (inv.customerPhone && inv.customerPhone.includes(term)) ||
      (inv.warehouseName && inv.warehouseName.toLowerCase().includes(term));

    let matchesStatus = true;
    if (statusFilter === 'PAID') {
      matchesStatus = inv.status === 'paid';
    } else if (statusFilter === 'PENDING') {
      matchesStatus = inv.status === 'pending';
    } else if (statusFilter === 'CREDIT') {
      matchesStatus = inv.status === 'credit';
    }

    return matchesSearch && matchesStatus;
  });

  const handleCreateClick = () => {
    const liveShift = getStoredActiveShift();
    setActiveShift(liveShift);
    if (!liveShift || liveShift.status !== 'ACTIVE') {
      setShowNoShiftModal(true);
      return;
    }

    if (onNavigateToCreate) {
      onNavigateToCreate();
    } else if (onOpenCreateModal) {
      onOpenCreateModal();
    }
  };

  return (
    <div className="view-content-wrapper fade-in" dir={isAr ? 'rtl' : 'ltr'}>
      {/* Top Header Bar */}
      <div className="view-header-bar flex items-center justify-between mb-5">
        <div className="flex items-center gap-3">
          <div className="w-10 h-10 rounded-xl bg-primary/10 text-primary flex items-center justify-center shrink-0">
            <FileText className="w-5 h-5" />
          </div>
          <div>
            <div className="flex items-center gap-2 flex-wrap">
              <h2 className="view-title text-xl font-bold m-0 leading-tight">
                {isAr ? 'فواتير المبيعات' : 'Sales Invoices'}
              </h2>
              {isShiftActive && activeShift ? (
                <span className="inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full text-[11px] font-semibold bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border border-emerald-500/20">
                  <Unlock size={11} />
                  <span>{gt('activeShiftLinkedBadge').replace('{shiftId}', formatActiveShiftLabel(activeShift))}</span>
                </span>
              ) : (
                <span className="inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full text-[11px] font-semibold bg-amber-500/10 text-amber-600 dark:text-amber-400 border border-amber-500/25">
                  <Lock size={11} />
                  <span>{gt('noActiveShiftBadge')}</span>
                </span>
              )}
            </div>
            <p className="view-subtitle text-xs text-muted-foreground m-0 mt-0.5">
              {isAr ? 'سجل العمليات المفوترة، التحصيل النقدي، وإدارة الذمم المدينة' : 'Issued invoices register, cash receipts, and customer receivables'}
            </p>
          </div>
        </div>

        <div className="view-header-actions">
          {hasPermission('sales.invoices.create') && (
            <Button
              type="button"
              onClick={handleCreateClick}
              className="h-10 px-4 text-sm font-medium bg-primary text-primary-foreground shadow-sm hover:bg-primary/90 flex items-center gap-2"
            >
              <Plus size={16} />
              <span>{isAr ? 'إنشاء فاتورة جديدة' : 'New Invoice'}</span>
            </Button>
          )}
        </div>

      </div>

      {/* Top KPI Metrics Row */}
      <div className="inventory-kpi-row grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4 mb-5">
        <div className="inv-kpi-card bg-card border border-border p-4 rounded-xl shadow-xs">
          <div className="inv-kpi-data">
            <span className="inv-kpi-label text-xs font-semibold text-muted-foreground">{isAr ? 'إجمالي المبيعات المفوترة' : 'Total Revenue'}</span>
            <div className="inv-kpi-val-row mt-1">
              <span className="inv-kpi-val text-xl font-extrabold text-foreground font-mono">
                {formatMoney(totalRevenue)}
              </span>
            </div>
            <span className="inv-kpi-sub text-xs text-muted-foreground">{isAr ? 'إجمالي المبيعات الصادرة' : 'Gross revenue'}</span>
          </div>
        </div>

        <div 
          className="inv-kpi-card bg-card border border-border p-4 rounded-xl shadow-xs cursor-pointer hover:border-primary/50 transition-colors" 
          onClick={() => setStatusFilter(statusFilter === 'PAID' ? 'ALL' : 'PAID')}
        >
          <div className="inv-kpi-data">
            <span className="inv-kpi-label text-xs font-semibold text-muted-foreground">{isAr ? 'فواتير مسددة بالكامل' : 'Paid Invoices'}</span>
            <div className="inv-kpi-val-row mt-1 flex items-baseline gap-1.5">
              <span className="inv-kpi-val text-xl font-extrabold text-emerald-600 font-mono">{paidCount}</span>
              <span className="text-xs text-muted-foreground font-medium">{isAr ? 'فاتورة' : 'invoices'}</span>
            </div>
            <span className="inv-kpi-sub text-xs text-muted-foreground">
              ({formatMoney(paidAmount)} {isAr ? 'متحصلات' : 'collected'})
            </span>
          </div>
        </div>

        <div 
          className="inv-kpi-card bg-card border border-border p-4 rounded-xl shadow-xs cursor-pointer hover:border-primary/50 transition-colors" 
          onClick={() => setStatusFilter(statusFilter === 'CREDIT' ? 'ALL' : 'CREDIT')}
        >
          <div className="inv-kpi-data">
            <span className="inv-kpi-label text-xs font-semibold text-muted-foreground">{isAr ? 'فواتير آجلة وذمم' : 'Pending Receivables'}</span>
            <div className="inv-kpi-val-row mt-1 flex items-baseline gap-1.5">
              <span className="inv-kpi-val text-xl font-extrabold text-amber-500 font-mono">{pendingCount + creditCount}</span>
              <span className="text-xs text-muted-foreground font-medium">{isAr ? 'فاتورة' : 'invoices'}</span>
            </div>
            <span className="inv-kpi-sub text-xs text-muted-foreground">
              ({formatMoney(outstandingAmount)} {isAr ? 'مستحقات معلقة' : 'due'})
            </span>
          </div>
        </div>

        <div className="inv-kpi-card bg-card border border-border p-4 rounded-xl shadow-xs">
          <div className="inv-kpi-data">
            <span className="inv-kpi-label text-xs font-semibold text-muted-foreground">{isAr ? 'عدد العمليات الصادرة' : 'Issued Invoices'}</span>
            <div className="inv-kpi-val-row mt-1 flex items-baseline gap-1.5">
              <span className="inv-kpi-val text-xl font-extrabold text-foreground font-mono">{invoices.length}</span>
              <span className="text-xs text-muted-foreground font-medium">{isAr ? 'عملية' : 'total'}</span>
            </div>
            <span className="inv-kpi-sub text-xs text-muted-foreground">{isAr ? 'سجل العمليات المعتمد' : 'approved operations'}</span>
          </div>
        </div>
      </div>

      {/* Filter & Search Panel */}
      <div className="inventory-filter-panel mb-4 p-3 bg-card border border-border rounded-xl">
        <div className="inventory-search-row flex flex-wrap items-center justify-between gap-3">
          <div className="inventory-search-input-box relative flex-1 min-w-[280px]">
            <Search size={16} className="absolute start-3 top-1/2 -translate-y-1/2 text-muted-foreground pointer-events-none" />
            <input 
              type="text" 
              className="h-10 w-full rounded-lg border border-border/80 bg-background ps-9 pe-8 text-sm text-foreground focus:outline-none focus:border-primary focus:ring-1 focus:ring-primary shadow-xs"
              placeholder={isAr ? 'ابحث برقم الفاتورة، اسم العميل، الهاتف، أو المستودع...' : 'Search by invoice number, customer name, phone, or warehouse...'}
              value={searchTerm}
              onChange={(e) => setSearchTerm(e.target.value)}
            />
            {searchTerm && (
              <button 
                type="button" 
                className="absolute end-2.5 top-1/2 -translate-y-1/2 text-muted-foreground hover:text-foreground p-1" 
                onClick={() => setSearchTerm('')}
                aria-label="Clear search"
              >
                <X size={14} />
              </button>
            )}
          </div>

          {/* Status Filter Tabs */}
          <div className="inventory-status-tabs flex items-center gap-1.5 bg-muted/60 p-1 rounded-lg border border-border/60">
            <button 
              type="button" 
              className={`px-3 py-1.5 rounded-md text-xs font-medium transition-colors ${statusFilter === 'ALL' ? 'bg-card text-foreground shadow-xs font-semibold' : 'text-muted-foreground hover:text-foreground'}`}
              onClick={() => setStatusFilter('ALL')}
            >
              <span>{isAr ? 'الكل' : 'All'}</span>
              <span className="ms-1.5 text-[11px] opacity-75">({invoices.length})</span>
            </button>
            <button 
              type="button" 
              className={`px-3 py-1.5 rounded-md text-xs font-medium transition-colors ${statusFilter === 'PAID' ? 'bg-card text-emerald-600 shadow-xs font-semibold' : 'text-muted-foreground hover:text-foreground'}`}
              onClick={() => setStatusFilter('PAID')}
            >
              <span>{isAr ? 'مسددة' : 'Paid'}</span>
              <span className="ms-1.5 text-[11px] opacity-75">({paidCount})</span>
            </button>
            <button 
              type="button" 
              className={`px-3 py-1.5 rounded-md text-xs font-medium transition-colors ${statusFilter === 'PENDING' ? 'bg-card text-amber-600 shadow-xs font-semibold' : 'text-muted-foreground hover:text-foreground'}`}
              onClick={() => setStatusFilter('PENDING')}
            >
              <span>{isAr ? 'معلقة' : 'Pending'}</span>
              <span className="ms-1.5 text-[11px] opacity-75">({pendingCount})</span>
            </button>
            <button 
              type="button" 
              className={`px-3 py-1.5 rounded-md text-xs font-medium transition-colors ${statusFilter === 'CREDIT' ? 'bg-card text-amber-600 shadow-xs font-semibold' : 'text-muted-foreground hover:text-foreground'}`}
              onClick={() => setStatusFilter('CREDIT')}
            >
              <span>{isAr ? 'آجل / ذمم' : 'Credit'}</span>
              <span className="ms-1.5 text-[11px] opacity-75">({creditCount})</span>
            </button>
          </div>
        </div>
      </div>

      {/* Invoices Master Table */}
      <div className="inventory-table-card bg-card border border-border rounded-2xl shadow-xs overflow-hidden">
        <div className="table-responsive-wrapper overflow-x-auto">
          <table className="inventory-master-table w-full text-sm text-start">
            <thead>
              <tr className="bg-muted/90 backdrop-blur-md border-b border-border text-xs uppercase font-bold text-muted-foreground sticky top-0 z-10">
                <th className="py-3 px-3.5">{isAr ? 'رقم الفاتورة' : 'Invoice No'}</th>
                <th className="py-3 px-3.5">{isAr ? 'تاريخ الإصدار' : 'Date'}</th>
                <th className="py-3 px-3.5">{isAr ? 'العميل / المشتري' : 'Customer'}</th>
                <th className="py-3 px-3.5">{isAr ? 'مستودع التجهيز' : 'Warehouse'}</th>
                <th className="py-3 px-3.5">{isAr ? 'طريقة السداد' : 'Payment'}</th>
                <th className="py-3 px-3.5 text-center">{isAr ? 'الأصناف' : 'Items'}</th>
                <th className="py-3 px-3.5">{isAr ? 'المبلغ الإجمالي' : 'Total Amount'}</th>
                <th className="py-3 px-3.5">{isAr ? 'حالة الفاتورة' : 'Status'}</th>
                <th className="py-3 px-3.5 text-center">{isAr ? 'الإجراءات' : 'Actions'}</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-border/60">
              {filtered.length === 0 ? (
                <tr>
                  <td colSpan={9} className="py-12 text-center text-muted-foreground">
                    <FileText size={36} className="mx-auto mb-2 opacity-40 text-muted-foreground" />
                    <h4 className="text-sm font-semibold text-foreground m-0">{isAr ? 'لا توجد فواتير تطابق معايير البحث' : 'No invoices match current search'}</h4>
                    <p className="text-xs text-muted-foreground m-0 mt-1">{isAr ? 'يمكنك إنشاء فاتورة جديدة بالضغط على زر "إنشاء فاتورة جديدة"' : 'Create a new invoice by clicking "New Invoice"'}</p>
                  </td>
                </tr>
              ) : (
                filtered.map(inv => {
                  const isCancelled = inv.status === 'cancelled' || inv.invoiceStatus === 'CANCELLED';
                  const isPaid = inv.status === 'paid' && !isCancelled;
                  const isCredit = inv.status === 'credit' && !isCancelled;
                  const isPreparedOrFulfilled =
                    inv.dispatchStatus === 'PREPARED' ||
                    inv.dispatchStatus === 'FULFILLED' ||
                    inv.fulfillmentStatus === 'PREPARED';
                  const isUndispatchedWarehouseOrder =
                    inv.dispenseMode === 'WAREHOUSE_DISPATCH' &&
                    inv.fulfillmentStatus !== 'FULFILLED' &&
                    !isCancelled;
                  const canCancelBeforePrep =
                    !isCancelled &&
                    !isPreparedOrFulfilled &&
                    (inv.returnStatus === 'NONE' || !inv.returnStatus);
                  return (
                    <tr 
                      key={inv.id} 
                      className="hover:bg-muted/50 transition-colors cursor-pointer"
                      onClick={() => onOpenInvoiceDetails(inv)}
                      title={isAr ? 'انقر لعرض وطباعة الفاتورة' : 'Click to view invoice details'}
                    >
                      {/* Invoice No */}
                      <td className="py-3 px-3.5">
                        <span className="font-mono text-xs font-semibold px-2.5 py-1 rounded-md border border-border bg-muted text-primary tabular-nums" dir="ltr">
                          {inv.invoiceNo}
                        </span>
                      </td>

                      {/* Date */}
                      <td className="py-3 px-3.5 text-xs text-muted-foreground font-mono font-medium tabular-nums" dir="ltr">
                        {inv.date}
                      </td>

                      {/* Customer */}
                      <td className="py-3 px-3.5">
                        <strong className="block text-sm font-semibold text-foreground" dir="auto">{inv.customerName}</strong>
                        {inv.customerPhone && <span className="text-xs text-muted-foreground font-mono tabular-nums" dir="ltr">{inv.customerPhone}</span>}
                      </td>

                      {/* Warehouse */}
                      <td className="py-3 px-3.5 text-xs text-muted-foreground font-medium" dir="auto">
                        {localizeWarehouse(inv.warehouseName, lang)}
                      </td>

                      {/* Payment Method */}
                      <td className="py-3 px-3.5">
                        <span className="text-xs px-2.5 py-1 rounded-md bg-muted text-foreground border border-border font-medium">
                          {isAr 
                            ? (inv.paymentMethod === 'cash' ? 'نقداً' : inv.paymentMethod === 'card' ? 'بطاقة مصرفية' : 'آجل')
                            : (inv.paymentMethod === 'cash' ? 'Cash' : inv.paymentMethod === 'card' ? 'Card' : 'Credit')}
                        </span>
                      </td>

                      {/* Items */}
                      <td className="py-3 px-3.5 text-center font-bold text-xs text-foreground font-mono tabular-nums" dir="ltr">
                        {inv.itemsCount}
                      </td>

                      {/* Total */}
                      <td className="py-3 px-3.5 font-mono font-bold text-sm text-foreground tabular-nums" dir="ltr">
                        {formatMoney(Number(inv.total || 0))}
                      </td>

                      {/* Status */}
                      <td className="py-3 px-3">
                        <div className="flex flex-wrap items-center gap-1">
                          {isCancelled ? (
                            <span
                              className="inline-flex items-center gap-1.5 px-2.5 py-0.5 rounded-full text-xs font-semibold bg-rose-500/15 text-rose-700 dark:text-rose-300 border border-rose-500/30"
                              title={inv.cancelReason}
                            >
                              <span className="w-1.5 h-1.5 rounded-full bg-rose-500" />
                              <span>{getTranslation(lang, 'invoices.cancelledBadge')}</span>
                            </span>
                          ) : (
                            <span className={`inline-flex items-center gap-1.5 px-2.5 py-0.5 rounded-full text-xs font-semibold ${
                              isPaid
                                ? 'bg-emerald-500/15 text-emerald-700 dark:text-emerald-300 border border-emerald-500/30'
                                : isCredit
                                ? 'bg-amber-500/15 text-amber-700 dark:text-amber-300 border border-amber-500/30'
                                : 'bg-destructive/15 text-destructive border border-destructive/30'
                            }`}>
                              <span className={`w-1.5 h-1.5 rounded-full ${isPaid ? 'bg-emerald-500' : 'bg-amber-500'}`} />
                              <span>
                                {isAr
                                  ? (isPaid ? 'مسددة بالكامل' : isCredit ? 'آجل / ذمة' : 'بانتظار السداد')
                                  : inv.status.toUpperCase()}
                              </span>
                            </span>
                          )}
                          {!isCancelled && isPreparedOrFulfilled && inv.dispenseMode === 'WAREHOUSE_DISPATCH' && inv.fulfillmentStatus !== 'FULFILLED' && (
                            <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-semibold bg-amber-500/15 text-amber-700 dark:text-amber-300 border border-amber-500/30">
                              <Lock size={10} />
                              <span>{getTranslation(lang, 'invoices.cannotCancelPreparedHint')}</span>
                            </span>
                          )}
                          {inv.returnStatus === 'PARTIAL_RETURN' && (
                            <span className="inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-semibold bg-amber-500/15 text-amber-700 dark:text-amber-300 border border-amber-500/30">
                              {getTranslation(lang, 'invoices.partialReturnBadge')}
                            </span>
                          )}
                          {inv.returnStatus === 'FULL_RETURN' && (
                            <span className="inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-semibold bg-rose-500/15 text-rose-700 dark:text-rose-300 border border-rose-500/30">
                              {getTranslation(lang, 'invoices.fullReturnBadge')}
                            </span>
                          )}
                        </div>
                      </td>

                      {/* Action */}
                      <td className="py-3 px-3 text-center">
                        <div className="inline-flex items-center justify-center gap-1.5 flex-wrap">
                          <Button 
                            type="button" 
                            variant="outline"
                            size="sm"
                            className="h-8 px-2.5 text-xs gap-1"
                            onClick={(e) => {
                              e.stopPropagation();
                              onOpenInvoiceDetails(inv);
                            }}
                          >
                            <Eye size={13} />
                            <span>{isAr ? 'عرض' : 'View'}</span>
                          </Button>
                          {!isCancelled && inv.returnStatus !== 'FULL_RETURN' && (
                            <>
                              {!isUndispatchedWarehouseOrder && (
                                <Button
                                  type="button"
                                  variant="outline"
                                  size="sm"
                                  className="h-8 px-2.5 text-xs gap-1 text-amber-700 dark:text-amber-300 border-amber-500/30 hover:bg-amber-500/10"
                                  onClick={(e) => openReturnModal(inv, e)}
                                >
                                  <RotateCcw size={13} />
                                  <span>{getTranslation(lang, 'invoices.returnBtn')}</span>
                                </Button>
                              )}
                              {onEditInvoice && !isPreparedOrFulfilled && (
                                <Button
                                  type="button"
                                  variant="outline"
                                  size="sm"
                                  className="h-8 px-2.5 text-xs gap-1 text-blue-700 dark:text-blue-300 border-blue-500/30 hover:bg-blue-500/10"
                                  onClick={(e) => {
                                    e.stopPropagation();
                                    onEditInvoice(inv);
                                  }}
                                >
                                  <Pencil size={13} />
                                  <span>{getTranslation(lang, 'invoices.editBtn')}</span>
                                </Button>
                              )}
                              {canCancelBeforePrep && (
                                <Button
                                  type="button"
                                  variant="outline"
                                  size="sm"
                                  className="h-8 px-2.5 text-xs gap-1 text-rose-700 dark:text-rose-300 border-rose-500/30 hover:bg-rose-500/10"
                                  onClick={(e) => openCancelModal(inv, e)}
                                >
                                  <Ban size={13} />
                                  <span>{getTranslation(lang, 'invoices.cancelBtn')}</span>
                                </Button>
                              )}
                            </>
                          )}
                          <Button
                            type="button"
                            variant="outline"
                            size="sm"
                            className="h-8 px-2.5 text-xs gap-1 text-emerald-600 dark:text-emerald-400 border-emerald-500/30 hover:bg-emerald-500/10"
                            onClick={(e) => handleShareInvoiceWhatsApp(inv, e)}
                            title={getTranslation(lang, 'whatsapp.sendBtn')}
                          >
                            <MessageCircle size={13} />
                            <span>{getTranslation(lang, 'whatsapp.sendBtn')}</span>
                          </Button>
                        </div>
                      </td>
                    </tr>
                  );
                })
              )}
            </tbody>
          </table>
        </div>
      </div>

      {/* Blocking Modal when user tries to create a Sales Invoice without an Active Shift */}
      {showNoShiftModal && (
        <DialogPortal>
          <DialogOverlay onClick={() => setShowNoShiftModal(false)} />
          <DialogContent
            className="w-full max-w-md bg-card border border-border shadow-2xl rounded-2xl p-6 text-foreground"
            style={{ maxWidth: '460px', width: '92%' }}
            dir={isAr ? 'rtl' : 'ltr'}
          >
            <div className="flex items-start gap-3.5">
              <div className="w-11 h-11 rounded-xl bg-amber-500/15 text-amber-600 dark:text-amber-400 flex items-center justify-center border border-amber-500/30 shrink-0">
                <AlertTriangle size={22} />
              </div>
              <div className="flex-1">
                <h3 className="text-base font-bold text-foreground m-0">
                  {gt('noActiveShiftTitle')}
                </h3>
                <p className="text-xs text-muted-foreground mt-1.5 leading-relaxed m-0">
                  {gt('noActiveShiftMessage')}
                </p>
              </div>
            </div>

            <div className="flex items-center justify-end gap-2.5 mt-5 pt-4 border-t border-border">
              <Button
                type="button"
                variant="outline"
                onClick={() => setShowNoShiftModal(false)}
                className="h-9 px-4 text-xs font-semibold rounded-lg"
              >
                {gt('dismissBtn')}
              </Button>
              {onNavigateToShifts && (
                <Button
                  type="button"
                  onClick={() => {
                    setShowNoShiftModal(false);
                    onNavigateToShifts();
                  }}
                  className="h-9 px-4 text-xs font-bold bg-primary text-primary-foreground hover:bg-primary/90 rounded-lg flex items-center gap-1.5"
                >
                  <Unlock size={14} />
                  <span>{gt('openShiftActionBtn')}</span>
                </Button>
              )}
            </div>
          </DialogContent>
        </DialogPortal>
      )}

      {/* Structured Return Modal */}
      {returnModalInvoice && (
        <DialogPortal>
          <DialogOverlay onClick={() => !isSubmittingReturn && setReturnModalInvoice(null)} />
          <DialogContent
            className="w-full max-w-2xl bg-card border border-border shadow-2xl rounded-2xl p-6 text-foreground"
            style={{ maxWidth: '640px', width: '94%' }}
          >
            <div className="flex items-center justify-between border-b border-border pb-3 mb-4">
              <div>
                <h3 className="text-base font-bold m-0">
                  {getTranslation(lang, 'invoices.returnModalTitle')} — #{returnModalInvoice.invoiceNo}
                </h3>
                <p className="text-xs text-muted-foreground mt-1 m-0">
                  {returnModalInvoice.customerName}
                </p>
              </div>
              <Button
                type="button"
                variant="outline"
                size="sm"
                onClick={handleReturnAll}
                className="h-8 text-xs font-semibold gap-1.5"
              >
                <RotateCcw size={13} />
                <span>{getTranslation(lang, 'invoices.returnAllBtn')}</span>
              </Button>
            </div>

            {isLoadingReturnItems ? (
              <div className="py-8 text-center text-sm text-muted-foreground">
                {getTranslation(lang, 'common.loading')}
              </div>
            ) : (
              <div className="space-y-4 max-h-[55vh] overflow-y-auto pr-1">
                <div className="divide-y divide-border rounded-xl border border-border">
                  {returnableItems.map((item) => {
                    const qty = returnQuantities[item.productId] || 0;
                    return (
                      <div key={item.productId} className="flex items-center justify-between gap-3 p-3">
                        <div className="min-w-0 flex-1">
                          <p className="text-sm font-semibold m-0 truncate">{item.productName}</p>
                          <p className="text-xs text-muted-foreground m-0 mt-0.5 tabular-nums">
                            {getTranslation(lang, 'invoices.soldQtyLabel')}: {item.soldQty} • {getTranslation(lang, 'invoices.returnedQtyLabel')}: {item.alreadyReturnedQty} • {getTranslation(lang, 'invoices.remainingQtyLabel')}: {item.remainingReturnableQty}
                          </p>
                        </div>
                        <div className="flex items-center gap-1.5 shrink-0">
                          <Button
                            type="button"
                            variant="outline"
                            size="sm"
                            className="h-8 w-8 p-0"
                            disabled={qty <= 0}
                            onClick={() =>
                              setReturnQuantities((prev) => ({
                                ...prev,
                                [item.productId]: Math.max(0, (prev[item.productId] || 0) - 1),
                              }))
                            }
                          >
                            -
                          </Button>
                          <span className="w-8 text-center text-sm font-bold tabular-nums">{qty}</span>
                          <Button
                            type="button"
                            variant="outline"
                            size="sm"
                            className="h-8 w-8 p-0"
                            disabled={qty >= item.remainingReturnableQty}
                            onClick={() =>
                              setReturnQuantities((prev) => ({
                                ...prev,
                                [item.productId]: Math.min(item.remainingReturnableQty, (prev[item.productId] || 0) + 1),
                              }))
                            }
                          >
                            +
                          </Button>
                        </div>
                      </div>
                    );
                  })}
                </div>

                <div>
                  <label className="block text-xs font-semibold mb-1.5">
                    {getTranslation(lang, 'invoices.refundSettlementLabel')}
                  </label>
                  <select
                    value={returnSettlement}
                    onChange={(e) => setReturnSettlement(e.target.value as 'CashBoxRefund' | 'CreditOrInstallmentAdjustment')}
                    className="w-full h-9 rounded-lg border border-border bg-background px-3 text-sm"
                  >
                    <option value="CashBoxRefund">{getTranslation(lang, 'invoices.settlementCashBox')}</option>
                    <option value="CreditOrInstallmentAdjustment">{getTranslation(lang, 'invoices.settlementCreditOrInstallment')}</option>
                  </select>
                </div>

                <div>
                  <label className="block text-xs font-semibold mb-1.5">
                    {getTranslation(lang, 'invoices.returnNotesLabel')}
                  </label>
                  <input
                    type="text"
                    value={returnNotes}
                    onChange={(e) => setReturnNotes(e.target.value)}
                    placeholder={getTranslation(lang, 'invoices.returnNotesPlaceholder')}
                    className="w-full h-9 rounded-lg border border-border bg-background px-3 text-sm"
                  />
                </div>
              </div>
            )}

            <div className="flex items-center justify-end gap-2 mt-5 pt-4 border-t border-border">
              <Button
                type="button"
                variant="outline"
                disabled={isSubmittingReturn}
                onClick={() => setReturnModalInvoice(null)}
              >
                {getTranslation(lang, 'common.cancel')}
              </Button>
              <Button
                type="button"
                disabled={isSubmittingReturn || isLoadingReturnItems}
                onClick={handleSubmitReturn}
                className="bg-amber-600 hover:bg-amber-700 text-white font-bold"
              >
                {isSubmittingReturn ? getTranslation(lang, 'common.saving') : getTranslation(lang, 'invoices.confirmReturnBtn')}
              </Button>
            </div>
          </DialogContent>
        </DialogPortal>
      )}

      {/* Pre-Dispatch Cancellation Modal */}
      {cancelModalInvoice && (
        <ModalBackdropPortal
          onClose={() => !isSubmittingCancel && setCancelModalInvoice(null)}
          dir={isAr ? 'rtl' : 'ltr'}
        >
          <form
            onSubmit={handleSubmitCancel}
            className="w-full max-w-md bg-card border border-border rounded-2xl shadow-2xl p-6 space-y-4 text-foreground"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-start justify-between gap-3 border-b border-border pb-3">
              <div className="flex items-start gap-2.5">
                <div className="w-9 h-9 rounded-xl bg-rose-500/15 text-rose-600 dark:text-rose-400 flex items-center justify-center border border-rose-500/30 shrink-0">
                  <Ban size={18} />
                </div>
                <div>
                  <h3 className="text-base font-bold m-0">
                    {getTranslation(lang, 'invoices.cancelModalTitle')} — <span className="font-mono" dir="ltr">#{cancelModalInvoice.invoiceNo}</span>
                  </h3>
                  <p className="text-xs text-muted-foreground mt-1 m-0">
                    {getTranslation(lang, 'invoices.cancelModalHint')}
                  </p>
                </div>
              </div>
              <button
                type="button"
                disabled={isSubmittingCancel}
                onClick={() => setCancelModalInvoice(null)}
                className="p-1 rounded-md text-muted-foreground hover:text-foreground"
              >
                <X size={16} />
              </button>
            </div>

            <div>
              <label className="block text-xs font-semibold mb-1.5">
                {getTranslation(lang, 'invoices.cancelReasonLabel')}
              </label>
              <textarea
                rows={3}
                value={cancelReason}
                onChange={(e) => setCancelReason(e.target.value)}
                placeholder={getTranslation(lang, 'invoices.cancelReasonPlaceholder')}
                className="w-full rounded-lg border border-border bg-background p-3 text-sm"
                required
              />
            </div>

            <div className="flex items-center justify-end gap-2 pt-3 border-t border-border">
              <Button
                type="button"
                variant="outline"
                disabled={isSubmittingCancel}
                onClick={() => setCancelModalInvoice(null)}
              >
                {getTranslation(lang, 'common.cancel')}
              </Button>
              <Button
                type="submit"
                disabled={isSubmittingCancel || !cancelReason.trim()}
                className="bg-rose-600 hover:bg-rose-700 text-white font-bold gap-1.5"
              >
                <Ban size={14} />
                <span>
                  {isSubmittingCancel
                    ? getTranslation(lang, 'invoices.cancellingBtn')
                    : getTranslation(lang, 'invoices.confirmCancelBtn')}
                </span>
              </Button>
            </div>
          </form>
        </ModalBackdropPortal>
      )}
    </div>
  );
}
