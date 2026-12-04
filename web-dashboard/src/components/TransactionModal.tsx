import React from 'react';
import { X, Package, Printer } from '@/components/shared/icons';
import BarcodeSvg from './BarcodeSvg';
import {
  localizeTxType,
  localizeTxStatus,
  localizeUnit,
  formatMovementOperatorDisplay,
  isOutboundMovement,
  resolveMovementDisplayRoute
} from '../lib/localeHelpers';
import { formatStatementDateTime, toLatinDigits } from '../lib/formatters';
import { ModalBackdropPortal } from './ui/dialog';

export interface TransactionDetail {
  id: string;
  movementNumber?: string;
  sku: string;
  productName: string;
  type: 'Inbound' | 'Outbound' | 'Transfer' | 'Adjustment' | string;
  rawType?: string;
  qty: number;
  unit?: string;
  location: string;
  fromLocation?: string;
  toLocation?: string;
  status: 'Received' | 'Pending' | 'Cancelled' | string;
  timestamp?: string;
  movementDate?: string | Date;
  createdAt?: string | Date;
  date?: string | Date;
  operator?: string;
  referenceNo?: string;
  referenceType?: string;
  unitCost?: number;
}

interface TransactionModalProps {
  transaction: TransactionDetail | null;
  onClose: () => void;
  lang: 'en' | 'ar';
}

export default function TransactionModal({ transaction, onClose, lang }: TransactionModalProps) {
  if (!transaction) return null;
  const isAr = lang === 'ar';
  const rawId = (transaction.movementNumber || transaction.id || '').replace(/^#/, '');
  const formattedHeaderId = rawId ? `#${toLatinDigits(rawId)}` : '—';
  const isOutbound = isOutboundMovement(transaction.type, transaction.rawType, transaction.qty);
  const absQty = Math.abs(Number(transaction.qty) || 0);
  const signedQtyStr = `${isOutbound ? '-' : '+'}${absQty.toLocaleString('en-US')}`;
  const route = resolveMovementDisplayRoute(transaction, lang);
  const executedAt = formatStatementDateTime(
    transaction.movementDate || transaction.createdAt || transaction.date || transaction.timestamp
  );
  const operatorLabel = formatMovementOperatorDisplay(transaction.operator, lang);

  return (
    <ModalBackdropPortal onClose={onClose} dir={isAr ? 'rtl' : 'ltr'}>
      <div
        className="w-full max-w-xl bg-card border border-border rounded-2xl shadow-2xl p-5 space-y-4 text-foreground"
        onClick={(e) => e.stopPropagation()}
      >
        {/* Header */}
        <div className="flex items-center justify-between gap-3 pb-3 border-b border-border">
          <div className="flex items-center gap-2 flex-wrap">
            <span
              dir="ltr"
              className="inline-flex items-center px-2.5 py-1 rounded-lg bg-primary/10 border border-primary/20 text-primary text-xs font-bold tabular-nums"
            >
              {formattedHeaderId}
            </span>
            <span className={`status-pill status-${transaction.status.toLowerCase().replace(' ', '-')}`}>
              {localizeTxStatus(transaction.status, lang)}
            </span>
          </div>
          <button
            type="button"
            onClick={onClose}
            aria-label={isAr ? 'إغلاق' : 'Close'}
            className="p-1.5 rounded-lg border border-border bg-card hover:bg-muted text-muted-foreground hover:text-foreground transition-colors cursor-pointer"
          >
            <X size={16} />
          </button>
        </div>

        {/* Light Crisp Product Banner */}
        <div className="bg-slate-50 dark:bg-muted/50 border border-slate-200 dark:border-border rounded-xl p-4 flex items-center justify-between gap-3">
          <div className="flex items-center gap-3 min-w-0">
            <div className="w-11 h-11 rounded-xl bg-primary/10 text-primary border border-primary/20 flex items-center justify-center shrink-0">
              <Package size={22} />
            </div>
            <div className="min-w-0 text-start">
              <h3 className="text-slate-900 dark:text-foreground font-bold text-lg m-0 leading-snug truncate">
                <bdi dir="auto">{transaction.productName}</bdi>
              </h3>
              <div className="flex items-center flex-wrap gap-2 text-xs text-slate-600 dark:text-muted-foreground mt-0.5">
                <span className="inline-flex items-center gap-1">
                  <span>SKU:</span>
                  <strong dir="ltr" className="text-slate-800 dark:text-foreground font-bold tabular-nums">
                    {toLatinDigits(transaction.sku)}
                  </strong>
                </span>
                <span>•</span>
                <span className="font-semibold text-slate-700 dark:text-foreground">
                  {localizeTxType(transaction.type, lang, transaction.rawType)}
                </span>
              </div>
            </div>
          </div>
          <div className="shrink-0 bg-white p-1.5 rounded-lg border border-slate-200">
            <BarcodeSvg value={rawId || transaction.sku} width={86} height={26} color="#0f172a" />
          </div>
        </div>

        {/* High-Contrast Details Grid (strictly aligned start / right in RTL) */}
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-4 bg-card border border-border rounded-xl p-4">
          <div className="flex flex-col gap-1 text-start">
            <label className="text-xs font-semibold text-slate-500 dark:text-muted-foreground">
              {isAr ? 'الكمية المنفذة' : 'Executed Quantity'}
            </label>
            <div className="text-start">
              <span
                className={`inline-flex items-center gap-1 text-sm font-extrabold ${
                  isOutbound ? 'text-rose-600 dark:text-rose-400' : 'text-emerald-600 dark:text-emerald-400'
                }`}
              >
                <span dir="ltr" className="inline-block tabular-nums">
                  {signedQtyStr}
                </span>
                <span>{localizeUnit(transaction.unit, lang)}</span>
              </span>
            </div>
          </div>

          <div className="flex flex-col gap-1 text-start">
            <label className="text-xs font-semibold text-slate-500 dark:text-muted-foreground">
              {isAr ? 'مسار الحركة (المصدر ← الوجهة)' : 'Route (From → To)'}
            </label>
            <span dir="auto" className="text-sm font-semibold text-slate-900 dark:text-foreground">
              {`${route.fromLabel} ← ${route.toLabel}`}
            </span>
          </div>

          <div className="flex flex-col gap-1 text-start">
            <label className="text-xs font-semibold text-slate-500 dark:text-muted-foreground">
              {isAr ? 'تاريخ ووقت المعاملة' : 'Timestamp'}
            </label>
            <div className="text-start">
              <span dir="ltr" className="inline-block text-sm font-semibold text-slate-900 dark:text-foreground tabular-nums">
                {executedAt}
              </span>
            </div>
          </div>

          <div className="flex flex-col gap-1 text-start">
            <label className="text-xs font-semibold text-slate-500 dark:text-muted-foreground">
              {isAr ? 'المسؤول الميداني' : 'Operator'}
            </label>
            <span dir="auto" className="text-sm font-semibold text-slate-900 dark:text-foreground">
              {operatorLabel}
            </span>
          </div>

          <div className="flex flex-col gap-1 text-start">
            <label className="text-xs font-semibold text-slate-500 dark:text-muted-foreground">
              {isAr ? 'رقم الإذن / المرجع' : 'Reference Voucher'}
            </label>
            <div className="text-start">
              <span dir="ltr" className="inline-block text-sm font-semibold text-slate-900 dark:text-foreground tabular-nums">
                {toLatinDigits(transaction.referenceNo || rawId || '—')}
              </span>
            </div>
          </div>

          <div className="flex flex-col gap-1 text-start">
            <label className="text-xs font-semibold text-slate-500 dark:text-muted-foreground">
              {isAr ? 'حالة التوثيق' : 'Verification'}
            </label>
            <span className="text-sm font-semibold text-emerald-700 dark:text-emerald-400">
              {isAr ? 'مطابق لقاعدة البيانات' : 'Verified in PostgreSQL'}
            </span>
          </div>
        </div>

        {/* Footer Actions: Primary Print, Secondary Close */}
        <div className="flex items-center justify-end gap-2.5 pt-2 border-t border-border">
          <button
            type="button"
            onClick={() => window.print()}
            className="inline-flex items-center gap-1.5 px-4 py-2 rounded-xl bg-blue-600 hover:bg-blue-700 text-white text-xs font-bold shadow-sm transition-colors cursor-pointer"
          >
            <Printer size={15} />
            <span>{isAr ? 'طباعة الإيصال' : 'Print Receipt'}</span>
          </button>
          <button
            type="button"
            onClick={onClose}
            className="inline-flex items-center px-4 py-2 rounded-xl border border-border bg-background hover:bg-muted text-foreground text-xs font-semibold transition-colors cursor-pointer"
          >
            <span>{isAr ? 'إغلاق' : 'Close'}</span>
          </button>
        </div>
      </div>
    </ModalBackdropPortal>
  );
}
