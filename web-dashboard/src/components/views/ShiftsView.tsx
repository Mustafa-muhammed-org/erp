import React, { useState, useEffect, useMemo } from 'react';
import { 
  Clock, 
  DollarSign, 
  Lock, 
  Unlock,
  Printer, 
  CheckCircle2, 
  AlertTriangle, 
  Receipt, 
  CreditCard, 
  Banknote, 
  UserCheck, 
  Plus,
  X,
  Smartphone,
  Check,
  User,
  Calculator,
  Coins,
  RotateCcw,
  Calendar,
  Hourglass,
  Timer,
  ChevronDown,
  ChevronUp,
  Eye,
  ArrowUpRight,
  ArrowDownRight,
  ShieldCheck,
  RefreshCw,
  FileText
} from '@/components/shared/icons';
import { useSettings } from '../../context/settings-context';
import { useBranch } from '../../context/BranchContext';
import { BranchRequiredNotice } from '../layout/BranchRequiredNotice';
import { DialogPortal, DialogOverlay, DialogContent } from '../ui/dialog';
import { SalesInvoice } from '../../types/warehouse';
import { getTranslation } from '../../lib/i18n';
import {
  closeShiftOnServer,
  fetchShiftHistoryFromServer,
  formatShiftClockTime12h,
  fetchShiftSummaryFromServer,
  isShiftAuthError,
  resolveShiftErrorMessage
} from '../../services/shiftService';
import { ServerShiftRecordDto, ShiftBreakdownSummaryDto, ShiftConfigurationDto } from '../../types/shifts';
import { useActiveShift } from '../../services/activeShiftStore';
import ReconcileShiftModal from '../shifts/ReconcileShiftModal';
import { toast } from 'sonner';
import InvoiceDetailsModal from '../modals/InvoiceDetailsModal';
import { 
  formatMovementDate,
  formatShiftDateTime,
  calculateShiftDuration
} from '../../utils/dateFormatter';

import { UserProfile } from '../../types/rbac';
import OpenShiftModal from '../modals/OpenShiftModal';
import { getCurrencyDecimals } from '../../lib/currencyUtils';

export const IQD_DENOMINATIONS = [
  { value: 50000, labelAr: '50,000 د.ع', labelEn: '50,000 IQD', nameAr: 'خمسون ألف دينار', color: '#16a34a' },
  { value: 25000, labelAr: '25,000 د.ع', labelEn: '25,000 IQD', nameAr: 'خمسة وعشرون ألف دينار', color: '#dc2626' },
  { value: 10000, labelAr: '10,000 د.ع', labelEn: '10,000 IQD', nameAr: 'عشرة آلاف دينار', color: '#2563eb' },
  { value: 5000,  labelAr: '5,000 د.ع',  labelEn: '5,000 IQD',  nameAr: 'خمسة آلاف دينار', color: '#9333ea' },
  { value: 1000,  labelAr: '1,000 د.ع',  labelEn: '1,000 IQD',  nameAr: 'ألف دينار', color: '#d97706' },
  { value: 500,   labelAr: '500 د.ع',    labelEn: '500 IQD',    nameAr: 'خمسمائة دينار', color: '#0891b2' },
  { value: 250,   labelAr: '250 د.ع',    labelEn: '250 IQD',    nameAr: 'مائتان وخمسون دينار', color: '#4b5563' },
];

interface ShiftsViewProps {
  lang: 'en' | 'ar';
  currentUser?: UserProfile | null;
}

type ShiftMovementRow = {
  key: string;
  kind: 'INVOICE' | 'REPAIR' | 'INSTALLMENT' | 'EXPENSE';
  /** ui.shiftBreakdown key of the row's type label. */
  typeKey: string;
  /** IN adds to the drawer, OUT takes from it. */
  direction: 'IN' | 'OUT';
  reference: string;
  timestamp: string;
  paymentMethodKey: string;
  amount: number;
  cashierOrUser: string;
  note?: string;
  invoiceObj?: SalesInvoice;
};

function mapPaymentKey(rawMethod: string): string {
  const m = rawMethod.toUpperCase();
  if (m === 'CARD' || m === 'CREDIT_CARD') return 'methodCard';
  if (m === 'ZAIN_CASH') return 'methodZainCash';
  if (m === 'QI_CARD') return 'methodQiCard';
  if (m === 'BANK_TRANSFER') return 'methodBankTransfer';
  if (m === 'INSTALLMENT') return 'methodInstallment';
  return 'methodCash';
}

function normalizeMethodCode(rawMethod: string): SalesInvoice['paymentMethod'] {
  const m = rawMethod.toUpperCase();
  if (m === 'CARD' || m === 'CREDIT_CARD') return 'card';
  if (m === 'ZAIN_CASH') return 'zain_cash';
  if (m === 'QI_CARD') return 'qi_card';
  if (m === 'BANK_TRANSFER') return 'bank_transfer';
  if (m === 'INSTALLMENT') return 'installment';
  return 'cash';
}

export default function ShiftsView({ lang, currentUser }: ShiftsViewProps) {
  const isAr = lang === 'ar';
  const { settings, formatMoney, currencySymbol } = useSettings();
  const { activeBranchId, isAllBranchesMode } = useBranch();
  const isIraqTenant = (settings.tenantCountryCode === 'IQ');
  const baseCurrencyCode = settings?.baseCurrency || (isIraqTenant ? 'IQD' : 'USD');
  const isIqd = (baseCurrencyCode === 'IQD');
  const decimals = getCurrencyDecimals(baseCurrencyCode);
  const effectiveCurrencySymbol = currencySymbol || (isIqd ? (isAr ? 'د.ع' : 'IQD') : '$');

  const formatShiftMoney = (val: number) => {
    return formatMoney(val);
  };

  const tr = (subKey: string, fallback?: string) =>
    getTranslation(lang, `ui.shiftBreakdown.${subKey}`, fallback);

  // Permission & Role Check
  const hasShiftPermission = currentUser ? (
    currentUser.role === 'SuperAdmin' || 
    currentUser.role === 'BranchManager' || 
    currentUser.role === 'Cashier' ||
    (currentUser.permissions && currentUser.permissions.includes('shifts.manage')) || 
    (currentUser.permissions && currentUser.permissions.includes('pos.terminal.access'))
  ) : true;

  const isManagerOrAdmin = currentUser ? (
    currentUser.role === 'SuperAdmin' || currentUser.role === 'BranchManager'
  ) : false;

  // The current shift comes only from the server (GET /api/pos/shifts/current) through the shared store.
  const shiftState = useActiveShift();
  const activeShift = shiftState.activeShift;
  const shiftConfig: ShiftConfigurationDto | null = shiftState.status === 'ready' ? shiftState.data.configuration : null;
  const shiftBlockReason = shiftState.status === 'ready' ? (shiftState.data.blockReasonCode ?? null) : null;
  const refreshShift = shiftState.refresh;
  // Until the server answers, nothing is claimed about the shift: no 'no shift open' card, no open button.
  const isShiftStatusKnown = shiftState.status === 'ready';

  // Closed shifts (Z-reports) of the active branch, from the server only.
  const [pastShifts, setPastShifts] = useState<ServerShiftRecordDto[]>([]);
  const [historyError, setHistoryError] = useState<unknown>(null);
  const [historyRevision, setHistoryRevision] = useState(0);

  const [isOpenShiftModalOpen, setIsOpenShiftModalOpen] = useState(false);

  // Close Shift Verification State
  const [countedCash, setCountedCash] = useState<string>('0');
  const [showCloseShiftModal, setShowCloseShiftModal] = useState<boolean>(false);
  const [showZReportModal, setShowZReportModal] = useState<boolean>(false);
  const [currentZReport, setCurrentZReport] = useState<ServerShiftRecordDto | null>(null);
  const [reconcilingShift, setReconcilingShift] = useState<ServerShiftRecordDto | null>(null);
  const [closeError, setCloseError] = useState('');
  const [isClosingShift, setIsClosingShift] = useState(false);

  // Active Shift Breakdown: totals and movements of the open shift, computed by the server.
  const [isBreakdownOpen, setIsBreakdownOpen] = useState<boolean>(true);
  const [breakdownTab, setBreakdownTab] = useState<'ALL' | 'INVOICES' | 'EXPENSES'>('ALL');
  const [selectedBreakdownInvoice, setSelectedBreakdownInvoice] = useState<SalesInvoice | null>(null);
  const [summary, setSummary] = useState<ShiftBreakdownSummaryDto | null>(null);
  const [summaryError, setSummaryError] = useState('');
  const [summaryRevision, setSummaryRevision] = useState(0);


  // Iraqi Denominations Banknote Counter State
  const [showDenomCalculator, setShowDenomCalculator] = useState<boolean>(false);
  const [denomCounts, setDenomCounts] = useState<Record<number, number>>({
    50000: 0,
    25000: 0,
    10000: 0,
    5000: 0,
    1000: 0,
    500: 0,
    250: 0
  });


  useEffect(() => {
    setPastShifts([]);
    setHistoryError(null);
    if (isAllBranchesMode) return;
    let cancelled = false;
    fetchShiftHistoryFromServer(1, 50).then(
      rows => {
        if (!cancelled) setPastShifts(rows);
      },
      (err: unknown) => {
        if (!cancelled) setHistoryError(err);
      }
    );
    return () => {
      cancelled = true;
    };
  }, [activeBranchId, isAllBranchesMode, historyRevision]);

  const activeShiftId = activeShift?.id ?? null;

  // A different shift (or none): drop the previous shift's totals at once.
  useEffect(() => {
    setSummary(null);
    setSummaryError('');
  }, [activeShiftId]);

  // Reload the totals whenever the store reloads the shift (sale, expense, focus) or on refresh.
  useEffect(() => {
    if (!activeShift || isAllBranchesMode) return;
    const controller = new AbortController();
    fetchShiftSummaryFromServer(activeShift.id, controller.signal).then(
      data => {
        if (controller.signal.aborted) return;
        setSummary(data);
        setSummaryError('');
      },
      (err: unknown) => {
        if (controller.signal.aborted) return;
        setSummary(null);
        setSummaryError(resolveShiftErrorMessage(lang, err, 'shifts.errors.summaryLoadFailed'));
      }
    );
    return () => {
      controller.abort();
    };
  }, [activeShift, isAllBranchesMode, summaryRevision, lang]);

  const refreshAll = () => {
    void refreshShift();
    setHistoryRevision(prev => prev + 1);
    setSummaryRevision(prev => prev + 1);
  };

  const serverErrorSource: unknown = shiftState.status === 'error' ? shiftState.error : historyError;
  const serverError = serverErrorSource ? resolveShiftErrorMessage(lang, serverErrorSource, 'shifts.errors.loadFailed') : '';
  const isServerAuthError = serverErrorSource ? isShiftAuthError(serverErrorSource) : false;

  const shiftMovements = useMemo<ShiftMovementRow[]>(() => {
    if (!activeShift || !summary) return [];

    const invoiceRows: ShiftMovementRow[] = summary.invoices.map(inv => {
      const previewInvoice: SalesInvoice = {
        id: String(inv.id),
        invoiceNo: inv.invoiceNumber,
        customerName: tr('typePosSale'),
        warehouseName: activeShift.terminalId,
        shiftId: activeShift.id,
        sourceModule: 'POS',
        dispenseMode: inv.dispenseMode === 'WAREHOUSE_DISPATCH' ? 'WAREHOUSE_DISPATCH' : 'IN_STORE',
        itemsCount: inv.itemsCount,
        subtotal: inv.totalAmount,
        tax: 0,
        discount: 0,
        total: inv.totalAmount,
        paymentMethod: normalizeMethodCode(inv.paymentMethod),
        status: 'paid',
        date: inv.createdAt,
        createdAt: inv.createdAt,
        operator: inv.cashierName,
        items: []
      };
      return {
        key: `inv-${inv.id}`,
        kind: 'INVOICE',
        typeKey: 'typePosSale',
        direction: 'IN',
        reference: inv.invoiceNumber,
        timestamp: inv.createdAt,
        paymentMethodKey: mapPaymentKey(inv.paymentMethod),
        amount: inv.totalAmount,
        cashierOrUser: inv.cashierName,
        invoiceObj: previewInvoice
      };
    });

    const repairRows: ShiftMovementRow[] = summary.repairs.map(rep => ({
      key: `rep-${rep.id}`,
      kind: 'REPAIR',
      typeKey: 'typeRepair',
      direction: 'IN',
      reference: rep.ticketNumber,
      timestamp: rep.deliveredAt || '',
      paymentMethodKey: mapPaymentKey(rep.paymentMethod),
      amount: rep.totalAmount,
      cashierOrUser: '—'
    }));

    const installmentRows: ShiftMovementRow[] = summary.installmentReceipts.map((rec, index) => ({
      key: `ins-${rec.kind}-${rec.referenceNumber}-${index}`,
      kind: 'INSTALLMENT',
      typeKey: rec.kind === 'DOWN_PAYMENT' ? 'typeInstallmentDownPayment' : 'typeInstallmentCollection',
      direction: 'IN',
      reference: rec.referenceNumber,
      timestamp: rec.createdAt,
      paymentMethodKey: 'methodCash',
      amount: rec.amount,
      cashierOrUser: '—',
      note: rec.partyName || undefined
    }));

    const expenseRows: ShiftMovementRow[] = summary.expenses.map(exp => {
      const expIdStr = String(exp.id);
      return {
        key: `exp-${expIdStr}`,
        kind: 'EXPENSE',
        typeKey: 'typeExpense',
        direction: 'OUT',
        reference: `EXP-${expIdStr.slice(0, 6).toUpperCase()}`,
        timestamp: exp.createdAt,
        paymentMethodKey: 'typeExpense',
        amount: exp.amount,
        cashierOrUser: exp.createdBy || '—',
        note: exp.notes ? `${exp.categoryName} — ${exp.notes}` : exp.categoryName
      };
    });

    return [...invoiceRows, ...repairRows, ...installmentRows, ...expenseRows].sort((x, y) => {
      const tx = new Date(x.timestamp).getTime() || 0;
      const ty = new Date(y.timestamp).getTime() || 0;
      return ty - tx;
    });
  }, [activeShift, summary, lang]);

  const invoiceMovementsCount = summary ? summary.invoices.length : 0;
  const expenseMovementsCount = summary ? summary.expenses.length : 0;

  const filteredShiftMovements = useMemo(() => {
    if (breakdownTab === 'INVOICES') {
      return shiftMovements.filter(m => m.kind === 'INVOICE');
    }
    if (breakdownTab === 'EXPENSES') {
      return shiftMovements.filter(m => m.kind === 'EXPENSE');
    }
    return shiftMovements;
  }, [shiftMovements, breakdownTab]);

  /** A summary amount for display, or a dash while the server summary is not loaded. */
  const summaryAmount = (pick: (s: ShiftBreakdownSummaryDto) => number, sign: '' | '+' | '-' = '') =>
    summary ? `${sign}${formatShiftMoney(pick(summary))}` : '—';

  // Counted cash is validated, never defaulted: an empty or invalid entry cannot close the shift.
  const countedNum = Number(countedCash);
  const isCountedCashValid = countedCash.trim() !== '' && Number.isFinite(countedNum) && countedNum >= 0;
  const discrepancy = summary && isCountedCashValid ? countedNum - summary.expectedCash : null;
  const handleDenomChange = (val: number, count: number) => {
    const safeCount = Math.max(0, Math.floor(count) || 0);
    const updated = { ...denomCounts, [val]: safeCount };
    setDenomCounts(updated);
    const total = Object.entries(updated).reduce((sum, [dVal, cnt]) => sum + (Number(dVal) * cnt), 0);
    setCountedCash(total.toString());
  };

  const handleResetDenomCounts = () => {
    setDenomCounts({
      50000: 0,
      25000: 0,
      10000: 0,
      5000: 0,
      1000: 0,
      500: 0,
      250: 0
    });
    setCountedCash('0');
  };

  const handleMatchExpected = () => {
    if (!summary) return;
    const expected = summary.expectedCash;
    if (isIqd) {
      let remaining = expected;
      const newCounts: Record<number, number> = {
        50000: 0, 25000: 0, 10000: 0, 5000: 0, 1000: 0, 500: 0, 250: 0
      };
      for (const item of IQD_DENOMINATIONS) {
        if (remaining >= item.value) {
          const count = Math.floor(remaining / item.value);
          newCounts[item.value] = count;
          remaining = remaining % item.value;
        }
      }
      setDenomCounts(newCounts);
    }
    setCountedCash(String(expected));
  };

  const openCloseShiftDialog = () => {
    if (!summary) return;
    setCountedCash(String(summary.expectedCash));
    setCloseError('');
    setShowCloseShiftModal(true);
  };

  // Close the shift on the server; the server computes expected cash and the variance.
  const handleConfirmCloseShift = async () => {
    if (!activeShift || isClosingShift) return;
    if (!isCountedCashValid) {
      setCloseError(getTranslation(lang, 'shifts.errors.invalidCountedCash'));
      return;
    }

    setIsClosingShift(true);
    setCloseError('');
    try {
      const closedDto = await closeShiftOnServer({
        shiftId: activeShift.id,
        actualCash: countedNum
      });
      setCurrentZReport(closedDto);
      setShowCloseShiftModal(false);
      setShowZReportModal(true);
      setHistoryRevision(prev => prev + 1);
      void refreshShift();
      window.dispatchEvent(new CustomEvent('zilox_audit_logs_updated'));
      toast.success(getTranslation(lang, 'shifts.toasts.closed').replace('{time}', closedDto.endTime));
    } catch (err) {
      const msg = resolveShiftErrorMessage(lang, err, 'shifts.errors.closeFailed');
      setCloseError(msg);
      toast.error(msg);
    } finally {
      setIsClosingShift(false);
    }
  };

  if (isAllBranchesMode) {
    return (
      <div className="view-content-wrapper fade-in" style={{ paddingBottom: '3rem' }}>
        <BranchRequiredNotice lang={lang} />
      </div>
    );
  }

  return (
    <div className="view-content-wrapper fade-in" style={{ paddingBottom: '3rem' }}>
      {/* Module Context Header */}
      <div className="module-header-clean" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '1rem', marginBottom: '1.25rem' }}>
        <div className="module-context-box">
          <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
            <Clock size={20} style={{ color: 'var(--primary)' }} />
            <h2 className="view-title" style={{ margin: 0 }}>
              {isAr ? 'إدارة الورديات وإغلاق الصناديق (Z-Report)' : 'Shift Management & Cash Drawer'}
            </h2>
          </div>
          <p className="view-subtitle" style={{ margin: '4px 0 0' }}>
            {isAr 
              ? 'تسجيل العهد النقدية الافتتاحية، مطابقة مبيعات الكاش والبطاقات، وإصدار تقارير الإغلاق المالي اليومي' 
              : 'Cash drawer floats, tender reconciliations, and fiscal Z-Report closures'}
          </p>
        </div>

        <div className="module-actions-wrap" style={{ display: 'flex', alignItems: 'center', gap: '10px', flexWrap: 'wrap' }}>
          {shiftConfig?.shiftMode === 'Automatic' && (
            <span className="inline-flex items-center gap-1.5 px-3 py-1 rounded-full text-xs font-bold bg-primary/10 text-primary border border-primary/25">
              <Timer size={13} />
              <span>{getTranslation(lang, 'shifts.settings.automaticTitle')}</span>
              <span dir="ltr" className="tabular-nums">
                ({formatShiftClockTime12h(shiftConfig.autoOpenTime)} – {formatShiftClockTime12h(shiftConfig.autoCloseTime)})
              </span>
              {shiftConfig.crossesMidnight && (
                <span className="px-1.5 py-0.5 rounded bg-amber-500/15 text-amber-700 dark:text-amber-300 text-[10px]">
                  {getTranslation(lang, 'shifts.settings.crossesMidnightBadge')}
                </span>
              )}
            </span>
          )}
          <button
            type="button"
            onClick={refreshAll}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg border border-border bg-background hover:bg-muted text-foreground text-xs font-semibold cursor-pointer"
          >
            <RefreshCw size={13} />
            <span>{getTranslation(lang, 'common.actions.refresh')}</span>
          </button>
          {activeShift ? (
            <span style={{
              display: 'inline-flex',
              alignItems: 'center',
              gap: '6px',
              padding: '6px 14px',
              borderRadius: '20px',
              fontSize: '12px',
              fontWeight: 700,
              background: 'rgba(16, 185, 129, 0.15)',
              color: '#059669',
              border: '1px solid rgba(16, 185, 129, 0.3)'
            }}>
              <span style={{ width: '8px', height: '8px', borderRadius: '50%', background: '#10b981' }}></span>
              <span>{isAr ? 'الوردية الحالية: نشطة ومفتوحة' : 'Current Shift: Active'}</span>
            </span>
          ) : isShiftStatusKnown ? (
            <button
              type="button"
              id="open-shift-top-btn"
              onClick={() => setIsOpenShiftModalOpen(true)}
              style={{
                display: 'inline-flex',
                alignItems: 'center',
                gap: '8px',
                padding: '8px 18px',
                borderRadius: '8px',
                background: 'var(--primary, #0284c7)',
                color: '#ffffff',
                border: 'none',
                fontWeight: 700,
                fontSize: '13px',
                cursor: 'pointer',
                boxShadow: '0 4px 12px rgba(2, 132, 199, 0.3)'
              }}
            >
              <Unlock size={16} />
              <span>{shiftConfig?.shiftMode === 'Automatic' ? getTranslation(lang, 'shifts.pos.openEarlyBtn') : (isAr ? 'فتح وردية كاشير جديدة' : 'Open New Shift')}</span>
            </button>
          ) : null}
        </div>
      </div>

      {serverError && (
        <div role="alert" className="mb-4 p-3 rounded-xl border border-destructive/30 bg-destructive/10 text-destructive text-xs font-semibold flex flex-wrap items-center justify-between gap-3">
          <div className="flex items-center gap-2">
            <AlertTriangle size={16} className="shrink-0" />
            <span>{serverError}</span>
          </div>
          <div className="flex items-center gap-2">
            {isServerAuthError && (
              <button
                type="button"
                onClick={() => window.dispatchEvent(new CustomEvent('zilox_require_relogin'))}
                className="px-3 py-1 rounded-lg bg-destructive text-destructive-foreground text-[11px] font-bold cursor-pointer border-0"
              >
                {getTranslation(lang, 'shifts.errors.reloginBtn')}
              </button>
            )}
            <button
              type="button"
              onClick={refreshAll}
              className="px-2.5 py-1 rounded-lg border border-destructive/30 bg-background text-destructive text-[11px] font-bold cursor-pointer"
            >
              {getTranslation(lang, 'common.actions.retry')}
            </button>
          </div>
        </div>
      )}

      {shiftBlockReason === 'ERR_OUTSIDE_SHIFT_HOURS' && !activeShift && (
        <div className="mb-4 p-3 rounded-xl border border-amber-500/30 bg-amber-500/10 text-amber-800 dark:text-amber-300 text-xs font-semibold flex items-center gap-2">
          <Clock size={15} className="shrink-0" />
          <span>{getTranslation(lang, 'errors.ERR.POS.ERR_OUTSIDE_SHIFT_HOURS')}</span>
        </div>
      )}

      {/* ACTIVE SHIFT SECTION */}
      {activeShift ? (
        <div style={{ padding: '24px', borderRadius: '16px', border: '1px solid var(--border)', marginBottom: '24px', background: 'var(--card, #ffffff)', boxShadow: '0 4px 16px rgba(0,0,0,0.04)' }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', borderBottom: '1px solid var(--border)', paddingBottom: '16px', marginBottom: '20px', flexWrap: 'wrap', gap: '12px' }}>
            <div style={{ display: 'flex', alignItems: 'center', gap: '12px' }}>
              <div style={{ width: '42px', height: '42px', borderRadius: '10px', background: 'var(--primary)', display: 'flex', alignItems: 'center', justifyContent: 'center', color: '#fff' }}>
                <UserCheck size={22} />
              </div>
              <div>
                <div style={{ display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
                  <h3 style={{ margin: 0, fontSize: '16px', fontWeight: 700, color: 'var(--foreground)' }}>{activeShift.cashierName}</h3>
                  <span style={{ fontSize: '11px', padding: '2px 8px', borderRadius: '6px', background: 'var(--muted)', border: '1px solid var(--border)', fontFamily: 'monospace', fontWeight: 600 }}>
                    {activeShift.terminalId}
                  </span>
                  <span style={{ fontSize: '11px', padding: '2px 8px', borderRadius: '6px', background: 'var(--badge-emerald-bg)', color: 'var(--badge-emerald-fg)', border: '1px solid var(--badge-emerald-border)', fontWeight: 700 }}>
                    {isAr ? 'وردية نشطة' : 'Active Shift'}
                  </span>
                </div>
                <div style={{ display: 'flex', alignItems: 'center', gap: '14px', marginTop: '6px', flexWrap: 'wrap' }}>
                  <span style={{ fontSize: '12px', color: 'var(--muted-foreground)', display: 'flex', alignItems: 'center', gap: '4px' }}>
                    <Calendar size={13} className="text-primary" />
                    <span>{isAr ? 'تاريخ ووقت الفتح:' : 'Opened at:'}</span>
                    <strong style={{ fontFamily: 'monospace', color: 'var(--foreground)' }}>{activeShift.startTime}</strong>
                  </span>
                  <span style={{ fontSize: '12px', color: 'var(--badge-emerald-fg)', display: 'flex', alignItems: 'center', gap: '4px' }}>
                    <Timer size={13} className="text-emerald-600" />
                    <span>{isAr ? 'المدة المنقضية:' : 'Elapsed:'}</span>
                    <strong style={{ fontWeight: 700 }}>{calculateShiftDuration(activeShift.openedAt || activeShift.startTime, new Date(), isAr)}</strong>
                  </span>
                </div>
              </div>
            </div>

            <button 
              type="button"
              id="open-close-shift-dialog-btn"
              onClick={openCloseShiftDialog}
              disabled={!summary}
              title={summary ? undefined : (summaryError || getTranslation(lang, 'errors.ERR.POS.ERR_SHIFT_STATUS_LOADING'))}
              style={{
                display: 'flex',
                alignItems: 'center',
                gap: '8px',
                padding: '9px 18px',
                borderRadius: '8px',
                background: '#dc2626',
                color: '#ffffff',
                border: 'none',
                fontWeight: 700,
                fontSize: '13px',
                cursor: summary ? 'pointer' : 'not-allowed',
                opacity: summary ? 1 : 0.6,
                boxShadow: '0 4px 12px rgba(220, 38, 38, 0.25)'
              }}
            >
              <Lock size={16} />
              <span>{isAr ? 'إغلاق الوردية وتوليد Z-Report' : 'Close Shift & Z-Report'}</span>
            </button>
          </div>

          {/* Live Shift Metrics Grid */}
          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(180px, 1fr))', gap: '14px', marginBottom: '16px' }}>
            <div style={{ background: 'var(--muted, #f8fafc)', border: '1px solid var(--border)', padding: '14px', borderRadius: '10px' }}>
              <span style={{ fontSize: '12px', color: '#64748b', fontWeight: 600 }}>{isAr ? 'العهدة الافتتاحية (Float):' : 'Opening Float:'}</span>
              <h4 style={{ margin: '6px 0 0', fontSize: '20px', fontWeight: 800, color: 'var(--foreground)', fontFamily: 'monospace' }}>
                {formatShiftMoney(activeShift.openingFloat)}
              </h4>
            </div>

            <div style={{ background: 'var(--muted, #f8fafc)', border: '1px solid var(--border)', padding: '14px', borderRadius: '10px' }}>
              <span style={{ fontSize: '12px', color: '#64748b', fontWeight: 600 }}>{isAr ? 'المبيعات النقدية (Cash):' : 'Cash Sales:'}</span>
              <h4 style={{ margin: '6px 0 0', fontSize: '20px', fontWeight: 800, color: '#059669', fontFamily: 'monospace' }}>
                {summaryAmount(x => x.cashSales, '+')}
              </h4>
            </div>

            <div style={{ background: 'var(--muted, #f8fafc)', border: '1px solid var(--border)', padding: '14px', borderRadius: '10px' }}>
              <span style={{ fontSize: '12px', color: '#64748b', fontWeight: 600 }}>{isAr ? 'مبيعات البطاقات (Card):' : 'Card Payments:'}</span>
              <h4 style={{ margin: '6px 0 0', fontSize: '20px', fontWeight: 800, color: 'var(--primary)', fontFamily: 'monospace' }}>
                {summaryAmount(x => x.cardSales, '+')}
              </h4>
            </div>

            {/* Regional Iraqi Tenders */}
            {isIraqTenant && (
              <div style={{ background: 'rgba(219, 39, 119, 0.08)', border: '1px solid rgba(219, 39, 119, 0.25)', padding: '14px', borderRadius: '10px' }}>
                <span style={{ fontSize: '12px', color: '#be185d', fontWeight: 700 }}>{isAr ? 'محفظة زين كاش:' : 'ZainCash:'}</span>
                <h4 style={{ margin: '6px 0 0', fontSize: '20px', fontWeight: 800, color: '#9d174d', fontFamily: 'monospace' }}>
                  {summaryAmount(x => x.zainCashSales, '+')}
                </h4>
              </div>
            )}

            {isIraqTenant && (
              <div style={{ background: 'rgba(217, 119, 6, 0.08)', border: '1px solid rgba(217, 119, 6, 0.25)', padding: '14px', borderRadius: '10px' }}>
                <span style={{ fontSize: '12px', color: '#b45309', fontWeight: 700 }}>{isAr ? 'مدفوعات كي كارد:' : 'Qi Card:'}</span>
                <h4 style={{ margin: '6px 0 0', fontSize: '20px', fontWeight: 800, color: '#92400e', fontFamily: 'monospace' }}>
                  {summaryAmount(x => x.qiCardSales, '+')}
                </h4>
              </div>
            )}

            {summary && summary.installmentDownPayments > 0 && (
              <div className="rounded-[10px] border border-primary/25 bg-primary/5 p-3.5">
                <span className="text-xs font-bold text-primary">{tr('installmentDownPaymentsLabel')}</span>
                <h4 className="mt-1.5 mb-0 font-mono text-xl font-extrabold text-foreground">
                  +{formatShiftMoney(summary.installmentDownPayments)}
                </h4>
              </div>
            )}

            {summary && summary.installmentCollections > 0 && (
              <div className="rounded-[10px] border border-primary/25 bg-primary/5 p-3.5">
                <span className="text-xs font-bold text-primary">{tr('installmentCollectionsLabel')}</span>
                <h4 className="mt-1.5 mb-0 font-mono text-xl font-extrabold text-foreground">
                  +{formatShiftMoney(summary.installmentCollections)}
                </h4>
              </div>
            )}

            {summary && summary.pettyExpenses > 0 && (
              <div style={{ background: 'rgba(239, 68, 68, 0.08)', border: '1px solid rgba(239, 68, 68, 0.25)', padding: '14px', borderRadius: '10px' }}>
                <span style={{ fontSize: '12px', color: '#dc2626', fontWeight: 700 }}>{isAr ? 'مصروفات نثرية مسجلة:' : 'Petty Expenses:'}</span>
                <h4 style={{ margin: '6px 0 0', fontSize: '20px', fontWeight: 800, color: '#dc2626', fontFamily: 'monospace' }}>
                  -{formatShiftMoney(summary.pettyExpenses)}
                </h4>
              </div>
            )}

            <div style={{ background: 'rgba(2, 132, 199, 0.08)', border: '1px solid rgba(2, 132, 199, 0.25)', padding: '14px', borderRadius: '10px' }}>
              <span style={{ fontSize: '12px', color: '#0369a1', fontWeight: 700 }}>{isAr ? 'النقد الدفتري المتوقع بالدرج:' : 'Expected in Drawer:'}</span>
              <h4 style={{ margin: '6px 0 0', fontSize: '20px', fontWeight: 800, color: 'var(--primary)', fontFamily: 'monospace' }}>
                {summaryAmount(x => x.expectedCash)}
              </h4>
            </div>
          </div>

          {/* Shift Invoices & Cash Movements Breakdown Section */}
          <div className="rounded-xl border border-border bg-muted/20 overflow-hidden">
            <div className="px-4 py-3.5 border-b border-border/80 bg-muted/40 flex flex-wrap items-center justify-between gap-3">
              <div className="flex items-start gap-2.5">
                <div className="w-8 h-8 rounded-lg bg-primary/10 text-primary flex items-center justify-center shrink-0 mt-0.5">
                  <Receipt size={16} />
                </div>
                <div>
                  <div className="flex flex-wrap items-center gap-2">
                    <h4 className="text-sm font-bold text-foreground m-0">
                      {tr('sectionTitle')}
                    </h4>
                    <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-semibold bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border border-emerald-500/20">
                      <ShieldCheck size={12} />
                      <span>{tr('strictIsolationBadge')}</span>
                    </span>
                    {summary && (
                      <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-semibold bg-primary/10 text-primary border border-primary/20">
                        <span>{tr('liveDbSyncLabel')}</span>
                      </span>
                    )}
                  </div>
                  <p className="text-xs text-muted-foreground mt-0.5 mb-0">
                    {tr('sectionSubtitle')}
                  </p>
                  {summaryError && (
                    <p role="alert" className="mt-1.5 mb-0 flex items-center gap-1.5 text-xs font-semibold text-destructive">
                      <AlertTriangle size={13} className="shrink-0" />
                      <span>{summaryError}</span>
                    </p>
                  )}
                </div>
              </div>

              <div className="flex flex-wrap items-center gap-2">
                <div className="inline-flex rounded-lg border border-border bg-background p-0.5">
                  <button
                    type="button"
                    onClick={() => setBreakdownTab('ALL')}
                    className={`px-2.5 py-1 rounded-md text-xs font-semibold transition-colors cursor-pointer ${
                      breakdownTab === 'ALL'
                        ? 'bg-primary text-primary-foreground shadow-xs'
                        : 'text-muted-foreground hover:text-foreground'
                    }`}
                  >
                    {tr('allTab')} ({shiftMovements.length})
                  </button>
                  <button
                    type="button"
                    onClick={() => setBreakdownTab('INVOICES')}
                    className={`px-2.5 py-1 rounded-md text-xs font-semibold transition-colors cursor-pointer ${
                      breakdownTab === 'INVOICES'
                        ? 'bg-primary text-primary-foreground shadow-xs'
                        : 'text-muted-foreground hover:text-foreground'
                    }`}
                  >
                    {tr('invoicesTab')} ({invoiceMovementsCount})
                  </button>
                  <button
                    type="button"
                    onClick={() => setBreakdownTab('EXPENSES')}
                    className={`px-2.5 py-1 rounded-md text-xs font-semibold transition-colors cursor-pointer ${
                      breakdownTab === 'EXPENSES'
                        ? 'bg-primary text-primary-foreground shadow-xs'
                        : 'text-muted-foreground hover:text-foreground'
                    }`}
                  >
                    {tr('expensesTab')} ({expenseMovementsCount})
                  </button>
                </div>

                <button
                  type="button"
                  onClick={() => setIsBreakdownOpen(prev => !prev)}
                  className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg border border-border bg-background hover:bg-muted text-foreground text-xs font-semibold transition-colors cursor-pointer"
                >
                  {isBreakdownOpen ? <ChevronUp size={15} /> : <ChevronDown size={15} />}
                  <span>{isBreakdownOpen ? tr('collapseBtn') : tr('expandBtn')}</span>
                </button>
              </div>
            </div>

            {isBreakdownOpen && (
              <div>
                {filteredShiftMovements.length === 0 ? (
                  <div className="px-4 py-8 text-center">
                    <div className="w-10 h-10 rounded-full bg-muted flex items-center justify-center mx-auto mb-2.5 text-muted-foreground">
                      <FileText size={18} />
                    </div>
                    <p className="text-sm font-semibold text-foreground m-0">{tr('emptyTitle')}</p>
                    <p className="text-xs text-muted-foreground mt-1 mb-0">{tr('emptySubtitle')}</p>
                  </div>
                ) : (
                  <div className="overflow-x-auto">
                    <table className="w-full text-xs border-collapse">
                      <thead>
                        <tr className="border-b border-border bg-muted/50 text-muted-foreground">
                          <th className="py-2.5 px-3 font-semibold text-start">{tr('colReference')}</th>
                          <th className="py-2.5 px-3 font-semibold text-start">{tr('colType')}</th>
                          <th className="py-2.5 px-3 font-semibold text-start">{tr('colTime')}</th>
                          <th className="py-2.5 px-3 font-semibold text-start">{tr('colPaymentMethod')}</th>
                          <th className="py-2.5 px-3 font-semibold text-start">{tr('colAmount')}</th>
                          <th className="py-2.5 px-3 font-semibold text-start">{tr('colCashier')}</th>
                          <th className="py-2.5 px-3 font-semibold text-center">{tr('colActions')}</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-border/60 bg-background/60">
                        {filteredShiftMovements.map(row => {
                          const isInvoice = row.kind === 'INVOICE' && Boolean(row.invoiceObj);
                          return (
                            <tr
                              key={row.key}
                              onClick={() => {
                                if (isInvoice && row.invoiceObj) {
                                  setSelectedBreakdownInvoice(row.invoiceObj);
                                }
                              }}
                              className={`transition-colors ${
                                isInvoice
                                  ? 'hover:bg-primary/5 cursor-pointer'
                                  : 'hover:bg-muted/40'
                              }`}
                            >
                              <td className="py-2.5 px-3 font-mono font-bold text-foreground">
                                <div className="flex items-center gap-1.5">
                                  <span>#{row.reference}</span>
                                </div>
                                {row.note && (
                                  <div className="text-[11px] font-sans font-normal text-muted-foreground mt-0.5 truncate max-w-[220px]">
                                    {row.note}
                                  </div>
                                )}
                              </td>
                              <td className="py-2.5 px-3">
                                {row.direction === 'IN' ? (
                                  <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-semibold bg-emerald-500/10 text-emerald-600 dark:text-emerald-400">
                                    <ArrowUpRight size={12} />
                                    <span>{tr(row.typeKey)}</span>
                                  </span>
                                ) : (
                                  <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-semibold bg-red-500/10 text-red-600 dark:text-red-400">
                                    <ArrowDownRight size={12} />
                                    <span>{tr(row.typeKey)}</span>
                                  </span>
                                )}
                              </td>
                              <td className="py-2.5 px-3 font-mono text-muted-foreground whitespace-nowrap">
                                {row.timestamp ? formatMovementDate(row.timestamp, lang) : '—'}
                              </td>
                              <td className="py-2.5 px-3">
                                <span className="inline-flex items-center px-2 py-0.5 rounded-md bg-muted border border-border text-[11px] font-medium text-foreground">
                                  {tr(row.paymentMethodKey)}
                                </span>
                              </td>
                              <td className="py-2.5 px-3 font-mono font-bold whitespace-nowrap">
                                <span className={row.direction === 'IN' ? 'text-emerald-600 dark:text-emerald-400' : 'text-red-600 dark:text-red-400'}>
                                  {row.direction === 'IN' ? '+' : '-'}{formatShiftMoney(row.amount)}
                                </span>
                              </td>
                              <td className="py-2.5 px-3 text-foreground whitespace-nowrap">
                                {row.cashierOrUser}
                              </td>
                              <td className="py-2.5 px-3 text-center">
                                {isInvoice && row.invoiceObj ? (
                                  <button
                                    type="button"
                                    title={tr('viewInvoiceTooltip')}
                                    onClick={e => {
                                      e.stopPropagation();
                                      setSelectedBreakdownInvoice(row.invoiceObj!);
                                    }}
                                    className="inline-flex items-center justify-center w-7 h-7 rounded-lg border border-border bg-background hover:bg-primary hover:text-primary-foreground text-muted-foreground transition-colors cursor-pointer"
                                  >
                                    <Eye size={14} />
                                  </button>
                                ) : (
                                  <span className="text-muted-foreground">—</span>
                                )}
                              </td>
                            </tr>
                          );
                        })}
                      </tbody>
                    </table>
                  </div>
                )}

                <div className="px-4 py-2.5 border-t border-border/80 bg-muted/30 flex flex-wrap items-center justify-between gap-2 text-[11px] text-muted-foreground">
                  <span>{tr('clickRowHint')}</span>
                  <div className="flex flex-wrap items-center gap-3 font-mono">
                    <span>
                      {invoiceMovementsCount} {tr('invoicesCountLabel')} • {expenseMovementsCount} {tr('expensesCountLabel')}
                    </span>
                    <span className="font-bold text-foreground">
                      {tr('cashImpactNet')}: {summaryAmount(x => x.expectedCash)}
                    </span>
                  </div>
                </div>
              </div>
            )}
          </div>
        </div>
      ) : isShiftStatusKnown ? (
        /* NO ACTIVE SHIFT PROMPT CARD */
        <div 
          style={{ 
            padding: '36px 24px', 
            borderRadius: '16px', 
            border: '2px dashed var(--border)', 
            marginBottom: '24px', 
            background: 'var(--card, #ffffff)', 
            textAlign: 'center' 
          }}
        >
          <div style={{ width: '56px', height: '56px', borderRadius: '16px', background: 'rgba(100, 116, 139, 0.1)', color: '#64748b', display: 'flex', alignItems: 'center', justifyContent: 'center', margin: '0 auto 14px' }}>
            <Lock size={28} />
          </div>
          <h3 style={{ margin: '0 0 6px', fontSize: '18px', fontWeight: 800, color: 'var(--foreground)' }}>
            {isAr ? 'لا توجد وردية كاشير مفتوحة حالياً' : 'No Active Cashier Shift Currently Running'}
          </h3>
          <p style={{ margin: '0 auto 18px', fontSize: '13px', color: '#64748b', maxWidth: '520px' }}>
            {isAr 
              ? 'عمليات البيع وإصدار الفواتير بنقاط البيع مغلقة تلقائياً حتى يقوم الكاشير بتسجيل الرصيد النقدي الافتتاحي (الفكة) وبدء الوردية.' 
              : 'POS terminal sales are locked until a cashier logs the opening cash float and starts a new fiscal shift.'}
          </p>
          <button
            type="button"
            id="start-shift-btn"
            onClick={() => setIsOpenShiftModalOpen(true)}
            style={{
              display: 'inline-flex',
              alignItems: 'center',
              gap: '8px',
              padding: '10px 22px',
              borderRadius: '10px',
              background: 'var(--primary, #0284c7)',
              color: '#ffffff',
              border: 'none',
              fontWeight: 700,
              fontSize: '14px',
              cursor: 'pointer',
              boxShadow: '0 4px 14px rgba(2, 132, 199, 0.3)'
            }}
          >
            <Unlock size={18} />
            <span>{isAr ? 'فتح وردية جديدة وبدء العهدة' : 'Open Shift & Float'}</span>
          </button>
        </div>
      ) : null}

      {/* Past Shifts Z-Reports Table */}
      <div className="transactions-table-card" style={{ background: 'var(--card)', border: '1px solid var(--border)', borderRadius: '14px', overflow: 'hidden' }}>
        <div style={{ padding: '16px 20px', borderBottom: '1px solid var(--border)', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <h3 style={{ margin: 0, fontSize: '15px', fontWeight: 700, color: 'var(--foreground)' }}>
            {isAr ? 'أرشيف تقارير الإغلاق السابقة (Z-Reports History)' : 'Previous Z-Reports Archive'}
          </h3>
          <span style={{ fontSize: '12px', color: '#64748b' }}>
            {pastShifts.length} {isAr ? 'تقارير معتمدة' : 'closed reports'}
          </span>
        </div>

        <div className="table-responsive" style={{ overflowX: 'auto' }}>
          <table className="custom-data-table" style={{ width: '100%', borderCollapse: 'collapse', textAlign: isAr ? 'right' : 'left' }}>
            <thead>
              <tr style={{ background: 'var(--muted)', borderBottom: '1px solid var(--border)' }}>
                <th style={{ padding: '12px 14px', fontSize: '12px', fontWeight: 700, color: 'var(--muted-foreground)' }}>{isAr ? 'رقم التقرير' : 'Z-Report #'}</th>
                <th style={{ padding: '12px 14px', fontSize: '12px', fontWeight: 700, color: 'var(--muted-foreground)' }}>{isAr ? 'الكاشير' : 'Cashier'}</th>
                <th style={{ padding: '12px 14px', fontSize: '12px', fontWeight: 700, color: 'var(--muted-foreground)' }}>{isAr ? 'نقطة البيع' : 'Terminal'}</th>
                <th style={{ padding: '12px 14px', fontSize: '12px', fontWeight: 700, color: 'var(--muted-foreground)' }}>{isAr ? 'تاريخ ووقت الفتح' : 'Open Timestamp'}</th>
                <th style={{ padding: '12px 14px', fontSize: '12px', fontWeight: 700, color: 'var(--muted-foreground)' }}>{isAr ? 'تاريخ ووقت الإغلاق' : 'Close Timestamp'}</th>
                <th style={{ padding: '12px 14px', fontSize: '12px', fontWeight: 700, color: 'var(--muted-foreground)' }}>{isAr ? 'المدة' : 'Duration'}</th>
                <th style={{ padding: '12px 14px', fontSize: '12px', fontWeight: 700, color: 'var(--muted-foreground)' }}>{isAr ? 'مبيعات الكاش' : 'Cash Sales'}</th>
                <th style={{ padding: '12px 14px', fontSize: '12px', fontWeight: 700, color: 'var(--muted-foreground)' }}>{isAr ? 'مبيعات البطاقات' : 'Card Sales'}</th>
                {isIraqTenant && <th style={{ padding: '12px 14px', fontSize: '12px', fontWeight: 700, color: 'var(--muted-foreground)' }}>{isAr ? 'زين كاش / كي كارد' : 'ZainCash / Qi'}</th>}
                <th style={{ padding: '12px 14px', fontSize: '12px', fontWeight: 700, color: 'var(--muted-foreground)' }}>{isAr ? 'الفارق (عجز/فائض)' : 'Variance'}</th>
                <th style={{ padding: '12px 14px', fontSize: '12px', fontWeight: 700, color: 'var(--muted-foreground)' }}>{isAr ? 'الحالة ونوع الإغلاق' : 'Status & Trigger'}</th>
              </tr>
            </thead>
            <tbody>
              {historyError ? (
                <tr>
                  <td colSpan={isIraqTenant ? 11 : 10} className="px-5 py-12 text-center text-sm font-semibold text-destructive">
                    {resolveShiftErrorMessage(lang, historyError, 'shifts.errors.loadFailed')}
                  </td>
                </tr>
              ) : pastShifts.length === 0 ? (
                <tr>
                  <td colSpan={isIraqTenant ? 11 : 10} style={{ textAlign: 'center', padding: '48px 20px', color: '#64748b' }}>
                    <div style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', gap: '8px' }}>
                      <Clock size={28} style={{ color: '#94a3b8', strokeWidth: 1.5 }} />
                      <span style={{ fontSize: '13px', fontWeight: 500, color: '#64748b' }}>
                        {isAr ? 'لا توجد تقارير ورديات سابقة مغلقة' : 'No closed shift reports recorded'}
                      </span>
                    </div>
                  </td>
                </tr>
              ) : (
                pastShifts.map(s => {
                  const shiftDuration = s.duration || calculateShiftDuration(s.openedAt || s.startTime, s.closedAt || s.endTime, isAr);
                  const isPendingAudit = s.status === 'AutoClosedPendingAudit';
                  const closeTriggerLabel =
                    s.closeTrigger === 'Automatic'
                      ? getTranslation(lang, 'shifts.triggers.AutoClose')
                      : getTranslation(lang, 'shifts.triggers.ManualClose');

                  return (
                    <tr key={s.id} style={{ borderBottom: '1px solid var(--border)' }}>
                      <td style={{ padding: '12px 14px', fontFamily: 'monospace', fontWeight: 700, color: 'var(--primary)' }}>{s.zReportNumber}</td>
                      <td style={{ padding: '12px 14px', color: 'var(--foreground)', fontWeight: 600 }}>{s.cashierName}</td>
                      <td style={{ padding: '12px 14px', fontFamily: 'monospace', color: '#64748b' }}>{s.terminalId}</td>
                      <td style={{ padding: '12px 14px', color: '#64748b', fontSize: '12px', fontFamily: 'monospace' }}>{s.startTime || '—'}</td>
                      <td style={{ padding: '12px 14px', color: '#64748b', fontSize: '12px', fontFamily: 'monospace' }}>{s.endTime || '—'}</td>
                      <td style={{ padding: '12px 14px', color: '#64748b', fontSize: '12px' }}>
                        <span style={{ display: 'inline-flex', alignItems: 'center', gap: '4px', padding: '2px 8px', borderRadius: '6px', background: 'var(--muted)', fontSize: '11px', fontWeight: 600 }}>
                          <Timer size={12} className="text-primary shrink-0" />
                          <span>{shiftDuration}</span>
                        </span>
                      </td>
                      <td style={{ padding: '12px 14px', color: '#059669', fontWeight: 700, fontFamily: 'monospace' }}>+{formatShiftMoney(s.cashSales)}</td>
                      <td style={{ padding: '12px 14px', color: 'var(--primary)', fontWeight: 700, fontFamily: 'monospace' }}>+{formatShiftMoney(s.cardSales)}</td>
                      {isIraqTenant && (
                        <td style={{ padding: '12px 14px', fontSize: '12px', fontFamily: 'monospace' }}>
                          <span style={{ color: '#be185d', fontWeight: 700 }}>{formatShiftMoney(s.zainCashSales || 0)}</span> / <span style={{ color: '#b45309', fontWeight: 700 }}>{formatShiftMoney(s.qiCardSales || 0)}</span>
                        </td>
                      )}
                      <td style={{ padding: '12px 14px', fontWeight: 800, color: isPendingAudit && s.actualCountedCash == null ? '#64748b' : (s.difference === 0 ? '#059669' : '#dc2626'), fontFamily: 'monospace' }}>
                        {isPendingAudit && s.actualCountedCash == null
                          ? '—'
                          : s.difference === 0
                            ? formatShiftMoney(0)
                            : (s.difference > 0 ? `+${formatShiftMoney(s.difference)}` : `-${formatShiftMoney(Math.abs(s.difference))}`)}
                      </td>
                      <td style={{ padding: '12px 14px' }}>
                        <div className="flex flex-wrap items-center gap-1.5">
                          <span className={`inline-flex items-center px-2.5 py-0.5 rounded-full text-[11px] font-bold border ${
                            s.closeTrigger === 'Automatic'
                              ? 'bg-sky-500/10 text-sky-700 dark:text-sky-300 border-sky-500/25'
                              : 'bg-muted text-muted-foreground border-border'
                          }`}>
                            {closeTriggerLabel}
                          </span>
                          {isPendingAudit ? (
                            <>
                              <span className="inline-flex items-center px-2.5 py-0.5 rounded-full text-[11px] font-bold bg-amber-500/10 text-amber-700 dark:text-amber-300 border border-amber-500/25">
                                {getTranslation(lang, 'shifts.statuses.AutoClosedPendingAudit')}
                              </span>
                              {s.shiftEntityId && (
                                <button
                                  type="button"
                                  onClick={() => setReconcilingShift(s)}
                                  className="px-2.5 py-1 rounded-lg bg-primary text-primary-foreground hover:opacity-90 text-[11px] font-bold cursor-pointer border-0"
                                >
                                  {getTranslation(lang, 'shifts.actions.reconcileBtn')}
                                </button>
                              )}
                            </>
                          ) : (
                            <span className="inline-flex items-center px-2.5 py-0.5 rounded-full text-[11px] font-bold bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 border border-emerald-500/25">
                              {getTranslation(lang, 'shifts.statuses.CLOSED')}
                            </span>
                          )}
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

      {/* 1. MODAL: OPEN NEW SHIFT VIA DIALOGPORTAL */}
      <OpenShiftModal
        isOpen={isOpenShiftModalOpen}
        onClose={() => setIsOpenShiftModalOpen(false)}
        currentUser={currentUser}
        lang={lang}
        onConfirm={(shift) => {
          toast.success(getTranslation(lang, 'shifts.toasts.opened').replace('{time}', shift.startTime));
        }}
      />

      {/* 2. MODAL: CLOSE SHIFT CASH COUNT VERIFICATION */}
      {showCloseShiftModal && activeShift && summary && (
        <DialogPortal>
          <DialogOverlay onClick={() => setShowCloseShiftModal(false)} />
          <DialogContent
            className="w-full max-w-3xl bg-card text-card-foreground border border-border shadow-2xl rounded-2xl p-0 overflow-hidden my-auto"
            style={{ maxWidth: '760px', width: '94%', maxHeight: '90vh', padding: 0 }}
            dir={isAr ? 'rtl' : 'ltr'}
          >
            {/* Modern Modal Header */}
            <div className="flex items-center justify-between px-6 py-3.5 border-b border-border bg-muted/30 shrink-0">
              <div className="flex items-center gap-3">
                <div className="w-10 h-10 rounded-xl bg-destructive/10 text-destructive flex items-center justify-center border border-destructive/20 shrink-0">
                  <Lock size={18} />
                </div>
                <div>
                  <h3 className="text-base font-bold text-foreground m-0 leading-tight">
                    {isAr ? 'إغلاق الوردية ومطابقة النقد الفعلي' : 'Close Shift & Physical Cash Count'}
                  </h3>
                  <p className="text-xs text-muted-foreground m-0 mt-0.5 leading-normal">
                    {isAr ? `${activeShift.terminalId} • الكاشير: ${activeShift.cashierName}` : `${activeShift.terminalId} • Cashier: ${activeShift.cashierName}`}
                  </p>
                </div>
              </div>

              <button
                type="button"
                onClick={() => setShowCloseShiftModal(false)}
                className="w-8 h-8 rounded-lg text-muted-foreground hover:text-foreground hover:bg-muted flex items-center justify-center transition-colors cursor-pointer"
                title={isAr ? 'إغلاق' : 'Close'}
              >
                <X size={18} />
              </button>
            </div>

            {/* Modal Body: 2 Columns taking advantage of width, zero scroll */}
            <div className="p-5 max-h-[calc(90vh-125px)] overflow-y-auto space-y-4">
              {/* Shift Timestamp & Duration Audit Card */}
              <div className="rounded-xl border border-primary/20 bg-primary/5 p-3.5 flex flex-wrap items-center justify-between gap-3 text-xs">
                <div className="flex items-center gap-2">
                  <Calendar size={15} className="text-primary shrink-0" />
                  <span className="text-muted-foreground">{isAr ? 'تاريخ ووقت الفتح:' : 'Opened:'}</span>
                  <strong className="font-mono text-foreground">{activeShift.startTime}</strong>
                </div>
                <div className="flex items-center gap-2">
                  <Clock size={15} className="text-amber-500 shrink-0" />
                  <span className="text-muted-foreground">{isAr ? 'تاريخ ووقت الإغلاق الحالي:' : 'Current Closing:'}</span>
                  <strong className="font-mono text-foreground">{formatShiftDateTime(new Date(), isAr)}</strong>
                </div>
                <div className="flex items-center gap-2">
                  <Hourglass size={15} className="text-emerald-500 shrink-0" />
                  <span className="text-muted-foreground">{isAr ? 'المدة الإجمالية للوردية:' : 'Total Duration:'}</span>
                  <strong className="font-semibold text-emerald-600 dark:text-emerald-400">
                    {calculateShiftDuration(activeShift.openedAt || activeShift.startTime, new Date(), isAr)}
                  </strong>
                </div>
              </div>

              <div className="grid grid-cols-1 md:grid-cols-2 gap-4 items-start">
                {/* Column 1: Reconciliation Breakdown Card */}
                <div className="rounded-xl border border-border/80 bg-muted/30 p-3.5 space-y-2.5">
                  <div className="flex items-center justify-between text-xs pb-2 border-b border-border/60">
                    <span className="font-semibold text-muted-foreground flex items-center gap-1.5">
                      <Banknote size={15} className="text-primary" />
                      <span>{isAr ? 'الرصيد الافتتاحي (الفكة بالدرج):' : 'Opening Float:'}</span>
                    </span>
                    <span className="font-mono font-bold text-foreground">
                      {formatShiftMoney(activeShift.openingFloat)}
                    </span>
                  </div>

                  <div className="flex items-center justify-between text-xs pb-2 border-b border-border/60">
                    <span className="font-semibold text-muted-foreground flex items-center gap-1.5">
                      <DollarSign size={15} className="text-emerald-500" />
                      <span>{isAr ? 'المبيعات النقدية المسجلة (Cash):' : 'Recorded Cash Sales:'}</span>
                    </span>
                    <span className="font-mono font-bold text-emerald-600 dark:text-emerald-400">
                      +{formatShiftMoney(summary.cashSales)}
                    </span>
                  </div>

                  {isIraqTenant && summary.zainCashSales > 0 && (
                    <div className="flex items-center justify-between text-xs pb-2 border-b border-border/60">
                      <span className="font-semibold text-muted-foreground flex items-center gap-1.5">
                        <Smartphone size={15} className="text-primary" />
                        <span>{isAr ? 'مبيعات محفظة زين كاش:' : 'ZainCash Sales:'}</span>
                      </span>
                      <span className="font-mono font-bold text-primary">
                        +{formatShiftMoney(summary.zainCashSales)}
                      </span>
                    </div>
                  )}

                  {isIraqTenant && summary.qiCardSales > 0 && (
                    <div className="flex items-center justify-between text-xs pb-2 border-b border-border/60">
                      <span className="font-semibold text-muted-foreground flex items-center gap-1.5">
                        <CreditCard size={15} className="text-amber-500" />
                        <span>{isAr ? 'مدفوعات كي كارد الإلكترونية:' : 'Qi Card Sales:'}</span>
                      </span>
                      <span className="font-mono font-bold text-amber-500">
                        +{formatShiftMoney(summary.qiCardSales)}
                      </span>
                    </div>
                  )}

                  {summary.installmentDownPayments > 0 && (
                    <div className="flex items-center justify-between text-xs pb-2 border-b border-border/60">
                      <span className="font-semibold text-muted-foreground flex items-center gap-1.5">
                        <Banknote size={15} className="text-primary" />
                        <span>{tr('installmentDownPaymentsLabel')}</span>
                      </span>
                      <span className="font-mono font-bold text-primary">
                        +{formatShiftMoney(summary.installmentDownPayments)}
                      </span>
                    </div>
                  )}

                  {summary.installmentCollections > 0 && (
                    <div className="flex items-center justify-between text-xs pb-2 border-b border-border/60">
                      <span className="font-semibold text-muted-foreground flex items-center gap-1.5">
                        <Banknote size={15} className="text-primary" />
                        <span>{tr('installmentCollectionsLabel')}</span>
                      </span>
                      <span className="font-mono font-bold text-primary">
                        +{formatShiftMoney(summary.installmentCollections)}
                      </span>
                    </div>
                  )}

                  {summary.pettyExpenses > 0 && (
                    <div className="flex items-center justify-between text-xs pb-2 border-b border-border/60">
                      <span className="font-semibold text-muted-foreground flex items-center gap-1.5">
                        <Receipt size={15} className="text-destructive" />
                        <span>{tr('pettyExpensesLabel')}</span>
                      </span>
                      <span className="font-mono font-bold text-destructive">
                        -{formatShiftMoney(summary.pettyExpenses)}
                      </span>
                    </div>
                  )}

                  <div className="flex items-center justify-between text-sm pt-1">
                    <span className="font-bold text-foreground">
                      {isAr ? 'النقد الدفتري المطلوب بالدرج:' : 'Expected Cash in Drawer:'}
                    </span>
                    <span className="font-mono font-extrabold text-primary text-base">
                      {formatShiftMoney(summary.expectedCash)}
                    </span>
                  </div>
                </div>

                {/* Column 2: Physical Cash Count + Live Difference Card */}
                <div className="space-y-3">
                  {/* Physical Cash Count Input */}
                  <div className="space-y-1.5">
                    <div className="flex items-center justify-between">
                      <label htmlFor="counted-cash-input" className="text-xs font-bold text-foreground flex items-center gap-1.5">
                        <span>{isAr ? 'النقد الفعلي بالدرج:' : 'Actual Counted Cash:'}</span>
                        <span className="text-destructive">*</span>
                      </label>
                      <button
                        type="button"
                        onClick={handleMatchExpected}
                        className="text-[11px] font-semibold text-primary hover:underline flex items-center gap-1 cursor-pointer bg-primary/10 px-2 py-0.5 rounded-full border border-primary/20"
                      >
                        <CheckCircle2 size={12} />
                        <span>{isAr ? 'مطابقة الرصيد' : 'Match Expected'}</span>
                      </button>
                    </div>

                    <div className="relative">
                      <input
                        type="number"
                        step={isIqd ? "250" : (decimals === 0 ? "1" : (decimals === 3 ? "0.001" : "0.01"))}
                        min="0"
                        id="counted-cash-input"
                        data-testid="counted-cash-input"
                        value={countedCash}
                        onChange={(e) => setCountedCash(e.target.value)}
                        className={`w-full h-11 ps-3.5 pe-14 rounded-xl border-2 bg-background text-foreground text-base font-bold font-mono outline-none shadow-xs transition-all ${
                          discrepancy === 0
                            ? 'border-emerald-500/80 focus:border-emerald-500 focus:ring-2 focus:ring-emerald-500/20'
                            : discrepancy !== null && discrepancy > 0
                            ? 'border-blue-500/80 focus:border-blue-500 focus:ring-2 focus:ring-blue-500/20'
                            : 'border-destructive/80 focus:border-destructive focus:ring-2 focus:ring-destructive/20'
                        }`}
                      />
                      <div className="absolute end-3 top-3 text-xs font-bold text-muted-foreground pointer-events-none font-mono">
                        {effectiveCurrencySymbol}
                      </div>
                    </div>

                    {isCountedCashValid && countedNum > 0 && (
                      <p className="text-[10px] text-muted-foreground font-mono ps-1">
                        {isAr ? `المبلغ المسجل: ${formatShiftMoney(countedNum)}` : `Entered: ${formatShiftMoney(countedNum)}`}
                      </p>
                    )}
                  </div>

                  {/* Iraqi Denominations Banknote Counter / Calculator */}
                  {isIqd && (
                    <div className="rounded-xl border border-primary/20 bg-primary/5 p-2.5">
                      <button
                        type="button"
                        onClick={() => setShowDenomCalculator(!showDenomCalculator)}
                        className="w-full flex items-center justify-between text-xs font-bold text-primary cursor-pointer border-0 bg-transparent p-0"
                      >
                        <span className="flex items-center gap-1.5">
                          <Calculator size={15} />
                          <span>{isAr ? 'عدّاد فئات النقد العراقي (250 - 50,000 د.ع)' : 'IQD Banknotes Counter (250 - 50,000)'}</span>
                        </span>
                        <span className="text-[11px] underline">
                          {showDenomCalculator ? (isAr ? 'إخفاء ▲' : 'Hide ▲') : (isAr ? 'فتح العدّاد ▼' : 'Open ▼')}
                        </span>
                      </button>

                      {showDenomCalculator && (
                        <div className="mt-2.5 pt-2 border-t border-primary/20 space-y-2">
                          <div className="flex items-center justify-between text-[11px]">
                            <span className="font-semibold text-muted-foreground flex items-center gap-1">
                              <Coins size={13} className="text-amber-500" />
                              <span>{isAr ? 'عدّ الأوراق النقدية بالدرج:' : 'Count Banknotes:'}</span>
                            </span>
                            <button
                              type="button"
                              onClick={handleResetDenomCounts}
                              className="text-[11px] text-muted-foreground hover:text-destructive flex items-center gap-1 cursor-pointer transition-colors bg-transparent border-0"
                              title={isAr ? 'تصفير العدّاد' : 'Reset'}
                            >
                              <RotateCcw size={11} />
                              <span>{isAr ? 'تصفير' : 'Reset'}</span>
                            </button>
                          </div>

                          <div className="space-y-1 max-h-44 overflow-y-auto pe-1">
                            {IQD_DENOMINATIONS.map((denom) => {
                              const count = denomCounts[denom.value] || 0;
                              const lineTotal = count * denom.value;
                              return (
                                <div
                                  key={denom.value}
                                  className="flex items-center justify-between text-xs py-1 px-2 rounded-lg bg-card/80 border border-border/50 hover:border-primary/40 transition-colors"
                                >
                                  <div className="flex items-center gap-1.5 min-w-[95px]">
                                    <span
                                      className="w-2.5 h-2.5 rounded-full shrink-0"
                                      style={{ backgroundColor: denom.color }}
                                    />
                                    <span className="font-bold font-mono text-[11px] text-foreground">
                                      {isAr ? denom.labelAr : denom.labelEn}
                                    </span>
                                  </div>

                                  <div className="flex items-center gap-1">
                                    <button
                                      type="button"
                                      onClick={() => handleDenomChange(denom.value, Math.max(0, count - 1))}
                                      className="w-5 h-5 rounded flex items-center justify-center bg-muted border border-border text-foreground hover:bg-border text-xs font-bold cursor-pointer"
                                    >
                                      -
                                    </button>
                                    <input
                                      type="number"
                                      min="0"
                                      value={count === 0 ? '' : count}
                                      onChange={(e) => handleDenomChange(denom.value, parseInt(e.target.value) || 0)}
                                      placeholder="0"
                                      className="w-12 h-6 text-center text-xs font-mono font-bold rounded border border-border bg-background text-foreground outline-none focus:border-primary"
                                    />
                                    <button
                                      type="button"
                                      onClick={() => handleDenomChange(denom.value, count + 1)}
                                      className="w-5 h-5 rounded flex items-center justify-center bg-muted border border-border text-foreground hover:bg-border text-xs font-bold cursor-pointer"
                                    >
                                      +
                                    </button>
                                  </div>

                                  <span className="font-mono font-bold text-[11px] text-muted-foreground w-20 text-end">
                                    {lineTotal > 0 ? formatShiftMoney(lineTotal) : '-'}
                                  </span>
                                </div>
                              );
                            })}
                          </div>

                          <div className="pt-1.5 border-t border-primary/20 flex items-center justify-between text-xs">
                            <span className="font-semibold text-muted-foreground">
                              {isAr ? 'مجموع فئات النقد:' : 'Total Notes Value:'}
                            </span>
                            <span className="font-mono font-bold text-primary text-xs">
                              {formatShiftMoney(countedNum)}
                            </span>
                          </div>
                        </div>
                      )}
                    </div>
                  )}

                  {/* Live Reconciliation Difference Card */}
                  {discrepancy === null ? (
                    <p role="alert" className="m-0 flex items-center gap-2 rounded-xl border border-destructive/30 bg-destructive/10 p-3 text-xs font-semibold text-destructive">
                      <AlertTriangle size={16} className="shrink-0" />
                      <span>{getTranslation(lang, 'shifts.errors.invalidCountedCash')}</span>
                    </p>
                  ) : (
                  <div
                    className={`p-3 rounded-xl border flex items-center justify-between text-xs transition-all ${
                      discrepancy === 0
                        ? 'bg-emerald-500/10 border-emerald-500/30 text-emerald-700 dark:text-emerald-400'
                        : discrepancy > 0
                        ? 'bg-blue-500/10 border-blue-500/30 text-blue-700 dark:text-blue-400'
                        : 'bg-destructive/10 border-destructive/30 text-destructive'
                    }`}
                  >
                    <div className="flex items-center gap-2">
                      {discrepancy === 0 ? (
                        <CheckCircle2 size={16} className="text-emerald-500 shrink-0" />
                      ) : (
                        <AlertTriangle size={16} className="text-destructive shrink-0" />
                      )}
                      <div>
                        <span className="font-bold block">
                          {discrepancy === 0
                            ? (isAr ? 'الرصيد مطابق تماماً' : 'Perfect Match (Balanced)')
                            : discrepancy > 0
                            ? (isAr ? 'فائض نقدي بالدرج (زيادة)' : 'Cash Surplus in Drawer')
                            : (isAr ? 'عجز نقدي في الدرج (نقص)' : 'Cash Deficit in Drawer')}
                        </span>
                        <span className="text-[10px] opacity-80">
                          {discrepancy === 0
                            ? (isAr ? 'جاهز لترحيل الوردية وطباعة تقرير Z' : 'Ready to close & print Z-Report')
                            : (isAr ? 'سيتم توثيق الفارق في تقرير Z-Report' : 'Variance logged in Z-Report')}
                        </span>
                      </div>
                    </div>

                    <span className="font-mono font-extrabold text-sm">
                      {discrepancy === 0
                        ? (isAr ? 'مطابق (0.00)' : 'Balanced (0.00)')
                        : discrepancy > 0
                        ? `+${formatShiftMoney(discrepancy)}`
                        : `-${formatShiftMoney(Math.abs(discrepancy))}`}
                    </span>
                  </div>
                  )}
                </div>
              </div>
            </div>

            {/* Modal Footer */}
            {closeError && (
              <div role="alert" className="mx-6 mb-0 mt-0 flex items-center gap-2 rounded-xl border border-destructive/30 bg-destructive/10 p-3 text-xs font-semibold text-destructive">
                <AlertTriangle size={15} className="shrink-0" />
                <span>{closeError}</span>
              </div>
            )}
            <div className="flex items-center justify-end gap-3 px-6 py-4 border-t border-border bg-muted/20">
              <button
                type="button"
                onClick={() => setShowCloseShiftModal(false)}
                className="px-4 py-2 rounded-xl border border-border bg-background hover:bg-muted text-foreground text-xs font-semibold transition-colors cursor-pointer"
              >
                {isAr ? 'إلغاء' : 'Cancel'}
              </button>
              <button
                type="button"
                id="confirm-close-shift-btn"
                onClick={handleConfirmCloseShift}
                disabled={isClosingShift || !isCountedCashValid}
                className="px-5 py-2 rounded-xl bg-destructive hover:bg-destructive/90 text-destructive-foreground text-xs font-bold flex items-center gap-2 shadow-sm transition-all cursor-pointer disabled:cursor-not-allowed disabled:opacity-60"
              >
                <Check size={16} />
                <span>{isAr ? 'اعتماد الإغلاق وطباعة Z-Report' : 'Confirm Close & Print Z-Report'}</span>
              </button>
            </div>
          </DialogContent>
        </DialogPortal>
      )}

      {/* 3. MODAL: FISCAL Z-REPORT PRINT PREVIEW */}
      {showZReportModal && currentZReport && (
        <DialogPortal>
          <DialogOverlay onClick={() => setShowZReportModal(false)} />
          <DialogContent
            className="w-full max-w-md bg-card text-card-foreground border border-border shadow-2xl rounded-2xl p-6 my-auto"
            style={{ maxWidth: '440px', width: '92%' }}
            dir={isAr ? 'rtl' : 'ltr'}
          >
            <div className="text-center border-b border-dashed border-border pb-3.5 mb-4">
              <Receipt size={32} className="text-primary mx-auto mb-2" />
              <h3 className="m-0 text-lg font-extrabold text-foreground">
                Z-REPORT (إغلاق الوردية)
              </h3>
              <p className="mt-1 mb-0 text-xs text-muted-foreground">ZiloX Business Suite • POS Fiscal Close</p>
              <span className="text-xs text-primary font-mono font-bold">
                {currentZReport.zReportNumber}
              </span>
            </div>

            <div className="text-xs space-y-2 mb-4 leading-relaxed">
              <div className="flex justify-between items-center">
                <span className="text-muted-foreground">{isAr ? 'الكاشير:' : 'Cashier:'}</span>
                <strong className="text-foreground">{currentZReport.cashierName}</strong>
              </div>
              <div className="flex justify-between items-center">
                <span className="text-muted-foreground">{isAr ? 'نقطة البيع:' : 'Terminal:'}</span>
                <span className="font-mono text-foreground font-semibold">{currentZReport.terminalId}</span>
              </div>
              <div className="flex justify-between items-center">
                <span className="text-muted-foreground">{isAr ? 'تاريخ ووقت الفتح:' : 'Open Time:'}</span>
                <span className="text-foreground font-mono">{currentZReport.startTime || '—'}</span>
              </div>
              <div className="flex justify-between items-center">
                <span className="text-muted-foreground">{isAr ? 'تاريخ ووقت الإغلاق:' : 'Close Time:'}</span>
                <span className="text-foreground font-mono">{currentZReport.endTime}</span>
              </div>
              <div className="flex justify-between items-center">
                <span className="text-muted-foreground">{isAr ? 'مدة الوردية:' : 'Shift Duration:'}</span>
                <span className="text-primary font-semibold font-mono">
                  {currentZReport.duration || calculateShiftDuration(currentZReport.openedAt || currentZReport.startTime, currentZReport.closedAt || currentZReport.endTime, isAr)}
                </span>
              </div>
              <div className="border-t border-dashed border-border my-2"></div>
              <div className="flex justify-between items-center">
                <span className="text-muted-foreground">{isAr ? 'الرصيد الافتتاحي:' : 'Opening Float:'}</span>
                <span className="text-foreground font-semibold font-mono">{formatShiftMoney(currentZReport.openingFloat)}</span>
              </div>
              <div className="flex justify-between items-center">
                <span className="text-muted-foreground">{isAr ? 'المبيعات النقدية:' : 'Cash Sales:'}</span>
                <span className="text-emerald-500 font-bold font-mono">+{formatShiftMoney(currentZReport.cashSales)}</span>
              </div>
              <div className="flex justify-between items-center">
                <span className="text-muted-foreground">{isAr ? 'مبيعات البطاقات:' : 'Card Sales:'}</span>
                <span className="text-primary font-bold font-mono">+{formatShiftMoney(currentZReport.cardSales)}</span>
              </div>
              {isIraqTenant && (
                <>
                  <div className="flex justify-between items-center text-primary font-semibold">
                    <span>{isAr ? 'محفظة زين كاش:' : 'ZainCash:'}</span>
                    <span className="font-mono">+{formatShiftMoney(currentZReport.zainCashSales || 0)}</span>
                  </div>
                  <div className="flex justify-between items-center text-amber-500 font-semibold">
                    <span>{isAr ? 'مدفوعات كي كارد:' : 'Qi Card:'}</span>
                    <span className="font-mono">+{formatShiftMoney(currentZReport.qiCardSales || 0)}</span>
                  </div>
                </>
              )}
              <div className="flex justify-between items-center font-bold border-t border-border pt-2 text-foreground">
                <span>{isAr ? 'النقد المتوقع:' : 'Expected Cash:'}</span>
                <span className="font-mono">{formatShiftMoney(currentZReport.expectedCash)}</span>
              </div>
              <div className="flex justify-between items-center font-bold text-foreground">
                <span>{isAr ? 'النقد الفعلي المعدود:' : 'Actual Cash:'}</span>
                <span className="font-mono">{formatShiftMoney(currentZReport.actualCash)}</span>
              </div>
              <div className={`flex justify-between items-center font-extrabold ${currentZReport.difference === 0 ? 'text-emerald-500' : 'text-destructive'}`}>
                <span>{isAr ? 'الفارق (العجز/الزيادة):' : 'Difference:'}</span>
                <span className="font-mono">
                  {currentZReport.difference === 0 ? formatShiftMoney(0) : (currentZReport.difference > 0 ? `+${formatShiftMoney(currentZReport.difference)}` : `-${formatShiftMoney(Math.abs(currentZReport.difference))}`)}
                </span>
              </div>
            </div>

            <div className="flex items-center justify-end gap-3 mt-4 pt-3.5 border-t border-border">
              <button 
                type="button"
                onClick={() => setShowZReportModal(false)}
                className="px-4 py-2 rounded-xl border border-border bg-background hover:bg-muted text-foreground text-xs font-semibold transition-colors cursor-pointer"
              >
                {isAr ? 'إغلاق' : 'Close'}
              </button>
              <button 
                type="button"
                onClick={() => {
                  window.print();
                  setShowZReportModal(false);
                }}
                className="px-5 py-2 rounded-xl bg-primary text-primary-foreground hover:opacity-90 text-xs font-bold flex items-center gap-2 shadow-sm transition-all cursor-pointer"
              >
                <Printer size={16} />
                <span>{isAr ? 'طباعة تقرير Z' : 'Print Z-Report'}</span>
              </button>
            </div>
          </DialogContent>
        </DialogPortal>
      )}

      {/* Quick Invoice Inspection Modal triggered from Shift Breakdown */}
      <InvoiceDetailsModal
        invoice={selectedBreakdownInvoice}
        isOpen={Boolean(selectedBreakdownInvoice)}
        onClose={() => setSelectedBreakdownInvoice(null)}
        lang={lang}
      />

      {/* Reconcile Auto-Closed Shift Modal */}
      <ReconcileShiftModal
        isOpen={Boolean(reconcilingShift)}
        shift={reconcilingShift}
        lang={lang}
        currencyCode={baseCurrencyCode}
        onClose={() => setReconcilingShift(null)}
        onReconciled={(updatedDto) => {
          setPastShifts(prev => prev.map(s => (s.id === updatedDto.id ? updatedDto : s)));
          setReconcilingShift(null);
          toast.success(getTranslation(lang, 'shifts.reconcileModal.successToast'));
        }}
      />
    </div>
  );
}
