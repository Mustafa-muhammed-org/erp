import React, { useState, useEffect, useMemo } from 'react';
import {
  getStoredCustomers,
  saveStoredCustomers,
  getStoredLoyaltySettings,
  saveStoredLoyaltySettings,
  getStoredLoyaltyTransactions,
  calculateLoyaltyCurrencyEquivalent,
  adjustCustomerLoyaltyPointsLocally,
  LoyaltyTransactionRecord,
  LoyaltySettingsConfig
} from '../../services/storageService';
import NewCustomerModal from '../modals/NewCustomerModal';
import DigitalLoyaltyCardModal, { DigitalLoyaltyCustomerInfo } from '../modals/DigitalLoyaltyCardModal';
import RewardsStorePanel from './RewardsStorePanel';
import { syncCustomersToBackend } from '../../services/loyaltyRewardsService';
import {
  fetchTreasuryAccountsList,
  createReceiptVoucher,
  fetchCustomerLedgerApi,
  formatTreasuryErrorMessage,
  TreasuryAccountRecord,
  CustomerLedgerResponse
} from '../../services/treasuryService';
import { useSettings } from '../../context/settings-context';
import { useBranch } from '../../context/BranchContext';
import { getTranslation } from '../../lib/i18n';
import { formatLatinDateTime, formatLatinNumber, formatStatementDateTime, toLatinDigits } from '../../lib/formatters';
import { ModalBackdropPortal } from '../ui/dialog';
import { Switch } from '../ui/switch';
import { toast } from 'sonner';
import { LayoutGroup, motion } from 'motion/react';
import PageHero, { LeadPanel } from '@/components/shared/PageHero';
import { heroGhostButton, heroPrimaryButton } from '@/components/shared/page-hero-styles';
import KpiCard from '@/components/dashboard/KpiCard';
import { cn } from '@/lib/utils';

const glideSpring = { type: 'spring', stiffness: 520, damping: 42, mass: 0.9 } as const;
import {
  Users,
  Award,
  CreditCard,
  Search,
  Plus,
  CheckCircle2,
  Star,
  History,
  SlidersHorizontal,
  X,
  ArrowUpRight,
  ArrowDownRight,
  ArrowDownLeft,
  RotateCcw,
  KeyRound,
  Bell,
  Gift,
  QrCode,
  FileText,
  Printer,
  AlertCircle
} from '@/components/shared/icons';

interface CustomerRecord {
  id: string;
  code: string;
  name: string;
  phone: string;
  city: string;
  creditLimit: number;
  currentBalance: number;
  loyaltyTier: 'BRONZE' | 'SILVER' | 'GOLD' | 'PLATINUM';
  loyaltyPoints: number;
  loyaltyPointsBalance?: number;
  loyaltyMemberCode?: string;
  loyaltyCardToken?: string;
  normalizedPhone?: string;
  isDefaultCashCustomer?: boolean;
}

interface CustomersLoyaltyViewProps {
  lang: 'en' | 'ar';
}

export default function CustomersLoyaltyView({ lang }: CustomersLoyaltyViewProps) {
  const isAr = lang === 'ar';
  const { formatMoney, settings, updateSetting } = useSettings();
  const { activeBranch } = useBranch();
  const lTr = (key: string, fallback?: string) => getTranslation(lang, `ui.loyalty.${key}`, fallback);
  const cv = (key: string) => getTranslation(lang, `ui.customersView.${key}`);
  const [isTogglingLoyalty, setIsTogglingLoyalty] = useState(false);

  const [activeTab, setActiveTab] = useState<'directory' | 'history' | 'rewards'>('directory');
  const [customers, setCustomers] = useState<CustomerRecord[]>(() => getStoredCustomers());
  const [digitalCardTarget, setDigitalCardTarget] = useState<DigitalLoyaltyCustomerInfo | null>(null);
  const [loyaltyTransactions, setLoyaltyTransactions] = useState<LoyaltyTransactionRecord[]>(() =>
    getStoredLoyaltyTransactions()
  );
  const [loyaltySettings, setLoyaltySettings] = useState<LoyaltySettingsConfig>(() =>
    settings.loyaltySettings || getStoredLoyaltySettings()
  );

  const [searchQuery, setSearchQuery] = useState('');
  const [tierFilter, setTierFilter] = useState<string>('ALL');
  const [historyCustomerFilter, setHistoryCustomerFilter] = useState<string>('ALL');
  const [toastMsg, setToastMsg] = useState('');
  const [isNewCustomerModalOpen, setIsNewCustomerModalOpen] = useState(false);

  // Manual Adjustment Modal
  const [adjustTarget, setAdjustTarget] = useState<CustomerRecord | null>(null);
  const [adjustPointsInput, setAdjustPointsInput] = useState('');
  const [adjustNotes, setAdjustNotes] = useState('');

  // Quick Customer Receipt Voucher Modal
  const [receiptTarget, setReceiptTarget] = useState<CustomerRecord | null>(null);
  const [treasuryAccounts, setTreasuryAccounts] = useState<TreasuryAccountRecord[]>([]);
  const [receiptAccountId, setReceiptAccountId] = useState('');
  const [receiptAmount, setReceiptAmount] = useState<number>(0);
  const [receiptDate, setReceiptDate] = useState(() => new Date().toISOString().slice(0, 10));
  const [receiptRef, setReceiptRef] = useState('');
  const [receiptNotes, setReceiptNotes] = useState('');
  const [receiptError, setReceiptError] = useState('');
  const [isSubmittingReceipt, setIsSubmittingReceipt] = useState(false);

  // Customer Statement / Ledger Modal
  const [statementTarget, setStatementTarget] = useState<CustomerRecord | null>(null);
  const [statementData, setStatementData] = useState<CustomerLedgerResponse | null>(null);
  const [statementTab, setStatementTab] = useState<'ledger' | 'invoices'>('ledger');
  const [statementLoading, setStatementLoading] = useState(false);
  const [statementError, setStatementError] = useState('');
  const [statementPrintedAt, setStatementPrintedAt] = useState('');

  useEffect(() => {
    setLoyaltySettings(settings.loyaltySettings || getStoredLoyaltySettings());
  }, [settings.loyaltySettings]);

  const handleToggleLoyaltySwitch = async (patch: { isEnabled?: boolean; isRewardsCatalogEnabled?: boolean }) => {
    if (isTogglingLoyalty) return;
    const token = typeof window !== 'undefined'
      ? (localStorage.getItem('zilox_auth_token') || localStorage.getItem('logistock_erp_jwt_token'))
      : null;
    if (!token) return;
    const previousSettings = loyaltySettings;
    const optimisticSettings: LoyaltySettingsConfig = {
      ...loyaltySettings,
      isLoyaltyEnabled: patch.isEnabled !== undefined ? patch.isEnabled : loyaltySettings.isLoyaltyEnabled,
      isRewardsCatalogEnabled: patch.isRewardsCatalogEnabled !== undefined
        ? patch.isRewardsCatalogEnabled
        : (loyaltySettings.isRewardsCatalogEnabled ?? true),
    };
    setLoyaltySettings(optimisticSettings);
    saveStoredLoyaltySettings(optimisticSettings);
    setIsTogglingLoyalty(true);
    try {
      const res = await fetch('/api/loyalty/settings/toggle', {
        method: 'PUT',
        headers: {
          'Content-Type': 'application/json',
          Authorization: `Bearer ${token}`
        },
        body: JSON.stringify(patch)
      });
      const json = await res.json().catch(() => null);
      if (!res.ok) {
        setLoyaltySettings(previousSettings);
        saveStoredLoyaltySettings(previousSettings);
        const code = json?.errorCode || 'ERR_LOYALTY_SETTINGS_UPDATE_FAILED';
        toast.error(getTranslation(lang, `errors.ERR.LOYALTY.${code}`, getTranslation(lang, `errors.${code}`, code)));
        return;
      }
      const remote = json?.data ?? json;
      const updated: LoyaltySettingsConfig = {
        ...loyaltySettings,
        isLoyaltyEnabled: remote?.isLoyaltyEnabled !== undefined ? Boolean(remote.isLoyaltyEnabled) : optimisticSettings.isLoyaltyEnabled,
        isRewardsCatalogEnabled: remote?.isRewardsCatalogEnabled !== undefined
          ? Boolean(remote.isRewardsCatalogEnabled)
          : optimisticSettings.isRewardsCatalogEnabled,
      };
      setLoyaltySettings(updated);
      saveStoredLoyaltySettings(updated);
      await updateSetting('loyaltySettings', updated, { silent: true });
      toast.success(getTranslation(lang, 'loyalty.toggle.toggleSaved'));
    } catch {
      setLoyaltySettings(previousSettings);
      saveStoredLoyaltySettings(previousSettings);
      toast.error(getTranslation(lang, 'errors.ERR_NETWORK_ERROR'));
    } finally {
      setIsTogglingLoyalty(false);
    }
  };

  // Sync live backend customers & immutable loyalty ledger when online and on SignalR updates
  useEffect(() => {
    const token = typeof window !== 'undefined'
      ? (localStorage.getItem('zilox_auth_token') || localStorage.getItem('logistock_erp_jwt_token'))
      : null;
    if (!token) return;
    let active = true;
    const headers = { Authorization: `Bearer ${token}` };

    const syncLoyaltyData = () => {
      syncCustomersToBackend().catch(() => {});

      fetch('/api/customers', { headers })
        .then(res => (res.ok ? res.json() : null))
        .then((remote) => {
          if (!active) return;
          if (Array.isArray(remote) && remote.length > 0) {
            setCustomers(prev => {
              const byId = new Map(prev.map(c => [c.id, c]));
              for (const rc of remote) {
                const ex = byId.get(String(rc.id));
                const pts = Number(rc.loyaltyPointsBalance ?? ex?.loyaltyPointsBalance ?? ex?.loyaltyPoints ?? 0) || 0;
                byId.set(String(rc.id), {
                  id: String(rc.id),
                  code: rc.code || ex?.code || '',
                  name: rc.name || ex?.name || '',
                  phone: rc.phone || ex?.phone || '—',
                  city: ex?.city || '—',
                  creditLimit: Number(rc.creditLimit ?? ex?.creditLimit ?? 0),
                  currentBalance: Number(rc.currentBalance ?? ex?.currentBalance ?? 0),
                  loyaltyTier: ex?.loyaltyTier || (pts >= 5000 ? 'PLATINUM' : pts >= 2000 ? 'GOLD' : pts >= 500 ? 'SILVER' : 'BRONZE'),
                  loyaltyPoints: pts,
                  loyaltyPointsBalance: pts,
                  loyaltyMemberCode: rc.loyaltyMemberCode || ex?.loyaltyMemberCode,
                  loyaltyCardToken: rc.loyaltyCardToken || ex?.loyaltyCardToken,
                  normalizedPhone: rc.normalizedPhone || ex?.normalizedPhone,
                  isDefaultCashCustomer: Boolean(rc.isDefaultCashCustomer)
                });
              }
              const next = Array.from(byId.values());
              saveStoredCustomers(next);
              return next;
            });
          }
        })
        .catch(() => {});

      fetch('/api/loyalty/transactions?limit=200', { headers })
        .then(res => (res.ok ? res.json() : null))
        .then((remoteTxs) => {
          if (!active) return;
          if (Array.isArray(remoteTxs) && remoteTxs.length > 0) {
            setLoyaltyTransactions(prev => {
              const byId = new Map<string, LoyaltyTransactionRecord>(prev.map(t => [t.id, t]));
              for (const rt of remoteTxs) {
                byId.set(String(rt.id), {
                  id: String(rt.id),
                  customerId: String(rt.customerId),
                  customerName: rt.customerName || '—',
                  invoiceId: rt.invoiceId ? String(rt.invoiceId) : undefined,
                  invoiceNumber: rt.invoiceNumber || undefined,
                  returnId: rt.returnId ? String(rt.returnId) : undefined,
                  rmaNumber: rt.rmaNumber || undefined,
                  type: rt.type,
                  pointsChange: Number(rt.pointsChange) || 0,
                  profitBasis: Number(rt.profitBasis) || 0,
                  balanceAfter: Number(rt.balanceAfter) || 0,
                  notes: rt.notes || undefined,
                  createdBy: rt.createdBy || 'System',
                  createdAt: rt.createdAt
                });
              }
              return Array.from(byId.values()).sort(
                (a, b) => new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime()
              );
            });
          }
        })
        .catch(() => {});
    };

    syncLoyaltyData();
    window.addEventListener('zilox_realtime_loyalty', syncLoyaltyData);
    window.addEventListener('zilox_realtime_finance', syncLoyaltyData);
    return () => {
      active = false;
      window.removeEventListener('zilox_realtime_loyalty', syncLoyaltyData);
      window.removeEventListener('zilox_realtime_finance', syncLoyaltyData);
    };
  }, []);

  const showToast = (msg: string) => {
    setToastMsg(msg);
    setTimeout(() => setToastMsg(''), 3500);
  };

  const getCustomerPoints = (c: CustomerRecord) =>
    Number(c.loyaltyPointsBalance ?? c.loyaltyPoints ?? 0) || 0;

  const filtered = customers.filter(c => {
    const matchesTier = tierFilter === 'ALL' || c.loyaltyTier === tierFilter;
    const matchesSearch =
      c.name.toLowerCase().includes(searchQuery.toLowerCase()) ||
      (c.phone || '').toLowerCase().includes(searchQuery.toLowerCase()) ||
      (c.code || '').toLowerCase().includes(searchQuery.toLowerCase());
    return matchesTier && matchesSearch;
  });

  const filteredHistory = useMemo(() => {
    return loyaltyTransactions.filter(tx => {
      if (historyCustomerFilter !== 'ALL' && tx.customerId !== historyCustomerFilter) return false;
      if (searchQuery.trim()) {
        const q = searchQuery.trim().toLowerCase();
        return (
          (tx.customerName || '').toLowerCase().includes(q) ||
          (tx.invoiceNumber || '').toLowerCase().includes(q) ||
          (tx.rmaNumber || '').toLowerCase().includes(q) ||
          (tx.notes || '').toLowerCase().includes(q)
        );
      }
      return true;
    });
  }, [loyaltyTransactions, historyCustomerFilter, searchQuery]);

  const totalDebt = customers.reduce((acc, c) => acc + (Number(c.currentBalance) > 0 ? Number(c.currentBalance) : 0), 0);
  const totalPoints = customers.reduce((acc, c) => acc + getCustomerPoints(c), 0);
  const vipCount = customers.filter(c => c.loyaltyTier === 'GOLD' || c.loyaltyTier === 'PLATINUM').length;
  const debtorsCount = customers.filter(c => Number(c.currentBalance) > 0).length;
  const tierMix: { id: CustomerRecord['loyaltyTier']; label: string; dot: string; count: number }[] = [
    { id: 'PLATINUM', label: isAr ? 'بلاتيني' : 'Platinum', dot: 'bg-indigo-500' },
    { id: 'GOLD', label: isAr ? 'ذهبي' : 'Gold', dot: 'bg-amber-400' },
    { id: 'SILVER', label: isAr ? 'فضي' : 'Silver', dot: 'bg-slate-400' },
    { id: 'BRONZE', label: isAr ? 'برونزي' : 'Bronze', dot: 'bg-orange-400' },
  ].map(t => ({ ...t, id: t.id as CustomerRecord['loyaltyTier'], count: customers.filter(c => c.loyaltyTier === t.id).length }));
  const sectionTabs: { id: 'directory' | 'history' | 'rewards'; label: string; icon: typeof Users; badge: number }[] = [
    { id: 'directory', label: lTr('customersTabDirectory'), icon: Users, badge: 0 },
    { id: 'history', label: lTr('customersTabHistory'), icon: History, badge: loyaltyTransactions.length },
    { id: 'rewards', label: getTranslation(lang, 'ui.rewardsStore.tabTitle'), icon: Gift, badge: 0 },
  ];

  const openReceiptForCustomer = async (cust: CustomerRecord) => {
    setReceiptTarget(cust);
    setReceiptAmount(cust.currentBalance > 0 ? cust.currentBalance : 0);
    setReceiptDate(new Date().toISOString().slice(0, 10));
    setReceiptRef('');
    setReceiptNotes('');
    setReceiptError('');
    try {
      const list = await fetchTreasuryAccountsList(false);
      setTreasuryAccounts(list);
      setReceiptAccountId(list[0]?.id || '');
    } catch (err: any) {
      setReceiptError(formatTreasuryErrorMessage(err, lang));
    }
  };

  const handleSubmitCustomerReceipt = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!receiptTarget || isSubmittingReceipt) return;
    setReceiptError('');

    if (!receiptAccountId) {
      setReceiptError(formatTreasuryErrorMessage({ errorCode: 'ERR_TREASURY_ACCOUNT_REQUIRED' }, lang));
      return;
    }
    if (receiptAmount <= 0) {
      setReceiptError(formatTreasuryErrorMessage({ errorCode: 'ERR_INVALID_AMOUNT' }, lang));
      return;
    }

    setIsSubmittingReceipt(true);
    try {
      const created = await createReceiptVoucher({
        accountId: receiptAccountId,
        amount: receiptAmount,
        partyType: 'Customer',
        customerId: receiptTarget.id,
        reference: receiptRef.trim() || undefined,
        notes: receiptNotes.trim() || undefined,
        voucherDate: receiptDate
      });

      const updatedCustomers = customers.map(c =>
        c.id === receiptTarget.id
          ? { ...c, currentBalance: Math.round((c.currentBalance - receiptAmount) * 10000) / 10000 }
          : c
      );
      setCustomers(updatedCustomers);
      saveStoredCustomers(updatedCustomers);
      setReceiptTarget(null);
      showToast(
        getTranslation(lang, 'finance.receiptCreatedToast')
          .replace('{voucher}', created.referenceNumber)
          .replace('{amount}', formatMoney(created.amount))
      );
    } catch (err: any) {
      setReceiptError(formatTreasuryErrorMessage(err, lang));
    } finally {
      setIsSubmittingReceipt(false);
    }
  };

  const openCustomerStatement = async (cust: CustomerRecord) => {
    setStatementTarget(cust);
    setStatementTab('ledger');
    setStatementData(null);
    setStatementError('');
    setStatementPrintedAt(formatStatementDateTime(new Date()));
    setStatementLoading(true);
    try {
      const data = await fetchCustomerLedgerApi(cust.id);
      setStatementData(data);
    } catch (err: any) {
      setStatementError(formatTreasuryErrorMessage(err, lang));
    } finally {
      setStatementLoading(false);
    }
  };

  const [resettingPinId, setResettingPinId] = useState<string | null>(null);
  const [pinResetFeedback, setPinResetFeedback] = useState<string | null>(null);
  const [isNotifyModalOpen, setIsNotifyModalOpen] = useState(false);
  const [notifyTitle, setNotifyTitle] = useState('');
  const [notifyBody, setNotifyBody] = useState('');
  const [isSendingNotify, setIsSendingNotify] = useState(false);
  const [recipientsList, setRecipientsList] = useState<Array<{
    id: string;
    fullName: string;
    phoneNumber?: string | null;
    pointsBalance: number;
    hasActivePushSubscription: boolean;
  }>>([]);
  const [recipientsLoading, setRecipientsLoading] = useState(false);
  const [recipientSearch, setRecipientSearch] = useState('');
  const [recipientFilter, setRecipientFilter] = useState<'all' | 'pushOnly'>('all');
  const [selectionMode, setSelectionMode] = useState<'AllWithExclusions' | 'ExplicitSelection'>('AllWithExclusions');
  const [selectedCustomerIds, setSelectedCustomerIds] = useState<string[]>([]);
  const [excludedCustomerIds, setExcludedCustomerIds] = useState<string[]>([]);
  const selectAllCheckboxRef = React.useRef<HTMLInputElement | null>(null);

  useEffect(() => {
    if (!isNotifyModalOpen) return;
    const token = typeof window !== 'undefined'
      ? (localStorage.getItem('zilox_auth_token') || localStorage.getItem('logistock_erp_jwt_token'))
      : null;
    if (!token) return;

    setRecipientsLoading(true);
    fetch('/api/loyalty/customers/recipients', {
      headers: { Authorization: `Bearer ${token}` }
    })
      .then(res => (res.ok ? res.json() : null))
      .then(json => {
        if (json?.success && Array.isArray(json.data)) {
          setRecipientsList(json.data);
        }
      })
      .catch(() => {})
      .finally(() => setRecipientsLoading(false));
  }, [isNotifyModalOpen]);

  const effectiveSelectedSet = useMemo(() => {
    const allIds = recipientsList.map(r => r.id);
    if (selectionMode === 'AllWithExclusions') {
      const exSet = new Set(excludedCustomerIds);
      return new Set(allIds.filter(id => !exSet.has(id)));
    }
    return new Set(selectedCustomerIds.filter(id => allIds.includes(id)));
  }, [recipientsList, selectionMode, excludedCustomerIds, selectedCustomerIds]);

  const filteredRecipients = useMemo(() => {
    const normalizedQ = recipientSearch
      .replace(/[\u0660-\u0669]/g, c => String(c.charCodeAt(0) - 0x0660))
      .replace(/[\u06F0-\u06F9]/g, c => String(c.charCodeAt(0) - 0x06F0))
      .trim()
      .toLowerCase();
    return recipientsList.filter(r => {
      if (recipientFilter === 'pushOnly' && !r.hasActivePushSubscription) return false;
      if (!normalizedQ) return true;
      return (
        r.fullName.toLowerCase().includes(normalizedQ) ||
        (r.phoneNumber || '').toLowerCase().includes(normalizedQ)
      );
    });
  }, [recipientsList, recipientSearch, recipientFilter]);

  useEffect(() => {
    if (!selectAllCheckboxRef.current) return;
    const total = recipientsList.length;
    const count = effectiveSelectedSet.size;
    selectAllCheckboxRef.current.indeterminate = total > 0 && count > 0 && count < total;
  }, [recipientsList.length, effectiveSelectedSet.size]);

  const handleToggleSelectAll = () => {
    if (effectiveSelectedSet.size === recipientsList.length) {
      setSelectionMode('ExplicitSelection');
      setSelectedCustomerIds([]);
      setExcludedCustomerIds([]);
    } else {
      setSelectionMode('AllWithExclusions');
      setExcludedCustomerIds([]);
      setSelectedCustomerIds([]);
    }
  };

  const handleToggleRecipient = (id: string) => {
    if (selectionMode === 'AllWithExclusions') {
      setExcludedCustomerIds(prev =>
        prev.includes(id) ? prev.filter(x => x !== id) : [...prev, id]
      );
    } else {
      setSelectedCustomerIds(prev =>
        prev.includes(id) ? prev.filter(x => x !== id) : [...prev, id]
      );
    }
  };

  const handleSendLoyaltyNotification = async (e: React.FormEvent) => {
    e.preventDefault();
    const token = typeof window !== 'undefined'
      ? (localStorage.getItem('zilox_auth_token') || localStorage.getItem('logistock_erp_jwt_token'))
      : null;
    if (!token || !notifyTitle.trim() || !notifyBody.trim() || effectiveSelectedSet.size === 0) return;
    setIsSendingNotify(true);
    try {
      const res = await fetch('/api/loyalty/campaigns/send', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          Authorization: `Bearer ${token}`
        },
        body: JSON.stringify({
          title: notifyTitle.trim(),
          body: notifyBody.trim(),
          selectionMode,
          customerIds: selectionMode === 'ExplicitSelection' ? selectedCustomerIds : [],
          excludedCustomerIds: selectionMode === 'AllWithExclusions' ? excludedCustomerIds : []
        })
      });
      const json = await res.json().catch(() => null);
      if (!res.ok) {
        const code = json?.errorCode || 'ERR_LOYALTY_NOTIFICATION_SEND_FAILED';
        setPinResetFeedback(getTranslation(lang, `errors.${code}`) || code);
        return;
      }
      setIsNotifyModalOpen(false);
      setNotifyTitle('');
      setNotifyBody('');
      setSelectionMode('AllWithExclusions');
      setExcludedCustomerIds([]);
      setSelectedCustomerIds([]);
      setRecipientSearch('');
      const delivered = Number(json?.data?.pushDeliveredCount ?? 0);
      const activeSubs = Number(json?.data?.activePushSubscriptions ?? 0);
      const sentCount = Number(json?.data?.sentCount ?? effectiveSelectedSet.size);
      const diag = json?.data?.pushDiagnostic ? ` (${json.data.pushDiagnostic})` : '';
      setPinResetFeedback(`${lTr('notificationSentToast')} (${formatLatinNumber(sentCount)}) [${delivered}/${activeSubs}]${diag}`);
      setTimeout(() => setPinResetFeedback(null), 8000);
    } catch {
      setPinResetFeedback(getTranslation(lang, 'errors.ERR_NETWORK_ERROR'));
    } finally {
      setIsSendingNotify(false);
    }
  };

  const handleResetCustomerPin = async (customer: CustomerRecord) => {
    const token = typeof window !== 'undefined'
      ? (localStorage.getItem('zilox_auth_token') || localStorage.getItem('logistock_erp_jwt_token'))
      : null;
    if (!token || !customer?.id) return;
    setResettingPinId(customer.id);
    setPinResetFeedback(null);
    try {
      const res = await fetch(`/api/loyalty/customers/${encodeURIComponent(customer.id)}/reset-pin`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          Authorization: `Bearer ${token}`
        },
        body: JSON.stringify({})
      });
      const json = await res.json().catch(() => null);
      if (!res.ok) {
        const code = json?.errorCode || 'ERR_LOYALTY_PIN_RESET_FAILED';
        setPinResetFeedback(getTranslation(lang, `errors.${code}`) || code);
        return;
      }
      setPinResetFeedback(lTr('pinResetSuccessToast').replace('{name}', customer.name));
      setTimeout(() => setPinResetFeedback(null), 4000);
    } catch {
      setPinResetFeedback(getTranslation(lang, 'errors.ERR_NETWORK_ERROR'));
    } finally {
      setResettingPinId(null);
    }
  };

  const handleOpenCustomerHistory = (customerId: string) => {
    setHistoryCustomerFilter(customerId);
    setActiveTab('history');
  };

  const handleConfirmAdjustPoints = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!adjustTarget) return;
    const delta = parseFloat(adjustPointsInput);
    if (isNaN(delta) || delta === 0) return;

    const uuidRegex = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
    const token = typeof window !== 'undefined'
      ? (localStorage.getItem('zilox_auth_token') || localStorage.getItem('logistock_erp_jwt_token'))
      : null;

    if (token && uuidRegex.test(adjustTarget.id)) {
      await fetch('/api/loyalty/adjust', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          Authorization: `Bearer ${token}`
        },
        body: JSON.stringify({
          customerId: adjustTarget.id,
          pointsChange: delta,
          notes: adjustNotes.trim() || undefined
        })
      }).catch(() => {});
    }

    adjustCustomerLoyaltyPointsLocally({
      customerId: adjustTarget.id,
      pointsChange: delta,
      notes: adjustNotes.trim() || undefined,
      operator: 'Admin'
    });

    setCustomers(getStoredCustomers());
    setLoyaltyTransactions(getStoredLoyaltyTransactions());
    setAdjustTarget(null);
    setAdjustPointsInput('');
    setAdjustNotes('');
    showToast(lTr('saveSuccessToast'));
  };

  const getTxTypeMeta = (type: string) => {
    switch (type) {
      case 'Earned':
        return { label: lTr('typeEarned'), cls: 'emerald', icon: <ArrowUpRight size={12} /> };
      case 'Redeemed':
        return { label: lTr('typeRedeemed'), cls: 'amber', icon: <ArrowDownRight size={12} /> };
      case 'ReversedOnReturn':
        return { label: lTr('typeReversedOnReturn'), cls: 'rose', icon: <RotateCcw size={12} /> };
      default:
        return { label: lTr('typeManualAdjustment'), cls: 'indigo', icon: <SlidersHorizontal size={12} /> };
    }
  };

  return (
    <div className="view-content-wrapper fade-in">
      {toastMsg && (
        <div className="toast-banner glass-panel" style={{ position: 'fixed', bottom: '24px', left: '24px', zIndex: 9999 }}>
          <CheckCircle2 size={16} className="green-text" />
          <span>{toastMsg}</span>
        </div>
      )}

      {/* Page header (title, actions), then money owed beside the loyalty program switchboard */}
      <PageHero
        className="mb-5"
        icon={Users}
        title={cv('title')}
        subtitle={isAr ? 'العملاء والمالية / دليل العملاء وسقوف الائتمان وبرنامج الولاء' : 'Commercial / Customer Accounts, Credit Limits & Profit-Based Loyalty'}
        actions={
          <>
            <button type="button" className={heroPrimaryButton} onClick={() => setIsNewCustomerModalOpen(true)}>
              <Plus size={15} />
              <span>{isAr ? 'إضافة عميل جديد' : 'New Customer'}</span>
            </button>
            <button
              type="button"
              className={heroGhostButton}
              disabled={!loyaltySettings.isLoyaltyEnabled}
              onClick={() => setIsNotifyModalOpen(true)}
            >
              <Bell size={15} />
              <span>{lTr('sendNotificationBtn')}</span>
            </button>
            <button
              type="button"
              className={heroGhostButton}
              onClick={() => setActiveTab(activeTab === 'directory' ? 'history' : 'directory')}
            >
              {activeTab === 'directory' ? <History size={15} /> : <Users size={15} />}
              <span>{activeTab === 'directory' ? lTr('customersTabHistory') : lTr('customersTabDirectory')}</span>
            </button>
          </>
        }
      />

      <div className="mb-4 grid grid-cols-1 gap-3 md:grid-cols-2 xl:grid-cols-12">
        <LeadPanel className="md:col-span-2 xl:col-span-8">
          <div className="mt-auto">
            <span className="text-xs font-semibold text-indigo-100">{isAr ? 'إجمالي الديون المستحقة' : 'Outstanding Receivables'}</span>
            <div className="mt-1.5 flex flex-wrap items-end gap-x-3 gap-y-2">
              <span dir="ltr" className="text-[2rem] font-black leading-none tracking-[-0.04em] tabular-nums sm:text-[2.5rem]">
                {formatMoney(totalDebt)}
              </span>
              <span className="mb-1 inline-flex items-center gap-1.5 rounded-full bg-white/15 px-2.5 py-1 text-[11px] font-semibold ring-1 ring-inset ring-white/20">
                <CreditCard size={12} />
                <bdi dir="ltr">{formatLatinNumber(debtorsCount)}</bdi>
                <span>{cv('debtorsLabel')}</span>
              </span>
            </div>
          </div>
        </LeadPanel>

        {/* Loyalty program switchboard */}
        <section className="flex flex-col gap-4 rounded-2xl border border-border bg-muted/60 p-[18px] shadow-2xs dark:bg-muted/50 md:col-span-2 xl:col-span-4">
          <div className="flex items-start justify-between gap-3">
            <div className="flex min-w-0 items-start gap-2.5">
              <span className="flex h-8 w-8 shrink-0 items-center justify-center rounded-xl bg-primary/10 text-primary dark:bg-primary/25 dark:text-indigo-300">
                <Award size={16} />
              </span>
              <div className="min-w-0">
                <h3 className="m-0 text-[13px] font-bold text-foreground">{getTranslation(lang, 'loyalty.toggle.headerTitle')}</h3>
                <p className="m-0 mt-0.5 text-[11px] leading-relaxed text-muted-foreground">{getTranslation(lang, 'loyalty.toggle.masterDesc')}</p>
              </div>
            </div>
            <span
              className={cn(
                'inline-flex shrink-0 items-center rounded-full border px-2.5 py-0.5 text-[11px] font-bold',
                loyaltySettings.isLoyaltyEnabled
                  ? 'border-emerald-500/30 bg-emerald-500/10 text-emerald-700 dark:text-emerald-300'
                  : 'border-rose-500/30 bg-rose-500/10 text-rose-700 dark:text-rose-300'
              )}
            >
              {loyaltySettings.isLoyaltyEnabled
                ? getTranslation(lang, 'loyalty.toggle.statusEnabled')
                : getTranslation(lang, 'loyalty.toggle.statusPaused')}
            </span>
          </div>

          <div className="mt-auto divide-y divide-border rounded-xl border border-border bg-card/80">
            <label className="flex cursor-pointer items-center justify-between gap-3 px-4 py-3">
              <span className="text-xs font-semibold text-foreground">{getTranslation(lang, 'loyalty.toggle.masterLabel')}</span>
              <Switch
                checked={loyaltySettings.isLoyaltyEnabled}
                disabled={isTogglingLoyalty}
                onCheckedChange={(checked) => void handleToggleLoyaltySwitch({ isEnabled: checked })}
                aria-label={getTranslation(lang, 'loyalty.toggle.masterLabel')}
              />
            </label>
            <label className="flex cursor-pointer items-center justify-between gap-3 px-4 py-3">
              <span className="text-xs font-semibold text-foreground">{getTranslation(lang, 'loyalty.toggle.catalogLabel')}</span>
              <Switch
                checked={loyaltySettings.isRewardsCatalogEnabled !== false}
                disabled={isTogglingLoyalty || !loyaltySettings.isLoyaltyEnabled}
                onCheckedChange={(checked) => void handleToggleLoyaltySwitch({ isRewardsCatalogEnabled: checked })}
                aria-label={getTranslation(lang, 'loyalty.toggle.catalogLabel')}
              />
            </label>
          </div>

          {!loyaltySettings.isLoyaltyEnabled && (
            <div className="flex items-center gap-2 rounded-xl border border-amber-500/30 bg-amber-500/10 px-3.5 py-2 text-xs font-semibold text-amber-800 dark:text-amber-200">
              <AlertCircle size={15} className="shrink-0" />
              <span>{getTranslation(lang, 'loyalty.toggle.pausedBanner')}</span>
            </div>
          )}
        </section>

        <KpiCard
          className="xl:col-span-4"
          icon={Users}
          tone="primary"
          label={isAr ? 'حسابات العملاء النشطة' : 'Active Accounts'}
          value={formatLatinNumber(customers.length)}
          unit={isAr ? 'حساب' : 'accounts'}
        />

        <KpiCard
          className="xl:col-span-4"
          icon={Award}
          tone="amber"
          label={isAr ? 'نقاط الولاء الصادرة' : 'Issued Reward Points'}
          value={formatLatinNumber(totalPoints)}
          unit={lTr('pointsUnit')}
          valueClassName="text-amber-600 dark:text-amber-400"
          footer={<span>{cv('pointsWorth')} <bdi dir="ltr">{formatMoney(calculateLoyaltyCurrencyEquivalent(totalPoints, loyaltySettings))}</bdi></span>}
        />

        <KpiCard
          className="md:col-span-2 xl:col-span-4"
          icon={Star}
          tone="sky"
          label={isAr ? 'عملاء الفئة المميزة VIP' : 'VIP Tier Accounts'}
          value={formatLatinNumber(vipCount)}
          unit={isAr ? 'عملاء' : 'clients'}
          footer={
            <div className="space-y-1.5">
              <div className="flex h-2 w-full overflow-hidden rounded-full bg-muted" role="img" aria-label={cv('tierMix')}>
                {tierMix.map(t => (
                  <span
                    key={t.id}
                    className={cn('h-full transition-[width] duration-500 ease-out-quint', t.dot)}
                    style={{ width: `${customers.length > 0 ? (t.count / customers.length) * 100 : 0}%` }}
                  />
                ))}
              </div>
              <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
                {tierMix.map(t => (
                  <span key={t.id} className="inline-flex items-center gap-1">
                    <span className={cn('h-2 w-2 rounded-full', t.dot)} aria-hidden />
                    <span>{t.label}</span>
                    <bdi dir="ltr" className="font-bold text-foreground">{formatLatinNumber(t.count)}</bdi>
                  </span>
                ))}
              </div>
            </div>
          }
        />
      </div>

      {/* Sub-navigation Tabs */}
      {pinResetFeedback && (
        <div className="mb-3 rounded-xl border border-emerald-500/30 bg-emerald-500/10 px-4 py-2.5 text-xs font-semibold text-emerald-700 dark:text-emerald-300 flex items-center gap-2">
          <CheckCircle2 size={15} />
          <span>{pinResetFeedback}</span>
        </div>
      )}

      <LayoutGroup id="customers-sections">
        <div
          role="tablist"
          aria-label={cv('sectionsLabel')}
          className="mb-4 flex w-full items-center gap-1 overflow-x-auto rounded-2xl border border-border bg-card p-1 shadow-2xs [scrollbar-width:none] sm:w-fit [&::-webkit-scrollbar]:hidden"
        >
          {sectionTabs.map(tab => {
            const active = activeTab === tab.id;
            const TabIcon = tab.icon;
            return (
              <button
                key={tab.id}
                type="button"
                role="tab"
                aria-selected={active}
                onClick={() => setActiveTab(tab.id)}
                className={cn(
                  'relative inline-flex h-9 shrink-0 cursor-pointer items-center gap-2 rounded-xl border-0 bg-transparent px-4 text-[13px] font-semibold transition-colors duration-150',
                  active ? 'text-primary-foreground' : 'text-muted-foreground hover:text-foreground'
                )}
              >
                {active && (
                  <motion.span layoutId="customers-sections-pill" transition={glideSpring} className="absolute inset-0 rounded-xl bg-primary shadow-xs" />
                )}
                <TabIcon size={15} className="relative" />
                <span className="relative">{tab.label}</span>
                {tab.badge > 0 && (
                  <span className={cn('relative rounded-full px-1.5 text-[10px] font-bold tabular-nums', active ? 'bg-white/20' : 'bg-primary/10 text-primary dark:text-indigo-300')}>
                    {formatLatinNumber(tab.badge)}
                  </span>
                )}
              </button>
            );
          })}
        </div>
      </LayoutGroup>

      {/* Toolbar */}
      {activeTab !== 'rewards' && (
      <div className="module-toolbar">
        <div className="module-search-box">
          <Search size={16} />
          <input
            type="text"
            placeholder={isAr ? 'بحث بالاسم، رقم الهاتف، الفاتورة أو الكود...' : 'Search customer, invoice, phone, code...'}
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
          />
        </div>

        {activeTab === 'directory' ? (
          <div className="module-filter-pills">
            {[
              { id: 'ALL', label: isAr ? 'جميع الفئات' : 'All Tiers' },
              ...tierMix.map(t => ({ id: t.id, label: t.label }))
            ].map(f => (
              <button
                key={f.id}
                type="button"
                className={`filter-pill ${tierFilter === f.id ? 'active' : ''}`}
                onClick={() => setTierFilter(f.id)}
              >
                {f.label}
              </button>
            ))}
          </div>
        ) : (
          <div className="flex items-center gap-2">
            <select
              value={historyCustomerFilter}
              onChange={(e) => setHistoryCustomerFilter(e.target.value)}
              className="h-9 px-3 rounded-lg border border-border bg-card text-xs font-semibold text-foreground"
            >
              <option value="ALL">{lTr('allCustomersFilter')}</option>
              {customers
                .filter(c => !c.isDefaultCashCustomer)
                .map(c => (
                  <option key={c.id} value={c.id}>{c.name}</option>
                ))}
            </select>
          </div>
        )}
      </div>
      )}

      {activeTab === 'rewards' ? (
        <RewardsStorePanel lang={lang} onToast={showToast} />
      ) : activeTab === 'directory' ? (
        <div className="transactions-table-card">
          <div className="table-responsive">
            <table className="custom-data-table">
              <thead>
                <tr>
                  <th className="whitespace-nowrap min-w-[115px]">{isAr ? 'كود العميل' : 'Customer Code'}</th>
                  <th className="whitespace-nowrap min-w-[140px]">{isAr ? 'اسم العميل' : 'Customer Name'}</th>
                  <th className="whitespace-nowrap">{isAr ? 'الهاتف والمدينة' : 'Phone & Location'}</th>
                  <th className="whitespace-nowrap">{isAr ? 'فئة الولاء' : 'Loyalty Tier'}</th>
                  <th className="whitespace-nowrap">{lTr('pointsBalanceCol')}</th>
                  <th className="whitespace-nowrap">{lTr('currencyEquivalentCol')}</th>
                  <th className="whitespace-nowrap">{isAr ? 'الحد الائتماني' : 'Credit Limit'}</th>
                  <th className="whitespace-nowrap">{isAr ? 'الرصيد المستحق (الدين)' : 'Outstanding Debt'}</th>
                  <th className="whitespace-nowrap min-w-[260px]">{getTranslation(lang, 'ui.common.actions')}</th>
                </tr>
              </thead>
              <tbody>
                {filtered.length === 0 ? (
                  <tr>
                    <td colSpan={9} className="text-muted-foreground" style={{ textAlign: 'center', padding: '40px 20px' }}>
                      {isAr ? 'سجل العملاء فارغ حالياً - النظام صافٍ وجاهز لتسجيل العملاء الجدد' : 'Customer registry is clean. Ready to enroll new clients.'}
                    </td>
                  </tr>
                ) : (
                  filtered.map(c => {
                    const pts = getCustomerPoints(c);
                    const eqVal = calculateLoyaltyCurrencyEquivalent(pts, loyaltySettings);
                    return (
                      <tr key={c.id}>
                        <td className="font-bold text-primary whitespace-nowrap min-w-[115px]" dir="ltr">
                          <div className="whitespace-nowrap tabular-nums">{toLatinDigits(c.code)}</div>
                          {!c.isDefaultCashCustomer && c.loyaltyMemberCode && (
                            <span className="inline-block mt-0.5 px-1.5 py-0.5 rounded bg-primary/10 text-primary text-[10px] font-bold whitespace-nowrap tabular-nums">
                              {toLatinDigits(c.loyaltyMemberCode)}
                            </span>
                          )}
                        </td>
                        <td className="font-bold text-foreground text-sm min-w-[140px] whitespace-nowrap">
                          <span dir="auto" className="whitespace-nowrap">{c.name}</span>
                        </td>
                        <td className="whitespace-nowrap">
                          <span className="block text-xs text-foreground font-semibold tabular-nums whitespace-nowrap" dir="ltr">
                            {c.phone && c.phone !== '—' ? toLatinDigits(c.phone) : '—'}
                          </span>
                          <span dir="auto" className="text-xs text-muted-foreground whitespace-nowrap">{c.city}</span>
                        </td>
                        <td className="whitespace-nowrap">
                          <span className={`status-pill whitespace-nowrap ${
                            c.loyaltyTier === 'PLATINUM' ? 'indigo' :
                            c.loyaltyTier === 'GOLD' ? 'amber' :
                            c.loyaltyTier === 'SILVER' ? 'slate' : 'purple'
                          }`}>
                            <Star size={11} />
                            <span>{c.loyaltyTier}</span>
                          </span>
                        </td>
                        <td className="font-extrabold text-amber-600 dark:text-amber-400 tabular-nums whitespace-nowrap">
                          <span className="inline-flex items-center gap-1 whitespace-nowrap">
                            <span dir="ltr">{formatLatinNumber(pts)}</span>
                            <span>{lTr('pointsUnit')}</span>
                          </span>
                        </td>
                        <td className="font-semibold text-emerald-600 dark:text-emerald-400 tabular-nums whitespace-nowrap" dir="ltr">
                          {formatMoney(eqVal)}
                        </td>
                        <td className="text-xs text-muted-foreground font-semibold tabular-nums whitespace-nowrap" dir="ltr">
                          {formatMoney(c.creditLimit)}
                        </td>
                        <td className="whitespace-nowrap">
                          {c.currentBalance < 0 ? (
                            <div className="flex flex-col items-start gap-0.5 whitespace-nowrap">
                              <strong className="text-sm tabular-nums text-emerald-600 dark:text-emerald-400" dir="ltr">
                                {formatMoney(Math.abs(c.currentBalance))}
                              </strong>
                              <span className="text-[10px] font-bold text-emerald-600 dark:text-emerald-400">
                                {getTranslation(lang, 'finance.advanceCreditLabel')}
                              </span>
                            </div>
                          ) : (
                            <strong className={`text-sm tabular-nums whitespace-nowrap ${c.currentBalance > 0 ? 'text-destructive' : 'text-emerald-500'}`} dir="ltr">
                              {formatMoney(c.currentBalance)}
                            </strong>
                          )}
                        </td>
                        <td>
                          <div className="flex flex-col gap-1.5">
                            {/* Top Row: Receipt, Statement, Points Log, QR */}
                            <div className="flex items-center gap-1.5 flex-nowrap">
                              {!c.isDefaultCashCustomer && (
                                <button
                                  type="button"
                                  data-testid={`customer-receipt-btn-${c.id}`}
                                  className="btn-clean-primary whitespace-nowrap shrink-0"
                                  style={{ padding: '4px 10px', fontSize: '11px' }}
                                  onClick={() => openReceiptForCustomer(c)}
                                >
                                  <ArrowDownLeft size={13} />
                                  <span>{getTranslation(lang, 'finance.customerReceiptActionBtn')}</span>
                                </button>
                              )}
                              {!c.isDefaultCashCustomer && (
                                <button
                                  type="button"
                                  data-testid={`customer-statement-btn-${c.id}`}
                                  className="btn-clean-secondary whitespace-nowrap shrink-0"
                                  style={{ padding: '4px 10px', fontSize: '11px' }}
                                  onClick={() => openCustomerStatement(c)}
                                >
                                  <FileText size={13} />
                                  <span>{getTranslation(lang, 'finance.customerStatementBtn')}</span>
                                </button>
                              )}
                              <button
                                type="button"
                                className="btn-clean-secondary whitespace-nowrap shrink-0"
                                style={{ padding: '4px 10px', fontSize: '11px' }}
                                onClick={() => handleOpenCustomerHistory(c.id)}
                              >
                                <History size={13} />
                                <span>{lTr('viewHistoryBtn')}</span>
                              </button>
                              {!c.isDefaultCashCustomer && c.loyaltyCardToken && (
                                <button
                                  type="button"
                                  className="btn-clean-secondary whitespace-nowrap shrink-0"
                                  style={{ padding: '4px 8px', fontSize: '11px' }}
                                  title={getTranslation(lang, 'ui.digitalWallet.cardModalBtn')}
                                  onClick={() => setDigitalCardTarget(c)}
                                >
                                  <QrCode size={13} />
                                  <span>QR</span>
                                </button>
                              )}
                            </div>

                            {/* Bottom Row: Reset PIN, Digital Loyalty Pass, Adjust Points */}
                            {!c.isDefaultCashCustomer && (
                              <div className="flex items-center gap-1.5 flex-nowrap">
                                <button
                                  type="button"
                                  disabled={resettingPinId === c.id}
                                  className="btn-clean-secondary whitespace-nowrap shrink-0"
                                  style={{ padding: '4px 10px', fontSize: '11px' }}
                                  onClick={() => handleResetCustomerPin(c)}
                                >
                                  <KeyRound size={13} />
                                  <span>{lTr('resetPinBtn')}</span>
                                </button>
                                {c.loyaltyCardToken && (
                                  <button
                                    type="button"
                                    className="btn-clean-secondary whitespace-nowrap shrink-0"
                                    style={{ padding: '4px 9px', fontSize: '11px' }}
                                    title={getTranslation(lang, 'ui.digitalWallet.cardModalBtn')}
                                    aria-label={getTranslation(lang, 'ui.digitalWallet.cardModalBtn')}
                                    onClick={() => setDigitalCardTarget(c)}
                                  >
                                    <CreditCard size={13} />
                                    <span>{getTranslation(lang, 'customers.digitalPassLabel')}</span>
                                  </button>
                                )}
                                <button
                                  type="button"
                                  className="btn-clean-secondary whitespace-nowrap shrink-0"
                                  style={{ padding: '4px 8px', fontSize: '11px' }}
                                  title={lTr('adjustPointsBtn')}
                                  aria-label={lTr('adjustPointsBtn')}
                                  onClick={() => {
                                    setAdjustTarget(c);
                                    setAdjustPointsInput('');
                                    setAdjustNotes('');
                                  }}
                                >
                                  <SlidersHorizontal size={13} />
                                </button>
                              </div>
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
      ) : (
        <div className="transactions-table-card">
          <div className="p-4 border-b border-border flex items-center justify-between flex-wrap gap-2">
            <div>
              <h3 className="text-sm font-bold text-foreground m-0 flex items-center gap-2">
                <Award size={16} className="text-amber-500" />
                <span>{lTr('historyTitle')}</span>
              </h3>
              <p className="text-xs text-muted-foreground mt-0.5 m-0">{lTr('historySubtitle')}</p>
            </div>
          </div>
          <div className="table-responsive">
            <table className="custom-data-table">
              <thead>
                <tr>
                  <th>{lTr('colDate')}</th>
                  <th>{lTr('colCustomer')}</th>
                  <th>{lTr('colType')}</th>
                  <th>{lTr('colInvoiceReturn')}</th>
                  <th>{lTr('colProfitBasis')}</th>
                  <th>{lTr('colPointsChange')}</th>
                  <th>{lTr('colBalanceAfter')}</th>
                  <th>{lTr('colBy')}</th>
                </tr>
              </thead>
              <tbody>
                {filteredHistory.length === 0 ? (
                  <tr>
                    <td colSpan={8} className="text-muted-foreground" style={{ textAlign: 'center', padding: '44px 20px' }}>
                      <div className="font-bold text-foreground text-sm mb-1">{lTr('noHistoryTitle')}</div>
                      <div className="text-xs text-muted-foreground">{lTr('noHistoryDesc')}</div>
                    </td>
                  </tr>
                ) : (
                  filteredHistory.map(tx => {
                    const meta = getTxTypeMeta(tx.type);
                    const isPositive = tx.pointsChange >= 0;
                    return (
                      <tr key={tx.id}>
                        <td className="text-xs font-mono tabular-nums text-muted-foreground" dir="ltr">
                          {formatLatinDateTime(tx.createdAt, lang)}
                        </td>
                        <td className="font-bold text-foreground text-sm">
                          <span dir="auto">{tx.customerName}</span>
                        </td>
                        <td>
                          <span className={`status-pill ${meta.cls}`}>
                            {meta.icon}
                            <span>{meta.label}</span>
                          </span>
                        </td>
                        <td className="font-mono text-xs font-semibold text-primary" dir="ltr">
                          {tx.rmaNumber ? `${tx.rmaNumber} (${tx.invoiceNumber || '—'})` : (tx.invoiceNumber || tx.notes || '—')}
                        </td>
                        <td className="font-mono text-xs tabular-nums text-muted-foreground" dir="ltr">
                          {tx.profitBasis > 0 ? formatMoney(tx.profitBasis) : '—'}
                        </td>
                        <td className={`font-mono text-xs font-extrabold tabular-nums ${isPositive ? 'text-emerald-600 dark:text-emerald-400' : 'text-rose-600 dark:text-rose-400'}`} dir="ltr">
                          {isPositive ? `+${tx.pointsChange.toLocaleString('en-US')}` : tx.pointsChange.toLocaleString('en-US')}
                        </td>
                        <td className="font-mono text-xs font-bold tabular-nums text-foreground" dir="ltr">
                          {tx.balanceAfter.toLocaleString('en-US')} {lTr('pointsUnit')}
                        </td>
                        <td className="text-xs text-muted-foreground">{tx.createdBy}</td>
                      </tr>
                    );
                  })
                )}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* Manual Points Adjustment Modal */}
      {adjustTarget && (
        <ModalBackdropPortal onClose={() => setAdjustTarget(null)} dir={isAr ? 'rtl' : 'ltr'}>
          <div
            className="bg-card border border-border rounded-2xl p-5 w-full max-w-md shadow-2xl space-y-4"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center justify-between border-b border-border pb-3">
              <h3 className="text-sm font-bold text-foreground m-0">
                {lTr('adjustPointsBtn')} — {adjustTarget.name}
              </h3>
              <button
                type="button"
                onClick={() => setAdjustTarget(null)}
                className="text-muted-foreground hover:text-foreground cursor-pointer"
              >
                <X size={16} />
              </button>
            </div>
            <form onSubmit={handleConfirmAdjustPoints} className="space-y-3">
              <div>
                <label className="block text-xs font-semibold text-muted-foreground mb-1">
                  {lTr('colPointsChange')} (+ / -)
                </label>
                <input
                  type="number"
                  step="1"
                  required
                  value={adjustPointsInput}
                  onChange={(e) => setAdjustPointsInput(e.target.value)}
                  className="w-full h-10 px-3 rounded-lg border border-border bg-background text-sm font-mono tabular-nums text-foreground"
                />
              </div>
              <div>
                <label className="block text-xs font-semibold text-muted-foreground mb-1">
                  {isAr ? 'السبب / الملاحظات' : 'Reason / Notes'}
                </label>
                <input
                  type="text"
                  value={adjustNotes}
                  onChange={(e) => setAdjustNotes(e.target.value)}
                  className="w-full h-10 px-3 rounded-lg border border-border bg-background text-sm text-foreground"
                />
              </div>
              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setAdjustTarget(null)}
                  className="btn-clean-secondary"
                >
                  {isAr ? 'إلغاء' : 'Cancel'}
                </button>
                <button type="submit" className="btn-clean-primary">
                  {isAr ? 'تأكيد التعديل' : 'Confirm'}
                </button>
              </div>
            </form>
          </div>
        </ModalBackdropPortal>
      )}

      {/* New Customer Registration Modal */}
      <NewCustomerModal
        isOpen={isNewCustomerModalOpen}
        onClose={() => setIsNewCustomerModalOpen(false)}
        lang={lang}
        onOpenExistingCustomer={(existing) => {
          const matchedRecord = customers.find(c => c.id === existing.id) || {
            ...existing,
            loyaltyPointsBalance: existing.loyaltyPoints
          };
          setCustomers(prev => {
            const exists = prev.some(c => c.id === matchedRecord.id);
            return exists ? prev : [matchedRecord, ...prev];
          });
          setSearchQuery(matchedRecord.code || matchedRecord.name);
          setIsNewCustomerModalOpen(false);
          openCustomerStatement(matchedRecord);
        }}
        onSubmit={(newCustomer) => {
          const next = [newCustomer, ...customers.filter(c => c.id !== newCustomer.id)];
          setCustomers(next);
          saveStoredCustomers(next);
          setIsNewCustomerModalOpen(false);
          showToast(
            isAr
              ? `تم تسجيل العميل (${newCustomer.name}) بنجاح (${newCustomer.code})!`
              : `Customer (${newCustomer.name}) registered (${newCustomer.code})!`
          );
        }}
      />

      {/* Digital Loyalty Card Share Modal */}
      <DigitalLoyaltyCardModal
        isOpen={Boolean(digitalCardTarget)}
        onClose={() => setDigitalCardTarget(null)}
        customer={digitalCardTarget}
        lang={lang}
      />

      {/* Quick Customer Receipt Voucher Modal */}
      {receiptTarget && (
        <ModalBackdropPortal onClose={() => !isSubmittingReceipt && setReceiptTarget(null)} dir={isAr ? 'rtl' : 'ltr'}>
          <div className="bg-card border border-border rounded-2xl w-full max-w-md p-5 shadow-2xl space-y-4 text-foreground" onClick={e => e.stopPropagation()}>
            <div className="flex justify-between items-center border-b border-border pb-3">
              <div className="flex items-center gap-2.5">
                <div className="w-9 h-9 rounded-xl bg-emerald-500/10 text-emerald-600 border border-emerald-500/20 flex items-center justify-center">
                  <ArrowDownLeft size={18} />
                </div>
                <div>
                  <h3 className="font-extrabold text-sm m-0">{getTranslation(lang, 'finance.receiptModalTitle')}</h3>
                  <p className="text-[11px] text-muted-foreground m-0 mt-0.5">{receiptTarget.name}</p>
                </div>
              </div>
              <button type="button" onClick={() => !isSubmittingReceipt && setReceiptTarget(null)} className="p-1 hover:bg-muted rounded-lg">
                <X size={16} />
              </button>
            </div>

            <form onSubmit={handleSubmitCustomerReceipt} className="space-y-3">
              {receiptError && (
                <div className="p-2.5 rounded-xl bg-destructive/10 border border-destructive/20 text-destructive text-xs font-semibold flex items-center gap-2">
                  <AlertCircle size={15} className="shrink-0" />
                  <span>{receiptError}</span>
                </div>
              )}

              <div className="p-3 rounded-xl bg-muted/40 border border-border flex items-center justify-between text-xs">
                <span className="text-muted-foreground font-semibold">
                  {receiptTarget.currentBalance >= 0
                    ? getTranslation(lang, 'finance.currentDebtLabel')
                    : getTranslation(lang, 'finance.advanceCreditLabel')}
                </span>
                <strong className="font-mono tabular-nums text-foreground" dir="ltr">
                  {formatMoney(Math.abs(receiptTarget.currentBalance))}
                </strong>
              </div>

              <div className="space-y-1">
                <label className="block text-xs font-semibold text-foreground">
                  {getTranslation(lang, 'finance.targetAccountLabel')} <span className="text-destructive">*</span>
                </label>
                <select
                  data-testid="customer-receipt-account-select"
                  value={receiptAccountId}
                  onChange={e => setReceiptAccountId(e.target.value)}
                  required
                  className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground text-xs font-semibold outline-none focus:border-primary"
                >
                  {treasuryAccounts.map(acc => (
                    <option key={acc.id} value={acc.id}>
                      {(isAr ? acc.nameAr || acc.name : acc.nameEn || acc.name)} ({formatMoney(acc.currentBalance)})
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
                    data-testid="customer-receipt-amount-input"
                    inputMode="decimal"
                    min="0.01"
                    step="0.01"
                    required
                    value={receiptAmount || ''}
                    onChange={e => setReceiptAmount(Math.max(0, parseFloat(e.target.value) || 0))}
                    className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground font-mono tabular-nums font-bold text-xs outline-none focus:border-primary"
                  />
                </div>
                <div className="space-y-1">
                  <label className="block text-xs font-semibold text-foreground">
                    {getTranslation(lang, 'finance.voucherDateLabel')}
                  </label>
                  <input
                    type="date"
                    value={receiptDate}
                    onChange={e => setReceiptDate(e.target.value)}
                    className="h-9 w-full px-3 rounded-lg border border-border bg-background text-foreground text-xs outline-none focus:border-primary"
                  />
                </div>
              </div>

              <div className="space-y-1">
                <label className="block text-xs font-semibold text-foreground">
                  {getTranslation(lang, 'finance.referenceLabel')}
                </label>
                <input
                  type="text"
                  value={receiptRef}
                  onChange={e => setReceiptRef(e.target.value)}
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
                  value={receiptNotes}
                  onChange={e => setReceiptNotes(e.target.value)}
                  placeholder={getTranslation(lang, 'finance.notesPlaceholder')}
                  className="w-full p-2.5 rounded-lg border border-border bg-background text-foreground text-xs outline-none focus:border-primary resize-none"
                />
              </div>

              <div className="flex justify-end gap-2 pt-2 border-t border-border">
                <button
                  type="button"
                  disabled={isSubmittingReceipt}
                  onClick={() => setReceiptTarget(null)}
                  className="btn-clean-secondary"
                >
                  {isAr ? 'إلغاء' : 'Cancel'}
                </button>
                <button
                  type="submit"
                  data-testid="customer-receipt-submit-btn"
                  disabled={isSubmittingReceipt}
                  className="px-4 py-2 rounded-lg bg-emerald-600 hover:bg-emerald-700 text-white text-xs font-bold disabled:opacity-50"
                >
                  {getTranslation(lang, 'finance.confirmReceiptBtn')}
                </button>
              </div>
            </form>
          </div>
        </ModalBackdropPortal>
      )}

      {/* Customer Statement & Ledger Modal */}
      {statementTarget && (
        <ModalBackdropPortal onClose={() => setStatementTarget(null)} dir={isAr ? 'rtl' : 'ltr'}>
          <div
            className="customer-statement-printable bg-card border border-border rounded-2xl w-full max-w-4xl p-5 shadow-2xl space-y-4 text-foreground"
            onClick={e => e.stopPropagation()}
          >
            <style>{`
              @media print {
                @page {
                  size: A4 portrait;
                  margin: 12mm;
                }
                body * {
                  visibility: hidden !important;
                }
                .customer-statement-printable,
                .customer-statement-printable * {
                  visibility: visible !important;
                }
                .modal-backdrop {
                  position: static !important;
                  width: 100% !important;
                  height: auto !important;
                  overflow: visible !important;
                  background: transparent !important;
                  backdrop-filter: none !important;
                  -webkit-backdrop-filter: none !important;
                  padding: 0 !important;
                }
                .customer-statement-printable {
                  position: absolute !important;
                  left: 0 !important;
                  top: 0 !important;
                  width: 100% !important;
                  max-width: 100% !important;
                  max-height: none !important;
                  height: auto !important;
                  overflow: visible !important;
                  background: #ffffff !important;
                  color: #0f172a !important;
                  border: none !important;
                  box-shadow: none !important;
                  border-radius: 0 !important;
                  padding: 0 !important;
                  margin: 0 !important;
                }
                .customer-statement-printable .no-print {
                  display: none !important;
                }
                .customer-statement-printable .print-only {
                  display: block !important;
                }
                .customer-statement-printable .statement-scroll-body {
                  max-height: none !important;
                  overflow: visible !important;
                  border: 1px solid #cbd5e1 !important;
                }
                .customer-statement-printable table {
                  width: 100% !important;
                  border-collapse: collapse !important;
                }
                .customer-statement-printable th,
                .customer-statement-printable td {
                  border-bottom: 1px solid #cbd5e1 !important;
                }
              }
            `}</style>

            {/* PRINT ONLY: Store & Customer Statement Header */}
            <div className="hidden print-only pb-3 mb-3 border-b-2 border-slate-900 text-slate-900">
              <div className="flex items-start justify-between gap-4 mb-3">
                <div className="flex items-center gap-3">
                  {settings.logoUrl && (
                    <img
                      src={settings.logoUrl}
                      alt={settings.organizationName || 'Store'}
                      className="w-12 h-12 object-contain rounded-lg border border-slate-200"
                    />
                  )}
                  <div>
                    <div className="text-lg font-extrabold text-slate-900">
                      {settings.organizationName || (isAr ? 'كشف الحساب التجاري' : 'Commercial Store')}
                    </div>
                    {activeBranch?.name && (
                      <div className="text-xs text-slate-600 font-semibold">
                        {getTranslation(lang, 'finance.statementBranchLabel')}: {activeBranch.name}
                      </div>
                    )}
                    <div className="text-sm font-bold text-slate-800 mt-0.5">
                      {getTranslation(lang, 'finance.customerStatementTitle')}
                    </div>
                  </div>
                </div>
                <div className="text-xs text-slate-700 space-y-0.5 text-end">
                  <div>
                    <span className="font-semibold">{getTranslation(lang, 'finance.statementPrintedAtLabel')}: </span>
                    <span dir="ltr" className="inline-block tabular-nums font-bold">
                      {statementPrintedAt || formatStatementDateTime(statementData?.ledgerEntries[0]?.createdAt)}
                    </span>
                  </div>
                </div>
              </div>

              <div className="grid grid-cols-2 sm:grid-cols-5 gap-2 p-2.5 rounded-lg bg-slate-100 border border-slate-300 text-xs">
                <div>
                  <span className="text-slate-500 block text-[10px]">{isAr ? 'اسم العميل' : 'Customer'}</span>
                  <strong className="text-slate-900">{statementData?.customer.name || statementTarget.name}</strong>
                </div>
                <div>
                  <span className="text-slate-500 block text-[10px]">{getTranslation(lang, 'finance.statementCustomerCodeLabel')}</span>
                  <strong dir="ltr" className="inline-block tabular-nums text-slate-900">
                    {toLatinDigits(statementData?.customer.code || statementTarget.code)}
                  </strong>
                </div>
                <div>
                  <span className="text-slate-500 block text-[10px]">{getTranslation(lang, 'finance.statementCustomerPhoneLabel')}</span>
                  <strong dir="ltr" className="inline-block tabular-nums text-slate-900">
                    {toLatinDigits(statementData?.customer.phone || statementTarget.phone || '—')}
                  </strong>
                </div>
                <div>
                  <span className="text-slate-500 block text-[10px]">{isAr ? 'الحد الائتماني' : 'Credit Limit'}</span>
                  <strong dir="ltr" className="inline-block tabular-nums text-slate-900">
                    {formatMoney(statementData?.customer.creditLimit ?? statementTarget.creditLimit)}
                  </strong>
                </div>
                <div>
                  <span className="text-slate-500 block text-[10px]">{getTranslation(lang, 'finance.currentDebtLabel')}</span>
                  <strong dir="ltr" className="inline-block tabular-nums text-slate-900">
                    {formatMoney(Math.abs(statementData?.customer.currentBalance ?? statementTarget.currentBalance))}
                  </strong>
                </div>
              </div>
            </div>

            {/* Modal Header */}
            <div className="no-print flex justify-between items-center gap-3 border-b border-border pb-3">
              <div>
                <h3 className="font-extrabold text-sm m-0">{getTranslation(lang, 'finance.customerStatementTitle')}</h3>
                <p className="text-xs text-muted-foreground m-0 mt-0.5 flex items-center gap-1.5 flex-wrap">
                  <span className="font-semibold text-foreground">{statementTarget.name}</span>
                  <span dir="ltr" className="inline-block tabular-nums text-muted-foreground">
                    ({toLatinDigits(statementTarget.code)})
                  </span>
                </p>
              </div>
              <div className="flex items-center gap-2 shrink-0">
                {statementData && (
                  <button
                    type="button"
                    onClick={() => {
                      setStatementPrintedAt(formatStatementDateTime(new Date()));
                      setTimeout(() => window.print(), 50);
                    }}
                    className="btn-clean-secondary whitespace-nowrap shrink-0"
                    style={{ padding: '6px 12px', fontSize: '12px' }}
                  >
                    <Printer size={14} />
                    <span>{getTranslation(lang, 'finance.printStatementBtn')}</span>
                  </button>
                )}
                <button
                  type="button"
                  onClick={() => setStatementTarget(null)}
                  className="p-1.5 hover:bg-muted rounded-lg text-muted-foreground hover:text-foreground"
                  aria-label={isAr ? 'إغلاق' : 'Close'}
                >
                  <X size={16} />
                </button>
              </div>
            </div>

            {statementError && (
              <div className="p-3 rounded-xl bg-destructive/10 border border-destructive/20 text-destructive text-xs font-semibold flex items-center gap-2">
                <AlertCircle size={15} />
                <span>{statementError}</span>
              </div>
            )}

            {statementData && (() => {
              const totalDebits = statementData.ledgerEntries.reduce((sum, item) => sum + (Number(item.debit) || 0), 0);
              const totalCredits = statementData.ledgerEntries.reduce((sum, item) => sum + (Number(item.credit) || 0), 0);
              const netBalance = statementData.customer.currentBalance;
              const resolveLedgerDescription = (txType: string) =>
                getTranslation(lang, `finance.statementTxTypes.${txType}`, txType);

              return (
                <>
                  {/* Screen Summary KPI Cards - Consistent RTL Start Alignment */}
                  <div className="no-print grid grid-cols-1 sm:grid-cols-2 gap-3">
                    <div className="p-3.5 rounded-xl bg-muted/40 border border-border text-start">
                      <div className="text-xs text-muted-foreground font-semibold">
                        {netBalance >= 0
                          ? getTranslation(lang, 'finance.currentDebtLabel')
                          : getTranslation(lang, 'finance.advanceCreditLabel')}
                      </div>
                      <div className={`text-lg font-extrabold mt-1 text-start ${netBalance > 0 ? 'text-rose-600 dark:text-rose-400' : 'text-emerald-600 dark:text-emerald-400'}`}>
                        <span dir="ltr" className="inline-block tabular-nums">
                          {formatMoney(Math.abs(netBalance))}
                        </span>
                      </div>
                    </div>
                    <div className="p-3.5 rounded-xl bg-muted/40 border border-border text-start">
                      <div className="text-xs text-muted-foreground font-semibold">
                        {isAr ? 'الحد الائتماني' : 'Credit Limit'}
                      </div>
                      <div className="text-lg font-extrabold mt-1 text-start text-foreground">
                        <span dir="ltr" className="inline-block tabular-nums">
                          {formatMoney(statementData.customer.creditLimit)}
                        </span>
                      </div>
                    </div>
                  </div>

                  {/* Statement Tabs */}
                  <div className="no-print flex gap-2">
                    <button
                      type="button"
                      onClick={() => setStatementTab('ledger')}
                      className={`px-3 py-1.5 rounded-lg text-xs font-bold border cursor-pointer ${
                        statementTab === 'ledger' ? 'bg-primary text-white border-primary' : 'bg-background text-foreground border-border'
                      }`}
                    >
                      {getTranslation(lang, 'finance.statementLedgerTab')} ({formatLatinNumber(statementData.ledgerEntries.length)})
                    </button>
                    <button
                      type="button"
                      onClick={() => setStatementTab('invoices')}
                      className={`px-3 py-1.5 rounded-lg text-xs font-bold border cursor-pointer ${
                        statementTab === 'invoices' ? 'bg-primary text-white border-primary' : 'bg-background text-foreground border-border'
                      }`}
                    >
                      {getTranslation(lang, 'finance.statementCreditInvoicesTab')} ({formatLatinNumber(statementData.creditInvoices.length)})
                    </button>
                  </div>

                  {/* Statement Ledger / Invoices Table */}
                  <div className="statement-scroll-body max-h-80 overflow-y-auto overflow-x-auto border border-border rounded-xl">
                    {statementTab === 'ledger' ? (
                      statementData.ledgerEntries.length === 0 ? (
                        <div className="p-6 text-center text-xs text-muted-foreground">
                          {getTranslation(lang, 'finance.statementEmptyLedger')}
                        </div>
                      ) : (
                        <table className="w-full text-xs border-collapse">
                          <thead className="bg-muted/50 border-b border-border">
                            <tr>
                              <th className="p-2.5 text-start whitespace-nowrap">{getTranslation(lang, 'finance.colVoucherNo')}</th>
                              <th className="p-2.5 text-start whitespace-nowrap">{getTranslation(lang, 'finance.colStatementDescription')}</th>
                              <th className="p-2.5 text-start whitespace-nowrap">{getTranslation(lang, 'finance.colDebitAdded')}</th>
                              <th className="p-2.5 text-start whitespace-nowrap">{getTranslation(lang, 'finance.colCreditPaid')}</th>
                              <th className="p-2.5 text-start whitespace-nowrap">{getTranslation(lang, 'finance.colRunningBalance')}</th>
                              <th className="p-2.5 text-start whitespace-nowrap">{getTranslation(lang, 'finance.colTimestamp')}</th>
                            </tr>
                          </thead>
                          <tbody className="divide-y divide-border">
                            {statementData.ledgerEntries.map(entry => {
                              const hasDebit = (Number(entry.debit) || 0) > 0;
                              const hasCredit = (Number(entry.credit) || 0) > 0;
                              return (
                                <tr key={entry.id} className="hover:bg-muted/30">
                                  <td className="p-2.5 font-bold text-primary whitespace-nowrap">
                                    <span dir="ltr" className="inline-block tabular-nums">
                                      {toLatinDigits(entry.referenceNumber)}
                                    </span>
                                  </td>
                                  <td className="p-2.5">
                                    <div className="font-semibold text-foreground whitespace-nowrap">
                                      {resolveLedgerDescription(entry.transactionType)}
                                    </div>
                                    {entry.notes && (
                                      <div className="text-[11px] text-muted-foreground truncate max-w-[200px]" title={entry.notes}>
                                        {entry.notes}
                                      </div>
                                    )}
                                  </td>
                                  <td className="p-2.5 whitespace-nowrap">
                                    <span
                                      dir="ltr"
                                      className={`inline-block font-bold tabular-nums ${
                                        hasDebit ? 'text-rose-600 dark:text-rose-400' : 'text-muted-foreground font-medium'
                                      }`}
                                    >
                                      {formatMoney(entry.debit)}
                                    </span>
                                  </td>
                                  <td className="p-2.5 whitespace-nowrap">
                                    <span
                                      dir="ltr"
                                      className={`inline-block font-bold tabular-nums ${
                                        hasCredit ? 'text-emerald-600 dark:text-emerald-400' : 'text-muted-foreground font-medium'
                                      }`}
                                    >
                                      {formatMoney(entry.credit)}
                                    </span>
                                  </td>
                                  <td className="p-2.5 font-bold text-foreground whitespace-nowrap">
                                    <span dir="ltr" className="inline-block tabular-nums">
                                      {entry.runningBalance < 0
                                        ? `${formatMoney(Math.abs(entry.runningBalance))} (+)`
                                        : formatMoney(entry.runningBalance)}
                                    </span>
                                  </td>
                                  <td className="p-2.5 text-muted-foreground whitespace-nowrap">
                                    <span dir="ltr" className="inline-block tabular-nums whitespace-nowrap">
                                      {formatStatementDateTime(entry.createdAt)}
                                    </span>
                                  </td>
                                </tr>
                              );
                            })}
                          </tbody>
                        </table>
                      )
                    ) : statementData.creditInvoices.length === 0 ? (
                      <div className="p-6 text-center text-xs text-muted-foreground">
                        {getTranslation(lang, 'finance.statementEmptyInvoices')}
                      </div>
                    ) : (
                      <table className="w-full text-xs border-collapse">
                        <thead className="bg-muted/50 border-b border-border">
                          <tr>
                            <th className="p-2.5 text-start whitespace-nowrap">{getTranslation(lang, 'finance.referenceLabel')}</th>
                            <th className="p-2.5 text-start whitespace-nowrap">{getTranslation(lang, 'finance.amountLabel')}</th>
                            <th className="p-2.5 text-start whitespace-nowrap">{getTranslation(lang, 'finance.colTimestamp')}</th>
                          </tr>
                        </thead>
                        <tbody className="divide-y divide-border">
                          {statementData.creditInvoices.map(inv => (
                            <tr key={inv.id} className="hover:bg-muted/30">
                              <td className="p-2.5 font-bold whitespace-nowrap">
                                <span dir="ltr" className="inline-block tabular-nums">
                                  {toLatinDigits(inv.invoiceNumber)}
                                </span>
                              </td>
                              <td className="p-2.5 font-bold whitespace-nowrap">
                                <span dir="ltr" className="inline-block tabular-nums">
                                  {formatMoney(inv.totalAmount)}
                                </span>
                              </td>
                              <td className="p-2.5 text-muted-foreground whitespace-nowrap">
                                <span dir="ltr" className="inline-block tabular-nums whitespace-nowrap">
                                  {formatStatementDateTime(inv.createdAt)}
                                </span>
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    )}
                  </div>

                  {/* Statement Totals Summary Footer (Visible on Screen & Print) */}
                  {statementTab === 'ledger' && statementData.ledgerEntries.length > 0 && (
                    <div className="grid grid-cols-1 sm:grid-cols-3 gap-2.5 p-3 rounded-xl bg-muted/40 border border-border text-xs">
                      <div className="text-start">
                        <span className="text-muted-foreground font-semibold block text-[11px]">
                          {getTranslation(lang, 'finance.totalDebitsLabel')}
                        </span>
                        <span dir="ltr" className="inline-block font-extrabold tabular-nums text-rose-600 dark:text-rose-400 mt-0.5">
                          {formatMoney(totalDebits)}
                        </span>
                      </div>
                      <div className="text-start">
                        <span className="text-muted-foreground font-semibold block text-[11px]">
                          {getTranslation(lang, 'finance.totalCreditsPaidLabel')}
                        </span>
                        <span dir="ltr" className="inline-block font-extrabold tabular-nums text-emerald-600 dark:text-emerald-400 mt-0.5">
                          {formatMoney(totalCredits)}
                        </span>
                      </div>
                      <div className="text-start">
                        <span className="text-muted-foreground font-semibold block text-[11px]">
                          {getTranslation(lang, 'finance.netRemainingBalanceLabel')}
                        </span>
                        <span dir="ltr" className="inline-block font-extrabold tabular-nums text-foreground mt-0.5">
                          {netBalance < 0
                            ? `${formatMoney(Math.abs(netBalance))} (+)`
                            : formatMoney(netBalance)}
                        </span>
                      </div>
                    </div>
                  )}
                </>
              );
            })()}

            {statementLoading && (
              <div className="p-6 text-center text-xs text-muted-foreground">...</div>
            )}
          </div>
        </ModalBackdropPortal>
      )}

      {/* Send Customer Loyalty Notification Modal */}
      {isNotifyModalOpen && (
        <ModalBackdropPortal>
          <div className="fixed inset-0 z-50 bg-black/50 flex items-center justify-center p-4">
            <div dir={isAr ? 'rtl' : 'ltr'} className="bg-card border border-border rounded-2xl max-w-md w-full p-5 space-y-4 shadow-xl">
              <div className="flex items-center justify-between border-b border-border pb-3">
                <div className="flex items-center gap-2">
                  <Bell size={16} className="text-primary" />
                  <h3 className="text-sm font-bold text-foreground m-0">{lTr('sendNotificationModalTitle')}</h3>
                </div>
                <button type="button" onClick={() => setIsNotifyModalOpen(false)} className="p-1 rounded-lg hover:bg-muted">
                  <X size={16} />
                </button>
              </div>
              <form onSubmit={handleSendLoyaltyNotification} className="space-y-3">
                <div className="space-y-2">
                  <div className="flex items-center justify-between gap-2">
                    <label className="block text-xs font-semibold text-foreground">{lTr('notificationTargetLabel')}</label>
                    <span className="text-[11px] font-mono font-bold text-primary tabular-nums">
                      {lTr('selectedCountBadge')
                        .replace('{selected}', formatLatinNumber(effectiveSelectedSet.size))
                        .replace('{total}', formatLatinNumber(recipientsList.length))}
                    </span>
                  </div>

                  {/* Header Controls: Select All + Filter Pills + Search */}
                  <div className="rounded-xl border border-border bg-muted/20 p-2.5 space-y-2">
                    <div className="flex items-center justify-between gap-2 flex-wrap">
                      <label className="inline-flex items-center gap-2 text-xs font-bold text-foreground cursor-pointer select-none">
                        <input
                          ref={selectAllCheckboxRef}
                          type="checkbox"
                          checked={recipientsList.length > 0 && effectiveSelectedSet.size === recipientsList.length}
                          onChange={handleToggleSelectAll}
                          className="w-4 h-4 rounded accent-primary cursor-pointer"
                        />
                        <span>{lTr('selectAllRecipients')}</span>
                      </label>

                      <div className="flex items-center gap-1">
                        <button
                          type="button"
                          onClick={() => setRecipientFilter('all')}
                          className={`px-2 py-0.5 rounded-full text-[11px] font-semibold border transition-colors ${
                            recipientFilter === 'all'
                              ? 'bg-primary text-primary-foreground border-primary'
                              : 'bg-background text-muted-foreground border-border hover:bg-muted'
                          }`}
                        >
                          {lTr('filterAllRecipients')}
                        </button>
                        <button
                          type="button"
                          onClick={() => setRecipientFilter('pushOnly')}
                          className={`inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-semibold border transition-colors ${
                            recipientFilter === 'pushOnly'
                              ? 'bg-emerald-600 text-white border-emerald-600'
                              : 'bg-background text-muted-foreground border-border hover:bg-muted'
                          }`}
                        >
                          <Bell size={11} />
                          <span>{lTr('filterPushEnabledOnly')}</span>
                        </button>
                      </div>
                    </div>

                    <div className="relative">
                      <Search size={13} className="text-muted-foreground absolute top-1/2 -translate-y-1/2 start-2.5 pointer-events-none" />
                      <input
                        type="text"
                        value={recipientSearch}
                        onChange={(e) => setRecipientSearch(e.target.value)}
                        placeholder={lTr('searchRecipientsPlaceholder')}
                        className="w-full h-8 ps-8 pe-3 rounded-lg border border-border bg-background text-xs focus:outline-none focus:ring-1 focus:ring-primary"
                      />
                    </div>

                    {/* Exclusion Badges when AllWithExclusions has exclusions */}
                    {selectionMode === 'AllWithExclusions' && excludedCustomerIds.length > 0 && (
                      <div className="flex flex-wrap items-center gap-1 pt-0.5">
                        <span className="text-[10.5px] font-semibold text-amber-700 dark:text-amber-400">
                          {lTr('allExceptPrefix')}
                        </span>
                        {excludedCustomerIds.map(exId => {
                          const found = recipientsList.find(r => r.id === exId);
                          if (!found) return null;
                          return (
                            <button
                              key={exId}
                              type="button"
                              onClick={() => handleToggleRecipient(exId)}
                              className="inline-flex items-center gap-1 px-1.5 py-0.5 rounded-md bg-amber-500/15 text-amber-800 dark:text-amber-300 border border-amber-500/30 text-[10.5px] font-semibold hover:bg-amber-500/25"
                            >
                              <span>{found.fullName}</span>
                              <X size={10} />
                            </button>
                          );
                        })}
                      </div>
                    )}

                    {/* Scrollable Checkbox List */}
                    <div className="max-h-52 overflow-y-auto divide-y divide-border/60 rounded-lg border border-border bg-background">
                      {recipientsLoading ? (
                        <div className="p-4 text-center text-xs text-muted-foreground">...</div>
                      ) : filteredRecipients.length === 0 ? (
                        <div className="p-4 text-center text-xs text-muted-foreground">{lTr('noRecipientsMatch')}</div>
                      ) : (
                        filteredRecipients.map(r => {
                          const isChecked = effectiveSelectedSet.has(r.id);
                          return (
                            <label
                              key={r.id}
                              className="flex items-center justify-between gap-2 px-2.5 py-2 hover:bg-muted/40 cursor-pointer select-none"
                            >
                              <div className="flex items-center gap-2.5 min-w-0">
                                <input
                                  type="checkbox"
                                  checked={isChecked}
                                  onChange={() => handleToggleRecipient(r.id)}
                                  className="w-4 h-4 rounded accent-primary shrink-0 cursor-pointer"
                                />
                                <div className="min-w-0">
                                  <p className="text-xs font-bold text-foreground truncate m-0">{r.fullName}</p>
                                  <p className="text-[11px] font-mono text-muted-foreground truncate m-0" dir="ltr">
                                    {r.phoneNumber || lTr('noPhoneLabel')}
                                  </p>
                                </div>
                              </div>
                              <div className="flex items-center gap-1.5 shrink-0">
                                <span className="px-1.5 py-0.5 rounded-md bg-amber-500/10 text-amber-700 dark:text-amber-300 text-[10.5px] font-mono font-bold tabular-nums">
                                  {formatLatinNumber(r.pointsBalance)} {lTr('pointsUnit')}
                                </span>
                                {r.hasActivePushSubscription && (
                                  <span
                                    title={lTr('pushEnabledTooltip')}
                                    className="w-5 h-5 rounded-full bg-emerald-500/15 text-emerald-600 flex items-center justify-center"
                                  >
                                    <Bell size={11} />
                                  </span>
                                )}
                              </div>
                            </label>
                          );
                        })
                      )}
                    </div>
                  </div>
                </div>
                <div>
                  <label className="block text-xs font-semibold text-foreground mb-1">{lTr('notificationTitleLabel')}</label>
                  <input
                    type="text"
                    required
                    maxLength={200}
                    value={notifyTitle}
                    onChange={(e) => setNotifyTitle(e.target.value)}
                    placeholder={lTr('notificationTitlePlaceholder')}
                    className="w-full px-3 py-2 rounded-xl border border-border bg-background text-xs"
                  />
                </div>
                <div>
                  <label className="block text-xs font-semibold text-foreground mb-1">{lTr('notificationBodyLabel')}</label>
                  <textarea
                    required
                    rows={3}
                    maxLength={1000}
                    value={notifyBody}
                    onChange={(e) => setNotifyBody(e.target.value)}
                    placeholder={lTr('notificationBodyPlaceholder')}
                    className="w-full px-3 py-2 rounded-xl border border-border bg-background text-xs"
                  />
                </div>
                <div className="flex justify-end gap-2 pt-1">
                  <button
                    type="button"
                    onClick={() => setIsNotifyModalOpen(false)}
                    className="px-3.5 py-2 rounded-xl border border-border text-xs font-semibold"
                  >
                    {getTranslation(lang, 'ui.digitalWallet.cancel')}
                  </button>
                  <button
                    type="submit"
                    disabled={isSendingNotify || effectiveSelectedSet.size === 0}
                    className="btn-clean-primary disabled:opacity-50"
                  >
                    {lTr('sendToCountBtn').replace('{count}', formatLatinNumber(effectiveSelectedSet.size))}
                  </button>
                </div>
              </form>
            </div>
          </div>
        </ModalBackdropPortal>
      )}
    </div>
  );
}
