import React, { useState, useEffect } from 'react';
import { CheckCircle2, CalendarClock, AlertTriangle, X } from '@/components/shared/icons';
import { toast } from 'sonner';
import { ExpensePaymentSource, RecurringExpenseRule } from '../types/businessModules';
import { getTranslation } from '../lib/i18n';
import { formatDueDateDDMMYYYY, formatLatinNumber } from '../lib/formatters';
import { useSettings } from '../context/settings-context';
import { fetchTreasuryAccountsList, formatTreasuryErrorMessage, TreasuryAccountRecord } from '../services/treasuryService';
import { fetchCurrentActiveShiftIdApi } from '../services/profitabilityService';
import {
  confirmRecurringExpense,
  formatRecurringErrorMessage,
  formatRecurringScheduleLabel
} from '../services/recurringExpensesService';
import { ModalBackdropPortal } from './ui/dialog';

interface ConfirmRecurringExpenseModalProps {
  rule: RecurringExpenseRule | null;
  lang: 'en' | 'ar';
  onClose: () => void;
  onConfirmed: (updatedRule?: RecurringExpenseRule) => void | Promise<void>;
}

export default function ConfirmRecurringExpenseModal({
  rule,
  lang,
  onClose,
  onConfirmed
}: ConfirmRecurringExpenseModalProps) {
  const isAr = lang === 'ar';
  const { formatMoney } = useSettings();

  const [actualAmount, setActualAmount] = useState('');
  const [paymentSource, setPaymentSource] = useState<ExpensePaymentSource>('CashDrawer');
  const [cashBoxId, setCashBoxId] = useState('');
  const [shiftId, setShiftId] = useState('');
  const [treasuryAccounts, setTreasuryAccounts] = useState<TreasuryAccountRecord[]>([]);
  const [notes, setNotes] = useState('');
  const [errorMsg, setErrorMsg] = useState('');
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [prevRuleId, setPrevRuleId] = useState<string | null>(null);

  if (rule && rule.id !== prevRuleId) {
    setPrevRuleId(rule.id);
    setActualAmount(String(rule.amount));
    setPaymentSource((rule.paymentSource as ExpensePaymentSource) || 'CashDrawer');
    setCashBoxId(rule.cashBoxId || '');
    setNotes('');
    setErrorMsg('');
  } else if (!rule && prevRuleId !== null) {
    setPrevRuleId(null);
  }

  useEffect(() => {
    if (!rule) return;
    let cancelled = false;
    fetchTreasuryAccountsList(false)
      .then(rows => {
        if (cancelled) return;
        setTreasuryAccounts(rows);
        if (!rule.cashBoxId && rows.length > 0) {
          setCashBoxId(prev => prev || rows[0].id);
        }
      })
      .catch(err => {
        if (cancelled) return;
        setTreasuryAccounts([]);
        setErrorMsg(formatTreasuryErrorMessage(err, lang));
      });
    fetchCurrentActiveShiftIdApi()
      .then(activeId => {
        if (!cancelled && activeId) setShiftId(activeId);
      })
      .catch(() => {
        // Active shift lookup is optional
      });
    return () => {
      cancelled = true;
    };
  }, [rule, lang]);

  if (!rule) return null;

  const handleConfirm = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMsg('');

    const parsedAmount = Number(actualAmount);
    if (!Number.isFinite(parsedAmount) || parsedAmount <= 0) {
      setErrorMsg(getTranslation(lang, 'errors.ERR.RECURRING.ERR_INVALID_RECURRING_AMOUNT'));
      return;
    }

    const requiresCashBox =
      paymentSource === 'CashDrawer' ||
      paymentSource === 'BankAccount' ||
      paymentSource === 'EWallet';

    setIsSubmitting(true);
    try {
      const updatedRule = await confirmRecurringExpense(rule.id, {
        actualAmount: parsedAmount,
        paymentSource,
        cashBoxId: requiresCashBox && cashBoxId ? cashBoxId : null,
        shiftId: paymentSource === 'CashDrawer' && shiftId.trim() ? shiftId.trim() : null,
        notes: notes.trim() || null
      });
      const msg = getTranslation(lang, 'ui.recurringExpenses.confirmedToast')
        .replace('{title}', rule.title)
        .replace('{amount}', formatMoney(parsedAmount));
      toast.success(msg);
      await onConfirmed(updatedRule);
      onClose();
    } catch (err: unknown) {
      setErrorMsg(formatRecurringErrorMessage(err, lang));
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <ModalBackdropPortal onClose={onClose} dir={isAr ? 'rtl' : 'ltr'}>
      <div
        className="w-full max-w-md bg-card border border-border rounded-2xl shadow-2xl overflow-hidden animate-in zoom-in-95 duration-150"
        onClick={e => e.stopPropagation()}
      >
        <div className="flex items-center justify-between px-5 py-4 border-b border-border bg-muted/40">
          <div className="flex items-center gap-2.5">
            <div className="p-2 rounded-xl bg-amber-500/15 text-amber-600 dark:text-amber-400">
              <CalendarClock size={18} />
            </div>
            <div>
              <h3 className="text-base font-bold text-foreground">
                {getTranslation(lang, 'ui.recurringExpenses.confirmModalTitle')}
              </h3>
              <p className="text-xs text-muted-foreground">{rule.title}</p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="p-1.5 rounded-lg text-muted-foreground hover:text-foreground hover:bg-muted transition-colors"
          >
            <X size={18} />
          </button>
        </div>

        <form onSubmit={handleConfirm} className="p-5 space-y-4">
          <div className="p-3 rounded-xl bg-muted/50 border border-border space-y-1.5 text-xs">
            <div className="flex items-center justify-between text-foreground font-semibold">
              <span>{rule.category}</span>
              <span className="text-muted-foreground">{formatRecurringScheduleLabel(rule, lang)}</span>
            </div>
            <div className="flex items-center justify-between text-muted-foreground">
              <span>{getTranslation(lang, 'ui.recurringExpenses.nextDuePrefix')}</span>
              <span className="font-mono font-semibold text-foreground tabular-nums" dir="ltr">
                {formatDueDateDDMMYYYY(rule.nextDueDate)}
              </span>
            </div>
            <p className="text-muted-foreground">
              {getTranslation(lang, 'ui.recurringExpenses.confirmModalSubtitle')}
            </p>
          </div>

          {errorMsg && (
            <div className="p-3 rounded-xl bg-rose-500/10 border border-rose-500/30 text-rose-700 dark:text-rose-300 text-xs font-medium flex items-center gap-2">
              <AlertTriangle size={15} className="shrink-0" />
              <span>{errorMsg}</span>
            </div>
          )}

          <div className="space-y-1.5">
            <label className="text-xs font-semibold text-foreground">
              {getTranslation(lang, 'ui.recurringExpenses.confirmActualAmount')} *
            </label>
            <input
              type="number"
              step="any"
              min="0.01"
              required
              dir="ltr"
              value={actualAmount}
              onChange={e => setActualAmount(e.target.value)}
              className="w-full px-3.5 py-2.5 rounded-xl bg-background border border-border text-base font-bold text-foreground tabular-nums focus:outline-none focus:ring-2 focus:ring-primary/40"
            />
          </div>

          <div className="space-y-1.5">
            <label className="text-xs font-semibold text-foreground">
              {getTranslation(lang, 'expenses.paymentSourceLabel')}
            </label>
            <select
              value={paymentSource}
              onChange={e => setPaymentSource(e.target.value as ExpensePaymentSource)}
              className="w-full px-3.5 py-2.5 rounded-xl bg-background border border-border text-sm text-foreground focus:outline-none focus:ring-2 focus:ring-primary/40"
            >
              <option value="CashDrawer">{getTranslation(lang, 'expenses.sourceCashDrawer')}</option>
              <option value="BankAccount">{getTranslation(lang, 'expenses.sourceBankAccount')}</option>
              <option value="EWallet">{getTranslation(lang, 'expenses.sourceEWallet')}</option>
              <option value="OwnerLoan">{getTranslation(lang, 'expenses.sourceOwnerLoan')}</option>
              <option value="External">{getTranslation(lang, 'expenses.sourceExternal')}</option>
            </select>
          </div>

          {(paymentSource === 'CashDrawer' || paymentSource === 'BankAccount' || paymentSource === 'EWallet') ? (
            <div className="space-y-1.5">
              <label className="text-xs font-semibold text-foreground">
                {getTranslation(lang, 'expenses.cashBox')}
              </label>
              <select
                value={cashBoxId}
                onChange={e => setCashBoxId(e.target.value)}
                required
                className="w-full px-3.5 py-2.5 rounded-xl bg-background border border-border text-sm text-foreground focus:outline-none focus:ring-2 focus:ring-primary/40"
              >
                {treasuryAccounts.map(acc => (
                  <option key={acc.id} value={acc.id}>
                    {acc.name} ({formatLatinNumber(acc.currentBalance)} {acc.currency})
                  </option>
                ))}
              </select>
            </div>
          ) : (
            <p className="text-xs text-muted-foreground p-2.5 rounded-lg bg-muted/40 border border-border">
              {getTranslation(lang, 'expenses.externalNoCashBoxHint')}
            </p>
          )}

          {paymentSource === 'CashDrawer' && (
            <div className="space-y-1.5">
              <label className="text-xs font-semibold text-foreground">
                {getTranslation(lang, 'expenses.shiftIdLabel')}
              </label>
              <input
                type="text"
                dir="ltr"
                value={shiftId}
                onChange={e => setShiftId(e.target.value)}
                placeholder="SHF-..."
                className="w-full px-3.5 py-2 rounded-xl bg-background border border-border text-xs font-mono text-foreground focus:outline-none focus:ring-2 focus:ring-primary/40"
              />
            </div>
          )}

          <div className="space-y-1.5">
            <label className="text-xs font-semibold text-foreground">
              {getTranslation(lang, 'ui.recurringExpenses.fieldNotes')}
            </label>
            <textarea
              rows={2}
              value={notes}
              onChange={e => setNotes(e.target.value)}
              placeholder={getTranslation(lang, 'ui.recurringExpenses.fieldNotesPlaceholder')}
              className="w-full px-3.5 py-2 rounded-xl bg-background border border-border text-sm text-foreground focus:outline-none focus:ring-2 focus:ring-primary/40 resize-none"
            />
          </div>

          <div className="p-3 rounded-xl bg-emerald-500/10 border border-emerald-500/25 text-emerald-700 dark:text-emerald-300 text-xs flex items-center gap-2">
            <CheckCircle2 size={15} className="shrink-0" />
            <span>{getTranslation(lang, 'ui.recurringExpenses.confirmTreasuryNote')}</span>
          </div>

          <div className="flex items-center justify-end gap-2.5 pt-3 border-t border-border">
            <button
              type="button"
              onClick={onClose}
              className="px-4 py-2 rounded-xl border border-border bg-card hover:bg-muted text-sm font-medium text-foreground transition-colors"
            >
              {getTranslation(lang, 'ui.recurringExpenses.cancelBtn')}
            </button>
            <button
              type="submit"
              disabled={isSubmitting}
              className="inline-flex items-center gap-1.5 px-5 py-2 rounded-xl bg-primary text-primary-foreground hover:bg-primary/90 text-sm font-semibold shadow-sm transition-all disabled:opacity-60"
            >
              <CheckCircle2 size={15} />
              <span>
                {isSubmitting
                  ? getTranslation(lang, 'ui.recurringExpenses.confirmingBtn')
                  : getTranslation(lang, 'ui.recurringExpenses.confirmSubmitBtn')}
              </span>
            </button>
          </div>
        </form>
      </div>
    </ModalBackdropPortal>
  );
}
