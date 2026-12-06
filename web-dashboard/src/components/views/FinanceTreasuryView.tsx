import React, { useState, useEffect, useCallback } from 'react';
import {
  Wallet,
  ArrowDownLeft,
  ArrowUpRight,
  Search,
  Plus,
  CheckCircle2,
  CreditCard,
  Landmark,
  ArrowRightLeft,
  Pencil,
  EyeOff,
  Eye,
  X,
  AlertCircle,
  MessageCircle
} from '@/components/shared/icons';
import { LayoutGroup, motion } from 'motion/react';
import PageHero, { LeadPanel } from '@/components/shared/PageHero';
import { heroGhostButton, heroPrimaryButton } from '@/components/shared/page-hero-styles';
import KpiCard from '@/components/dashboard/KpiCard';
import { cn } from '@/lib/utils';
import {
  fetchTreasuryAccountsList,
  fetchTreasuryVouchers,
  createReceiptVoucher,
  createPaymentVoucher,
  transferTreasuryFunds,
  toggleTreasuryAccountActive,
  formatTreasuryErrorMessage,
  normalizeAccountSubtype,
  fetchVoucherCustomersList,
  fetchVoucherSuppliersList,
  TreasuryAccountRecord,
  TreasuryVoucherRecord,
  TreasuryVoucherPartyType,
  VoucherCustomerOption,
  VoucherSupplierOption
} from '../../services/treasuryService';
import { AddFinancialAccountModal } from '../treasury/AddFinancialAccountModal';
import { useSettings } from '../../context/settings-context';
import { useBranch } from '../../context/BranchContext';
import { BranchRequiredNotice } from '../layout/BranchRequiredNotice';
import { getTranslation } from '../../lib/i18n';
import { formatLatinDate, formatLatinDateTime, formatLatinNumber, formatLatinPercent } from '../../lib/formatters';
import { ModalBackdropPortal } from '../ui/dialog';
import { getStoredAuthSession } from '../../services/storageService';
import { formatReceiptVoucherWhatsAppMessage, openWhatsAppShare } from '../../utils/whatsappUtils';

interface FinanceTreasuryViewProps {
  lang: 'en' | 'ar';
  initialTab?: 'ACCOUNTS' | 'VOUCHERS';
}

const glideSpring = { type: 'spring', stiffness: 520, damping: 42, mass: 0.9 } as const;

export default function FinanceTreasuryView({ lang, initialTab = 'ACCOUNTS' }: FinanceTreasuryViewProps) {
  const isAr = lang === 'ar';
  const { financialSettings, settings, formatMoney } = useSettings();
  const { activeBranchId, isAllBranchesMode } = useBranch();
  const isIqdBase = financialSettings.baseCurrency.code === 'IQD' || settings?.baseCurrency === 'IQD';

  const [accounts, setAccounts] = useState<TreasuryAccountRecord[]>([]);
  const [vouchers, setVouchers] = useState<TreasuryVoucherRecord[]>([]);
  const [activeTab, setActiveTab] = useState<'ACCOUNTS' | 'VOUCHERS'>(initialTab);
  const [showHiddenAccounts, setShowHiddenAccounts] = useState(false);
  const [voucherTypeFilter, setVoucherTypeFilter] = useState<'ALL' | 'RECEIPT' | 'PAYMENT' | 'TRANSFER'>('ALL');
  const [searchQuery, setSearchQuery] = useState('');
  const [toastMsg, setToastMsg] = useState('');
  const [loadError, setLoadError] = useState('');

  // Receipt / Payment Voucher Modal State
  const [voucherModalMode, setVoucherModalMode] = useState<'RECEIPT' | 'PAYMENT' | null>(null);
  const [voucherAccountId, setVoucherAccountId] = useState('');
  const [voucherAmount, setVoucherAmount] = useState<number>(0);
  const [voucherPartyType, setVoucherPartyType] = useState<TreasuryVoucherPartyType>('Customer');
  const [voucherCustomerId, setVoucherCustomerId] = useState('');
  const [voucherSupplierId, setVoucherSupplierId] = useState('');
  const [voucherPartySearch, setVoucherPartySearch] = useState('');
  const [voucherCustomers, setVoucherCustomers] = useState<VoucherCustomerOption[]>([]);
  const [voucherSuppliers, setVoucherSuppliers] = useState<VoucherSupplierOption[]>([]);
  const [voucherPartyName, setVoucherPartyName] = useState('');
  const [voucherReference, setVoucherReference] = useState('');
  const [voucherNotes, setVoucherNotes] = useState('');
  const [voucherDate, setVoucherDate] = useState(() => new Date().toISOString().slice(0, 10));
  const [voucherError, setVoucherError] = useState('');
  const [isSubmittingVoucher, setIsSubmittingVoucher] = useState(false);

  // Transfer Modal State
  const [isTransferModalOpen, setIsTransferModalOpen] = useState(false);
  const [transferFromId, setTransferFromId] = useState('');
  const [transferToId, setTransferToId] = useState('');
  const [transferAmount, setTransferAmount] = useState<number>(0);
  const [transferReference, setTransferReference] = useState('');
  const [transferNotes, setTransferNotes] = useState('');
  const [transferDate, setTransferDate] = useState(() => new Date().toISOString().slice(0, 10));
  const [transferError, setTransferError] = useState('');
  const [isSubmittingTransfer, setIsSubmittingTransfer] = useState(false);

  // Add / Edit Account Modal State
  const [accountModalOpen, setAccountModalOpen] = useState(false);
  const [editingAccount, setEditingAccount] = useState<TreasuryAccountRecord | null>(null);

  useEffect(() => {
    if (initialTab) setActiveTab(initialTab);
  }, [initialTab]);

  const showToast = (msg: string) => {
    setToastMsg(msg);
    setTimeout(() => setToastMsg(''), 4000);
  };

  const loadTreasuryData = useCallback(async () => {
    setAccounts([]);
    setVouchers([]);
    setLoadError('');
    if (isAllBranchesMode) {
      return;
    }
    try {
      const [accList, voucherRes] = await Promise.all([
        fetchTreasuryAccountsList(true),
        fetchTreasuryVouchers({ page: 1, pageSize: 100 })
      ]);
      setAccounts(accList);
      setVouchers(voucherRes.items);
    } catch (err) {
      setLoadError(formatTreasuryErrorMessage(err, lang));
    }
  }, [activeBranchId, isAllBranchesMode, lang]);

  useEffect(() => {
    loadTreasuryData();
    const handler = () => {
      loadTreasuryData();
    };
    window.addEventListener('erp_treasury_updated', handler);
    window.addEventListener('erp_purchases_updated', handler);
    window.addEventListener('storage', handler);
    return () => {
      window.removeEventListener('erp_treasury_updated', handler);
      window.removeEventListener('erp_purchases_updated', handler);
      window.removeEventListener('storage', handler);
    };
  }, [loadTreasuryData]);

  const activeAccounts = accounts.filter(a => a.isActive);
  const hiddenCount = accounts.filter(a => !a.isActive).length;
  const displayedAccounts = showHiddenAccounts ? accounts : activeAccounts;

  const getAccountDisplayName = (acc: TreasuryAccountRecord) => {
    if (isAr) return acc.nameAr || acc.name;
    return acc.nameEn || acc.name;
  };

  const getAccountTypeLabel = (acc: TreasuryAccountRecord) => {
    const subtype = normalizeAccountSubtype(acc.accountSubtype, acc.accountType, acc.code, acc.name);
    if (subtype === 'ZAINCASH') return getTranslation(lang, 'finance.typeCardZainTitle');
    if (subtype === 'QICARD') return getTranslation(lang, 'finance.typeCardQiTitle');
    if (subtype === 'BANK') return getTranslation(lang, 'finance.typeCardBankTitle');
    return getTranslation(lang, 'finance.typeCardCashTitle');
  };

  // Liquidity totals from ACTIVE accounts only
  const totalLiquidityPrimary = activeAccounts.reduce((sum, acc) => sum + (acc.currentBalance || 0), 0);
  const cashVaultsPrimary = activeAccounts
    .filter(a => a.accountType === 'Cashbox')
    .reduce((sum, a) => sum + (a.currentBalance || 0), 0);
  const bankBalancesPrimary = activeAccounts
    .filter(a => a.accountType === 'BankAccount')
    .reduce((sum, a) => sum + (a.currentBalance || 0), 0);
  const walletBalancesPrimary = activeAccounts
    .filter(a => a.accountType === 'DigitalWallet')
    .reduce((sum, a) => sum + (a.currentBalance || 0), 0);

  const convertSecondary = (val: number) => (isIqdBase ? val / 1520 : val * 1520);
  const liquidityMix = [
    { id: 'cash', label: getTranslation(lang, 'finance.vaultCashLabel'), value: cashVaultsPrimary, bar: 'bg-amber-300' },
    { id: 'bank', label: getTranslation(lang, 'finance.bankBalancesLabel'), value: bankBalancesPrimary, bar: 'bg-sky-300' },
    { id: 'wallet', label: getTranslation(lang, 'finance.walletBalancesLabel'), value: walletBalancesPrimary, bar: 'bg-white' },
  ];
  const liquidityPositiveTotal = liquidityMix.reduce((sum, part) => sum + Math.max(part.value, 0), 0);
  const sectionTabs: { id: 'ACCOUNTS' | 'VOUCHERS'; label: string }[] = [
    { id: 'ACCOUNTS', label: getTranslation(lang, 'finance.tabAccounts') },
    { id: 'VOUCHERS', label: getTranslation(lang, 'finance.tabVouchers') },
  ];
  const fv = (key: string) => getTranslation(lang, `ui.financeView.${key}`);

  const openVoucherModal = async (mode: 'RECEIPT' | 'PAYMENT') => {
    setVoucherModalMode(mode);
    setVoucherAccountId(activeAccounts[0]?.id || '');
    setVoucherAmount(0);
    setVoucherPartyType(mode === 'RECEIPT' ? 'Customer' : 'Supplier');
    setVoucherCustomerId('');
    setVoucherSupplierId('');
    setVoucherPartySearch('');
    setVoucherPartyName('');
    setVoucherReference('');
    setVoucherNotes('');
    setVoucherDate(new Date().toISOString().slice(0, 10));
    setVoucherError('');

    try {
      if (mode === 'RECEIPT') {
        const list = await fetchVoucherCustomersList();
        setVoucherCustomers(list);
      } else {
        const list = await fetchVoucherSuppliersList();
        setVoucherSuppliers(list);
      }
    } catch (err: any) {
      setVoucherError(formatTreasuryErrorMessage(err, lang));
    }
  };

  const handleSubmitVoucher = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!voucherModalMode || isSubmittingVoucher) return;
    setVoucherError('');

    if (!voucherAccountId) {
      setVoucherError(formatTreasuryErrorMessage({ errorCode: 'ERR_TREASURY_ACCOUNT_REQUIRED' }, lang));
      return;
    }
    if (voucherAmount <= 0) {
      setVoucherError(formatTreasuryErrorMessage({ errorCode: 'ERR_INVALID_AMOUNT' }, lang));
      return;
    }
    if (voucherModalMode === 'RECEIPT' && voucherPartyType === 'Customer' && !voucherCustomerId) {
      setVoucherError(formatTreasuryErrorMessage({ errorCode: 'ERR_CUSTOMER_REQUIRED' }, lang));
      return;
    }
    if (voucherModalMode === 'PAYMENT' && voucherPartyType === 'Supplier' && !voucherSupplierId) {
      setVoucherError(formatTreasuryErrorMessage({ errorCode: 'ERR_SUPPLIER_REQUIRED' }, lang));
      return;
    }

    const chosenAcc = activeAccounts.find(a => a.id === voucherAccountId);
    if (voucherModalMode === 'PAYMENT' && chosenAcc && chosenAcc.currentBalance < voucherAmount) {
      setVoucherError(formatTreasuryErrorMessage({ errorCode: 'ERR_INSUFFICIENT_TREASURY_BALANCE' }, lang));
      return;
    }
    if (voucherModalMode === 'PAYMENT' && voucherPartyType === 'Supplier') {
      const chosenSup = voucherSuppliers.find(s => s.id === voucherSupplierId);
      if (chosenSup && voucherAmount > chosenSup.currentBalance) {
        setVoucherError(formatTreasuryErrorMessage({ errorCode: 'ERR_PAYMENT_EXCEEDS_SUPPLIER_BALANCE' }, lang));
        return;
      }
    }

    setIsSubmittingVoucher(true);
    try {
      const effectivePartyType: TreasuryVoucherPartyType =
        voucherModalMode === 'RECEIPT'
          ? (voucherPartyType === 'Customer' ? 'Customer' : 'General')
          : (voucherPartyType === 'Supplier' ? 'Supplier' : 'General');

      const payload = {
        accountId: voucherAccountId,
        amount: voucherAmount,
        partyType: effectivePartyType,
        customerId: effectivePartyType === 'Customer' ? voucherCustomerId : null,
        supplierId: effectivePartyType === 'Supplier' ? voucherSupplierId : null,
        partyName: effectivePartyType === 'General' ? (voucherPartyName.trim() || undefined) : undefined,
        reference: voucherReference.trim() || undefined,
        notes: voucherNotes.trim() || undefined,
        voucherDate
      };

      const created =
        voucherModalMode === 'RECEIPT'
          ? await createReceiptVoucher(payload)
          : await createPaymentVoucher(payload);

      await loadTreasuryData();
      setVoucherModalMode(null);
      showToast(
        getTranslation(
          lang,
          voucherModalMode === 'RECEIPT' ? 'finance.receiptCreatedToast' : 'finance.paymentCreatedToast'
        )
          .replace('{voucher}', created.referenceNumber)
          .replace('{amount}', formatMoney(created.amount))
      );
    } catch (err: any) {
      setVoucherError(formatTreasuryErrorMessage(err, lang));
    } finally {
      setIsSubmittingVoucher(false);
    }
  };

  const openTransferModal = () => {
    setTransferFromId(activeAccounts[0]?.id || '');
    setTransferToId(activeAccounts[1]?.id || activeAccounts[0]?.id || '');
    setTransferAmount(0);
    setTransferReference('');
    setTransferNotes('');
    setTransferDate(new Date().toISOString().slice(0, 10));
    setTransferError('');
    setIsTransferModalOpen(true);
  };

  const handleSubmitTransfer = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isSubmittingTransfer) return;
    setTransferError('');

    if (!transferFromId || !transferToId) {
      setTransferError(formatTreasuryErrorMessage({ errorCode: 'ERR_TREASURY_ACCOUNT_REQUIRED' }, lang));
      return;
    }
    if (transferFromId === transferToId) {
      setTransferError(formatTreasuryErrorMessage({ errorCode: 'ERR_SAME_TREASURY_ACCOUNT' }, lang));
      return;
    }
    if (transferAmount <= 0) {
      setTransferError(formatTreasuryErrorMessage({ errorCode: 'ERR_INVALID_AMOUNT' }, lang));
      return;
    }
    const sourceAcc = activeAccounts.find(a => a.id === transferFromId);
    if (sourceAcc && sourceAcc.currentBalance < transferAmount) {
      setTransferError(formatTreasuryErrorMessage({ errorCode: 'ERR_INSUFFICIENT_TREASURY_BALANCE' }, lang));
      return;
    }

    setIsSubmittingTransfer(true);
    try {
      const res = await transferTreasuryFunds({
        fromAccountId: transferFromId,
        toAccountId: transferToId,
        amount: transferAmount,
        reference: transferReference.trim() || undefined,
        notes: transferNotes.trim() || undefined,
        voucherDate: transferDate
      });
      await loadTreasuryData();
      setIsTransferModalOpen(false);
      showToast(
        getTranslation(lang, 'finance.transferCreatedToast')
          .replace('{ref}', res.transferRef)
          .replace('{amount}', formatMoney(transferAmount))
      );
    } catch (err: any) {
      setTransferError(formatTreasuryErrorMessage(err, lang));
    } finally {
      setIsSubmittingTransfer(false);
    }
  };

  const openCreateAccountModal = () => {
    setEditingAccount(null);
    setAccountModalOpen(true);
  };

  const openEditAccountModal = (acc: TreasuryAccountRecord) => {
    setEditingAccount(acc);
    setAccountModalOpen(true);
  };

  const handleToggleAccountVisibility = async (acc: TreasuryAccountRecord) => {
    try {
      await toggleTreasuryAccountActive(acc.id);
      await loadTreasuryData();
      showToast(
        getTranslation(lang, acc.isActive ? 'finance.accountHiddenToast' : 'finance.accountRestoredToast')
      );
    } catch (err: any) {
      showToast(formatTreasuryErrorMessage(err, lang));
    }
  };

  const filteredVouchers = vouchers.filter(v => {
    const matchesType =
      voucherTypeFilter === 'ALL' ||
      (voucherTypeFilter === 'TRANSFER'
        ? v.transactionType === 'TRANSFER_OUT' || v.transactionType === 'TRANSFER_IN'
        : v.transactionType === voucherTypeFilter);
    const q = searchQuery.toLowerCase().trim();
    const matchesSearch =
      !q ||
      v.referenceNumber.toLowerCase().includes(q) ||
      v.partyName.toLowerCase().includes(q) ||
      v.cashBoxName.toLowerCase().includes(q) ||
      v.notes.toLowerCase().includes(q);
    return matchesType && matchesSearch;
  });

  const getVoucherBadge = (txType: string) => {
    switch (txType) {
      case 'RECEIPT':
        return {
          label: getTranslation(lang, 'finance.receiptVoucher'),
          isInflow: true,
          cls: 'bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 border border-emerald-500/25'
        };
      case 'REFUND':
        return {
          label: getTranslation(lang, 'finance.refundVoucher'),
          isInflow: true,
          cls: 'bg-sky-500/10 text-sky-700 dark:text-sky-300 border border-sky-500/25'
        };
      case 'TRANSFER_IN':
        return {
          label: getTranslation(lang, 'finance.transferInVoucher'),
          isInflow: true,
          cls: 'bg-indigo-500/10 text-indigo-700 dark:text-indigo-300 border border-indigo-500/25'
        };
      case 'TRANSFER_OUT':
        return {
          label: getTranslation(lang, 'finance.transferOutVoucher'),
          isInflow: false,
          cls: 'bg-amber-500/10 text-amber-700 dark:text-amber-300 border border-amber-500/25'
        };
      case 'PAYMENT':
      default:
        return {
          label: getTranslation(lang, 'finance.paymentVoucher'),
          isInflow: false,
          cls: 'bg-rose-500/10 text-rose-700 dark:text-rose-300 border border-rose-500/25'
        };
    }
  };

  const selectedVoucherAccount = activeAccounts.find(a => a.id === voucherAccountId) || null;
  const selectedTransferSource = activeAccounts.find(a => a.id === transferFromId) || null;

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
        <div className="fixed bottom-6 start-6 z-50 flex items-center gap-2 px-4 py-3 bg-card text-foreground border border-border rounded-xl shadow-2xl text-xs font-bold">
          <CheckCircle2 size={16} className="text-emerald-500 shrink-0" />
          <span>{toastMsg}</span>
        </div>
      )}

      {/* Page header (title, vouchers), then total liquidity and where it sits beside the balance tiles */}
      <PageHero
        className="mb-5"
        icon={Wallet}
        title={fv('title')}
        subtitle={getTranslation(lang, 'finance.moduleSubtitle')}
        actions={
          <>
            <button type="button" className={heroPrimaryButton} onClick={() => openVoucherModal('RECEIPT')}>
              <ArrowDownLeft size={15} />
              <span>{getTranslation(lang, 'finance.receiptVoucher')}</span>
            </button>
            <button type="button" className={heroGhostButton} onClick={() => openVoucherModal('PAYMENT')}>
              <ArrowUpRight size={15} />
              <span>{getTranslation(lang, 'finance.paymentVoucher')}</span>
            </button>
            <button type="button" className={heroGhostButton} onClick={openTransferModal} disabled={activeAccounts.length < 2}>
              <ArrowRightLeft size={15} />
              <span>{getTranslation(lang, 'finance.transferFundsBtn')}</span>
            </button>
          </>
        }
      />

      {loadError && (
        <div role="alert" className="mb-4 p-3 rounded-xl bg-destructive/10 border border-destructive/20 text-destructive text-xs font-semibold flex items-center gap-2">
          <AlertCircle size={15} className="shrink-0" />
          <span>{loadError}</span>
        </div>
      )}

      {/* Balances are hidden while the server cannot be reached, so no placeholder zero is shown */}
      {!loadError && (
      <div className="mb-4 grid grid-cols-1 gap-3 md:grid-cols-2 xl:grid-cols-12">
        <LeadPanel className="md:col-span-2 xl:col-span-6 xl:row-span-2">
          <div className="mt-auto space-y-5">
            <div>
              <span className="text-xs font-semibold text-indigo-100">{getTranslation(lang, 'finance.totalLiquidityLabel')}</span>
              <div className="mt-1.5 flex flex-wrap items-end gap-x-3 gap-y-2">
                <span dir="ltr" className="text-[2rem] font-black leading-none tracking-[-0.04em] tabular-nums sm:text-[2.5rem]">
                  {formatMoney(totalLiquidityPrimary)}
                </span>
                {financialSettings.isMultiCurrencyEnabled && financialSettings.secondaryCurrency && (
                  <span dir="ltr" className="mb-1 inline-flex items-center rounded-full bg-white/15 px-2.5 py-1 text-[11px] font-semibold tabular-nums ring-1 ring-inset ring-white/20">
                    ≈ {formatLatinNumber(convertSecondary(totalLiquidityPrimary), {
                      minimumFractionDigits: financialSettings.secondaryCurrency.decimals,
                      maximumFractionDigits: financialSettings.secondaryCurrency.decimals
                    })} {financialSettings.secondaryCurrency.symbol}
                  </span>
                )}
              </div>
            </div>

            {/* Where the money sits: share of each account type, from positive balances only. The tiles beside the hero show the true balances. */}
            <div className="space-y-2.5">
              <span className="text-[11px] font-semibold text-indigo-100">{fv('liquidityMix')}</span>
              <div className="flex h-2.5 w-full gap-0.5 overflow-hidden rounded-full bg-white/15" aria-hidden>
                {liquidityMix.map(part => (
                  <span
                    key={part.id}
                    className={cn('h-full transition-[width] duration-500 ease-out-quint', part.bar)}
                    style={{ width: `${liquidityPositiveTotal > 0 ? (Math.max(part.value, 0) / liquidityPositiveTotal) * 100 : 0}%` }}
                  />
                ))}
              </div>
              <ul className="m-0 flex list-none flex-wrap items-center gap-x-4 gap-y-1.5 p-0 text-[11px] font-medium text-indigo-100">
                {liquidityMix.map(part => (
                  <li key={part.id} className="inline-flex items-center gap-1.5">
                    <span className={cn('h-2.5 w-2.5 shrink-0 rounded-full', part.bar)} aria-hidden />
                    <span>{part.label}</span>
                    <bdi dir="ltr" className="font-bold text-white tabular-nums">
                      {liquidityPositiveTotal > 0 ? formatLatinPercent((Math.max(part.value, 0) / liquidityPositiveTotal) * 100, 0) : '—'}
                    </bdi>
                  </li>
                ))}
              </ul>
            </div>
          </div>
        </LeadPanel>

        <KpiCard
          className="xl:col-span-3"
          icon={Wallet}
          tone="amber"
          label={getTranslation(lang, 'finance.vaultCashLabel')}
          value={formatMoney(cashVaultsPrimary)}
        />
        <KpiCard
          className="xl:col-span-3"
          icon={Landmark}
          tone="sky"
          label={getTranslation(lang, 'finance.bankBalancesLabel')}
          value={formatMoney(bankBalancesPrimary)}
        />
        <KpiCard
          className="md:col-span-2 xl:col-span-6"
          icon={CreditCard}
          tone="primary"
          label={getTranslation(lang, 'finance.walletBalancesLabel')}
          value={formatMoney(walletBalancesPrimary)}
        />
      </div>
      )}

      {/* Toolbar */}
      <div className="module-toolbar flex-wrap gap-3">
        <LayoutGroup id="finance-sections">
          <div
            role="tablist"
            aria-label={fv('sectionsLabel')}
            className="flex items-center gap-1 overflow-x-auto rounded-2xl border border-border/60 bg-muted/60 p-1 [scrollbar-width:none] [&::-webkit-scrollbar]:hidden"
          >
            {sectionTabs.map(tab => {
              const active = activeTab === tab.id;
              return (
                <button
                  key={tab.id}
                  type="button"
                  role="tab"
                  aria-selected={active}
                  onClick={() => setActiveTab(tab.id)}
                  className={cn(
                    'relative inline-flex h-8 shrink-0 cursor-pointer items-center rounded-xl border-0 bg-transparent px-3.5 text-xs font-semibold transition-colors duration-150',
                    active ? 'text-primary-foreground' : 'text-muted-foreground hover:text-foreground'
                  )}
                >
                  {active && (
                    <motion.span layoutId="finance-sections-pill" transition={glideSpring} className="absolute inset-0 rounded-xl bg-primary shadow-xs" />
                  )}
                  <span className="relative">{tab.label}</span>
                </button>
              );
            })}
          </div>
        </LayoutGroup>

        {activeTab === 'ACCOUNTS' && (
          <div className="flex flex-wrap items-center gap-2 ms-auto">
            {hiddenCount > 0 && (
              <button
                type="button"
                onClick={() => setShowHiddenAccounts(prev => !prev)}
                className="h-9 px-3 rounded-xl border border-border bg-card hover:bg-muted text-muted-foreground hover:text-foreground text-xs font-semibold inline-flex items-center gap-1.5 cursor-pointer transition-colors"
              >
                {showHiddenAccounts ? <EyeOff size={14} /> : <Eye size={14} />}
                <span>
                  {getTranslation(lang, showHiddenAccounts ? 'finance.hideInactiveBtn' : 'finance.showHiddenBtn').replace('{count}', String(hiddenCount))}
                </span>
              </button>
            )}
            <button
              type="button"
              onClick={openCreateAccountModal}
              className="h-9 px-3.5 rounded-xl bg-primary hover:bg-primary/90 text-primary-foreground text-xs font-bold inline-flex items-center gap-1.5 cursor-pointer transition-colors shadow-xs"
            >
              <Plus size={14} />
              <span>{getTranslation(lang, 'finance.addAccountBtn')}</span>
            </button>
          </div>
        )}

        {activeTab === 'VOUCHERS' && (
          <div className="flex flex-wrap items-center gap-2 ms-auto">
            <select
              value={voucherTypeFilter}
              onChange={e => setVoucherTypeFilter(e.target.value as any)}
              className="h-9 px-3 rounded-xl border border-border bg-card text-foreground text-xs font-semibold outline-none focus:border-primary cursor-pointer"
            >
              <option value="ALL">{getTranslation(lang, 'finance.filterAllTypes')}</option>
              <option value="RECEIPT">{getTranslation(lang, 'finance.receiptVoucher')}</option>
              <option value="PAYMENT">{getTranslation(lang, 'finance.paymentVoucher')}</option>
              <option value="TRANSFER">{getTranslation(lang, 'finance.filterTransfers')}</option>
            </select>
            <div className="module-search-box">
              <Search size={16} />
              <input
                type="text"
                placeholder={getTranslation(lang, 'finance.searchVouchersPlaceholder')}
                value={searchQuery}
                onChange={(e) => setSearchQuery(e.target.value)}
              />
            </div>
          </div>
        )}
      </div>

      {/* Tab 1: Treasury Accounts Cards */}
      {activeTab === 'ACCOUNTS' && (
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 2xl:grid-cols-3">
          {displayedAccounts.map(acc => (
            <div
              key={acc.id}
              className={cn(
                'flex flex-col gap-3 rounded-2xl border border-border bg-muted/60 p-5 shadow-2xs dark:bg-muted/50 transition-[border-color,opacity] duration-200 hover:border-primary/25',
                !acc.isActive && 'opacity-60'
              )}
            >
              <div className="flex items-center justify-between gap-2">
                <span className="text-xs font-semibold text-muted-foreground">
                  {getAccountTypeLabel(acc)}
                </span>

                <div className="flex items-center gap-1.5">
                  {acc.isDefaultPos && (
                    <span className="px-2 py-0.5 rounded-full text-[10px] font-bold bg-primary/10 text-primary border border-primary/20">
                      {getTranslation(lang, 'finance.defaultPosBadge')}
                    </span>
                  )}
                  {!acc.isActive && (
                    <span className="px-2 py-0.5 rounded-full text-[10px] font-bold bg-muted text-muted-foreground border border-border">
                      {getTranslation(lang, 'finance.hiddenAccountBadge')}
                    </span>
                  )}
                  <span className="px-2 py-0.5 rounded-full text-[10px] font-bold bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 border border-emerald-500/20">
                    {acc.currency}
                  </span>
                </div>
              </div>

              <div>
                <h3 className="m-0 text-sm font-extrabold text-foreground">
                  <bdi dir="auto">{getAccountDisplayName(acc)}</bdi>
                </h3>
                <div className="flex items-center gap-2 flex-wrap mt-0.5">
                  {acc.code && (
                    <span dir="ltr" className="text-[11px] font-semibold text-primary">{acc.code}</span>
                  )}
                  {acc.walletOrAccountNumber && (
                    <span dir="ltr" className="text-[11px] text-muted-foreground tabular-nums">
                      • {acc.walletOrAccountNumber}
                    </span>
                  )}
                </div>
              </div>

              <div className="border-t border-border pt-2.5 mt-1 flex items-end justify-between gap-2">
                <div>
                  <div className="text-xl font-black font-mono tabular-nums text-emerald-600 dark:text-emerald-400">
                    {formatMoney(acc.currentBalance)}
                  </div>
                  {financialSettings.isMultiCurrencyEnabled && financialSettings.secondaryCurrency && (
                    <div className="text-[11px] font-mono tabular-nums text-amber-600 dark:text-amber-400 font-semibold mt-0.5">
                      ≈ {formatLatinNumber(convertSecondary(acc.currentBalance), {
                        minimumFractionDigits: financialSettings.secondaryCurrency.decimals,
                        maximumFractionDigits: financialSettings.secondaryCurrency.decimals
                      })} {financialSettings.secondaryCurrency.symbol}
                    </div>
                  )}
                </div>

                <div className="flex items-center gap-1">
                  <button
                    type="button"
                    onClick={() => openEditAccountModal(acc)}
                    title={getTranslation(lang, 'finance.editAccountTooltip')}
                    className="p-1.5 rounded-lg border border-border bg-card hover:bg-muted text-muted-foreground hover:text-foreground transition-colors cursor-pointer"
                  >
                    <Pencil size={13} />
                  </button>
                  <button
                    type="button"
                    onClick={() => handleToggleAccountVisibility(acc)}
                    title={getTranslation(lang, acc.isActive ? 'finance.hideAccountTooltip' : 'finance.restoreAccountTooltip')}
                    className="p-1.5 rounded-lg border border-border bg-card hover:bg-muted text-muted-foreground hover:text-foreground transition-colors cursor-pointer"
                  >
                    {acc.isActive ? <EyeOff size={13} /> : <Eye size={13} />}
                  </button>
                </div>
              </div>
            </div>
          ))}
        </div>
      )}

      {/* Tab 2: Vouchers Table */}
      {activeTab === 'VOUCHERS' && (
        <div className="transactions-table-card">
          <div className="table-responsive">
            <table className="custom-data-table">
              <thead>
                <tr>
                  <th>{getTranslation(lang, 'finance.colVoucherNo')}</th>
                  <th>{getTranslation(lang, 'finance.colType')}</th>
                  <th>{getTranslation(lang, 'finance.colParty')}</th>
                  <th>{getTranslation(lang, 'finance.colAccount')}</th>
                  <th>{getTranslation(lang, 'finance.colAmount')}</th>
                  <th>{getTranslation(lang, 'finance.colBalanceAfter')}</th>
                  <th>{getTranslation(lang, 'finance.colTimestamp')}</th>
                  <th>{getTranslation(lang, 'finance.colNotes')}</th>
                  <th>{getTranslation(lang, 'general_settings.actionCol')}</th>
                </tr>
              </thead>
              <tbody>
                {filteredVouchers.length === 0 ? (
                  <tr>
                    <td colSpan={9} className="text-center py-10 text-muted-foreground text-xs">
                      {getTranslation(lang, 'finance.emptyVouchers')}
                    </td>
                  </tr>
                ) : (
                  filteredVouchers.map(v => {
                    const badge = getVoucherBadge(v.transactionType);
                    return (
                      <tr key={v.id}>
                        <td className="font-mono font-bold text-primary">{v.referenceNumber}</td>
                        <td>
                          <span className={`px-2.5 py-0.5 rounded-full text-[11px] font-bold ${badge.cls}`}>
                            {badge.label}
                          </span>
                        </td>
                        <td className="font-semibold text-foreground text-xs">
                          <div className="flex items-center gap-1.5 flex-wrap">
                            <bdi dir="auto">{v.partyName || '—'}</bdi>
                            {v.partyType === 'Customer' && (
                              <span className="px-1.5 py-0.5 rounded bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 border border-emerald-500/20 text-[10px] font-bold">
                                {getTranslation(lang, 'finance.partyBadgeCustomer')}
                              </span>
                            )}
                            {v.partyType === 'Supplier' && (
                              <span className="px-1.5 py-0.5 rounded bg-amber-500/10 text-amber-700 dark:text-amber-300 border border-amber-500/20 text-[10px] font-bold">
                                {getTranslation(lang, 'finance.partyBadgeSupplier')}
                              </span>
                            )}
                          </div>
                        </td>
                        <td className="text-xs text-muted-foreground">
                          <bdi dir="auto">{v.cashBoxName || '—'}</bdi>
                        </td>
                        <td>
                          <strong className={`font-mono tabular-nums text-xs font-extrabold ${badge.isInflow ? 'text-emerald-600 dark:text-emerald-400' : 'text-rose-600 dark:text-rose-400'}`}>
                            {badge.isInflow ? '+' : '-'}{formatMoney(v.amount)}
                          </strong>
                        </td>
                        <td className="font-mono tabular-nums text-xs text-muted-foreground">
                          {v.balanceAfter ? formatMoney(v.balanceAfter) : '—'}
                        </td>
                        <td className="text-xs text-muted-foreground font-mono tabular-nums">
                          {formatLatinDateTime(v.voucherDate || v.createdAt, lang)}
                        </td>
                        <td className="text-xs text-muted-foreground max-w-[220px] truncate" title={v.notes}>
                          {v.notes || '—'}
                        </td>
                        <td>
                          {v.transactionType === 'RECEIPT' ? (
                            <button
                              type="button"
                              onClick={() => {
                                const session = getStoredAuthSession();
                                const storeName = session?.tenantName || settings.organizationName || 'ZiloX ERP';
                                const msg = formatReceiptVoucherWhatsAppMessage({
                                  lang,
                                  storeName,
                                  voucherNo: v.referenceNumber,
                                  partyName: v.partyName || undefined,
                                  amountFormatted: formatMoney(v.amount),
                                  dateText: formatLatinDate(v.voucherDate || v.createdAt, lang),
                                  accountName: v.cashBoxName || undefined,
                                });
                                openWhatsAppShare(undefined, msg);
                                showToast(getTranslation(lang, 'whatsapp.openedToast'));
                              }}
                              className="inline-flex items-center gap-1 h-7 px-2.5 rounded-lg border border-emerald-500/30 bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 text-[11px] font-bold hover:bg-emerald-500/20 transition-colors cursor-pointer whitespace-nowrap"
                              title={getTranslation(lang, 'whatsapp.sendBtn')}
                            >
                              <MessageCircle size={12} />
                              <span>{getTranslation(lang, 'whatsapp.sendBtn')}</span>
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
      )}

      {/* Receipt / Payment Voucher Modal */}
      {voucherModalMode && (
        <ModalBackdropPortal onClose={() => !isSubmittingVoucher && setVoucherModalMode(null)} dir={isAr ? 'rtl' : 'ltr'}>
          <div className="bg-card border border-border rounded-2xl w-full max-w-md p-5 shadow-2xl space-y-4 text-foreground" onClick={e => e.stopPropagation()}>
            <div className="flex justify-between items-center border-b border-border pb-3">
              <div className="flex items-center gap-2.5">
                <div className={`w-9 h-9 rounded-xl flex items-center justify-center border ${
                  voucherModalMode === 'RECEIPT'
                    ? 'bg-emerald-500/10 text-emerald-600 border-emerald-500/20'
                    : 'bg-rose-500/10 text-rose-600 border-rose-500/20'
                }`}>
                  {voucherModalMode === 'RECEIPT' ? <ArrowDownLeft size={18} /> : <ArrowUpRight size={18} />}
                </div>
                <div>
                  <h3 className="font-extrabold text-sm m-0">
                    {getTranslation(lang, voucherModalMode === 'RECEIPT' ? 'finance.receiptModalTitle' : 'finance.paymentModalTitle')}
                  </h3>
                  <p className="text-[11px] text-muted-foreground m-0 mt-0.5">
                    {getTranslation(lang, voucherModalMode === 'RECEIPT' ? 'finance.receiptModalSubtitle' : 'finance.paymentModalSubtitle')}
                  </p>
                </div>
              </div>
              <button type="button" onClick={() => !isSubmittingVoucher && setVoucherModalMode(null)} className="p-1 hover:bg-muted rounded-lg">
                <X size={16} />
              </button>
            </div>

            <form onSubmit={handleSubmitVoucher} className="space-y-3">
              {voucherError && (
                <div className="p-2.5 rounded-xl bg-destructive/10 border border-destructive/20 text-destructive text-xs font-semibold flex items-center gap-2">
                  <AlertCircle size={15} className="shrink-0" />
                  <span>{voucherError}</span>
                </div>
              )}

              <div className="space-y-1">
                <label className="block text-xs font-semibold text-foreground">
                  {getTranslation(lang, 'finance.targetAccountLabel')} <span className="text-destructive">*</span>
                </label>
                <select
                  value={voucherAccountId}
                  onChange={e => setVoucherAccountId(e.target.value)}
                  required
                  className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground text-xs font-semibold outline-none focus:border-primary cursor-pointer"
                >
                  {activeAccounts.map(acc => (
                    <option key={acc.id} value={acc.id}>
                      {getAccountDisplayName(acc)} ({formatMoney(acc.currentBalance)})
                    </option>
                  ))}
                </select>
                {selectedVoucherAccount && (
                  <div className="text-[11px] text-muted-foreground font-mono tabular-nums">
                    {getTranslation(lang, 'purchasesModule.availableBalanceShort')}: {formatMoney(selectedVoucherAccount.currentBalance)}
                  </div>
                )}
              </div>

              <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                <div className="space-y-1">
                  <label className="block text-xs font-semibold text-foreground">
                    {getTranslation(lang, 'finance.amountLabel')} <span className="text-destructive">*</span>
                  </label>
                  <input
                    type="number"
                    inputMode="decimal"
                    min="0.01"
                    step="0.01"
                    required
                    value={voucherAmount || ''}
                    onChange={e => setVoucherAmount(Math.max(0, parseFloat(e.target.value) || 0))}
                    className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground font-mono tabular-nums font-bold text-xs outline-none focus:border-primary"
                  />
                  {voucherAmount > 0 && (
                    <div className="text-[11px] font-mono tabular-nums text-primary font-semibold" dir="ltr">
                      {formatLatinNumber(voucherAmount, { maximumFractionDigits: 2 })} {financialSettings.baseCurrency.symbol}
                    </div>
                  )}
                </div>

                <div className="space-y-1">
                  <label className="block text-xs font-semibold text-foreground">
                    {getTranslation(lang, 'finance.voucherDateLabel')}
                  </label>
                  <input
                    type="date"
                    value={voucherDate}
                    onChange={e => setVoucherDate(e.target.value)}
                    className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground text-xs outline-none focus:border-primary"
                  />
                </div>
              </div>

              <div className="space-y-2">
                <label className="block text-xs font-semibold text-foreground">
                  {getTranslation(lang, 'finance.partyTypeLabel')}
                </label>
                <div className="grid grid-cols-2 gap-2">
                  {voucherModalMode === 'RECEIPT' ? (
                    <button
                      type="button"
                      data-testid="voucher-party-type-customer"
                      onClick={() => setVoucherPartyType('Customer')}
                      className={`h-9 px-3 rounded-lg border text-xs font-bold transition-colors ${
                        voucherPartyType === 'Customer'
                          ? 'bg-emerald-600 text-white border-emerald-600'
                          : 'bg-background text-foreground border-border hover:bg-muted'
                      }`}
                    >
                      {getTranslation(lang, 'finance.partyTypeCustomer')}
                    </button>
                  ) : (
                    <button
                      type="button"
                      data-testid="voucher-party-type-supplier"
                      onClick={() => setVoucherPartyType('Supplier')}
                      className={`h-9 px-3 rounded-lg border text-xs font-bold transition-colors ${
                        voucherPartyType === 'Supplier'
                          ? 'bg-primary text-white border-primary'
                          : 'bg-background text-foreground border-border hover:bg-muted'
                      }`}
                    >
                      {getTranslation(lang, 'finance.partyTypeSupplier')}
                    </button>
                  )}
                  <button
                    type="button"
                    data-testid="voucher-party-type-general"
                    onClick={() => setVoucherPartyType('General')}
                    className={`h-9 px-3 rounded-lg border text-xs font-bold transition-colors ${
                      voucherPartyType === 'General'
                        ? 'bg-slate-800 dark:bg-zinc-200 text-white dark:text-zinc-900 border-slate-800 dark:border-zinc-200'
                        : 'bg-background text-foreground border-border hover:bg-muted'
                    }`}
                  >
                    {getTranslation(lang, 'finance.partyTypeGeneral')}
                  </button>
                </div>
              </div>

              {voucherModalMode === 'RECEIPT' && voucherPartyType === 'Customer' ? (() => {
                const term = voucherPartySearch.trim().toLowerCase();
                const filteredCustomers = voucherCustomers.filter(c =>
                  !term ||
                  c.name.toLowerCase().includes(term) ||
                  c.code.toLowerCase().includes(term) ||
                  c.phone.toLowerCase().includes(term)
                );
                const selectedCust = voucherCustomers.find(c => c.id === voucherCustomerId) || null;
                const nextBal = selectedCust ? selectedCust.currentBalance - (voucherAmount || 0) : 0;
                return (
                  <div className="space-y-2 p-3 rounded-xl border border-border bg-muted/30">
                    <label className="block text-xs font-semibold text-foreground">
                      {getTranslation(lang, 'finance.selectCustomerLabel')} <span className="text-destructive">*</span>
                    </label>
                    <input
                      type="text"
                      value={voucherPartySearch}
                      onChange={e => setVoucherPartySearch(e.target.value)}
                      placeholder={getTranslation(lang, 'finance.partySearchPlaceholder')}
                      className="h-8 w-full px-2.5 rounded-lg border border-border bg-background text-foreground text-xs outline-none focus:border-primary"
                    />
                    <select
                      data-testid="voucher-customer-select"
                      value={voucherCustomerId}
                      onChange={e => setVoucherCustomerId(e.target.value)}
                      required
                      className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground text-xs font-semibold outline-none focus:border-primary cursor-pointer"
                    >
                      <option value="">{getTranslation(lang, 'finance.selectCustomerPlaceholder')}</option>
                      {filteredCustomers.map(c => (
                        <option key={c.id} value={c.id}>
                          {c.name} {c.phone ? `(${c.phone})` : ''} — {formatMoney(c.currentBalance)}
                        </option>
                      ))}
                    </select>
                    {selectedCust && (
                      <div className="text-[11px] flex flex-wrap items-center justify-between gap-2 pt-1 text-muted-foreground">
                        <span>
                          {selectedCust.currentBalance >= 0
                            ? getTranslation(lang, 'finance.currentDebtLabel')
                            : getTranslation(lang, 'finance.advanceCreditLabel')}
                          :{' '}
                          <strong className="font-mono tabular-nums text-foreground" dir="ltr">
                            {formatMoney(Math.abs(selectedCust.currentBalance))}
                          </strong>
                        </span>
                        {voucherAmount > 0 && (
                          <span>
                            {getTranslation(lang, 'finance.balanceAfterVoucherLabel')}:{' '}
                            <strong
                              className={`font-mono tabular-nums ${nextBal > 0 ? 'text-amber-600' : 'text-emerald-600'}`}
                              dir="ltr"
                            >
                              {nextBal < 0
                                ? `${formatMoney(Math.abs(nextBal))} (+)`
                                : formatMoney(nextBal)}
                            </strong>
                          </span>
                        )}
                      </div>
                    )}
                  </div>
                );
              })() : voucherModalMode === 'PAYMENT' && voucherPartyType === 'Supplier' ? (() => {
                const term = voucherPartySearch.trim().toLowerCase();
                const filteredSuppliers = voucherSuppliers.filter(s =>
                  !term ||
                  s.companyName.toLowerCase().includes(term) ||
                  s.code.toLowerCase().includes(term) ||
                  s.phone.toLowerCase().includes(term)
                );
                const selectedSup = voucherSuppliers.find(s => s.id === voucherSupplierId) || null;
                const nextBal = selectedSup ? selectedSup.currentBalance - (voucherAmount || 0) : 0;
                return (
                  <div className="space-y-2 p-3 rounded-xl border border-border bg-muted/30">
                    <label className="block text-xs font-semibold text-foreground">
                      {getTranslation(lang, 'finance.selectSupplierLabel')} <span className="text-destructive">*</span>
                    </label>
                    <input
                      type="text"
                      value={voucherPartySearch}
                      onChange={e => setVoucherPartySearch(e.target.value)}
                      placeholder={getTranslation(lang, 'finance.partySearchPlaceholder')}
                      className="h-8 w-full px-2.5 rounded-lg border border-border bg-background text-foreground text-xs outline-none focus:border-primary"
                    />
                    <select
                      data-testid="voucher-supplier-select"
                      value={voucherSupplierId}
                      onChange={e => setVoucherSupplierId(e.target.value)}
                      required
                      className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground text-xs font-semibold outline-none focus:border-primary cursor-pointer"
                    >
                      <option value="">{getTranslation(lang, 'finance.selectSupplierPlaceholder')}</option>
                      {filteredSuppliers.map(s => (
                        <option key={s.id} value={s.id}>
                          {s.companyName} {s.phone ? `(${s.phone})` : ''} — {formatMoney(s.currentBalance)}
                        </option>
                      ))}
                    </select>
                    {selectedSup && (
                      <div className="text-[11px] flex flex-wrap items-center justify-between gap-2 pt-1 text-muted-foreground">
                        <span>
                          {getTranslation(lang, 'finance.supplierPayableLabel')}:{' '}
                          <strong className="font-mono tabular-nums text-foreground" dir="ltr">
                            {formatMoney(selectedSup.currentBalance)}
                          </strong>
                        </span>
                        {voucherAmount > 0 && (
                          <span>
                            {getTranslation(lang, 'finance.balanceAfterVoucherLabel')}:{' '}
                            <strong className="font-mono tabular-nums text-emerald-600" dir="ltr">
                              {formatMoney(nextBal)}
                            </strong>
                          </span>
                        )}
                      </div>
                    )}
                  </div>
                );
              })() : (
                <div className="space-y-1">
                  <label className="block text-xs font-semibold text-foreground">
                    {getTranslation(lang, voucherModalMode === 'RECEIPT' ? 'finance.payerLabel' : 'finance.payeeLabel')}
                  </label>
                  <input
                    type="text"
                    value={voucherPartyName}
                    onChange={e => setVoucherPartyName(e.target.value)}
                    placeholder={getTranslation(lang, 'finance.partyPlaceholder')}
                    className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground text-xs outline-none focus:border-primary"
                  />
                </div>
              )}

              <div className="space-y-1">
                <label className="block text-xs font-semibold text-foreground">
                  {getTranslation(lang, 'finance.referenceLabel')}
                </label>
                <input
                  type="text"
                  value={voucherReference}
                  onChange={e => setVoucherReference(e.target.value)}
                  placeholder={getTranslation(lang, 'finance.referencePlaceholder')}
                  className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground text-xs font-mono outline-none focus:border-primary"
                />
              </div>

              <div className="space-y-1">
                <label className="block text-xs font-semibold text-foreground">
                  {getTranslation(lang, 'finance.notesLabel')}
                </label>
                <textarea
                  rows={2}
                  value={voucherNotes}
                  onChange={e => setVoucherNotes(e.target.value)}
                  placeholder={getTranslation(lang, 'finance.notesPlaceholder')}
                  className="w-full p-2.5 rounded-lg border border-border bg-background text-foreground text-xs outline-none focus:border-primary resize-none"
                />
              </div>

              <div className="flex justify-end gap-2 pt-2 border-t border-border">
                <button
                  type="button"
                  disabled={isSubmittingVoucher}
                  onClick={() => setVoucherModalMode(null)}
                  className="px-4 py-2 rounded-lg border border-border bg-card hover:bg-muted text-xs font-bold"
                >
                  {getTranslation(lang, 'common.actions.cancel')}
                </button>
                <button
                  type="submit"
                  disabled={isSubmittingVoucher}
                  className={`px-4 py-2 rounded-lg text-white text-xs font-bold disabled:opacity-50 ${
                    voucherModalMode === 'RECEIPT' ? 'bg-emerald-600 hover:bg-emerald-700' : 'bg-primary hover:bg-primary/90'
                  }`}
                >
                  {getTranslation(lang, voucherModalMode === 'RECEIPT' ? 'finance.confirmReceiptBtn' : 'finance.confirmPaymentBtn')}
                </button>
              </div>
            </form>
          </div>
        </ModalBackdropPortal>
      )}

      {/* Internal Transfer Modal */}
      {isTransferModalOpen && (
        <ModalBackdropPortal onClose={() => !isSubmittingTransfer && setIsTransferModalOpen(false)} dir={isAr ? 'rtl' : 'ltr'}>
          <div className="bg-card border border-border rounded-2xl w-full max-w-md p-5 shadow-2xl space-y-4 text-foreground" onClick={e => e.stopPropagation()}>
            <div className="flex justify-between items-center border-b border-border pb-3">
              <div className="flex items-center gap-2.5">
                <div className="w-9 h-9 rounded-xl bg-primary/10 text-primary border border-primary/20 flex items-center justify-center">
                  <ArrowRightLeft size={18} />
                </div>
                <div>
                  <h3 className="font-extrabold text-sm m-0">{getTranslation(lang, 'finance.transferModalTitle')}</h3>
                  <p className="text-[11px] text-muted-foreground m-0 mt-0.5">{getTranslation(lang, 'finance.transferModalSubtitle')}</p>
                </div>
              </div>
              <button type="button" onClick={() => !isSubmittingTransfer && setIsTransferModalOpen(false)} className="p-1 hover:bg-muted rounded-lg">
                <X size={16} />
              </button>
            </div>

            <form onSubmit={handleSubmitTransfer} className="space-y-3">
              {transferError && (
                <div className="p-2.5 rounded-xl bg-destructive/10 border border-destructive/20 text-destructive text-xs font-semibold flex items-center gap-2">
                  <AlertCircle size={15} className="shrink-0" />
                  <span>{transferError}</span>
                </div>
              )}

              <div className="space-y-1">
                <label className="block text-xs font-semibold text-foreground">
                  {getTranslation(lang, 'finance.fromAccountLabel')} <span className="text-destructive">*</span>
                </label>
                <select
                  value={transferFromId}
                  onChange={e => setTransferFromId(e.target.value)}
                  className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground text-xs font-semibold outline-none focus:border-primary cursor-pointer"
                >
                  {activeAccounts.map(acc => (
                    <option key={acc.id} value={acc.id}>
                      {getAccountDisplayName(acc)} ({formatMoney(acc.currentBalance)})
                    </option>
                  ))}
                </select>
                {selectedTransferSource && (
                  <div className="text-[11px] text-muted-foreground font-mono tabular-nums">
                    {getTranslation(lang, 'purchasesModule.availableBalanceShort')}: {formatMoney(selectedTransferSource.currentBalance)}
                  </div>
                )}
              </div>

              <div className="space-y-1">
                <label className="block text-xs font-semibold text-foreground">
                  {getTranslation(lang, 'finance.toAccountLabel')} <span className="text-destructive">*</span>
                </label>
                <select
                  value={transferToId}
                  onChange={e => setTransferToId(e.target.value)}
                  className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground text-xs font-semibold outline-none focus:border-primary cursor-pointer"
                >
                  {activeAccounts.map(acc => (
                    <option key={acc.id} value={acc.id}>
                      {getAccountDisplayName(acc)} ({formatMoney(acc.currentBalance)})
                    </option>
                  ))}
                </select>
              </div>

              <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                <div className="space-y-1">
                  <label className="block text-xs font-semibold text-foreground">
                    {getTranslation(lang, 'finance.amountLabel')} <span className="text-destructive">*</span>
                  </label>
                  <input
                    type="number"
                    inputMode="decimal"
                    min="0.01"
                    step="0.01"
                    required
                    value={transferAmount || ''}
                    onChange={e => setTransferAmount(Math.max(0, parseFloat(e.target.value) || 0))}
                    className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground font-mono tabular-nums font-bold text-xs outline-none focus:border-primary"
                  />
                </div>
                <div className="space-y-1">
                  <label className="block text-xs font-semibold text-foreground">
                    {getTranslation(lang, 'finance.voucherDateLabel')}
                  </label>
                  <input
                    type="date"
                    value={transferDate}
                    onChange={e => setTransferDate(e.target.value)}
                    className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground text-xs outline-none focus:border-primary"
                  />
                </div>
              </div>

              <div className="space-y-1">
                <label className="block text-xs font-semibold text-foreground">
                  {getTranslation(lang, 'finance.notesLabel')}
                </label>
                <input
                  type="text"
                  value={transferNotes}
                  onChange={e => setTransferNotes(e.target.value)}
                  placeholder={getTranslation(lang, 'finance.notesPlaceholder')}
                  className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground text-xs outline-none focus:border-primary"
                />
              </div>

              <div className="flex justify-end gap-2 pt-2 border-t border-border">
                <button
                  type="button"
                  disabled={isSubmittingTransfer}
                  onClick={() => setIsTransferModalOpen(false)}
                  className="px-4 py-2 rounded-lg border border-border bg-card hover:bg-muted text-xs font-bold"
                >
                  {getTranslation(lang, 'common.actions.cancel')}
                </button>
                <button
                  type="submit"
                  disabled={isSubmittingTransfer}
                  className="px-4 py-2 rounded-lg bg-primary hover:bg-primary/90 text-primary-foreground text-xs font-bold disabled:opacity-50"
                >
                  {getTranslation(lang, 'finance.confirmTransferBtn')}
                </button>
              </div>
            </form>
          </div>
        </ModalBackdropPortal>
      )}

      {/* Add / Edit Account Modal (Redesigned Sleek Fintech Modal) */}
      <AddFinancialAccountModal
        isOpen={accountModalOpen}
        lang={lang}
        defaultCurrency={financialSettings.baseCurrency.code || 'IQD'}
        editingAccount={editingAccount}
        onClose={() => setAccountModalOpen(false)}
        onSuccess={loadTreasuryData}
      />
    </div>
  );
}
