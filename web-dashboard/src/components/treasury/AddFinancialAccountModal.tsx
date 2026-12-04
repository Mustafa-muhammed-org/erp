import React, { useEffect, useState } from 'react';
import {
  AlertCircle,
  Banknote,
  Check,
  CreditCard,
  Landmark,
  Loader2,
  Smartphone,
  Wallet,
  X
} from '@/components/shared/icons';
import { toast } from 'sonner';
import { getTranslation } from '../../lib/i18n';
import { toLatinDigits } from '../../lib/formatters';
import { useBranch } from '../../context/BranchContext';
import { ModalBackdropPortal } from '../ui/dialog';
import {
  createTreasuryAccount,
  formatTreasuryErrorMessage,
  normalizeAccountSubtype,
  TreasuryAccountRecord,
  TreasuryAccountSubtype,
  updateTreasuryAccount
} from '../../services/treasuryService';

interface AddFinancialAccountModalProps {
  isOpen: boolean;
  lang: 'en' | 'ar';
  defaultCurrency: string;
  editingAccount: TreasuryAccountRecord | null;
  onClose: () => void;
  onSuccess: () => Promise<void> | void;
}

const ACCOUNT_TYPE_OPTIONS: {
  key: TreasuryAccountSubtype;
  titleKey: string;
  hintKey: string;
  placeholderKey: string;
  icon: React.ReactNode;
  accentClass: string;
  selectedBorderClass: string;
}[] = [
  {
    key: 'CASH',
    titleKey: 'finance.typeCardCashTitle',
    hintKey: 'finance.typeCardCashHint',
    placeholderKey: 'finance.placeholderCash',
    icon: <Banknote size={18} />,
    accentClass: 'bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border-emerald-500/20',
    selectedBorderClass: 'border-emerald-500 bg-emerald-500/10 ring-2 ring-emerald-500/20'
  },
  {
    key: 'ZAINCASH',
    titleKey: 'finance.typeCardZainTitle',
    hintKey: 'finance.typeCardZainHint',
    placeholderKey: 'finance.placeholderZain',
    icon: <Smartphone size={18} />,
    accentClass: 'bg-fuchsia-500/10 text-fuchsia-600 dark:text-fuchsia-400 border-fuchsia-500/20',
    selectedBorderClass: 'border-fuchsia-500 bg-fuchsia-500/10 ring-2 ring-fuchsia-500/20'
  },
  {
    key: 'QICARD',
    titleKey: 'finance.typeCardQiTitle',
    hintKey: 'finance.typeCardQiHint',
    placeholderKey: 'finance.placeholderQi',
    icon: <CreditCard size={18} />,
    accentClass: 'bg-amber-500/10 text-amber-600 dark:text-amber-400 border-amber-500/20',
    selectedBorderClass: 'border-amber-500 bg-amber-500/10 ring-2 ring-amber-500/20'
  },
  {
    key: 'BANK',
    titleKey: 'finance.typeCardBankTitle',
    hintKey: 'finance.typeCardBankHint',
    placeholderKey: 'finance.placeholderBank',
    icon: <Landmark size={18} />,
    accentClass: 'bg-sky-500/10 text-sky-600 dark:text-sky-400 border-sky-500/20',
    selectedBorderClass: 'border-sky-500 bg-sky-500/10 ring-2 ring-sky-500/20'
  }
];

function formatAmountWithCommas(raw: string): string {
  if (!raw) return '';
  const cleaned = toLatinDigits(raw).replace(/,/g, '').replace(/[^\d.]/g, '');
  if (!cleaned) return '';

  const dotIdx = cleaned.indexOf('.');
  if (dotIdx >= 0) {
    const intPart = cleaned.slice(0, dotIdx);
    const decPart = cleaned.slice(dotIdx + 1).replace(/\./g, '').slice(0, 2);
    const formattedInt = (intPart || '0').replace(/\B(?=(\d{3})+(?!\d))/g, ',');
    return `${formattedInt}.${decPart}`;
  }

  const normalizedInt = cleaned.replace(/^0+(?=\d)/, '');
  return normalizedInt.replace(/\B(?=(\d{3})+(?!\d))/g, ',');
}

function parseFormattedAmount(displayValue: string): number {
  const clean = toLatinDigits(displayValue).replace(/,/g, '').trim();
  if (!clean) return 0;
  const parsed = Number(clean);
  return Number.isFinite(parsed) && parsed >= 0 ? parsed : NaN;
}

export const AddFinancialAccountModal: React.FC<AddFinancialAccountModalProps> = ({
  isOpen,
  lang,
  defaultCurrency,
  editingAccount,
  onClose,
  onSuccess
}) => {
  const isAr = lang === 'ar';
  const { activeBranchId, activeBranch, isAllBranchesMode, branches, switchBranch } = useBranch();
  const [name, setName] = useState('');
  const [accountSubtype, setAccountSubtype] = useState<TreasuryAccountSubtype>('CASH');
  const [currency, setCurrency] = useState<'IQD' | 'USD'>('IQD');
  const [balanceInput, setBalanceInput] = useState('0');
  const [walletOrAccountNumber, setWalletOrAccountNumber] = useState('');
  const [isDefaultPos, setIsDefaultPos] = useState(false);
  const [notes, setNotes] = useState('');
  const [errorMsg, setErrorMsg] = useState('');
  const [isSubmitting, setIsSubmitting] = useState(false);

  useEffect(() => {
    if (!isOpen) return;
    if (editingAccount) {
      setName(editingAccount.name || '');
      setAccountSubtype(
        normalizeAccountSubtype(
          editingAccount.accountSubtype,
          editingAccount.accountType,
          editingAccount.code,
          editingAccount.name
        )
      );
      setCurrency(editingAccount.currency?.toUpperCase() === 'USD' ? 'USD' : 'IQD');
      setBalanceInput(formatAmountWithCommas(String(editingAccount.currentBalance ?? 0)));
      setWalletOrAccountNumber(editingAccount.walletOrAccountNumber || '');
      setIsDefaultPos(Boolean(editingAccount.isDefaultPos));
      setNotes(editingAccount.notes || '');
    } else {
      setName('');
      setAccountSubtype('CASH');
      setCurrency(defaultCurrency?.toUpperCase() === 'USD' ? 'USD' : 'IQD');
      setBalanceInput('0');
      setWalletOrAccountNumber('');
      setIsDefaultPos(false);
      setNotes('');
    }
    setErrorMsg('');
  }, [isOpen, editingAccount, defaultCurrency]);

  useEffect(() => {
    if (!isOpen) return;
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !isSubmitting) {
        onClose();
      }
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [isOpen, isSubmitting, onClose]);

  if (!isOpen) return null;

  const selectedOption =
    ACCOUNT_TYPE_OPTIONS.find(opt => opt.key === accountSubtype) || ACCOUNT_TYPE_OPTIONS[0];
  const needsAccountNumber = accountSubtype !== 'CASH';
  const canSubmit = name.trim().length > 0 && !isSubmitting;

  const handleBalanceChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const raw = toLatinDigits(e.target.value).replace(/,/g, '');
    if (raw === '') {
      setBalanceInput('');
      return;
    }
    if (!/^\d*\.?\d*$/.test(raw)) return;
    setBalanceInput(formatAmountWithCommas(raw));
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isSubmitting) return;
    setErrorMsg('');

    const trimmedName = name.trim();
    if (!trimmedName) {
      const msg = formatTreasuryErrorMessage({ errorCode: 'ERR_TREASURY_ACCOUNT_NAME_REQUIRED' }, lang);
      setErrorMsg(msg);
      return;
    }

    if (!editingAccount && (isAllBranchesMode || !activeBranchId)) {
      const msg = getTranslation(lang, 'errors.ERR.BRANCH.ERR_BRANCH_REQUIRED');
      setErrorMsg(msg);
      return;
    }

    const parsedOpeningBalance = parseFormattedAmount(balanceInput || '0');
    if (Number.isNaN(parsedOpeningBalance) || parsedOpeningBalance < 0) {
      const msg = formatTreasuryErrorMessage({ errorCode: 'ERR_INVALID_OPENING_BALANCE' }, lang);
      setErrorMsg(msg);
      return;
    }

    setIsSubmitting(true);
    try {
      if (editingAccount) {
        await updateTreasuryAccount(editingAccount.id, {
          name: trimmedName,
          accountType: accountSubtype,
          currency,
          walletOrAccountNumber: needsAccountNumber ? walletOrAccountNumber.trim() : '',
          isDefaultPos,
          notes: notes.trim()
        });
        toast.success(getTranslation(lang, 'finance.accountUpdatedToast'));
      } else {
        await createTreasuryAccount({
          name: trimmedName,
          accountType: accountSubtype,
          currency,
          openingBalance: parsedOpeningBalance,
          walletOrAccountNumber: needsAccountNumber ? walletOrAccountNumber.trim() || undefined : undefined,
          isDefaultPos,
          notes: notes.trim() || undefined,
          branchId: activeBranchId
        });
        toast.success(getTranslation(lang, 'finance.accountCreatedToast'));
      }

      await onSuccess();
      onClose();
    } catch (err: unknown) {
      const msg = formatTreasuryErrorMessage(err, lang);
      setErrorMsg(msg);
      toast.error(msg);
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <ModalBackdropPortal
      onClose={() => {
        if (!isSubmitting) onClose();
      }}
      dir={isAr ? 'rtl' : 'ltr'}
    >
      <div
        role="dialog"
        aria-modal="true"
        onClick={e => e.stopPropagation()}
        className="w-full max-w-lg rounded-2xl bg-card border border-border shadow-2xl overflow-hidden text-foreground"
      >
        {/* Clean Fintech Header */}
        <div className="px-5 py-4 border-b border-border bg-muted/35 flex items-start justify-between gap-3">
          <div className="flex items-center gap-3 min-w-0">
            <div className="w-10 h-10 rounded-xl bg-primary/10 border border-primary/20 text-primary flex items-center justify-center shrink-0">
              <Wallet size={19} />
            </div>
            <div className="min-w-0">
              <h3 className="text-sm font-extrabold text-foreground m-0 truncate">
                {getTranslation(
                  lang,
                  editingAccount ? 'finance.editAccountModalTitle' : 'finance.addAccountModalTitle'
                )}
              </h3>
              <p className="text-[11px] text-muted-foreground m-0 mt-0.5 truncate">
                {getTranslation(lang, 'finance.addAccountSubtitle')}
              </p>
            </div>
          </div>

          <button
            type="button"
            disabled={isSubmitting}
            onClick={onClose}
            aria-label={getTranslation(lang, 'common.actions.cancel')}
            className="p-1.5 rounded-xl border border-transparent hover:border-border hover:bg-muted text-muted-foreground hover:text-foreground transition-colors shrink-0 disabled:opacity-40"
          >
            <X size={16} />
          </button>
        </div>

        <form onSubmit={handleSubmit} className="p-5 space-y-4">
          {!editingAccount && (
            isAllBranchesMode ? (
              <div className="p-3 rounded-xl bg-amber-500/10 border border-amber-500/30 text-amber-800 dark:text-amber-200 text-xs font-semibold space-y-2">
                <div>{getTranslation(lang, 'branches.selectSingleBranchForCashBox')}</div>
                {branches.length > 0 && (
                  <div className="flex flex-wrap gap-1.5">
                    {branches.map((b) => (
                      <button
                        key={b.id}
                        type="button"
                        onClick={() => switchBranch(b.id)}
                        className="px-2.5 py-1 rounded-lg bg-background border border-border hover:border-primary text-[11px] font-bold text-foreground"
                      >
                        {b.code} — {b.name}
                      </button>
                    ))}
                  </div>
                )}
              </div>
            ) : activeBranch ? (
              <div className="px-3 py-2 rounded-lg bg-muted/50 border border-border text-xs font-semibold text-foreground flex items-center justify-between">
                <span className="text-muted-foreground">{getTranslation(lang, 'branches.targetBranchLabel')}:</span>
                <span dir="auto">{activeBranch.code} — {activeBranch.name}</span>
              </div>
            ) : null
          )}

          {errorMsg && (
            <div className="p-3 rounded-xl bg-destructive/10 border border-destructive/20 text-destructive text-xs font-semibold flex items-center gap-2">
              <AlertCircle size={15} className="shrink-0" />
              <span>{errorMsg}</span>
            </div>
          )}

          {/* 4 Visual Selectable Account Type Cards */}
          <div className="space-y-1.5">
            <label className="block text-xs font-bold text-foreground">
              {getTranslation(lang, 'finance.accountTypeLabel')}
            </label>
            <div className="grid grid-cols-2 sm:grid-cols-4 gap-2">
              {ACCOUNT_TYPE_OPTIONS.map(opt => {
                const isActive = accountSubtype === opt.key;
                return (
                  <button
                    key={opt.key}
                    type="button"
                    onClick={() => setAccountSubtype(opt.key)}
                    className={`p-2.5 rounded-xl border text-start transition-all flex flex-col gap-1.5 cursor-pointer ${
                      isActive
                        ? opt.selectedBorderClass
                        : 'border-border bg-muted/30 hover:bg-muted/60'
                    }`}
                  >
                    <div className="flex items-center justify-between gap-1">
                      <span className={`w-8 h-8 rounded-lg border flex items-center justify-center ${opt.accentClass}`}>
                        {opt.icon}
                      </span>
                      {isActive && (
                        <span className="w-4 h-4 rounded-full bg-primary text-primary-foreground flex items-center justify-center">
                          <Check size={10} />
                        </span>
                      )}
                    </div>
                    <div className="min-w-0">
                      <div className="text-[11px] font-extrabold text-foreground truncate">
                        {getTranslation(lang, opt.titleKey)}
                      </div>
                      <div className="text-[10px] text-muted-foreground truncate">
                        {getTranslation(lang, opt.hintKey)}
                      </div>
                    </div>
                  </button>
                );
              })}
            </div>
          </div>

          {/* Account Name */}
          <div className="space-y-1.5">
            <label className="block text-xs font-bold text-foreground">
              {getTranslation(lang, 'finance.accountNameLabel')} <span className="text-destructive">*</span>
            </label>
            <input
              type="text"
              autoFocus
              value={name}
              onChange={e => setName(e.target.value)}
              placeholder={getTranslation(lang, selectedOption.placeholderKey)}
              className="h-10 w-full px-3 rounded-xl border border-input bg-background text-foreground text-xs font-semibold outline-none focus:ring-2 focus:ring-ring transition-shadow"
            />
          </div>

          {/* Currency Segmented Pill & Opening Balance */}
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <div className="space-y-1.5">
              <label className="block text-xs font-bold text-foreground">
                {getTranslation(lang, 'finance.accountCurrencyLabel')}
              </label>
              <div className="grid grid-cols-2 p-1 rounded-xl bg-muted border border-border gap-1">
                {(['IQD', 'USD'] as const).map(curr => {
                  const active = currency === curr;
                  return (
                    <button
                      key={curr}
                      type="button"
                      onClick={() => setCurrency(curr)}
                      className={`h-8 px-2 rounded-lg text-[11px] font-bold transition-all cursor-pointer truncate ${
                        active
                          ? 'bg-card text-primary shadow-xs border border-border/60'
                          : 'text-muted-foreground hover:text-foreground'
                      }`}
                    >
                      {getTranslation(
                        lang,
                        curr === 'IQD' ? 'finance.currencyIqdLabel' : 'finance.currencyUsdLabel'
                      )}
                    </button>
                  );
                })}
              </div>
            </div>

            {!editingAccount && (
              <div className="space-y-1.5">
                <label className="block text-xs font-bold text-foreground">
                  {getTranslation(lang, 'finance.openingBalanceLabel')}
                </label>
                <div className="relative flex items-center">
                  <input
                    type="text"
                    inputMode="decimal"
                    dir="ltr"
                    value={balanceInput}
                    onFocus={e => {
                      if (e.target.value === '0') setBalanceInput('');
                    }}
                    onBlur={() => {
                      if (!balanceInput.trim()) setBalanceInput('0');
                    }}
                    onChange={handleBalanceChange}
                    className="h-10 w-full ps-3 pe-14 rounded-xl border border-input bg-background text-foreground tabular-nums font-bold text-xs outline-none focus:ring-2 focus:ring-ring transition-shadow"
                  />
                  <span
                    dir="ltr"
                    className="absolute end-2 px-2 py-0.5 rounded-md bg-muted border border-border text-[10px] font-extrabold text-muted-foreground pointer-events-none"
                  >
                    {currency}
                  </span>
                </div>
              </div>
            )}
          </div>

          {/* Conditional Wallet / Card / Bank Account Number */}
          {needsAccountNumber && (
            <div className="space-y-1.5">
              <label className="block text-xs font-bold text-foreground">
                {getTranslation(lang, 'finance.walletOrAccountNumberLabel')}
              </label>
              <input
                type="text"
                dir="ltr"
                value={walletOrAccountNumber}
                onChange={e => setWalletOrAccountNumber(toLatinDigits(e.target.value))}
                placeholder={getTranslation(
                  lang,
                  accountSubtype === 'ZAINCASH'
                    ? 'finance.walletPhonePlaceholder'
                    : 'finance.cardOrBankNumberPlaceholder'
                )}
                className="h-10 w-full px-3 rounded-xl border border-input bg-background text-foreground text-xs font-semibold tracking-wide outline-none focus:ring-2 focus:ring-ring transition-shadow"
              />
            </div>
          )}

          {/* Optional Notes */}
          <div className="space-y-1.5">
            <label className="block text-xs font-bold text-foreground">
              {getTranslation(lang, 'finance.accountNotesLabel')}
            </label>
            <input
              type="text"
              value={notes}
              onChange={e => setNotes(e.target.value)}
              placeholder={getTranslation(lang, 'finance.accountNotesPlaceholder')}
              className="h-9 w-full px-3 rounded-xl border border-input bg-background text-foreground text-xs outline-none focus:ring-2 focus:ring-ring transition-shadow"
            />
          </div>

          {/* Default POS Switch Toggle */}
          <div className="p-3 rounded-xl bg-muted/40 border border-border flex items-center justify-between gap-3">
            <div className="min-w-0">
              <div className="text-xs font-bold text-foreground">
                {getTranslation(lang, 'finance.defaultPosLabel')}
              </div>
              <div className="text-[11px] text-muted-foreground mt-0.5">
                {getTranslation(lang, 'finance.defaultPosHint')}
              </div>
            </div>
            <button
              type="button"
              role="switch"
              aria-checked={isDefaultPos}
              onClick={() => setIsDefaultPos(prev => !prev)}
              className={`relative inline-flex h-6 w-11 shrink-0 items-center rounded-full border px-1 transition-colors cursor-pointer ${
                isDefaultPos
                  ? 'bg-primary border-primary justify-end'
                  : 'bg-muted border-border justify-start'
              }`}
            >
              <span className="inline-block h-4 w-4 rounded-full bg-white shadow-sm transition-transform" />
            </button>
          </div>

          {/* Footer Actions */}
          <div className="flex items-center justify-end gap-2 pt-3 border-t border-border">
            <button
              type="button"
              disabled={isSubmitting}
              onClick={onClose}
              className="h-10 px-4 rounded-xl border border-border bg-card hover:bg-muted text-foreground text-xs font-bold transition-colors disabled:opacity-50"
            >
              {getTranslation(lang, 'common.actions.cancel')}
            </button>
            <button
              type="submit"
              disabled={!canSubmit}
              className="btn-clean-primary h-10 px-5 rounded-xl text-xs font-bold inline-flex items-center gap-1.5 disabled:opacity-50 disabled:cursor-not-allowed"
            >
              {isSubmitting ? <Loader2 size={14} className="animate-spin" /> : <Check size={14} />}
              <span>
                {getTranslation(
                  lang,
                  isSubmitting ? 'finance.savingAccountBtn' : 'finance.saveAccountBtn'
                )}
              </span>
            </button>
          </div>
        </form>
      </div>
    </ModalBackdropPortal>
  );
};
