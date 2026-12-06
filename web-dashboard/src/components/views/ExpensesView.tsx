import React, { useState, useEffect, useCallback, useMemo } from 'react';
import {
  DollarSign,
  Plus,
  Search,
  CheckCircle2,
  XCircle,
  Clock,
  Tag,
  TrendingUp,
  Building2,
  Wallet,
  FileText,
  Filter,
  AlertTriangle,
  X,
  CalendarClock,
  RotateCcw,
  BellRing,
  Sparkles,
  RefreshCw,
  Settings2,
  Trash2,
} from '@/components/shared/icons';
import { useSettings } from '../../context/settings-context';
import { useBranch } from '../../context/BranchContext';
import { BranchRequiredNotice } from '../layout/BranchRequiredNotice';
import { getTranslation } from '../../lib/i18n';
import { formatDueDateDDMMYYYY, formatLatinNumber } from '../../lib/formatters';
import { fetchTreasuryAccountsList, formatTreasuryErrorMessage, TreasuryAccountRecord } from '../../services/treasuryService';
import { getStoredAuthSession } from '../../services/storageService';
import { toast } from 'sonner';
import { checkUserHasPermission } from '../../config/navigationSchema';
import { fetchRecurringExpenses, formatRecurringErrorMessage } from '../../services/recurringExpensesService';
import {
  fetchExpenseCategoriesApi,
  seedDefaultExpenseCategoriesApi,
  fetchExpenseVouchersApi,
  createExpenseVoucherApi,
  approveExpenseVoucherApi,
  rejectExpenseVoucherApi,
  reverseExpenseVoucherApi,
  fetchExpenseBudgetsApi,
  upsertExpenseBudgetApi,
  fetchCurrentActiveShiftIdApi,
  resolveCategoryDisplayName,
  translateExpenseApiError,
} from '../../services/profitabilityService';
import {
  ExpenseCategory,
  ExpenseVoucher,
  ExpenseStatus,
  ExpensePaymentMethod,
  ExpensePaymentSource,
  ExpenseGroupType,
  ExpenseBudgetStatus,
  RecurringExpenseRule,
} from '../../types/businessModules';
import { StatusBadge } from '../ui/StatusBadge';
import { EmptyState } from '../ui/EmptyState';
import { ModalBackdropPortal } from '../ui/dialog';
import RecurringExpensesTab from '../RecurringExpensesTab';
import ConfirmRecurringExpenseModal from '../ConfirmRecurringExpenseModal';
import InlineCategorySelector from '../InlineCategorySelector';
import ProfitabilityBreakEvenWidget from '../finance/ProfitabilityBreakEvenWidget';

interface ExpensesViewProps {
  lang: 'en' | 'ar';
  initialTab?: 'VOUCHERS' | 'RECURRING' | 'BUDGETS' | 'PROFITABILITY';
}

type ActiveExpenseTab = 'VOUCHERS' | 'RECURRING' | 'BUDGETS' | 'PROFITABILITY';
type StatusFilterOption = 'ALL' | 'Draft' | 'Approved' | 'Reversed' | 'Rejected';
type BudgetFilterOption = 'ALL' | 'WARNING' | 'EXCEEDED' | 'WITHIN';

interface RawVoucherPayload {
  id: string;
  tenantId?: string | null;
  voucherNumber?: string | null;
  voucherNo?: string | null;
  expenseCategoryId?: string | null;
  categoryId?: string | null;
  categoryCode?: string | null;
  categoryName?: string | null;
  groupType?: string | null;
  branchId?: string | null;
  cashBoxId?: string | null;
  treasuryAccountId?: string | null;
  cashBoxName?: string | null;
  treasuryAccountName?: string | null;
  amount?: number | string | null;
  currency?: string | null;
  exchangeRate?: number | string | null;
  beneficiaryName?: string | null;
  recipient?: string | null;
  paymentMethod?: string | null;
  paymentSource?: string | null;
  shiftId?: string | null;
  reversalOfExpenseId?: string | null;
  allocations?: ExpenseVoucher['allocations'];
  budgetAlert?: ExpenseBudgetStatus | null;
  notes?: string | null;
  status?: string | null;
  approvedAt?: string | null;
  approvedBy?: string | null;
  voidedAt?: string | null;
  voidedByUserId?: string | null;
  voidReason?: string | null;
  voucherDate?: string | null;
  createdAt?: string | null;
}

interface AllocationDraftRow {
  key: string;
  branchId: string;
  percentage: string;
}

function normalizeVoucherStatus(raw?: string | null): ExpenseStatus {
  const s = (raw || '').trim().toUpperCase();
  if (s === 'APPROVED') return 'Approved';
  if (s === 'POSTED') return 'Posted';
  if (s === 'REVERSED') return 'Reversed';
  if (s === 'REVERSAL') return 'Reversal';
  if (s === 'REJECTED') return 'Rejected';
  if (s === 'VOIDED') return 'Voided';
  return 'Draft';
}

function normalizeVoucherPaymentMethod(raw?: string | null): ExpensePaymentMethod {
  const p = (raw || '').trim().toUpperCase();
  if (p === 'BANKTRANSFER' || p === 'BANK_TRANSFER') return 'BankTransfer';
  if (p === 'CHECK') return 'Check';
  return 'Cash';
}

function normalizeVoucherDto(raw: RawVoucherPayload): ExpenseVoucher {
  return {
    id: String(raw.id),
    tenantId: String(raw.tenantId || 'default'),
    voucherNo: String(raw.voucherNumber || raw.voucherNo || ''),
    categoryId: String(raw.expenseCategoryId || raw.categoryId || ''),
    categoryCode: raw.categoryCode ? String(raw.categoryCode) : undefined,
    categoryName: String(raw.categoryName || ''),
    groupType: (raw.groupType || 'Variable') as ExpenseGroupType,
    branchId: raw.branchId || null,
    treasuryAccountId: String(raw.cashBoxId || raw.treasuryAccountId || ''),
    treasuryAccountName: String(raw.cashBoxName || raw.treasuryAccountName || ''),
    amount: Number(raw.amount) || 0,
    currency: String(raw.currency || 'IQD'),
    exchangeRate: Number(raw.exchangeRate) || 1,
    recipient: String(raw.beneficiaryName || raw.recipient || ''),
    paymentMethod: normalizeVoucherPaymentMethod(raw.paymentMethod),
    paymentSource: (raw.paymentSource || 'CashDrawer') as ExpensePaymentSource,
    shiftId: raw.shiftId || null,
    reversalOfExpenseId: raw.reversalOfExpenseId || null,
    allocations: Array.isArray(raw.allocations) ? raw.allocations : null,
    budgetAlert: raw.budgetAlert || null,
    notes: raw.notes || undefined,
    status: normalizeVoucherStatus(raw.status),
    approvedAt: raw.approvedAt || undefined,
    approvedBy: raw.approvedBy || undefined,
    voidedAt: raw.voidedAt || undefined,
    voidedByUserId: raw.voidedByUserId || undefined,
    voidReason: raw.voidReason || undefined,
    createdAt: raw.voucherDate || raw.createdAt || new Date().toISOString(),
  };
}

function getGroupTranslationKey(groupType?: string | null): string {
  switch ((groupType || '').trim()) {
    case 'Fixed':
      return 'expenses.groupFixed';
    case 'Marketing':
      return 'expenses.groupMarketing';
    case 'HiddenLoss':
      return 'expenses.groupHiddenLoss';
    default:
      return 'expenses.groupVariable';
  }
}

function getPaymentSourceTranslationKey(source?: string | null): string {
  switch ((source || '').trim()) {
    case 'BankAccount':
      return 'expenses.sourceBankAccount';
    case 'EWallet':
      return 'expenses.sourceEWallet';
    case 'OwnerLoan':
      return 'expenses.sourceOwnerLoan';
    case 'External':
      return 'expenses.sourceExternal';
    default:
      return 'expenses.sourceCashDrawer';
  }
}

export default function ExpensesView({ lang, initialTab = 'VOUCHERS' }: ExpensesViewProps) {
  const isAr = lang === 'ar';
  const { formatMoney, financialSettings } = useSettings();
  const { activeBranchId, branches, isAllBranchesMode } = useBranch();

  const [activeTab, setActiveTab] = useState<ActiveExpenseTab>(initialTab);
  const [prevInitialTab, setPrevInitialTab] = useState<ActiveExpenseTab>(initialTab);
  if (initialTab !== prevInitialTab) {
    setPrevInitialTab(initialTab);
    setActiveTab(initialTab);
  }

  const [categories, setCategories] = useState<ExpenseCategory[]>([]);
  const [vouchers, setVouchers] = useState<ExpenseVoucher[]>([]);
  const [budgets, setBudgets] = useState<ExpenseBudgetStatus[]>([]);
  const [dueRecurringRules, setDueRecurringRules] = useState<RecurringExpenseRule[]>([]);
  const [confirmRecurringTarget, setConfirmRecurringTarget] = useState<RecurringExpenseRule | null>(null);
  const [treasuryAccounts, setTreasuryAccounts] = useState<TreasuryAccountRecord[]>([]);
  const [isLoadingData, setIsLoadingData] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [accountsError, setAccountsError] = useState('');
  const [recurringError, setRecurringError] = useState('');
  const [isSeedingDefaults, setIsSeedingDefaults] = useState(false);

  // Filters
  const [searchQuery, setSearchQuery] = useState('');
  const [statusFilter, setStatusFilter] = useState<StatusFilterOption>('ALL');
  const [categoryFilter, setCategoryFilter] = useState<string>('ALL');
  const [groupFilter, setGroupFilter] = useState<'ALL' | ExpenseGroupType>('ALL');
  const [branchFilter, setBranchFilter] = useState<string>('ALL');
  const [budgetFilter, setBudgetFilter] = useState<BudgetFilterOption>('ALL');
  const [fromDate, setFromDate] = useState<string>('');
  const [toDate, setToDate] = useState<string>('');

  // Modals state
  const [isVoucherModalOpen, setIsVoucherModalOpen] = useState(false);
  const [isSubmittingVoucher, setIsSubmittingVoucher] = useState(false);
  const [voucherToApprove, setVoucherToApprove] = useState<ExpenseVoucher | null>(null);
  const [voucherToVoid, setVoucherToVoid] = useState<ExpenseVoucher | null>(null);
  const [voidReason, setVoidReason] = useState('');
  const [voidError, setVoidError] = useState('');
  const [isVoiding, setIsVoiding] = useState(false);

  // Budget Editor modal/row state
  const [budgetEditTarget, setBudgetEditTarget] = useState<{
    categoryId: string;
    categoryName: string;
    limitAmount: string;
    warningThresholdPercent: string;
  } | null>(null);
  const [isSavingBudget, setIsSavingBudget] = useState(false);

  // New Voucher Form State
  const [vCategory, setVCategory] = useState('');
  const [vAccount, setVAccount] = useState('');
  const [vAmount, setVAmount] = useState<number | ''>('');
  const [vRecipient, setVRecipient] = useState('');
  const [vPaymentMethod, setVPaymentMethod] = useState<ExpensePaymentMethod>('Cash');
  const [vPaymentSource, setVPaymentSource] = useState<ExpensePaymentSource>('CashDrawer');
  const [vShiftId, setVShiftId] = useState('');
  const [vBranchId, setVBranchId] = useState<string>('');
  const [vAutoApprove, setVAutoApprove] = useState(false);
  const [vNotes, setVNotes] = useState('');
  const [vDate, setVDate] = useState(() => new Date().toISOString().split('T')[0]);
  const [vSplitAcrossBranches, setVSplitAcrossBranches] = useState(false);
  const [vAllocations, setVAllocations] = useState<AllocationDraftRow[]>([]);

  const currentUser = getStoredAuthSession();
  const canReverseVoucher = Boolean(
    currentUser && (
      ['SuperAdmin', 'BranchManager', 'PlatformSuperAdmin', 'Admin', 'Owner'].includes(currentUser.role) ||
      checkUserHasPermission(currentUser.permissions ?? [], 'system.users.manage') ||
      checkUserHasPermission(currentUser.permissions ?? [], 'finance.expenses.reverse') ||
      checkUserHasPermission(currentUser.permissions ?? [], 'expenses.approve')
    )
  );

  const loadDueRecurring = useCallback(() => {
    fetchRecurringExpenses()
      .then(all => {
        setDueRecurringRules(all.filter(r => r.isActive && r.isDue));
        setRecurringError('');
      })
      .catch(err => {
        setDueRecurringRules([]);
        setRecurringError(formatRecurringErrorMessage(err, lang));
      });
  }, [lang]);

  const loadTreasuryAccounts = useCallback(() => {
    fetchTreasuryAccountsList(false)
      .then(rows => {
        setTreasuryAccounts(rows);
        setAccountsError('');
      })
      .catch(err => {
        setTreasuryAccounts([]);
        setAccountsError(formatTreasuryErrorMessage(err, lang));
      });
  }, [lang]);

  const loadExpenseData = useCallback(async () => {
    if (isAllBranchesMode) {
      setVouchers([]);
      return;
    }

    setIsLoadingData(true);
    setLoadError(null);
    try {
      const effectiveBranchQuery = branchFilter !== 'ALL' ? branchFilter : activeBranchId;
      const [cats, rawVouchers, budgetRows] = await Promise.all([
        fetchExpenseCategoriesApi(),
        fetchExpenseVouchersApi({
          fromDate: fromDate || undefined,
          toDate: toDate || undefined,
          categoryId: categoryFilter !== 'ALL' ? categoryFilter : undefined,
          groupType: groupFilter !== 'ALL' ? groupFilter : undefined,
          branchId: branchFilter !== 'ALL' ? branchFilter : undefined,
          budgetStatus: budgetFilter !== 'ALL' ? budgetFilter : undefined,
        }),
        fetchExpenseBudgetsApi(effectiveBranchQuery).catch(() => [] as ExpenseBudgetStatus[]),
      ]);

      setCategories(Array.isArray(cats) ? cats : []);
      const normalized = Array.isArray(rawVouchers)
        ? rawVouchers.map(item => normalizeVoucherDto(item as unknown as RawVoucherPayload))
        : [];
      setVouchers(normalized);
      setBudgets(Array.isArray(budgetRows) ? budgetRows : []);
    } catch (err) {
      const msg = translateExpenseApiError(lang, err);
      setLoadError(msg);
      toast.error(msg);
    } finally {
      setIsLoadingData(false);
    }
  }, [activeBranchId, branchFilter, budgetFilter, categoryFilter, fromDate, groupFilter, isAllBranchesMode, lang, toDate]);

  useEffect(() => {
    if (isAllBranchesMode) return;
    let cancelled = false;

    const effectiveBranchQuery = branchFilter !== 'ALL' ? branchFilter : activeBranchId;
    Promise.all([
      fetchExpenseCategoriesApi(),
      fetchExpenseVouchersApi({
        fromDate: fromDate || undefined,
        toDate: toDate || undefined,
        categoryId: categoryFilter !== 'ALL' ? categoryFilter : undefined,
        groupType: groupFilter !== 'ALL' ? groupFilter : undefined,
        branchId: branchFilter !== 'ALL' ? branchFilter : undefined,
        budgetStatus: budgetFilter !== 'ALL' ? budgetFilter : undefined,
      }),
      fetchExpenseBudgetsApi(effectiveBranchQuery).catch(() => [] as ExpenseBudgetStatus[]),
    ])
      .then(([cats, rawVouchers, budgetRows]) => {
        if (cancelled) return;
        setCategories(Array.isArray(cats) ? cats : []);
        const normalized = Array.isArray(rawVouchers)
          ? rawVouchers.map(item => normalizeVoucherDto(item as unknown as RawVoucherPayload))
          : [];
        setVouchers(normalized);
        setBudgets(Array.isArray(budgetRows) ? budgetRows : []);
        setLoadError(null);
        setIsLoadingData(false);
      })
      .catch(err => {
        if (cancelled) return;
        const msg = translateExpenseApiError(lang, err);
        setLoadError(msg);
        setIsLoadingData(false);
        toast.error(msg);
      });

    fetchRecurringExpenses()
      .then(all => {
        if (cancelled) return;
        setDueRecurringRules(all.filter(r => r.isActive && r.isDue));
        setRecurringError('');
      })
      .catch(err => {
        if (cancelled) return;
        setDueRecurringRules([]);
        setRecurringError(formatRecurringErrorMessage(err, lang));
      });

    fetchTreasuryAccountsList(false)
      .then(rows => {
        if (cancelled) return;
        setTreasuryAccounts(rows);
        setAccountsError('');
      })
      .catch(err => {
        if (cancelled) return;
        setTreasuryAccounts([]);
        setAccountsError(formatTreasuryErrorMessage(err, lang));
      });

    const handleRefresh = () => {
      void loadExpenseData();
    };
    const handleTreasury = () => loadTreasuryAccounts();
    const handleRecurring = () => loadDueRecurring();

    if (typeof window !== 'undefined') {
      window.addEventListener('erp_expenses_updated', handleRefresh);
      window.addEventListener('erp_recurring_expenses_updated', handleRecurring);
      window.addEventListener('erp_treasury_updated', handleTreasury);
    }
    return () => {
      cancelled = true;
      if (typeof window !== 'undefined') {
        window.removeEventListener('erp_expenses_updated', handleRefresh);
        window.removeEventListener('erp_recurring_expenses_updated', handleRecurring);
        window.removeEventListener('erp_treasury_updated', handleTreasury);
      }
    };
  }, [
    activeBranchId,
    branchFilter,
    budgetFilter,
    categoryFilter,
    fromDate,
    groupFilter,
    isAllBranchesMode,
    lang,
    loadDueRecurring,
    loadExpenseData,
    loadTreasuryAccounts,
    toDate,
  ]);

  const openNewVoucherModal = () => {
    if (categories.length > 0 && !vCategory) setVCategory(categories[0].id);
    if (treasuryAccounts.length > 0 && !vAccount) setVAccount(treasuryAccounts[0].id);
    if (!vBranchId && activeBranchId && activeBranchId !== 'ALL') setVBranchId(activeBranchId);
    setIsVoucherModalOpen(true);

    if (vPaymentSource === 'CashDrawer' && !vShiftId) {
      fetchCurrentActiveShiftIdApi()
        .then(shiftId => {
          if (shiftId) setVShiftId(shiftId);
        })
        .catch(() => {
          // Shift lookup stays empty; server validates CashDrawer requirement cleanly
        });
    }
  };

  const requiresCashBox =
    vPaymentSource === 'CashDrawer' ||
    vPaymentSource === 'BankAccount' ||
    vPaymentSource === 'EWallet';

  const selectedCategoryBudget = useMemo(
    () => budgets.find(b => b.categoryId === vCategory) ?? null,
    [budgets, vCategory]
  );

  const budgetByCategoryMap = useMemo(() => {
    const map = new Map<string, ExpenseBudgetStatus>();
    for (const b of budgets) {
      map.set(b.categoryId, b);
    }
    return map;
  }, [budgets]);

  const allocationPercentSum = useMemo(
    () => vAllocations.reduce((sum, row) => sum + (Number(row.percentage) || 0), 0),
    [vAllocations]
  );

  const allocationValid = useMemo(() => {
    if (!vSplitAcrossBranches) return true;
    if (vAllocations.length === 0) return false;
    const hasMissingBranch = vAllocations.some(a => !a.branchId);
    if (hasMissingBranch) return false;
    return Math.abs(allocationPercentSum - 100) <= 0.01;
  }, [allocationPercentSum, vAllocations, vSplitAcrossBranches]);

  // KPI Metrics
  const isEffectivePostedStatus = (status: ExpenseStatus) =>
    status === 'Approved' || status === 'Posted';
  const isReversedOrVoidStatus = (status: ExpenseStatus) =>
    status === 'Reversed' || status === 'Reversal' || status === 'Voided';

  const totalApproved = useMemo(
    () =>
      vouchers
        .filter(v => isEffectivePostedStatus(v.status))
        .reduce((sum, v) => sum + (v.amount || 0), 0),
    [vouchers]
  );

  const [currentMonthStr] = useState(() => new Date().toISOString().slice(0, 7));
  const monthlyApproved = useMemo(
    () =>
      vouchers
        .filter(
          v =>
            isEffectivePostedStatus(v.status) &&
            (v.createdAt || v.approvedAt || '').startsWith(currentMonthStr)
        )
        .reduce((sum, v) => sum + (v.amount || 0), 0),
    [currentMonthStr, vouchers]
  );

  const pendingVouchers = useMemo(
    () => vouchers.filter(v => v.status === 'Draft' || v.status === 'Pending'),
    [vouchers]
  );
  const pendingCount = pendingVouchers.length;
  const pendingAmount = pendingVouchers.reduce((sum, v) => sum + (v.amount || 0), 0);

  const alertBudgetCount = useMemo(
    () => budgets.filter(b => b.isWarning || b.isExceeded).length,
    [budgets]
  );

  // Filtered Vouchers
  const filteredVouchers = useMemo(() => {
    const q = searchQuery.toLowerCase().trim();
    return vouchers.filter(v => {
      const matchesSearch =
        !q ||
        v.voucherNo.toLowerCase().includes(q) ||
        v.recipient.toLowerCase().includes(q) ||
        (v.notes && v.notes.toLowerCase().includes(q));

      let matchesStatus = true;
      if (statusFilter === 'Approved') {
        matchesStatus = isEffectivePostedStatus(v.status);
      } else if (statusFilter === 'Reversed') {
        matchesStatus = isReversedOrVoidStatus(v.status);
      } else if (statusFilter !== 'ALL') {
        matchesStatus = v.status === statusFilter;
      }

      return matchesSearch && matchesStatus;
    });
  }, [searchQuery, statusFilter, vouchers]);

  const handleSeedDefaults = async () => {
    if (isSeedingDefaults) return;
    setIsSeedingDefaults(true);
    try {
      const seeded = await seedDefaultExpenseCategoriesApi(lang);
      setCategories(seeded);
      await loadExpenseData();
      toast.success(getTranslation(lang, 'expenses.seedDefaultsSuccess'));
    } catch (err) {
      toast.error(translateExpenseApiError(lang, err));
    } finally {
      setIsSeedingDefaults(false);
    }
  };

  const handleToggleBranchSplit = (checked: boolean) => {
    setVSplitAcrossBranches(checked);
    if (checked && vAllocations.length === 0) {
      if (branches.length > 0) {
        const share = Number((100 / branches.length).toFixed(2));
        setVAllocations(
          branches.map((b, idx) => ({
            key: `alloc-${b.id}-${idx}`,
            branchId: b.id,
            percentage:
              idx === branches.length - 1
                ? (100 - share * (branches.length - 1)).toFixed(2)
                : String(share),
          }))
        );
      } else if (activeBranchId && activeBranchId !== 'ALL') {
        setVAllocations([{ key: 'alloc-0', branchId: activeBranchId, percentage: '100' }]);
      }
    }
  };

  const handleSplitEvenly = () => {
    if (vAllocations.length === 0) return;
    const share = Number((100 / vAllocations.length).toFixed(2));
    setVAllocations(prev =>
      prev.map((row, idx) => ({
        ...row,
        percentage:
          idx === prev.length - 1
            ? (100 - share * (prev.length - 1)).toFixed(2)
            : String(share),
      }))
    );
  };

  const handleCreateVoucher = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!vAmount || Number(vAmount) <= 0 || !vRecipient.trim()) return;
    if (requiresCashBox && !vAccount) return;
    if (vSplitAcrossBranches && !allocationValid) {
      toast.error(getTranslation(lang, 'expenses.allocationSumMismatch'));
      return;
    }

    const numericAmount = Number(vAmount);
    const selectedAcc = treasuryAccounts.find(a => a.id === vAccount);

    const payloadAllocations = vSplitAcrossBranches
      ? vAllocations.map((row, idx) => {
          const pct = Number(row.percentage) || 0;
          const allocatedAmount =
            idx === vAllocations.length - 1
              ? Number(
                  (
                    numericAmount -
                    vAllocations
                      .slice(0, idx)
                      .reduce(
                        (s, prevRow) =>
                          s + Math.round(((numericAmount * (Number(prevRow.percentage) || 0)) / 100) * 10000) / 10000,
                        0
                      )
                  ).toFixed(4)
                )
              : Number(((numericAmount * pct) / 100).toFixed(4));
          return {
            branchId: row.branchId,
            allocatedAmount,
            allocationPercentage: pct,
          };
        })
      : undefined;

    setIsSubmittingVoucher(true);
    try {
      const createdRaw = await createExpenseVoucherApi({
        expenseCategoryId: vCategory || null,
        cashBoxId: requiresCashBox ? vAccount : null,
        amount: numericAmount,
        currency: selectedAcc?.currency || financialSettings.baseCurrency.code,
        exchangeRate: 1,
        paymentMethod:
          vPaymentMethod === 'BankTransfer'
            ? 'BANK_TRANSFER'
            : vPaymentMethod === 'Check'
              ? 'CHECK'
              : 'CASH',
        paymentSource: vPaymentSource,
        shiftId: vPaymentSource === 'CashDrawer' && vShiftId.trim() ? vShiftId.trim() : null,
        branchId: !vSplitAcrossBranches ? vBranchId || null : null,
        expenseDate: vDate || null,
        beneficiaryName: vRecipient.trim(),
        notes: vNotes.trim() || null,
        autoApprove: vAutoApprove,
        allocations: payloadAllocations ?? null,
      });

      const createdVoucher = normalizeVoucherDto(createdRaw as unknown as RawVoucherPayload);
      toast.success(getTranslation(lang, 'expenses.createSuccess'));

      if (createdVoucher.budgetAlert?.isExceeded) {
        toast.warning(
          getTranslation(lang, 'expenses.budgetExceededToast')
            .replace('{category}', createdVoucher.budgetAlert.categoryName)
            .replace('{percent}', formatLatinNumber(createdVoucher.budgetAlert.utilizationPercent))
        );
      } else if (createdVoucher.budgetAlert?.isWarning) {
        toast.warning(
          getTranslation(lang, 'expenses.budgetWarningToast')
            .replace('{category}', createdVoucher.budgetAlert.categoryName)
            .replace('{percent}', formatLatinNumber(createdVoucher.budgetAlert.utilizationPercent))
        );
      }

      setIsVoucherModalOpen(false);
      setVAmount('');
      setVRecipient('');
      setVNotes('');
      setVAutoApprove(false);
      setVSplitAcrossBranches(false);
      await loadExpenseData();
      loadTreasuryAccounts();
      if (typeof window !== 'undefined') {
        window.dispatchEvent(new CustomEvent('erp_treasury_updated'));
      }
    } catch (err) {
      toast.error(translateExpenseApiError(lang, err));
    } finally {
      setIsSubmittingVoucher(false);
    }
  };

  const handleConfirmApprove = async () => {
    if (!voucherToApprove) return;
    try {
      const approvedRaw = await approveExpenseVoucherApi(voucherToApprove.id, {
        cashBoxId: voucherToApprove.treasuryAccountId || null,
        paymentSource: voucherToApprove.paymentSource || null,
        shiftId: voucherToApprove.shiftId || null,
      });
      const approvedDto = normalizeVoucherDto(approvedRaw as unknown as RawVoucherPayload);
      toast.success(getTranslation(lang, 'expenses.approveSuccess'));
      if (approvedDto.budgetAlert?.isExceeded) {
        toast.warning(
          getTranslation(lang, 'expenses.budgetExceededToast')
            .replace('{category}', approvedDto.budgetAlert.categoryName)
            .replace('{percent}', formatLatinNumber(approvedDto.budgetAlert.utilizationPercent))
        );
      } else if (approvedDto.budgetAlert?.isWarning) {
        toast.warning(
          getTranslation(lang, 'expenses.budgetWarningToast')
            .replace('{category}', approvedDto.budgetAlert.categoryName)
            .replace('{percent}', formatLatinNumber(approvedDto.budgetAlert.utilizationPercent))
        );
      }
      setVoucherToApprove(null);
      await loadExpenseData();
      loadTreasuryAccounts();
      if (typeof window !== 'undefined') {
        window.dispatchEvent(new CustomEvent('erp_treasury_updated'));
      }
    } catch (err) {
      toast.error(translateExpenseApiError(lang, err));
    }
  };

  const handleRejectVoucher = async (v: ExpenseVoucher) => {
    try {
      await rejectExpenseVoucherApi(v.id);
      toast.success(getTranslation(lang, 'expenses.rejectSuccess'));
      await loadExpenseData();
    } catch (err) {
      toast.error(translateExpenseApiError(lang, err));
    }
  };

  const handleConfirmVoid = async () => {
    if (!voucherToVoid) return;
    setVoidError('');
    const trimmed = voidReason.trim();
    if (trimmed.length < 3) {
      setVoidError(getTranslation(lang, 'errors.EXPENSES.ERR_REVERSAL_REASON_REQUIRED'));
      return;
    }

    setIsVoiding(true);
    try {
      await reverseExpenseVoucherApi(voucherToVoid.id, trimmed);
      setVoucherToVoid(null);
      setVoidReason('');
      setVoidError('');
      toast.success(getTranslation(lang, 'expenses.voidSuccess'));
      await loadExpenseData();
      loadTreasuryAccounts();
      if (typeof window !== 'undefined') {
        window.dispatchEvent(new CustomEvent('erp_treasury_updated'));
      }
    } catch (err) {
      setVoidError(translateExpenseApiError(lang, err));
    } finally {
      setIsVoiding(false);
    }
  };

  const handleSaveBudget = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!budgetEditTarget) return;
    const limitAmount = Number(budgetEditTarget.limitAmount);
    const warningThreshold = Number(budgetEditTarget.warningThresholdPercent);
    if (!Number.isFinite(limitAmount) || limitAmount < 0) {
      toast.error(getTranslation(lang, 'errors.EXPENSES.ERR_INVALID_CATEGORY_BUDGET'));
      return;
    }
    if (!Number.isFinite(warningThreshold) || warningThreshold <= 0 || warningThreshold > 100) {
      toast.error(getTranslation(lang, 'errors.ERR.EXPENSES.ERR_EXPENSE_INVALID_BUDGET_THRESHOLD'));
      return;
    }

    setIsSavingBudget(true);
    try {
      await upsertExpenseBudgetApi({
        categoryId: budgetEditTarget.categoryId,
        branchId: branchFilter !== 'ALL' ? branchFilter : null,
        limitAmount,
        warningThresholdPercent: warningThreshold,
      });
      toast.success(getTranslation(lang, 'expenses.budgetSavedToast'));
      setBudgetEditTarget(null);
      await loadExpenseData();
    } catch (err) {
      toast.error(translateExpenseApiError(lang, err));
    } finally {
      setIsSavingBudget(false);
    }
  };

  if (isAllBranchesMode) {
    return (
      <div className="view-content-wrapper fade-in" dir={isAr ? 'rtl' : 'ltr'}>
        <BranchRequiredNotice lang={lang} />
      </div>
    );
  }

  return (
    <div className="view-content-wrapper fade-in" dir={isAr ? 'rtl' : 'ltr'}>
      {/* Module Header */}
      <div className="module-header-clean">
        <div className="module-context-box">
          <p className="module-context-subtitle">
            <DollarSign size={16} className="text-primary" />
            <span>{getTranslation(lang, 'expenses.subtitle')}</span>
          </p>
        </div>

        <div className="module-actions-wrap flex items-center gap-2 flex-wrap">
          <button
            type="button"
            className="btn-clean-secondary inline-flex items-center gap-1.5"
            disabled={isSeedingDefaults}
            onClick={handleSeedDefaults}
          >
            {isSeedingDefaults ? <RefreshCw size={14} className="animate-spin" /> : <Sparkles size={14} />}
            <span>{getTranslation(lang, 'expenses.seedDefaultsBtn')}</span>
          </button>

          <button
            type="button"
            className="btn-clean-primary"
            onClick={openNewVoucherModal}
          >
            <Plus size={15} />
            <span>{getTranslation(lang, 'expenses.newVoucher')}</span>
          </button>
        </div>
      </div>

      {/* KPI Strip */}
      <div className="module-kpi-grid">
        <div className="module-kpi-card">
          <div className="module-kpi-info">
            <span className="module-kpi-label">{getTranslation(lang, 'expenses.totalOperationalExpenses')}</span>
            <div className="module-kpi-value font-mono text-destructive tabular-nums" dir="ltr">
              {formatMoney(totalApproved)}
            </div>
          </div>
          <div className="module-kpi-icon rose">
            <TrendingUp size={20} />
          </div>
        </div>

        <div className="module-kpi-card">
          <div className="module-kpi-info">
            <span className="module-kpi-label">{getTranslation(lang, 'expenses.approvedExpensesMonth')}</span>
            <div className="module-kpi-value font-mono text-amber-600 dark:text-amber-400 tabular-nums" dir="ltr">
              {formatMoney(monthlyApproved)}
            </div>
          </div>
          <div className="module-kpi-icon amber">
            <DollarSign size={20} />
          </div>
        </div>

        <div className="module-kpi-card">
          <div className="module-kpi-info">
            <span className="module-kpi-label">{getTranslation(lang, 'expenses.pendingCount')}</span>
            <div className="module-kpi-value tabular-nums">
              {formatLatinNumber(pendingCount)} <span className="kpi-sub-unit" dir="ltr">({formatMoney(pendingAmount)})</span>
            </div>
          </div>
          <div className="module-kpi-icon indigo">
            <Clock size={20} />
          </div>
        </div>

        <div
          className="module-kpi-card cursor-pointer"
          onClick={() => setActiveTab(dueRecurringRules.length > 0 ? 'RECURRING' : 'BUDGETS')}
        >
          <div className="module-kpi-info">
            <span className="module-kpi-label">
              {dueRecurringRules.length > 0
                ? getTranslation(lang, 'expenses.dueRecurringCardLabel')
                : getTranslation(lang, 'expenses.budgetCountLabel')}
            </span>
            <div className="module-kpi-value tabular-nums">
              {dueRecurringRules.length > 0 ? (
                <>
                  {formatLatinNumber(dueRecurringRules.length)}{' '}
                  <span className="kpi-sub-unit">{getTranslation(lang, 'ui.recurringExpenses.dueBadge')}</span>
                </>
              ) : (
                <span className="text-sm font-semibold">
                  {getTranslation(lang, 'expenses.budgetAlertSummary').replace(
                    '{count}',
                    formatLatinNumber(alertBudgetCount)
                  )}
                </span>
              )}
            </div>
          </div>
          <div className="module-kpi-icon purple">
            <CalendarClock size={20} />
          </div>
        </div>
      </div>

      {/* Navigation Tabs */}
      <div className="module-filter-pills mb-4 flex-wrap">
        <button
          type="button"
          className={`module-filter-pill ${activeTab === 'VOUCHERS' ? 'active' : ''}`}
          onClick={() => setActiveTab('VOUCHERS')}
        >
          <FileText size={14} />
          <span>{getTranslation(lang, 'expenses.tabVouchers')}</span>
        </button>
        <button
          type="button"
          className={`module-filter-pill ${activeTab === 'RECURRING' ? 'active' : ''}`}
          onClick={() => setActiveTab('RECURRING')}
        >
          <CalendarClock size={14} />
          <span>{getTranslation(lang, 'expenses.tabRecurring')}</span>
        </button>
        <button
          type="button"
          className={`module-filter-pill ${activeTab === 'BUDGETS' ? 'active' : ''}`}
          onClick={() => setActiveTab('BUDGETS')}
        >
          <Tag size={14} />
          <span>{getTranslation(lang, 'expenses.tabBudgets')}</span>
          {alertBudgetCount > 0 && (
            <span className="ms-1 px-1.5 py-0.5 rounded-full bg-amber-500/20 text-amber-700 dark:text-amber-300 text-[10px] font-bold tabular-nums">
              {formatLatinNumber(alertBudgetCount)}
            </span>
          )}
        </button>
        <button
          type="button"
          className={`module-filter-pill ${activeTab === 'PROFITABILITY' ? 'active' : ''}`}
          onClick={() => setActiveTab('PROFITABILITY')}
        >
          <TrendingUp size={14} />
          <span>{getTranslation(lang, 'expenses.tabProfitability')}</span>
        </button>
      </div>

      {accountsError && (
        <div role="alert" className="mb-4 p-3 rounded-xl bg-rose-500/10 border border-rose-500/30 text-rose-700 dark:text-rose-300 text-xs flex items-center gap-2">
          <AlertTriangle size={15} className="shrink-0" />
          <span>{accountsError}</span>
        </div>
      )}

      {recurringError && (
        <div role="alert" className="mb-4 p-3 rounded-xl bg-rose-500/10 border border-rose-500/30 text-rose-700 dark:text-rose-300 text-xs flex items-center gap-2">
          <AlertTriangle size={15} className="shrink-0" />
          <span>{recurringError}</span>
        </div>
      )}

      {/* Error banner if API failed */}
      {loadError && (
        <div className="mb-4 p-3 rounded-xl bg-rose-500/10 border border-rose-500/30 text-rose-700 dark:text-rose-300 text-xs flex items-center justify-between gap-2">
          <div className="flex items-center gap-2">
            <AlertTriangle size={15} className="shrink-0" />
            <span>{loadError}</span>
          </div>
          <button
            type="button"
            onClick={() => void loadExpenseData()}
            className="px-2.5 py-1 rounded-lg border border-rose-500/30 hover:bg-rose-500/10 font-semibold"
          >
            {getTranslation(lang, 'expenses.applyFiltersBtn')}
          </button>
        </div>
      )}

      {/* Tab 1: VOUCHERS */}
      {activeTab === 'VOUCHERS' && (
        <>
          {dueRecurringRules.length > 0 && (
            <div className="mb-4 bg-amber-500/10 border border-amber-500/30 rounded-2xl p-4 space-y-3">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <div className="flex items-center gap-2.5">
                  <div className="p-2 rounded-xl bg-amber-500/20 text-amber-700 dark:text-amber-300">
                    <BellRing size={17} />
                  </div>
                  <div>
                    <h4 className="text-sm font-bold text-foreground">
                      {getTranslation(lang, 'ui.recurringExpenses.dueBannerTitle').replace(
                        '{count}',
                        formatLatinNumber(dueRecurringRules.length)
                      )}
                    </h4>
                    <p className="text-xs text-muted-foreground">
                      {getTranslation(lang, 'ui.recurringExpenses.dueBannerSubtitle')}
                    </p>
                  </div>
                </div>
              </div>

              <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-2.5">
                {dueRecurringRules.map(rule => (
                  <div
                    key={rule.id}
                    className="bg-card border border-border rounded-xl p-3 flex items-center justify-between gap-3 shadow-xs"
                  >
                    <div className="min-w-0">
                      <div className="text-xs font-bold text-foreground truncate">{rule.title}</div>
                      <div className="flex items-center gap-2 text-[11px] text-muted-foreground mt-0.5 tabular-nums" dir="ltr">
                        <span className="font-semibold text-amber-600 dark:text-amber-400">
                          {formatMoney(rule.amount)}
                        </span>
                        <span>•</span>
                        <span>{formatDueDateDDMMYYYY(rule.nextDueDate)}</span>
                      </div>
                    </div>
                    <button
                      type="button"
                      onClick={() => setConfirmRecurringTarget(rule)}
                      className="shrink-0 inline-flex items-center gap-1 px-2.5 py-1.5 rounded-lg bg-primary text-primary-foreground hover:bg-primary/90 text-xs font-semibold shadow-xs transition-all"
                    >
                      <CheckCircle2 size={13} />
                      <span>{getTranslation(lang, 'ui.recurringExpenses.confirmPaymentBtn')}</span>
                    </button>
                  </div>
                ))}
              </div>
            </div>
          )}

          {/* Filter Toolbar */}
          <div className="module-toolbar flex-wrap gap-2.5">
            <div className="module-search-box">
              <Search size={16} />
              <input
                type="text"
                placeholder={getTranslation(lang, 'expenses.searchPlaceholder')}
                value={searchQuery}
                onChange={e => setSearchQuery(e.target.value)}
              />
            </div>

            <div className="module-filter-pills">
              {([
                { id: 'ALL', label: getTranslation(lang, 'expenses.filterAll') },
                { id: 'Draft', label: getTranslation(lang, 'expenses.filterPending') },
                { id: 'Approved', label: getTranslation(lang, 'expenses.filterApproved') },
                { id: 'Reversed', label: getTranslation(lang, 'expenses.filterVoided') },
                { id: 'Rejected', label: getTranslation(lang, 'expenses.filterRejected') },
              ] as const).map(pill => (
                <button
                  key={pill.id}
                  type="button"
                  className={`module-filter-pill ${statusFilter === pill.id ? 'active' : ''}`}
                  onClick={() => setStatusFilter(pill.id)}
                >
                  {pill.label}
                </button>
              ))}
            </div>

            <div className="flex items-center gap-2 flex-wrap">
              <Filter size={14} className="text-muted-foreground" />
              <select
                className="select-clean px-3 py-1.5 text-xs rounded-lg"
                value={groupFilter}
                onChange={e => setGroupFilter(e.target.value as 'ALL' | ExpenseGroupType)}
                aria-label={getTranslation(lang, 'expenses.groupTypeLabel')}
              >
                <option value="ALL">{getTranslation(lang, 'expenses.groupAll')}</option>
                <option value="Fixed">{getTranslation(lang, 'expenses.groupFixed')}</option>
                <option value="Variable">{getTranslation(lang, 'expenses.groupVariable')}</option>
                <option value="Marketing">{getTranslation(lang, 'expenses.groupMarketing')}</option>
                <option value="HiddenLoss">{getTranslation(lang, 'expenses.groupHiddenLoss')}</option>
              </select>

              {categories.length > 0 && (
                <select
                  className="select-clean px-3 py-1.5 text-xs rounded-lg"
                  value={categoryFilter}
                  onChange={e => setCategoryFilter(e.target.value)}
                  aria-label={getTranslation(lang, 'expenses.category')}
                >
                  <option value="ALL">{getTranslation(lang, 'expenses.allCategories')}</option>
                  {categories.map(c => (
                    <option key={c.id} value={c.id}>
                      {resolveCategoryDisplayName(lang, c)}
                    </option>
                  ))}
                </select>
              )}

              {branches.length > 0 && (
                <select
                  className="select-clean px-3 py-1.5 text-xs rounded-lg"
                  value={branchFilter}
                  onChange={e => setBranchFilter(e.target.value)}
                  aria-label={getTranslation(lang, 'expenses.filterBranchLabel')}
                >
                  <option value="ALL">{getTranslation(lang, 'expenses.allBranchesLabel')}</option>
                  {branches.map(b => (
                    <option key={b.id} value={b.id}>
                      {b.name}
                    </option>
                  ))}
                </select>
              )}

              <select
                className="select-clean px-3 py-1.5 text-xs rounded-lg"
                value={budgetFilter}
                onChange={e => setBudgetFilter(e.target.value as BudgetFilterOption)}
                aria-label={getTranslation(lang, 'expenses.budgetStatusAll')}
              >
                <option value="ALL">{getTranslation(lang, 'expenses.budgetStatusAll')}</option>
                <option value="WARNING">{getTranslation(lang, 'expenses.budgetStatusWarning')}</option>
                <option value="EXCEEDED">{getTranslation(lang, 'expenses.budgetStatusExceeded')}</option>
                <option value="WITHIN">{getTranslation(lang, 'expenses.budgetStatusWithin')}</option>
              </select>

              <input
                type="date"
                dir="ltr"
                aria-label={getTranslation(lang, 'expenses.fromDateLabel')}
                value={fromDate}
                onChange={e => setFromDate(e.target.value)}
                className="input-clean px-2.5 py-1.5 text-xs rounded-lg"
              />
              <input
                type="date"
                dir="ltr"
                aria-label={getTranslation(lang, 'expenses.toDateLabel')}
                value={toDate}
                onChange={e => setToDate(e.target.value)}
                className="input-clean px-2.5 py-1.5 text-xs rounded-lg"
              />
            </div>
          </div>

          {/* Vouchers Table */}
          <div className="panel-clean">
            <div className="table-responsive">
              <table className="table-clean">
                <thead>
                  <tr>
                    <th>{getTranslation(lang, 'expenses.voucherNumber')}</th>
                    <th>{getTranslation(lang, 'expenses.category')}</th>
                    <th>{getTranslation(lang, 'expenses.paymentSourceColumn')} / {getTranslation(lang, 'expenses.cashBox')}</th>
                    <th>{getTranslation(lang, 'expenses.multiBranchColumn')}</th>
                    <th>{getTranslation(lang, 'expenses.beneficiary')}</th>
                    <th>{getTranslation(lang, 'expenses.amount')}</th>
                    <th>{getTranslation(lang, 'expenses.voucherDate')}</th>
                    <th>{getTranslation(lang, 'expenses.status')}</th>
                    <th className="text-center">{getTranslation(lang, 'expenses.actions')}</th>
                  </tr>
                </thead>
                <tbody>
                  {isLoadingData && filteredVouchers.length === 0 ? (
                    <tr>
                      <td colSpan={9} className="p-8 text-center text-xs text-muted-foreground">
                        <RefreshCw size={18} className="animate-spin inline me-2" />
                        <span>{getTranslation(lang, 'expenses.applyFiltersBtn')}</span>
                      </td>
                    </tr>
                  ) : filteredVouchers.length === 0 ? (
                    <tr>
                      <td colSpan={9} className="p-0">
                        <EmptyState
                          lang={lang}
                          icon={<FileText size={22} />}
                          title={getTranslation(lang, 'expenses.noVouchersFound')}
                        />
                      </td>
                    </tr>
                  ) : (
                    filteredVouchers.map(v => {
                      const isReversed = isReversedOrVoidStatus(v.status);
                      const matchedCat = categories.find(c => c.id === v.categoryId);
                      const catDisplay = matchedCat
                        ? resolveCategoryDisplayName(lang, matchedCat)
                        : v.categoryName || getTranslation(lang, 'expenses.uncategorized');
                      const branchName = v.branchId
                        ? branches.find(b => b.id === v.branchId)?.name
                        : null;

                      return (
                        <tr key={v.id} className={isReversed ? 'opacity-70 bg-muted/20' : ''}>
                          <td className="font-mono font-bold text-primary" dir="ltr">
                            {v.voucherNo}
                          </td>
                          <td>
                            <div className="font-semibold text-foreground" dir="auto">
                              {catDisplay}
                            </div>
                            <span className="inline-block mt-0.5 px-1.5 py-0.5 rounded bg-muted text-[10px] font-medium text-muted-foreground">
                              {getTranslation(lang, getGroupTranslationKey(v.groupType || matchedCat?.groupType))}
                            </span>
                          </td>
                          <td>
                            <div className="inline-flex items-center gap-1.5 text-xs text-foreground">
                              <Wallet size={13} className="text-muted-foreground shrink-0" />
                              <span dir="auto">
                                {v.treasuryAccountName ||
                                  treasuryAccounts.find(a => a.id === v.treasuryAccountId)?.name ||
                                  getTranslation(lang, getPaymentSourceTranslationKey(v.paymentSource))}
                              </span>
                            </div>
                            <div className="text-[11px] text-muted-foreground mt-0.5">
                              {getTranslation(lang, getPaymentSourceTranslationKey(v.paymentSource))}
                            </div>
                          </td>
                          <td>
                            {v.allocations && v.allocations.length > 0 ? (
                              <div className="flex flex-wrap gap-1">
                                {v.allocations.map((alloc, idx) => (
                                  <span
                                    key={alloc.id || `${v.id}-alloc-${idx}`}
                                    className="inline-flex items-center gap-1 px-1.5 py-0.5 rounded bg-primary/10 text-primary text-[10px] font-medium tabular-nums"
                                  >
                                    <Building2 size={10} />
                                    <span>{alloc.branchName || alloc.branchId}</span>
                                    <span dir="ltr">({formatLatinNumber(alloc.allocationPercentage)}%)</span>
                                  </span>
                                ))}
                              </div>
                            ) : (
                              <span className="text-xs text-muted-foreground">
                                {branchName || getTranslation(lang, 'expenses.allBranchesLabel')}
                              </span>
                            )}
                          </td>
                          <td>
                            <span
                              className={`font-semibold ${isReversed ? 'line-through text-muted-foreground' : 'text-foreground'}`}
                              dir="auto"
                            >
                              {v.recipient || '—'}
                            </span>
                            {v.notes && (
                              <span className="block text-[11px] text-muted-foreground" dir="auto">
                                {v.notes}
                              </span>
                            )}
                            {isReversed && v.voidReason && (
                              <span className="block text-[11px] text-amber-700 dark:text-amber-400 mt-0.5" dir="auto">
                                {getTranslation(lang, 'expenses.reversalReasonLabel')}: {v.voidReason}
                              </span>
                            )}
                          </td>
                          <td
                            className={`font-bold font-mono tabular-nums ${
                              isReversed
                                ? 'line-through text-muted-foreground'
                                : v.amount < 0
                                  ? 'text-emerald-600 dark:text-emerald-400'
                                  : 'text-destructive'
                            }`}
                            dir="ltr"
                          >
                            {formatMoney(v.amount)}
                          </td>
                          <td className="text-xs text-muted-foreground tabular-nums" dir="ltr">
                            {(v.createdAt || '').slice(0, 10)}
                          </td>
                          <td>
                            <StatusBadge
                              tone={
                                isEffectivePostedStatus(v.status)
                                  ? 'emerald'
                                  : v.status === 'Rejected'
                                    ? 'rose'
                                    : v.status === 'Reversal'
                                      ? 'amber'
                                      : isReversed
                                        ? 'slate'
                                        : 'amber'
                              }
                              dot
                              label={
                                isEffectivePostedStatus(v.status)
                                  ? getTranslation(lang, 'expenses.approved')
                                  : v.status === 'Reversal'
                                    ? getTranslation(lang, 'expenses.reversalStatusBadge')
                                    : v.status === 'Reversed'
                                      ? getTranslation(lang, 'expenses.reversedStatusBadge')
                                      : v.status === 'Voided'
                                        ? getTranslation(lang, 'expenses.voided')
                                        : v.status === 'Rejected'
                                          ? getTranslation(lang, 'expenses.rejected')
                                          : getTranslation(lang, 'expenses.draft')
                              }
                            />
                          </td>
                          <td className="text-center">
                            {v.status === 'Draft' || v.status === 'Pending' ? (
                              <div className="inline-flex gap-1.5">
                                <button
                                  type="button"
                                  className="btn-clean-primary py-1 px-2.5 text-[11px]"
                                  onClick={() => setVoucherToApprove(v)}
                                >
                                  <CheckCircle2 size={12} />
                                  <span>{getTranslation(lang, 'expenses.approve')}</span>
                                </button>
                                <button
                                  type="button"
                                  className="btn-clean-secondary py-1 px-2.5 text-[11px] text-destructive"
                                  onClick={() => handleRejectVoucher(v)}
                                >
                                  <XCircle size={12} />
                                  <span>{getTranslation(lang, 'expenses.reject')}</span>
                                </button>
                              </div>
                            ) : isEffectivePostedStatus(v.status) && !v.reversalOfExpenseId && canReverseVoucher ? (
                              <button
                                type="button"
                                onClick={() => {
                                  setVoucherToVoid(v);
                                  setVoidReason('');
                                  setVoidError('');
                                }}
                                title={getTranslation(lang, 'expenses.reverseEntryTooltip')}
                                aria-label={getTranslation(lang, 'expenses.reverseEntryTooltip')}
                                className="inline-flex items-center justify-center p-1.5 rounded-lg text-muted-foreground hover:text-amber-600 dark:hover:text-amber-400 hover:bg-muted transition-colors"
                              >
                                <RotateCcw size={15} />
                              </button>
                            ) : (
                              <span className="text-xs text-muted-foreground">—</span>
                            )}
                          </td>
                        </tr>
                      );
                    })
                  )}
                </tbody>
              </table>
            </div>
          </div>
        </>
      )}

      {/* Tab 2: RECURRING */}
      {activeTab === 'RECURRING' && (
        <RecurringExpensesTab
          lang={lang}
          categories={categories}
          onExpensesUpdated={() => {
            void loadExpenseData();
            loadDueRecurring();
          }}
          onCategoriesChange={setCategories}
        />
      )}

      {/* Tab 3: BUDGETS & CAPS */}
      {activeTab === 'BUDGETS' && (
        <div className="panel-clean p-4 space-y-4">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div>
              <h3 className="text-sm font-bold text-foreground m-0">
                {getTranslation(lang, 'expenses.tabBudgets')}
              </h3>
              <p className="text-xs text-muted-foreground mt-0.5 m-0">
                {getTranslation(lang, 'expenses.budgetLimitHint')}
              </p>
            </div>
            <button
              type="button"
              onClick={handleSeedDefaults}
              disabled={isSeedingDefaults}
              className="btn-clean-secondary inline-flex items-center gap-1.5 text-xs"
            >
              <Sparkles size={14} />
              <span>{getTranslation(lang, 'expenses.seedDefaultsBtn')}</span>
            </button>
          </div>

          {categories.length === 0 ? (
            <EmptyState
              lang={lang}
              icon={<Tag size={22} />}
              title={getTranslation(lang, 'expenses.noBudgetsFound')}
            />
          ) : (
            <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-3">
              {categories.map(cat => {
                const status = budgetByCategoryMap.get(cat.id);
                const cap = Number(status?.limitAmount ?? cat.monthlyBudgetCap ?? cat.budgetLimit ?? 0);
                const spent = Number(status?.spentThisMonth ?? 0);
                const threshold = Number(status?.warningThresholdPercent ?? 80);
                const pct =
                  cap > 0
                    ? Number(status?.utilizationPercent ?? Math.round((spent / cap) * 10000) / 100)
                    : 0;
                const isExceeded = Boolean(status?.isExceeded || (cap > 0 && spent > cap));
                const isWarning = Boolean(
                  status?.isWarning || (!isExceeded && cap > 0 && pct >= threshold)
                );

                return (
                  <div
                    key={cat.id}
                    className={`rounded-xl border p-4 bg-card space-y-3 ${
                      isExceeded
                        ? 'border-rose-500/40'
                        : isWarning
                          ? 'border-amber-500/40'
                          : 'border-border'
                    }`}
                  >
                    <div className="flex items-start justify-between gap-2">
                      <div className="min-w-0">
                        <div className="text-xs font-bold text-foreground truncate">
                          {resolveCategoryDisplayName(lang, cat)}
                        </div>
                        <span className="inline-block mt-0.5 px-1.5 py-0.5 rounded bg-muted text-[10px] font-medium text-muted-foreground">
                          {getTranslation(lang, getGroupTranslationKey(cat.groupType))}
                        </span>
                      </div>
                      <button
                        type="button"
                        onClick={() =>
                          setBudgetEditTarget({
                            categoryId: cat.id,
                            categoryName: resolveCategoryDisplayName(lang, cat),
                            limitAmount: String(cap > 0 ? cap : ''),
                            warningThresholdPercent: String(threshold || 80),
                          })
                        }
                        className="p-1.5 rounded-lg border border-border bg-background hover:bg-muted text-muted-foreground hover:text-foreground transition-colors"
                        title={getTranslation(lang, 'expenses.budgetSaveBtn')}
                      >
                        <Settings2 size={14} />
                      </button>
                    </div>

                    <div className="grid grid-cols-2 gap-2 text-xs">
                      <div>
                        <span className="block text-[11px] text-muted-foreground">
                          {getTranslation(lang, 'expenses.budgetSpentLabel')}
                        </span>
                        <span className="font-bold font-mono tabular-nums text-foreground" dir="ltr">
                          {formatMoney(spent)}
                        </span>
                      </div>
                      <div>
                        <span className="block text-[11px] text-muted-foreground">
                          {getTranslation(lang, 'expenses.budgetLimitMonthly')}
                        </span>
                        <span className="font-bold font-mono tabular-nums text-foreground" dir="ltr">
                          {cap > 0 ? formatMoney(cap) : getTranslation(lang, 'expenses.budgetUnlimited')}
                        </span>
                      </div>
                    </div>

                    {cap > 0 && (
                      <div className="space-y-1">
                        <div className="flex items-center justify-between text-[11px]">
                          <span className="text-muted-foreground">
                            {getTranslation(lang, 'expenses.budgetUtilizationLabel')}
                          </span>
                          <span
                            className={`font-bold tabular-nums ${
                              isExceeded
                                ? 'text-rose-600 dark:text-rose-400'
                                : isWarning
                                  ? 'text-amber-600 dark:text-amber-400'
                                  : 'text-emerald-600 dark:text-emerald-400'
                            }`}
                            dir="ltr"
                          >
                            {formatLatinNumber(pct)}%
                          </span>
                        </div>
                        <div className="h-2 rounded-full bg-muted overflow-hidden">
                          <div
                            className={`h-full transition-all ${
                              isExceeded
                                ? 'bg-rose-500'
                                : isWarning
                                  ? 'bg-amber-500'
                                  : 'bg-emerald-500'
                            }`}
                            style={{ width: `${Math.min(100, Math.max(0, pct))}%` }}
                          />
                        </div>
                      </div>
                    )}
                  </div>
                );
              })}
            </div>
          )}
        </div>
      )}

      {/* Tab 4: PROFITABILITY & BREAK-EVEN */}
      {activeTab === 'PROFITABILITY' && <ProfitabilityBreakEvenWidget lang={lang} />}

      {/* Modal: New Expense Voucher */}
      {isVoucherModalOpen && (
        <ModalBackdropPortal onClose={() => setIsVoucherModalOpen(false)} dir={isAr ? 'rtl' : 'ltr'}>
          <div
            className="modal-content glass-panel w-[94%] max-w-2xl rounded-2xl p-6 max-h-[90vh] flex flex-col overflow-hidden"
            onClick={e => e.stopPropagation()}
            dir={isAr ? 'rtl' : 'ltr'}
          >
            <div className="flex justify-between items-center mb-4 shrink-0">
              <div className="flex items-center gap-2">
                <div className="w-9 h-9 rounded-xl bg-destructive/10 text-destructive flex items-center justify-center">
                  <DollarSign size={20} />
                </div>
                <h3 className="m-0 text-base font-bold text-foreground">
                  {getTranslation(lang, 'expenses.newVoucher')}
                </h3>
              </div>
              <button
                type="button"
                onClick={() => setIsVoucherModalOpen(false)}
                className="p-1.5 rounded-lg text-muted-foreground hover:text-foreground hover:bg-muted transition-colors"
              >
                <X size={18} />
              </button>
            </div>

            <form onSubmit={handleCreateVoucher} className="flex-1 overflow-y-auto space-y-3.5 pe-1">
              <InlineCategorySelector
                lang={lang}
                categories={categories}
                value={vCategory}
                valueMode="id"
                onChange={setVCategory}
                onCategoriesChange={setCategories}
              />

              {/* Live Category Monthly Budget Preview */}
              {selectedCategoryBudget && selectedCategoryBudget.limitAmount > 0 && (
                <div
                  className={`p-3 rounded-xl border text-xs space-y-1.5 ${
                    selectedCategoryBudget.isExceeded
                      ? 'bg-rose-500/10 border-rose-500/30 text-rose-800 dark:text-rose-200'
                      : selectedCategoryBudget.isWarning
                        ? 'bg-amber-500/10 border-amber-500/30 text-amber-800 dark:text-amber-200'
                        : 'bg-muted/50 border-border text-foreground'
                  }`}
                >
                  <div className="flex items-center justify-between gap-2">
                    <span className="font-semibold">
                      {getTranslation(lang, 'expenses.budgetSpentLabel')}:{' '}
                      <span dir="ltr" className="font-mono">
                        {formatMoney(selectedCategoryBudget.spentThisMonth)}
                      </span>{' '}
                      / <span dir="ltr" className="font-mono">{formatMoney(selectedCategoryBudget.limitAmount)}</span>
                    </span>
                    <span className="font-bold tabular-nums" dir="ltr">
                      {formatLatinNumber(selectedCategoryBudget.utilizationPercent)}%
                    </span>
                  </div>
                  <div className="h-1.5 rounded-full bg-background/60 overflow-hidden">
                    <div
                      className={`h-full ${
                        selectedCategoryBudget.isExceeded
                          ? 'bg-rose-500'
                          : selectedCategoryBudget.isWarning
                            ? 'bg-amber-500'
                            : 'bg-emerald-500'
                      }`}
                      style={{
                        width: `${Math.min(100, Math.max(0, selectedCategoryBudget.utilizationPercent))}%`,
                      }}
                    />
                  </div>
                </div>
              )}

              <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                <div>
                  <label className="block text-xs font-semibold text-foreground mb-1">
                    {getTranslation(lang, 'expenses.paymentSourceLabel')}
                  </label>
                  <select
                    className="select-clean w-full px-3 py-2 rounded-lg text-sm"
                    value={vPaymentSource}
                    onChange={e => setVPaymentSource(e.target.value as ExpensePaymentSource)}
                  >
                    <option value="CashDrawer">{getTranslation(lang, 'expenses.sourceCashDrawer')}</option>
                    <option value="BankAccount">{getTranslation(lang, 'expenses.sourceBankAccount')}</option>
                    <option value="EWallet">{getTranslation(lang, 'expenses.sourceEWallet')}</option>
                    <option value="OwnerLoan">{getTranslation(lang, 'expenses.sourceOwnerLoan')}</option>
                    <option value="External">{getTranslation(lang, 'expenses.sourceExternal')}</option>
                  </select>
                </div>

                <div>
                  <label className="block text-xs font-semibold text-foreground mb-1">
                    {getTranslation(lang, 'expenses.paymentMethod')}
                  </label>
                  <select
                    className="select-clean w-full px-3 py-2 rounded-lg text-sm"
                    value={vPaymentMethod}
                    onChange={e => setVPaymentMethod(e.target.value as ExpensePaymentMethod)}
                  >
                    <option value="Cash">{getTranslation(lang, 'expenses.cash')}</option>
                    <option value="BankTransfer">{getTranslation(lang, 'expenses.bankTransfer')}</option>
                    <option value="Check">{getTranslation(lang, 'expenses.check')}</option>
                  </select>
                </div>
              </div>

              {vPaymentSource === 'CashDrawer' && (
                <div className="space-y-1">
                  <label className="block text-xs font-semibold text-foreground">
                    {getTranslation(lang, 'expenses.shiftIdLabel')}
                  </label>
                  <input
                    type="text"
                    dir="ltr"
                    value={vShiftId}
                    onChange={e => setVShiftId(e.target.value)}
                    placeholder="SHF-..."
                    className="input-clean w-full px-3 py-2 rounded-lg text-xs font-mono"
                  />
                  <p className="text-[11px] text-muted-foreground m-0">
                    {getTranslation(lang, 'expenses.shiftAutoDetectedHint')}
                  </p>
                </div>
              )}

              {requiresCashBox ? (
                <div>
                  <label className="block text-xs font-semibold text-foreground mb-1">
                    {getTranslation(lang, 'expenses.cashBox')}
                  </label>
                  <select
                    className="select-clean w-full px-3 py-2 rounded-lg text-sm"
                    value={vAccount}
                    onChange={e => setVAccount(e.target.value)}
                    required
                  >
                    {treasuryAccounts.map(a => (
                      <option key={a.id} value={a.id}>
                        {a.name} ({formatLatinNumber(a.currentBalance)} {a.currency})
                      </option>
                    ))}
                  </select>
                </div>
              ) : (
                <p className="text-xs text-muted-foreground p-2.5 rounded-lg bg-muted/40 border border-border">
                  {getTranslation(lang, 'expenses.externalNoCashBoxHint')}
                </p>
              )}

              <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                <div>
                  <label className="block text-xs font-semibold text-foreground mb-1">
                    {getTranslation(lang, 'expenses.amount')}
                  </label>
                  <input
                    type="number"
                    step="0.01"
                    min="0.01"
                    dir="ltr"
                    placeholder="0.00"
                    value={vAmount}
                    onChange={e => setVAmount(e.target.value ? Number(e.target.value) : '')}
                    required
                    className="input-clean w-full px-3 py-2 rounded-lg font-mono font-bold tabular-nums text-sm"
                  />
                </div>

                <div>
                  <label className="block text-xs font-semibold text-foreground mb-1">
                    {getTranslation(lang, 'expenses.voucherDate')}
                  </label>
                  <input
                    type="date"
                    dir="ltr"
                    value={vDate}
                    onChange={e => setVDate(e.target.value)}
                    required
                    className="input-clean w-full px-3 py-2 rounded-lg text-sm"
                  />
                </div>
              </div>

              <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                <div>
                  <label className="block text-xs font-semibold text-foreground mb-1">
                    {getTranslation(lang, 'expenses.beneficiary')}
                  </label>
                  <input
                    type="text"
                    value={vRecipient}
                    onChange={e => setVRecipient(e.target.value)}
                    required
                    className="input-clean w-full px-3 py-2 rounded-lg text-sm"
                  />
                </div>

                {!vSplitAcrossBranches && branches.length > 0 && (
                  <div>
                    <label className="block text-xs font-semibold text-foreground mb-1">
                      {getTranslation(lang, 'expenses.branchScopeLabel')}
                    </label>
                    <select
                      className="select-clean w-full px-3 py-2 rounded-lg text-sm"
                      value={vBranchId}
                      onChange={e => setVBranchId(e.target.value)}
                    >
                      <option value="">{getTranslation(lang, 'expenses.allBranchesLabel')}</option>
                      {branches.map(b => (
                        <option key={b.id} value={b.id}>
                          {b.name}
                        </option>
                      ))}
                    </select>
                  </div>
                )}
              </div>

              {/* Multi-Branch Cost Allocation Editor */}
              {branches.length > 1 && (
                <div className="rounded-xl border border-border bg-muted/30 p-3 space-y-2.5">
                  <div className="flex items-center justify-between gap-2 flex-wrap">
                    <label className="inline-flex items-center gap-2 text-xs font-semibold text-foreground cursor-pointer">
                      <input
                        type="checkbox"
                        checked={vSplitAcrossBranches}
                        onChange={e => handleToggleBranchSplit(e.target.checked)}
                        className="rounded border-border"
                      />
                      <span>{getTranslation(lang, 'expenses.splitMultiBranch')}</span>
                    </label>
                    {vSplitAcrossBranches && (
                      <div className="flex items-center gap-1.5">
                        <button
                          type="button"
                          onClick={handleSplitEvenly}
                          className="px-2 py-1 rounded-md border border-border bg-card hover:bg-muted text-[11px] font-medium"
                        >
                          {getTranslation(lang, 'expenses.splitEvenlyBtn')}
                        </button>
                        <button
                          type="button"
                          onClick={() =>
                            setVAllocations(prev => [
                              ...prev,
                              {
                                key: `alloc-${Date.now()}`,
                                branchId: branches[0]?.id || '',
                                percentage: '0',
                              },
                            ])
                          }
                          className="px-2 py-1 rounded-md bg-primary/10 text-primary hover:bg-primary/20 text-[11px] font-semibold"
                        >
                          <Plus size={11} className="inline me-0.5" />
                          {getTranslation(lang, 'expenses.addBranchSplitBtn')}
                        </button>
                      </div>
                    )}
                  </div>

                  {vSplitAcrossBranches && (
                    <div className="space-y-2">
                      <p className="text-[11px] text-muted-foreground m-0">
                        {getTranslation(lang, 'expenses.splitModeHint')}
                      </p>
                      {vAllocations.map((row, idx) => {
                        const pct = Number(row.percentage) || 0;
                        const amtPreview = Number(vAmount) > 0 ? (Number(vAmount) * pct) / 100 : 0;
                        return (
                          <div key={row.key} className="grid grid-cols-12 gap-2 items-center">
                            <div className="col-span-5">
                              <select
                                className="select-clean w-full px-2.5 py-1.5 rounded-lg text-xs"
                                value={row.branchId}
                                onChange={e =>
                                  setVAllocations(prev =>
                                    prev.map((item, i) =>
                                      i === idx ? { ...item, branchId: e.target.value } : item
                                    )
                                  )
                                }
                              >
                                {branches.map(b => (
                                  <option key={b.id} value={b.id}>
                                    {b.name}
                                  </option>
                                ))}
                              </select>
                            </div>
                            <div className="col-span-3">
                              <input
                                type="number"
                                step="0.01"
                                min="0"
                                max="100"
                                dir="ltr"
                                value={row.percentage}
                                onChange={e =>
                                  setVAllocations(prev =>
                                    prev.map((item, i) =>
                                      i === idx ? { ...item, percentage: e.target.value } : item
                                    )
                                  )
                                }
                                placeholder="%"
                                className="input-clean w-full px-2.5 py-1.5 rounded-lg text-xs font-mono tabular-nums"
                              />
                            </div>
                            <div className="col-span-3 text-xs font-mono tabular-nums text-muted-foreground text-end" dir="ltr">
                              {formatMoney(amtPreview)}
                            </div>
                            <div className="col-span-1 text-end">
                              <button
                                type="button"
                                disabled={vAllocations.length <= 1}
                                onClick={() =>
                                  setVAllocations(prev => prev.filter((_, i) => i !== idx))
                                }
                                className="p-1 text-muted-foreground hover:text-rose-600 disabled:opacity-40"
                              >
                                <Trash2 size={13} />
                              </button>
                            </div>
                          </div>
                        );
                      })}
                      <div
                        className={`text-[11px] font-semibold flex items-center justify-between pt-1 border-t border-border/60 ${
                          allocationValid ? 'text-emerald-600 dark:text-emerald-400' : 'text-rose-600 dark:text-rose-400'
                        }`}
                      >
                        <span>{getTranslation(lang, 'expenses.allocationPercentageLabel')}:</span>
                        <span className="font-mono tabular-nums" dir="ltr">
                          {formatLatinNumber(Number(allocationPercentSum.toFixed(2)))}%
                        </span>
                      </div>
                    </div>
                  )}
                </div>
              )}

              <div>
                <label className="block text-xs font-semibold text-foreground mb-1">
                  {getTranslation(lang, 'expenses.notes')}
                </label>
                <textarea
                  rows={2}
                  value={vNotes}
                  onChange={e => setVNotes(e.target.value)}
                  className="input-clean w-full px-3 py-2 rounded-lg text-sm resize-none"
                />
              </div>

              <label className="flex items-center gap-2 text-xs font-semibold text-foreground cursor-pointer">
                <input
                  type="checkbox"
                  checked={vAutoApprove}
                  onChange={e => setVAutoApprove(e.target.checked)}
                  className="rounded border-border"
                />
                <span>{getTranslation(lang, 'expenses.autoApproveOnSave')}</span>
              </label>

              <p className="my-1 text-xs text-muted-foreground flex items-center gap-1.5">
                <AlertTriangle size={14} className="text-amber-500 shrink-0" />
                <span>{getTranslation(lang, 'expenses.deductNotice')}</span>
              </p>

              <div className="flex justify-end gap-2.5 pt-2 border-t border-border">
                <button
                  type="button"
                  className="btn-clean-secondary"
                  onClick={() => setIsVoucherModalOpen(false)}
                >
                  {getTranslation(lang, 'expenses.cancel')}
                </button>
                <button
                  type="submit"
                  disabled={isSubmittingVoucher || (vSplitAcrossBranches && !allocationValid)}
                  className="btn-clean-primary disabled:opacity-50"
                >
                  {getTranslation(lang, 'expenses.save')}
                </button>
              </div>
            </form>
          </div>
        </ModalBackdropPortal>
      )}

      {/* Modal: Edit Monthly Category Budget */}
      {budgetEditTarget && (
        <ModalBackdropPortal onClose={() => setBudgetEditTarget(null)} dir={isAr ? 'rtl' : 'ltr'}>
          <div
            className="w-full max-w-md bg-card border border-border rounded-2xl shadow-2xl overflow-hidden"
            onClick={e => e.stopPropagation()}
            dir={isAr ? 'rtl' : 'ltr'}
          >
            <div className="flex items-center justify-between px-5 py-4 border-b border-border bg-muted/40">
              <h3 className="text-sm font-bold text-foreground m-0">
                {budgetEditTarget.categoryName}
              </h3>
              <button
                type="button"
                onClick={() => setBudgetEditTarget(null)}
                className="p-1.5 rounded-lg text-muted-foreground hover:text-foreground hover:bg-muted"
              >
                <X size={16} />
              </button>
            </div>
            <form onSubmit={handleSaveBudget} className="p-5 space-y-4">
              <div>
                <label className="block text-xs font-semibold text-foreground mb-1">
                  {getTranslation(lang, 'expenses.budgetLimitMonthly')}
                </label>
                <input
                  type="number"
                  step="0.01"
                  min="0"
                  dir="ltr"
                  value={budgetEditTarget.limitAmount}
                  onChange={e =>
                    setBudgetEditTarget(prev => (prev ? { ...prev, limitAmount: e.target.value } : null))
                  }
                  className="input-clean w-full px-3 py-2 rounded-lg text-sm font-mono tabular-nums"
                  required
                />
              </div>
              <div>
                <label className="block text-xs font-semibold text-foreground mb-1">
                  {getTranslation(lang, 'expenses.budgetThresholdPercent')}
                </label>
                <input
                  type="number"
                  step="1"
                  min="1"
                  max="100"
                  dir="ltr"
                  value={budgetEditTarget.warningThresholdPercent}
                  onChange={e =>
                    setBudgetEditTarget(prev =>
                      prev ? { ...prev, warningThresholdPercent: e.target.value } : null
                    )
                  }
                  className="input-clean w-full px-3 py-2 rounded-lg text-sm font-mono tabular-nums"
                  required
                />
              </div>
              <div className="flex justify-end gap-2 pt-2 border-t border-border">
                <button
                  type="button"
                  onClick={() => setBudgetEditTarget(null)}
                  className="btn-clean-secondary"
                >
                  {getTranslation(lang, 'expenses.cancel')}
                </button>
                <button
                  type="submit"
                  disabled={isSavingBudget}
                  className="btn-clean-primary disabled:opacity-50"
                >
                  {getTranslation(lang, 'expenses.budgetSaveBtn')}
                </button>
              </div>
            </form>
          </div>
        </ModalBackdropPortal>
      )}

      {/* Inline Confirm Modal for Due Recurring Bills Banner */}
      <ConfirmRecurringExpenseModal
        rule={confirmRecurringTarget}
        lang={lang}
        onClose={() => setConfirmRecurringTarget(null)}
        onConfirmed={() => {
          loadDueRecurring();
          void loadExpenseData();
          loadTreasuryAccounts();
        }}
      />

      {/* Confirmation Dialog: Approve & Deduct Voucher */}
      {voucherToApprove && (
        <ModalBackdropPortal onClose={() => setVoucherToApprove(null)} dir={isAr ? 'rtl' : 'ltr'}>
          <div
            className="modal-content glass-panel w-[92%] max-w-md rounded-2xl p-6"
            onClick={e => e.stopPropagation()}
            dir={isAr ? 'rtl' : 'ltr'}
          >
            <div className="flex items-center gap-2.5 mb-3.5">
              <div className="w-10 h-10 rounded-xl bg-emerald-500/15 text-emerald-600 dark:text-emerald-400 flex items-center justify-center">
                <CheckCircle2 size={22} />
              </div>
              <div>
                <h3 className="m-0 text-base font-bold text-foreground">
                  {getTranslation(lang, 'expenses.confirmApprove')}
                </h3>
                <span className="text-xs font-mono text-muted-foreground" dir="ltr">
                  {voucherToApprove.voucherNo}
                </span>
              </div>
            </div>

            <p className="text-xs text-muted-foreground leading-relaxed m-0 mb-4">
              {getTranslation(lang, 'expenses.confirmApproveMsg')}
            </p>

            <div className="bg-destructive/10 border border-destructive/20 rounded-xl p-3 mb-4 space-y-1">
              <div className="flex justify-between text-xs">
                <span className="text-muted-foreground">{getTranslation(lang, 'expenses.amount')}:</span>
                <span className="text-sm font-bold text-destructive font-mono tabular-nums" dir="ltr">
                  {formatMoney(voucherToApprove.amount)}
                </span>
              </div>
              <div className="flex justify-between text-xs">
                <span className="text-muted-foreground">{getTranslation(lang, 'expenses.cashBox')}:</span>
                <span className="font-semibold text-foreground">
                  {voucherToApprove.treasuryAccountName ||
                    voucherToApprove.treasuryAccountId ||
                    getTranslation(lang, getPaymentSourceTranslationKey(voucherToApprove.paymentSource))}
                </span>
              </div>
            </div>

            <div className="flex justify-end gap-2.5">
              <button
                type="button"
                className="btn-clean-secondary"
                onClick={() => setVoucherToApprove(null)}
              >
                {getTranslation(lang, 'expenses.cancel')}
              </button>
              <button
                type="button"
                className="px-4 py-2 rounded-xl bg-emerald-600 text-white hover:bg-emerald-700 text-xs font-semibold transition-colors"
                onClick={handleConfirmApprove}
              >
                {getTranslation(lang, 'expenses.approve')}
              </button>
            </div>
          </div>
        </ModalBackdropPortal>
      )}

      {/* Confirmation Dialog: Formal Ledger Reversal Entry */}
      {voucherToVoid && (
        <ModalBackdropPortal onClose={() => setVoucherToVoid(null)} dir={isAr ? 'rtl' : 'ltr'}>
          <div
            className="w-full max-w-md bg-card border border-border rounded-2xl shadow-2xl overflow-hidden animate-in zoom-in-95 duration-150"
            onClick={e => e.stopPropagation()}
            dir={isAr ? 'rtl' : 'ltr'}
          >
            <div className="flex items-center justify-between px-5 py-4 border-b border-border bg-muted/40">
              <div className="flex items-center gap-2.5">
                <div className="p-2 rounded-xl bg-amber-500/15 text-amber-600 dark:text-amber-400">
                  <RotateCcw size={18} />
                </div>
                <div>
                  <h3 className="text-base font-bold text-foreground">
                    {getTranslation(lang, 'expenses.voidConfirmTitle')}
                  </h3>
                  <span className="text-xs font-mono text-muted-foreground" dir="ltr">
                    {voucherToVoid.voucherNo}
                  </span>
                </div>
              </div>
              <button
                type="button"
                onClick={() => setVoucherToVoid(null)}
                className="p-1.5 rounded-lg text-muted-foreground hover:text-foreground hover:bg-muted transition-colors"
              >
                <X size={18} />
              </button>
            </div>

            <div className="p-5 space-y-4">
              <div className="p-3 rounded-xl bg-amber-500/10 border border-amber-500/30 text-amber-900 dark:text-amber-200 text-xs leading-relaxed">
                {getTranslation(lang, 'expenses.voidConfirmMsg')
                  .replace('{amount}', formatMoney(voucherToVoid.amount))
                  .replace(
                    '{account}',
                    voucherToVoid.treasuryAccountName ||
                      treasuryAccounts.find(a => a.id === voucherToVoid.treasuryAccountId)?.name ||
                      voucherToVoid.treasuryAccountId ||
                      getTranslation(lang, getPaymentSourceTranslationKey(voucherToVoid.paymentSource))
                  )}
              </div>

              {voidError && (
                <div className="p-3 rounded-xl bg-rose-500/10 border border-rose-500/30 text-rose-700 dark:text-rose-300 text-xs font-medium flex items-center gap-2">
                  <AlertTriangle size={15} className="shrink-0" />
                  <span>{voidError}</span>
                </div>
              )}

              <div className="space-y-1.5">
                <label className="text-xs font-semibold text-foreground">
                  {getTranslation(lang, 'expenses.reversalReasonLabel')} *
                </label>
                <textarea
                  rows={2}
                  autoFocus
                  value={voidReason}
                  onChange={e => {
                    setVoidReason(e.target.value);
                    if (voidError) setVoidError('');
                  }}
                  placeholder={getTranslation(lang, 'expenses.voidReasonPlaceholder')}
                  className="w-full px-3.5 py-2 rounded-xl bg-background border border-border text-sm text-foreground focus:outline-none focus:ring-2 focus:ring-primary/40 resize-none"
                />
              </div>

              <div className="flex items-center justify-end gap-2.5 pt-2 border-t border-border">
                <button
                  type="button"
                  onClick={() => setVoucherToVoid(null)}
                  className="px-4 py-2 rounded-xl border border-border bg-card hover:bg-muted text-sm font-medium text-foreground transition-colors"
                >
                  {getTranslation(lang, 'expenses.cancel')}
                </button>
                <button
                  type="button"
                  disabled={isVoiding || voidReason.trim().length < 3}
                  onClick={handleConfirmVoid}
                  className="px-5 py-2 rounded-xl bg-amber-600 text-white hover:bg-amber-700 text-sm font-semibold shadow-sm transition-all disabled:opacity-50"
                >
                  {getTranslation(lang, 'expenses.voidBtn')}
                </button>
              </div>
            </div>
          </div>
        </ModalBackdropPortal>
      )}
    </div>
  );
}
