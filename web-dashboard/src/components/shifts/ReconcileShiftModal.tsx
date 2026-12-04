import React, { useEffect, useState } from 'react';
import { createPortal } from 'react-dom';
import { Calculator, CheckCircle2, Loader2, X, AlertCircle } from '@/components/shared/icons';
import { getTranslation } from '../../lib/i18n';
import { formatLatinNumber, toLatinDigits } from '../../lib/formatters';
import { ServerShiftRecordDto } from '../../types/shifts';
import { reconcileShiftOnServer, resolveShiftErrorMessage } from '../../services/shiftService';
import { Button } from '../ui/button';
import { Input } from '../ui/input';

interface ReconcileShiftModalProps {
  isOpen: boolean;
  shift: ServerShiftRecordDto | null;
  lang: 'ar' | 'en';
  currencyCode: string;
  onClose: () => void;
  onReconciled: (updatedShift: ServerShiftRecordDto) => void;
}

export default function ReconcileShiftModal({
  isOpen,
  shift,
  lang,
  currencyCode,
  onClose,
  onReconciled
}: ReconcileShiftModalProps) {
  const t = (subKey: string) => getTranslation(lang, `shifts.reconcileModal.${subKey}`);
  const isAr = lang === 'ar';

  const [countedCashInput, setCountedCashInput] = useState('');
  const [notes, setNotes] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [errorMsg, setErrorMsg] = useState('');

  useEffect(() => {
    if (isOpen && shift) {
      setCountedCashInput(String(shift.expectedCash ?? 0));
      setNotes('');
      setErrorMsg('');
    }
  }, [isOpen, shift]);

  useEffect(() => {
    if (!isOpen) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !submitting) onClose();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [isOpen, submitting, onClose]);

  if (!isOpen || !shift || typeof document === 'undefined') {
    return null;
  }

  const parsedCounted = Number(toLatinDigits(countedCashInput || '0'));
  const validCount = !Number.isNaN(parsedCounted) && parsedCounted >= 0;
  const variance = validCount ? parsedCounted - shift.expectedCash : 0;

  const handleConfirm = async (e: React.FormEvent) => {
    e.preventDefault();
    if (submitting || !shift.shiftEntityId || !validCount) return;

    setSubmitting(true);
    setErrorMsg('');
    try {
      const updated = await reconcileShiftOnServer(shift.shiftEntityId, {
        actualCountedCash: parsedCounted,
        notes: notes.trim() || undefined
      });
      onReconciled(updated);
    } catch (err) {
      setErrorMsg(resolveShiftErrorMessage(lang, err, 'shifts.errors.reconcileFailed'));
    } finally {
      setSubmitting(false);
    }
  };

  return createPortal(
    <div
      className="fixed inset-0 z-[120] bg-slate-950/55 backdrop-blur-[2px] flex items-center justify-center p-4"
      dir={isAr ? 'rtl' : 'ltr'}
      onClick={() => !submitting && onClose()}
    >
      <div
        role="dialog"
        aria-modal="true"
        aria-label={t('title')}
        onClick={(e) => e.stopPropagation()}
        className="w-full max-w-lg bg-card text-card-foreground border border-border rounded-2xl shadow-2xl overflow-hidden flex flex-col"
      >
        <div className="px-5 py-4 border-b border-border bg-muted/30 flex items-start justify-between gap-3">
          <div className="flex items-start gap-2.5">
            <div className="w-9 h-9 rounded-xl bg-amber-500/15 text-amber-700 dark:text-amber-300 border border-amber-500/30 flex items-center justify-center shrink-0">
              <Calculator className="w-4 h-4" />
            </div>
            <div>
              <h2 className="text-sm font-bold text-foreground m-0">{t('title')}</h2>
              <p className="text-[11px] text-muted-foreground m-0 mt-0.5">{t('subtitle')}</p>
            </div>
          </div>
          <button
            type="button"
            disabled={submitting}
            onClick={onClose}
            aria-label={t('cancelBtn')}
            className="p-1.5 rounded-lg border border-border bg-background hover:bg-muted text-muted-foreground cursor-pointer"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <form onSubmit={handleConfirm} className="p-5 space-y-4">
          {errorMsg && (
            <div role="alert" className="p-3 rounded-lg border border-destructive/30 bg-destructive/10 text-destructive text-xs font-semibold flex items-center gap-2">
              <AlertCircle className="w-4 h-4 shrink-0" />
              <span>{errorMsg}</span>
            </div>
          )}

          {/* Shift Breakdown Summary */}
          <div className="grid grid-cols-2 gap-2.5 text-xs">
            <div className="p-3 rounded-xl border border-border bg-muted/25">
              <span className="block text-[11px] text-muted-foreground">{t('openingFloatLabel')}</span>
              <strong dir="ltr" className="tabular-nums text-foreground">
                {formatLatinNumber(shift.openingFloat)} {currencyCode}
              </strong>
            </div>
            <div className="p-3 rounded-xl border border-border bg-muted/25">
              <span className="block text-[11px] text-muted-foreground">{t('cashSalesLabel')}</span>
              <strong dir="ltr" className="tabular-nums text-emerald-600 dark:text-emerald-400">
                +{formatLatinNumber(shift.cashSales)} {currencyCode}
              </strong>
            </div>
            <div className="p-3 rounded-xl border border-border bg-muted/25">
              <span className="block text-[11px] text-muted-foreground">{t('expensesLabel')}</span>
              <strong dir="ltr" className="tabular-nums text-rose-600 dark:text-rose-400">
                -{formatLatinNumber(shift.pettyExpenses)} {currencyCode}
              </strong>
            </div>
            <div className="p-3 rounded-xl border border-primary/25 bg-primary/8">
              <span className="block text-[11px] text-primary font-semibold">{t('expectedCashLabel')}</span>
              <strong dir="ltr" className="tabular-nums text-primary text-sm">
                {formatLatinNumber(shift.expectedCash)} {currencyCode}
              </strong>
            </div>
          </div>

          {/* Counted Cash Input */}
          <div>
            <label className="block text-xs font-bold text-foreground mb-1.5">
              {t('actualCashLabel')} ({currencyCode})
            </label>
            <Input
              type="number"
              min="0"
              step="any"
              required
              dir="ltr"
              value={countedCashInput}
              onChange={(e) => setCountedCashInput(toLatinDigits(e.target.value))}
              className="h-11 text-base font-bold tabular-nums"
            />
          </div>

          {/* Live Variance Box */}
          <div
            className={`p-3 rounded-xl border flex items-center justify-between text-xs font-bold ${
              variance === 0
                ? 'border-emerald-500/30 bg-emerald-500/10 text-emerald-700 dark:text-emerald-300'
                : variance > 0
                ? 'border-sky-500/30 bg-sky-500/10 text-sky-700 dark:text-sky-300'
                : 'border-rose-500/30 bg-rose-500/10 text-rose-700 dark:text-rose-300'
            }`}
          >
            <span>
              {t('varianceLabel')} (
              {variance === 0 ? t('matchedLabel') : variance > 0 ? t('surplusLabel') : t('shortageLabel')}
              )
            </span>
            <span dir="ltr" className="tabular-nums text-sm">
              {variance > 0 ? '+' : variance < 0 ? '-' : ''}
              {formatLatinNumber(Math.abs(variance))} {currencyCode}
            </span>
          </div>

          {/* Optional Reconciliation Notes */}
          <div>
            <label className="block text-xs font-semibold text-foreground mb-1.5">
              {t('notesLabel')}
            </label>
            <Input
              type="text"
              value={notes}
              onChange={(e) => setNotes(e.target.value)}
              placeholder={t('notesPlaceholder')}
              className="h-10 text-xs"
            />
          </div>

          <div className="flex items-center justify-end gap-2 pt-2 border-t border-border">
            <Button
              type="button"
              variant="outline"
              disabled={submitting}
              onClick={onClose}
              className="h-9 px-4 text-xs font-semibold rounded-lg"
            >
              {t('cancelBtn')}
            </Button>
            <Button
              type="submit"
              disabled={submitting || !validCount}
              className="h-9 px-4 text-xs font-bold gap-1.5 rounded-lg"
            >
              {submitting ? (
                <Loader2 className="w-3.5 h-3.5 animate-spin" />
              ) : (
                <CheckCircle2 className="w-3.5 h-3.5" />
              )}
              <span>{submitting ? t('confirmingBtn') : t('confirmBtn')}</span>
            </Button>
          </div>
        </form>
      </div>
    </div>,
    document.body
  );
}
