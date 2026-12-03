import React, { useState, useMemo } from 'react';
import { Copy, Check, FileText, ChevronRight, Box } from 'lucide-react';
import { TransactionDetail } from './TransactionModal';
import {
  localizeTxType,
  localizeTxStatus,
  localizeUnit,
  formatMovementOperatorDisplay,
  isOutboundMovement,
  resolveMovementDisplayRoute
} from '../lib/localeHelpers';
import { getTranslation } from '../lib/i18n';
import { formatLatinNumber, toLatinDigits } from '../lib/formatters';
import { formatMovementDate, extractMovementDate, parseDateSafely } from '../utils/dateFormatter';
import { Product } from '../types/warehouse';
import { getStoredProducts } from '../services/storageService';

interface RecentTransactionsTableProps {
  transactions: TransactionDetail[];
  products?: Product[];
  lang?: 'en' | 'ar';
  onSelectTx: (tx: TransactionDetail) => void;
  showToast?: (msg: string) => void;
}

export const RecentTransactionsTable: React.FC<RecentTransactionsTableProps> = ({
  transactions,
  products: inputProducts,
  lang = 'ar',
  onSelectTx,
  showToast
}) => {
  const isAr = lang === 'ar';
  const [copiedId, setCopiedId] = useState<string>('');
  const [currentPage, setCurrentPage] = useState<number>(1);
  const pageSize = 8;

  // Resolve products for SKU & name lookup
  const productsList = useMemo(() => {
    return inputProducts && inputProducts.length > 0 ? inputProducts : getStoredProducts();
  }, [inputProducts]);

  const formatTxId = (id: string, movementNumber?: string): string => {
    const raw = (movementNumber || id || '').trim();
    if (!raw) return '—';
    return raw.startsWith('#') ? raw : `#${raw}`;
  };

  const handleCopyId = (formattedId: string) => {
    navigator.clipboard.writeText(formattedId);
    setCopiedId(formattedId);
    if (showToast) {
      showToast(isAr ? `تم نسخ رقم الإذن: ${formattedId}` : `Copied Transaction ID: ${formattedId}`);
    }
    setTimeout(() => {
      setCopiedId('');
    }, 2000);
  };

  const getResolvedSku = (tx: TransactionDetail): string => {
    if (tx.sku && tx.sku !== 'SKU' && tx.sku !== 'SKU-INVOICE' && tx.sku.trim() !== '') {
      return tx.sku;
    }
    const found = productsList.find(p => 
      p.id === tx.sku || 
      p.nameAr === tx.productName || 
      p.nameEn === tx.productName ||
      (tx.productName && p.nameAr && tx.productName.includes(p.nameAr))
    );
    if (found?.sku) return found.sku;
    const num = (tx.id || '').replace(/[^0-9]/g, '');
    return `SKU-${num.slice(-4) || '4647'}`;
  };

  const getTypeStyle = (type: string, rawType?: string, qty?: number) => {
    const t = (type || '').toLowerCase();
    const out = isOutboundMovement(type, rawType, qty);
    if (out) {
      return 'bg-rose-500/10 text-rose-600 dark:text-rose-400 border border-rose-500/20';
    }
    if (t === 'inbound' || t === 'in' || t === 'receipt') {
      return 'bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border border-emerald-500/20';
    }
    if (t === 'transfer') {
      return 'bg-sky-500/10 text-sky-600 dark:text-sky-400 border border-sky-500/20';
    }
    return 'bg-amber-500/10 text-amber-600 dark:text-amber-400 border border-amber-500/20';
  };

  const getStatusClass = (status: string) => {
    const s = (status || '').toLowerCase();
    if (s === 'received' || s === 'completed' || s === 'openingbalance') {
      return 'bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border border-emerald-500/20';
    }
    if (s === 'dispatched' || s === 'shipped') {
      return 'bg-primary/10 text-primary border border-primary/20';
    }
    if (s === 'pending') {
      return 'bg-amber-500/10 text-amber-600 dark:text-amber-400 border border-amber-500/20';
    }
    if (s === 'cancelled') {
      return 'bg-rose-500/10 text-rose-600 dark:text-rose-400 border border-rose-500/20';
    }
    return 'bg-muted text-muted-foreground border border-border';
  };

  const sortedTransactions = useMemo(() => {
    return [...(transactions || [])].sort((a, b) => {
      const ta = parseDateSafely(extractMovementDate(a))?.getTime() || 0;
      const tb = parseDateSafely(extractMovementDate(b))?.getTime() || 0;
      return tb - ta;
    });
  }, [transactions]);

  const totalPages = Math.max(1, Math.ceil(sortedTransactions.length / pageSize));
  const safePage = Math.min(currentPage, totalPages);
  const startIdx = (safePage - 1) * pageSize;
  const paginatedTransactions = sortedTransactions.slice(startIdx, startIdx + pageSize);

  return (
    <div
      className="transactions-table-card rounded-2xl bg-card border border-border p-4 mt-5 shadow-2xs"
    >
      {/* Table Header */}
      <div className="flex items-center justify-between mb-3.5 flex-wrap gap-2.5">
        <div className="flex items-center gap-2.5">
          <div className="w-9 h-9 rounded-xl bg-primary/10 text-primary flex items-center justify-center shrink-0">
            <FileText size={18} />
          </div>
          <div>
            <h3 className="text-sm font-bold text-foreground m-0 leading-snug">
              {getTranslation(lang, 'inventoryMovements.title')}
            </h3>
            <span className="text-[11px] text-muted-foreground">
              {getTranslation(lang, 'inventoryMovements.subtitle')}
            </span>
          </div>
        </div>

        <span className="text-[11px] font-semibold text-muted-foreground bg-muted border border-border px-2.5 py-1 rounded-lg tabular-nums">
          {formatLatinNumber(transactions.length)} {getTranslation(lang, 'inventoryMovements.recordsLogged')}
        </span>
      </div>

      {/* Table Container - Fits 100% standard desktop width */}
      <div className="w-full overflow-x-auto lg:overflow-x-visible">
        <table className="w-full border-collapse text-start text-xs">
          <thead>
            <tr className="bg-muted/60 border-b border-border text-[11px] font-bold text-muted-foreground">
              <th className="px-2.5 py-2.5 text-start whitespace-nowrap">{isAr ? 'رقم الإذن' : 'Ref ID'}</th>
              <th className="px-2.5 py-2.5 text-start whitespace-nowrap">{isAr ? 'التوقيت' : 'Date'}</th>
              <th className="px-2.5 py-2.5 text-start whitespace-nowrap">{isAr ? 'رمز الصنف' : 'SKU'}</th>
              <th className="px-2.5 py-2.5 text-start">{isAr ? 'اسم المنتج' : 'Product Name'}</th>
              <th className="px-2.5 py-2.5 text-start whitespace-nowrap">{isAr ? 'نوع الحركة' : 'Type'}</th>
              <th className="px-2.5 py-2.5 text-start whitespace-nowrap">{isAr ? 'المسار (من إلى)' : 'Route (From / To)'}</th>
              <th className="px-2.5 py-2.5 text-start whitespace-nowrap">{isAr ? 'الكمية' : 'Qty'}</th>
              <th className="px-2.5 py-2.5 text-start whitespace-nowrap">{isAr ? 'الحالة' : 'Status'}</th>
              <th className="px-2.5 py-2.5 text-start whitespace-nowrap">{isAr ? 'المنفّذ' : 'By'}</th>
              <th className="px-1.5 py-2.5 w-6"></th>
            </tr>
          </thead>
          <tbody className="divide-y divide-border/70">
            {transactions.length === 0 ? (
              <tr>
                <td colSpan={10} className="text-center py-12 px-4 text-muted-foreground">
                  <div className="flex flex-col items-center justify-center gap-2">
                    <Box size={28} className="text-muted-foreground/70" strokeWidth={1.5} />
                    <span className="text-xs font-medium text-muted-foreground">
                      {isAr ? 'لا توجد حركات مخزنية مسجلة لهذا اليوم' : 'No warehouse transactions recorded for today'}
                    </span>
                  </div>
                </td>
              </tr>
            ) : (
              paginatedTransactions.map((tx) => {
                const formattedId = formatTxId(tx.id, tx.movementNumber);
                const isCopied = copiedId === formattedId;
                const typeClass = getTypeStyle(tx.type, tx.rawType, tx.qty);
                const statusClass = getStatusClass(tx.status);
                const skuCode = getResolvedSku(tx);
                const prodName = tx.productName || (productsList.find(p => p.sku === skuCode)?.nameAr) || (isAr ? 'صنف مخزني' : 'Inventory Item');
                const outbound = isOutboundMovement(tx.type, tx.rawType, tx.qty);
                const inbound = !outbound && ((tx.type || '').toLowerCase().includes('inbound') || tx.type === 'استلام' || tx.type === 'توريد' || (tx.qty || 0) > 0);
                const absQty = Math.abs(Number(tx.qty) || 0);
                const signedQtyText = outbound
                  ? `-${formatLatinNumber(absQty)}`
                  : inbound
                    ? `+${formatLatinNumber(absQty)}`
                    : formatLatinNumber(absQty);
                const { fromLabel, toLabel } = resolveMovementDisplayRoute(tx, lang);
                const operatorLabel = formatMovementOperatorDisplay(tx.operator, lang);

                return (
                  <tr
                    key={tx.id}
                    onClick={() => onSelectTx(tx)}
                    className="clickable-row hover:bg-muted/40 transition-colors cursor-pointer"
                    title={isAr ? 'انقر لعرض تفاصيل الإيصال والمطابقة' : 'Click to view voucher receipt'}
                  >
                    {/* 1. Reference Badge (Compact with Copy) */}
                    <td className="px-2.5 py-2.5 align-middle whitespace-nowrap" dir="ltr">
                      <button
                        type="button"
                        dir="ltr"
                        onClick={(e) => {
                          e.stopPropagation();
                          handleCopyId(formattedId);
                        }}
                        className="inline-flex items-center gap-1 max-w-[150px] px-2 py-1 rounded-md bg-primary/10 border border-primary/20 text-primary text-[10.5px] font-bold tracking-wide cursor-pointer hover:bg-primary/15 transition-colors tabular-nums"
                        title={`${formattedId} — ${getTranslation(lang, 'inventoryMovements.copyRefTooltip')}`}
                      >
                        <span className="truncate" style={{ direction: 'ltr', unicodeBidi: 'embed' }}>
                          {toLatinDigits(formattedId)}
                        </span>
                        {isCopied ? (
                          <Check size={11} className="text-emerald-500 shrink-0" />
                        ) : (
                          <Copy size={11} className="text-muted-foreground shrink-0" />
                        )}
                      </button>
                    </td>

                    {/* 2. Date & Time */}
                    <td className="px-2.5 py-2.5 align-middle whitespace-nowrap text-[11px] text-muted-foreground font-medium tabular-nums">
                      {formatMovementDate(tx.movementDate || tx.createdAt || tx.date || tx.timestamp, lang)}
                    </td>

                    {/* 3. SKU */}
                    <td className="px-2.5 py-2.5 align-middle whitespace-nowrap" dir="ltr">
                      <span className="inline-block px-2 py-0.5 rounded bg-muted border border-border text-foreground text-[11px] font-bold tracking-wide tabular-nums select-all">
                        {toLatinDigits(skuCode)}
                      </span>
                    </td>

                    {/* 4. Product Name */}
                    <td className="px-2.5 py-2.5 align-middle max-w-[175px]">
                      <span
                        dir="auto"
                        title={prodName}
                        className="block truncate font-semibold text-xs text-foreground"
                      >
                        {prodName}
                      </span>
                    </td>

                    {/* 5. Movement Type (Localized i18n) */}
                    <td className="px-2.5 py-2.5 align-middle whitespace-nowrap">
                      <span className={`inline-flex items-center px-2 py-0.5 rounded-full text-[10.5px] font-bold whitespace-nowrap ${typeClass}`}>
                        {localizeTxType(tx.type, lang, tx.rawType)}
                      </span>
                    </td>

                    {/* 6. Directional Route (From -> To) */}
                    <td className="px-2.5 py-2.5 align-middle whitespace-nowrap">
                      <div className="inline-flex items-center gap-1 text-[11px] text-muted-foreground" dir="auto">
                        <span className="font-semibold text-foreground">{fromLabel}</span>
                        <span className="text-muted-foreground">→</span>
                        <span className="font-semibold text-foreground">{toLabel}</span>
                      </div>
                    </td>

                    {/* 7. Signed Quantity Badge (+Green / -Red) */}
                    <td className="px-2.5 py-2.5 align-middle whitespace-nowrap">
                      <span
                        className={`inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-bold whitespace-nowrap ${
                          outbound
                            ? 'bg-rose-500/10 text-rose-600 dark:text-rose-400 border border-rose-500/20'
                            : inbound
                              ? 'bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border border-emerald-500/20'
                              : 'bg-muted text-foreground border border-border'
                        }`}
                      >
                        <span dir="ltr" className="tabular-nums font-extrabold">
                          {signedQtyText}
                        </span>
                        <span className="text-[10.5px] font-semibold">
                          {localizeUnit(tx.unit, lang)}
                        </span>
                      </span>
                    </td>

                    {/* 8. Status */}
                    <td className="px-2.5 py-2.5 align-middle whitespace-nowrap">
                      <span className={`inline-flex items-center px-2 py-0.5 rounded-full text-[10.5px] font-bold whitespace-nowrap ${statusClass}`}>
                        {localizeTxStatus(tx.status, lang)}
                      </span>
                    </td>

                    {/* 9. Handled By (Resolved Full Name, never UUID/Email) */}
                    <td className="px-2.5 py-2.5 align-middle whitespace-nowrap text-xs font-semibold text-foreground">
                      <span dir="auto">{operatorLabel}</span>
                    </td>

                    {/* 10. Expand Chevron */}
                    <td className="px-1.5 py-2.5 align-middle text-center text-muted-foreground">
                      <ChevronRight size={14} className="rtl:rotate-180 inline-block" />
                    </td>
                  </tr>
                );
              })
            )}
          </tbody>
        </table>
      </div>

      {/* Pagination Controls - Prevents table cutoff */}
      {transactions.length > pageSize && (
        <div 
          style={{
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
            paddingTop: '14px',
            marginTop: '10px',
            borderTop: '1px solid var(--border)',
            flexWrap: 'wrap',
            gap: '10px'
          }}
        >
          <span style={{ fontSize: '12px', color: 'var(--muted-foreground)', fontWeight: 500 }}>
            {isAr 
              ? `عرض ${startIdx + 1} - ${Math.min(startIdx + pageSize, transactions.length)} من إجمالي ${transactions.length} حركة`
              : `Showing ${startIdx + 1} - ${Math.min(startIdx + pageSize, transactions.length)} of ${transactions.length} records`}
          </span>

          <div style={{ display: 'flex', alignItems: 'center', gap: '6px' }}>
            <button
              type="button"
              disabled={safePage <= 1}
              onClick={() => setCurrentPage(prev => Math.max(1, prev - 1))}
              style={{
                display: 'inline-flex',
                alignItems: 'center',
                gap: '4px',
                padding: '5px 12px',
                borderRadius: '6px',
                border: '1px solid var(--border)',
                background: safePage <= 1 ? 'var(--muted)' : 'var(--card)',
                color: safePage <= 1 ? 'var(--muted-foreground)' : 'var(--foreground)',
                fontSize: '12px',
                fontWeight: 600,
                cursor: safePage <= 1 ? 'not-allowed' : 'pointer',
                opacity: safePage <= 1 ? 0.6 : 1
              }}
            >
              {isAr ? 'السابق' : 'Previous'}
            </button>

            <span style={{ fontSize: '12px', fontWeight: 700, color: 'var(--foreground)', padding: '0 8px' }}>
              {safePage} / {totalPages}
            </span>

            <button
              type="button"
              disabled={safePage >= totalPages}
              onClick={() => setCurrentPage(prev => Math.min(totalPages, prev + 1))}
              style={{
                display: 'inline-flex',
                alignItems: 'center',
                gap: '4px',
                padding: '5px 12px',
                borderRadius: '6px',
                border: '1px solid var(--border)',
                background: safePage >= totalPages ? 'var(--muted)' : 'var(--card)',
                color: safePage >= totalPages ? 'var(--muted-foreground)' : 'var(--foreground)',
                fontSize: '12px',
                fontWeight: 600,
                cursor: safePage >= totalPages ? 'not-allowed' : 'pointer',
                opacity: safePage >= totalPages ? 0.6 : 1
              }}
            >
              {isAr ? 'التالي' : 'Next'}
            </button>
          </div>
        </div>
      )}
    </div>
  );
};
