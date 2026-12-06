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
  Ban
} from '@/components/shared/icons';
import { SalesInvoice, Product } from '../../types/warehouse';
import { Button } from '../ui/button';
import { DialogPortal, DialogOverlay, DialogContent, ModalBackdropPortal } from '../ui/dialog';
import { usePermissions } from '../../hooks/usePermissions';
import { useSettings } from '../../context/settings-context';
import { useBranch } from '../../context/BranchContext';
import { localizeWarehouse } from '../../lib/localeHelpers';
import { getTranslation } from '../../lib/i18n';
import { getTenantAuthHeaders } from '../../lib/api-client';
import { ActiveShift, getStoredActiveShift, getStoredAuthSession } from '../../services/storageService';
import { formatActiveShiftLabel } from '../../lib/salesWarehouseUtils';
import { formatInvoiceWhatsAppMessage, openWhatsAppShare } from '../../utils/whatsappUtils';
import { toast } from 'sonner';
import { LayoutGroup, motion } from 'motion/react';
import PageHero, { LeadPanel } from '@/components/shared/PageHero';
import { heroPrimaryButton } from '@/components/shared/page-hero-styles';
import KpiCard from '@/components/dashboard/KpiCard';
import { formatLatinNumber, formatLatinPercent } from '@/lib/formatters';
import { cn } from '@/lib/utils';

const glideSpring = { type: 'spring', stiffness: 520, damping: 42, mass: 0.9 } as const;

interface ReturnableInvoiceItem {
  itemId: string;
  productId: string;
  productName: string;
  sku: string;
  soldQty: number;
  alreadyReturnedQty: number;
  remainingReturnableQty: number;
  unitPrice: number;
  requiresSerialNumber: boolean;
  soldSerialNumbers: string[];
}

export interface SalesInvoicesViewProps {
  invoices: SalesInvoice[];
  products: Product[];
  lang: 'en' | 'ar';
  onOpenCreateModal?: () => void;
  onNavigateToCreate?: () => void;
  onNavigateToShifts?: () => void;
  onOpenInvoiceDetails: (invoice: SalesInvoice) => void;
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
  onInvoiceReturned,
  onInvoiceCancelled
}: SalesInvoicesViewProps) {
  const isAr = lang === 'ar';
  const { hasPermission } = usePermissions();
  const { settings, formatMoney } = useSettings();
  const { activeBranchId } = useBranch();
  const gt = (key: string, fallback?: string) => getTranslation(lang, `ui.invoiceShiftGate.${key}`, fallback);
  const sv = (key: string) => getTranslation(lang, `ui.salesInvoicesView.${key}`);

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
  // Serialized lines are returned by serial: the quantity is the number of serials picked.
  const [returnSerials, setReturnSerials] = useState<Record<string, string[]>>({});
  const [returnNotes, setReturnNotes] = useState('');
  const [isLoadingReturnItems, setIsLoadingReturnItems] = useState(false);
  const [isSubmittingReturn, setIsSubmittingReturn] = useState(false);

  // Server error bodies are { errorCode, domain }: look up the domain key first, then the flat one.
  const translateReturnError = (
    body: { errorCode?: string; domain?: string } | null,
    fallbackKey = 'invoices.returnFailed'
  ): string => {
    const code = body?.errorCode;
    if (code) {
      if (body?.domain) {
        const domainKey = `errors.ERR.${body.domain}.${code}`;
        const domainText = getTranslation(lang, domainKey, '');
        if (domainText && domainText !== domainKey) return domainText;
      }
      const flatKey = `errors.${code}`;
      const flatText = getTranslation(lang, flatKey, '');
      if (flatText && flatText !== flatKey) return flatText;
    }
    return getTranslation(lang, fallbackKey);
  };

  // Where the server will send the money, shown before confirming. The server decides; this only describes it.
  const refundDestinationHint = (inv: SalesInvoice): string => {
    if (inv.paymentMethod === 'installment') return getTranslation(lang, 'invoices.refundHintInstallment');
    if (inv.paymentMethod === 'credit' || inv.status === 'credit') return getTranslation(lang, 'invoices.refundHintCustomerAccount');
    return getTranslation(lang, 'invoices.refundHintTreasury');
  };

  const [cancelModalInvoice, setCancelModalInvoice] = useState<SalesInvoice | null>(null);
  const [cancelReason, setCancelReason] = useState('');
  const [isSubmittingCancel, setIsSubmittingCancel] = useState(false);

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
    setReturnableItems([]);
    setReturnQuantities({});
    setReturnSerials({});
    setIsLoadingReturnItems(true);
    try {
      const res = await fetch(`/api/invoices/${encodeURIComponent(inv.id)}/returnable-items`, {
        headers: getTenantAuthHeaders(),
      });
      const body = await res.json().catch(() => null);
      if (!res.ok || !Array.isArray(body)) {
        toast.error(translateReturnError(body));
        setReturnModalInvoice(null);
        return;
      }
      const list = body as ReturnableInvoiceItem[];
      setReturnableItems(list);
      const initial: Record<string, number> = {};
      list.forEach((it) => {
        initial[it.itemId] = 0;
      });
      setReturnQuantities(initial);
    } catch {
      toast.error(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
      setReturnModalInvoice(null);
    } finally {
      setIsLoadingReturnItems(false);
    }
  };

  const handleReturnAll = () => {
    const next: Record<string, number> = {};
    const nextSerials: Record<string, string[]> = {};
    returnableItems.forEach((it) => {
      if (it.requiresSerialNumber) {
        nextSerials[it.itemId] = (it.soldSerialNumbers || []).slice(0, it.remainingReturnableQty);
      } else {
        next[it.itemId] = it.remainingReturnableQty > 0 ? it.remainingReturnableQty : 0;
      }
    });
    setReturnQuantities(next);
    setReturnSerials(nextSerials);
  };

  const toggleReturnSerial = (item: ReturnableInvoiceItem, serial: string) => {
    setReturnSerials((prev) => {
      const current = prev[item.itemId] || [];
      if (current.includes(serial)) {
        return { ...prev, [item.itemId]: current.filter((s) => s !== serial) };
      }
      if (current.length >= item.remainingReturnableQty) return prev;
      return { ...prev, [item.itemId]: [...current, serial] };
    });
  };

  const handleSubmitReturn = async () => {
    if (!returnModalInvoice) return;
    const itemsPayload = returnableItems
      .map((it) => {
        if (it.requiresSerialNumber) {
          const serials = returnSerials[it.itemId] || [];
          return { invoiceItemId: it.itemId, productId: it.productId, quantity: serials.length, serialNumbers: serials };
        }
        return { invoiceItemId: it.itemId, productId: it.productId, quantity: Number(returnQuantities[it.itemId] || 0) };
      })
      .filter((x) => x.quantity > 0);
    if (itemsPayload.length === 0) {
      toast.error(getTranslation(lang, 'invoices.returnNoItemsSelected'));
      return;
    }
    setIsSubmittingReturn(true);
    try {
      const res = await fetch(`/api/sales/invoices/${encodeURIComponent(returnModalInvoice.id)}/return`, {
        method: 'POST',
        headers: getTenantAuthHeaders(),
        body: JSON.stringify({
          items: itemsPayload,
          notes: returnNotes.trim() || undefined,
        }),
      });
      const body = await res.json().catch(() => null);
      if (!res.ok || !body?.rmaNumber) {
        toast.error(translateReturnError(body));
        return;
      }
      const result = body as {
        invoiceId: string;
        rmaNumber: string;
        returnedAmount: number;
        returnStatus: string;
        refundTarget: 'TREASURY' | 'CUSTOMER_ACCOUNT' | 'INSTALLMENT_CONTRACT' | 'NONE';
        refundAccountName?: string | null;
      };
      const amountText = formatLatinNumber(result.returnedAmount);
      const destination =
        result.refundTarget === 'TREASURY'
          ? getTranslation(lang, 'invoices.refundDoneTreasury')
              .replace('{{amount}}', amountText)
              .replace('{{account}}', result.refundAccountName || '')
          : result.refundTarget === 'CUSTOMER_ACCOUNT'
            ? getTranslation(lang, 'invoices.refundDoneCustomerAccount').replace('{{amount}}', amountText)
            : result.refundTarget === 'INSTALLMENT_CONTRACT'
              ? getTranslation(lang, 'invoices.refundDoneInstallment').replace('{{amount}}', amountText)
              : '';
      toast.success(getTranslation(lang, 'invoices.returnSuccess').replace('{{rma}}', result.rmaNumber), {
        description: destination || undefined,
      });
      onInvoiceReturned?.(returnModalInvoice.id, result.returnStatus, result.returnedAmount);
      setReturnModalInvoice(null);
    } catch {
      toast.error(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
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
      const res = await fetch(`/api/invoices/${encodeURIComponent(cancelModalInvoice.id)}/cancel`, {
        method: 'POST',
        headers: getTenantAuthHeaders(),
        body: JSON.stringify({ reason: cancelReason.trim() }),
      });
      if (!res.ok) {
        toast.error(translateReturnError(await res.json().catch(() => null), 'errors.ERR.COMMON.ERR_UNKNOWN'));
        return;
      }
      const cancelledNo = cancelModalInvoice.invoiceNo;
      const cancelledId = cancelModalInvoice.id;
      const reasonText = cancelReason.trim();
      setCancelModalInvoice(null);
      onInvoiceCancelled?.(cancelledId, reasonText);
      toast.success(getTranslation(lang, 'invoices.cancelSuccessToast').replace('{invoice}', cancelledNo));
    } catch {
      toast.error(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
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
  // Only unpaid and credit invoices are owed; a fully returned ('refunded') invoice owes nothing.
  const outstandingAmount = activeInvoices.filter(inv => inv.status === 'pending' || inv.status === 'credit').reduce((sum, inv) => sum + (inv.total || 0), 0);
  const collectedRatio = totalRevenue > 0 ? paidAmount / totalRevenue : null;
  const statusTabs: { id: 'ALL' | 'PAID' | 'PENDING' | 'CREDIT'; label: string; count: number; activeText: string }[] = [
    { id: 'ALL', label: isAr ? 'الكل' : 'All', count: invoices.length, activeText: 'text-foreground' },
    { id: 'PAID', label: isAr ? 'مسددة' : 'Paid', count: paidCount, activeText: 'text-emerald-600 dark:text-emerald-400' },
    { id: 'PENDING', label: isAr ? 'معلقة' : 'Pending', count: pendingCount, activeText: 'text-amber-600 dark:text-amber-400' },
    { id: 'CREDIT', label: isAr ? 'آجل / ذمم' : 'Credit', count: creditCount, activeText: 'text-amber-600 dark:text-amber-400' },
  ];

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
      {/* Page header (title, shift), then total and collection beside the status tiles */}
      <PageHero
        className="mb-5"
        icon={FileText}
        title={isAr ? 'فواتير المبيعات' : 'Sales Invoices'}
        subtitle={isAr ? 'سجل العمليات المفوترة، التحصيل النقدي، وإدارة الذمم المدينة' : 'Issued invoices register, cash receipts, and customer receivables'}
        actions={
          <>
            {hasPermission('sales.invoices.create') && (
              <button type="button" className={heroPrimaryButton} onClick={handleCreateClick}>
                <Plus size={15} />
                <span>{isAr ? 'إنشاء فاتورة جديدة' : 'New Invoice'}</span>
              </button>
            )}
            {isShiftActive && activeShift ? (
              <span className="inline-flex h-9 items-center gap-1.5 rounded-xl bg-emerald-500/10 px-3 text-xs font-semibold text-emerald-700 ring-1 ring-inset ring-emerald-500/25 dark:text-emerald-300">
                <Unlock size={13} />
                <span>{gt('activeShiftLinkedBadge').replace('{shiftId}', formatActiveShiftLabel(activeShift))}</span>
              </span>
            ) : (
              <span className="inline-flex h-9 items-center gap-1.5 rounded-xl bg-amber-500/10 px-3 text-xs font-semibold text-amber-800 ring-1 ring-inset ring-amber-500/30 dark:text-amber-200">
                <Lock size={13} />
                <span>{gt('noActiveShiftBadge')}</span>
              </span>
            )}
          </>
        }
      />

      <div className="mb-4 grid grid-cols-1 gap-3 md:grid-cols-2 xl:grid-cols-12">
        <LeadPanel className="md:col-span-2 xl:col-span-6">
          <div className="mt-auto space-y-4">
            <div>
              <span className="text-xs font-semibold text-indigo-100">{isAr ? 'إجمالي المبيعات المفوترة' : 'Total Revenue'}</span>
              <div className="mt-1.5 flex flex-wrap items-end gap-x-3 gap-y-2">
                <span dir="ltr" className="text-[2rem] font-black leading-none tracking-[-0.04em] tabular-nums sm:text-[2.5rem]">
                  {formatMoney(totalRevenue)}
                </span>
                <span className="mb-1 inline-flex items-center gap-1.5 rounded-full bg-white/15 px-2.5 py-1 text-[11px] font-semibold ring-1 ring-inset ring-white/20">
                  <Layers size={12} />
                  <bdi dir="ltr">{formatLatinNumber(invoices.length)}</bdi>
                  <span>{isAr ? 'عملية' : 'total'}</span>
                </span>
              </div>
            </div>

            {/* Collection: share of invoiced value already paid. Width is capped for geometry only; the label prints the true ratio. */}
            <div className="space-y-2">
              <div className="flex items-center justify-between text-[11px] font-semibold text-indigo-100">
                <span>{sv('collectionRate')}</span>
                <span dir="ltr" className="text-xs font-bold text-white tabular-nums">
                  {collectedRatio === null ? '—' : formatLatinPercent(collectedRatio * 100, 0)}
                </span>
              </div>
              <div className="flex h-2 w-full overflow-hidden rounded-full bg-white/15" aria-hidden>
                <span
                  className="h-full rounded-full bg-white transition-[width] duration-500 ease-out-quint"
                  style={{ width: `${collectedRatio === null ? 0 : Math.min(Math.max(collectedRatio, 0), 1) * 100}%` }}
                />
              </div>
              <div className="flex flex-wrap items-center justify-between gap-2 text-[11px] font-medium text-indigo-100">
                <span className="inline-flex items-center gap-1.5">
                  <span className="h-2 w-2 rounded-full bg-white" aria-hidden />
                  <bdi dir="ltr" className="font-bold text-white">{formatMoney(paidAmount)}</bdi>
                  <span>{isAr ? 'متحصلات' : 'collected'}</span>
                </span>
                <span className="inline-flex items-center gap-1.5">
                  <span className="h-2 w-2 rounded-full bg-white/30" aria-hidden />
                  <bdi dir="ltr" className="font-bold text-white">{formatMoney(outstandingAmount)}</bdi>
                  <span>{isAr ? 'مستحقات معلقة' : 'due'}</span>
                </span>
              </div>
            </div>
          </div>
        </LeadPanel>

        <KpiCard
          className="xl:col-span-3"
          icon={CheckCircle2}
          tone="emerald"
          label={isAr ? 'فواتير مسددة بالكامل' : 'Paid Invoices'}
          value={formatLatinNumber(paidCount)}
          unit={isAr ? 'فاتورة' : 'invoices'}
          valueClassName="text-emerald-600 dark:text-emerald-400"
          selected={statusFilter === 'PAID'}
          onClick={() => setStatusFilter(statusFilter === 'PAID' ? 'ALL' : 'PAID')}
          footer={<span><bdi dir="ltr">{formatMoney(paidAmount)}</bdi> {isAr ? 'متحصلات' : 'collected'}</span>}
        />

        <KpiCard
          className="xl:col-span-3"
          icon={Clock}
          tone="amber"
          label={isAr ? 'فواتير آجلة وذمم' : 'Pending Receivables'}
          value={formatLatinNumber(pendingCount + creditCount)}
          unit={isAr ? 'فاتورة' : 'invoices'}
          valueClassName="text-amber-600 dark:text-amber-400"
          selected={statusFilter === 'CREDIT'}
          onClick={() => setStatusFilter(statusFilter === 'CREDIT' ? 'ALL' : 'CREDIT')}
          footer={<span><bdi dir="ltr">{formatMoney(outstandingAmount)}</bdi> {isAr ? 'مستحقات معلقة' : 'due'}</span>}
        />
      </div>

      {/* Filter & Search Panel */}
      <div className="inventory-filter-panel mb-4 rounded-2xl border border-border bg-muted/60 p-3 shadow-2xs dark:bg-muted/50">
        <div className="inventory-search-row flex flex-wrap items-center justify-between gap-3">
          <div className="inventory-search-input-box relative flex-1 min-w-[280px]">
            <Search size={16} className="absolute start-3 top-1/2 -translate-y-1/2 text-muted-foreground pointer-events-none" />
            <input 
              type="text" 
              className="h-10 w-full rounded-xl border border-border/80 bg-background ps-9 pe-8 text-sm text-foreground focus:outline-none focus:border-primary focus:ring-1 focus:ring-primary shadow-xs"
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

          {/* Status filter: one sliding pill marks the active status */}
          <LayoutGroup id="sales-invoices-status">
            <div
              role="radiogroup"
              aria-label={sv('statusFilterLabel')}
              className="flex items-center gap-1 overflow-x-auto rounded-2xl border border-border/60 bg-muted/60 p-1 [scrollbar-width:none] [&::-webkit-scrollbar]:hidden"
            >
              {statusTabs.map(tab => {
                const active = statusFilter === tab.id;
                return (
                  <button
                    key={tab.id}
                    type="button"
                    role="radio"
                    aria-checked={active}
                    onClick={() => setStatusFilter(tab.id)}
                    className={cn(
                      'relative inline-flex h-8 shrink-0 cursor-pointer items-center gap-1.5 rounded-xl border-0 bg-transparent px-3 text-xs font-semibold transition-colors duration-150',
                      active ? tab.activeText : 'text-muted-foreground hover:text-foreground'
                    )}
                  >
                    {active && (
                      <motion.span
                        layoutId="sales-invoices-status-pill"
                        transition={glideSpring}
                        className="absolute inset-0 -z-0 rounded-xl bg-card shadow-xs ring-1 ring-border/60"
                      />
                    )}
                    <span className="relative">{tab.label}</span>
                    <span className="relative rounded-full bg-foreground/5 px-1.5 text-[10px] font-bold tabular-nums dark:bg-white/10">
                      {formatLatinNumber(tab.count)}
                    </span>
                  </button>
                );
              })}
            </div>
          </LayoutGroup>
        </div>
      </div>

      {/* Invoices Master Table */}
      <div className="inventory-table-card overflow-hidden rounded-2xl border border-border bg-card shadow-2xs">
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
                  const isRefunded = inv.status === 'refunded';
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
                          ) : !isRefunded && (
                            /* A fully returned invoice owes nothing: the full-return badge alone describes it */
                            <span className={`inline-flex items-center gap-1.5 px-2.5 py-0.5 rounded-full text-xs font-semibold ${
                              isPaid
                                ? 'bg-emerald-500/15 text-emerald-700 dark:text-emerald-300 border border-emerald-500/30'
                                : isCredit
                                ? 'bg-amber-500/15 text-amber-700 dark:text-amber-300 border border-amber-500/30'
                                : 'bg-destructive/15 text-destructive border border-destructive/30'
                            }`}>
                              <span className={`w-1.5 h-1.5 rounded-full ${isPaid ? 'bg-emerald-500' : 'bg-amber-500'}`} />
                              <span>
                                {getTranslation(lang, isPaid
                                  ? 'invoices.paymentStatusPaid'
                                  : isCredit
                                    ? 'invoices.paymentStatusCredit'
                                    : 'invoices.paymentStatusPending')}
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
                          {(inv.returnStatus === 'FULL_RETURN' || isRefunded) && (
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
                    if (item.requiresSerialNumber) {
                      const picked = returnSerials[item.itemId] || [];
                      const soldSerials = item.soldSerialNumbers || [];
                      return (
                        <div key={item.itemId} className="p-3 space-y-2">
                          <div className="flex items-center justify-between gap-3">
                            <div className="min-w-0 flex-1">
                              <p className="text-sm font-semibold m-0 truncate">{item.productName}</p>
                              <p className="text-xs text-muted-foreground m-0 mt-0.5 tabular-nums">
                                {getTranslation(lang, 'invoices.soldQtyLabel')}: {item.soldQty} • {getTranslation(lang, 'invoices.returnedQtyLabel')}: {item.alreadyReturnedQty} • {getTranslation(lang, 'invoices.remainingQtyLabel')}: {item.remainingReturnableQty}
                              </p>
                            </div>
                            <span className="w-8 text-center text-sm font-bold tabular-nums shrink-0">{picked.length}</span>
                          </div>
                          {item.remainingReturnableQty > 0 && soldSerials.length === 0 ? (
                            <p className="text-xs text-destructive m-0">{getTranslation(lang, 'invoices.returnSerialsUnavailable')}</p>
                          ) : item.remainingReturnableQty > 0 ? (
                            <div className="space-y-1">
                              <p className="text-xs text-muted-foreground m-0">{getTranslation(lang, 'invoices.returnPickSerials')}</p>
                              <div className="flex flex-wrap gap-1.5" dir="ltr">
                                {soldSerials.map((sn) => {
                                  const isPicked = picked.includes(sn);
                                  return (
                                    <button
                                      key={sn}
                                      type="button"
                                      aria-pressed={isPicked}
                                      onClick={() => toggleReturnSerial(item, sn)}
                                      disabled={!isPicked && picked.length >= item.remainingReturnableQty}
                                      className={`px-2 py-0.5 rounded-md text-xs font-mono font-semibold border transition-colors disabled:opacity-50 disabled:cursor-not-allowed ${
                                        isPicked
                                          ? 'bg-primary text-primary-foreground border-primary'
                                          : 'bg-muted/50 text-foreground border-border hover:bg-muted'
                                      }`}
                                    >
                                      {sn}
                                    </button>
                                  );
                                })}
                              </div>
                            </div>
                          ) : null}
                        </div>
                      );
                    }
                    const qty = returnQuantities[item.itemId] || 0;
                    return (
                      <div key={item.itemId} className="flex items-center justify-between gap-3 p-3">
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
                                [item.itemId]: Math.max(0, (prev[item.itemId] || 0) - 1),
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
                                [item.itemId]: Math.min(item.remainingReturnableQty, (prev[item.itemId] || 0) + 1),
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

                <p className="text-xs text-muted-foreground m-0 rounded-lg border border-border bg-muted/40 px-3 py-2">
                  {refundDestinationHint(returnModalInvoice)}
                </p>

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
