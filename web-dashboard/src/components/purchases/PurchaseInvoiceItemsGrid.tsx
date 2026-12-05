import React, { useState } from 'react';
import { Plus, Trash2, Package, Barcode, X, CalendarClock, Layers } from '@/components/shared/icons';
import { Product } from '../../types/warehouse';
import { PurchaseInvoiceItem } from '../../types/purchases';
import type { BatchSplitInput } from '../../types/batches';
import PurchaseItemCombobox from './PurchaseItemCombobox';
import { getTranslation } from '../../lib/i18n';
import { ModalBackdropPortal } from '../ui/dialog';

export interface PurchaseInvoiceItemsGridProps {
  lineItems: PurchaseInvoiceItem[];
  products: Product[];
  isAr?: boolean;
  onUpdateLineItem: (index: number, updates: Partial<PurchaseInvoiceItem>) => void;
  onAddNewLine: () => void;
  onRemoveLine: (index: number) => void;
  onSelectProduct: (index: number, product: Product) => void;
  onOpenDefineProduct: (index: number, query: string) => void;
  uomOptions?: string[];
  currencySymbol?: string;
  isSerialModuleEnabled?: boolean;
}

const DEFAULT_UOM_OPTIONS_AR = ['قطعة', 'درزن', 'كرتونة', 'كجم', 'طرد', 'بكرة', 'متر'];
const DEFAULT_UOM_OPTIONS_EN = ['Piece', 'Dozen', 'Box/Carton', 'Kg', 'Pack', 'Roll', 'Meter'];

export const formatCurrencyAmount = (amount: number | undefined | null, sym: string = '$'): string => {
  const num = Number(amount) || 0;
  return `${Math.round(num).toLocaleString('en-US')} ${sym}`;
};

// Maintain backwards compatibility for existing imports
export const formatIQD = formatCurrencyAmount;

export default function PurchaseInvoiceItemsGrid({
  lineItems,
  products,
  isAr = true,
  onUpdateLineItem,
  onAddNewLine,
  onRemoveLine,
  onSelectProduct,
  onOpenDefineProduct,
  uomOptions,
  currencySymbol,
  isSerialModuleEnabled = false
}: PurchaseInvoiceItemsGridProps) {
  const langKey: 'ar' | 'en' = isAr ? 'ar' : 'en';
  const [serialDraftByRow, setSerialDraftByRow] = useState<Record<string, string>>({});
  const [splitModalRowIdx, setSplitModalRowIdx] = useState<number | null>(null);
  const [splitDrafts, setSplitDrafts] = useState<BatchSplitInput[]>([]);
  const effectiveSymbol = currencySymbol || '$';
  const activeUomOptions = uomOptions || (isAr ? DEFAULT_UOM_OPTIONS_AR : DEFAULT_UOM_OPTIONS_EN);
  const subtotal = lineItems.reduce((acc, it) => acc + (it.lineTotal || 0), 0);
  const itemsCount = lineItems.length;

  const headerItemsLabel = isAr
    ? (itemsCount === 1 ? 'مادة واحدة' : itemsCount === 2 ? 'مادتان' : itemsCount <= 10 ? `${itemsCount} مواد` : `${itemsCount} مادة`)
    : (itemsCount === 1 ? '1 item' : `${itemsCount} items`);

  const footerEnteredLabel = isAr
    ? (itemsCount === 1 ? 'مادة واحدة مسجلة' : itemsCount === 2 ? 'مادتان مسجلتان' : itemsCount <= 10 ? `${itemsCount} مواد مسجلة` : `${itemsCount} مادة مسجلة`)
    : (itemsCount === 1 ? '1 line item' : `${itemsCount} line items`);

  return (
    <div className="bg-card border border-border/80 rounded-2xl p-4 sm:p-5 w-full shadow-xs space-y-4">
      {/* 1. Header Bar */}
      <div className="flex flex-wrap items-center justify-between gap-3 pb-3 border-b border-border/70">
        <div className="flex items-center gap-3">
          <div className="w-9 h-9 rounded-xl bg-primary/10 text-primary flex items-center justify-center shrink-0 border border-primary/20 shadow-xs">
            <Package className="w-5 h-5" />
          </div>
          <div>
            <div className="flex items-center gap-2">
              <h3 className="text-sm font-bold text-foreground m-0 leading-tight">
                {isAr ? 'بنود المواد والتوريد الفعلي' : 'Inward Goods Line Items'}
              </h3>
              <span className="inline-flex items-center px-2 py-0.5 rounded text-[11px] font-semibold bg-muted text-muted-foreground border border-border/60">
                {headerItemsLabel}
              </span>
            </div>
            <p className="text-xs text-muted-foreground m-0 mt-0.5">
              {isAr
                ? 'مسح الباركود، تحديد الصنف من الدليل، وإدخال الكميات وأسعار التوريد والبيع'
                : 'Scan barcodes, pick SKUs from catalog, and enter received quantities with unit costs'}
            </p>
          </div>
        </div>

        <button
          type="button"
          onClick={onAddNewLine}
          className="inline-flex items-center gap-1.5 px-3.5 py-1.5 rounded-lg text-xs font-semibold bg-primary text-primary-foreground hover:bg-primary/90 transition-all shadow-xs cursor-pointer h-8.5"
        >
          <Plus className="w-3.5 h-3.5" />
          <span>{isAr ? 'إضافة مادة' : 'Add Line Item'}</span>
        </button>
      </div>

      {/* 2. Full-Width Grid Table Container */}
      <div className="border border-border/80 rounded-xl bg-card overflow-hidden w-full shadow-2xs">
        <div className="w-full overflow-x-auto">
          <div className="w-full min-w-[900px]">
            {/* Header Row: 8 Aligned Columns */}
            <div className="grid grid-cols-[44px_minmax(240px,2fr)_105px_90px_120px_120px_125px_44px] gap-2 items-center px-3.5 py-2.5 bg-muted/60 border-b border-border/80 text-muted-foreground text-[11px] font-semibold uppercase tracking-wider select-none">
              <div className="text-center font-mono">#</div>
              <div className="text-start">{isAr ? 'الصنف والباركود' : 'Item & Barcode'}</div>
              <div className="text-center">{isAr ? 'الوحدة' : 'UOM'}</div>
              <div className="text-center">{isAr ? 'الكمية' : 'Quantity'}</div>
              <div className="text-end leading-tight">{isAr ? `سعر الشراء (${effectiveSymbol})` : `Cost Price (${effectiveSymbol})`}</div>
              <div className="text-end leading-tight">{isAr ? `سعر البيع (${effectiveSymbol})` : `Selling (${effectiveSymbol})`}</div>
              <div className="text-end leading-tight font-bold">{isAr ? `الإجمالي (${effectiveSymbol})` : `Line Total (${effectiveSymbol})`}</div>
              <div className="text-center" title={isAr ? 'حذف البند' : 'Action'}>
                <Trash2 className="w-3.5 h-3.5 opacity-50 mx-auto" />
              </div>
            </div>

            {/* Item Rows */}
            <div className="divide-y divide-border/60 max-h-[380px] overflow-y-auto">
              {lineItems.map((item, idx) => {
                const cost = Number(item.unitCost) || 0;
                const sell = Number(item.newSellingPrice || item.currentSellingPrice) || 0;
                const marginPct = cost > 0 && sell > 0 ? (((sell - cost) / cost) * 100).toFixed(1) : null;
                const isCostHigher = cost > 0 && sell > 0 && cost > sell;
                const matchedProd = products.find(p => (item.productId && p.id === item.productId) || (item.sku && p.sku === item.sku));
                const showSerialInput = isSerialModuleEnabled && (Boolean(item.requiresSerialNumber) || Boolean(matchedProd?.requiresSerialNumber) || (item.serialNumbers && item.serialNumbers.length > 0));
                const showExpiryInput = Boolean(item.hasExpiryDate || matchedProd?.hasExpiryDate || item.expiryDate || (item.batchSplits && item.batchSplits.length > 0));
                const rowSerials = item.serialNumbers || [];
                const rowKey = item.id || `line-${idx}`;
                const draftVal = serialDraftByRow[rowKey] || '';

                const openSplitModalForRow = () => {
                  const existing = item.batchSplits && item.batchSplits.length > 0
                    ? item.batchSplits
                    : [{
                        batchNumber: item.batchNumber || '',
                        productionDate: item.productionDate || null,
                        expiryDate: item.expiryDate || '',
                        quantity: Number(item.quantity) || 1,
                        allowExpiredQuarantineOverride: Boolean(item.allowExpiredQuarantineOverride),
                      }];
                  setSplitDrafts(existing.map(s => ({ ...s })));
                  setSplitModalRowIdx(idx);
                };

                const appendSerialsToRow = (rawText: string) => {
                  const tokens = rawText
                    .split(/[\n,;]+/)
                    .map(s => s.trim())
                    .filter(Boolean);
                  if (tokens.length === 0) return;
                  const existingSet = new Set(rowSerials.map(s => s.toLowerCase()));
                  const nextSerials = [...rowSerials];
                  for (const tok of tokens) {
                    if (!existingSet.has(tok.toLowerCase())) {
                      existingSet.add(tok.toLowerCase());
                      nextSerials.push(tok);
                    }
                  }
                  onUpdateLineItem(idx, {
                    serialNumbers: nextSerials,
                    requiresSerialNumber: true,
                    quantity: Math.max(Number(item.quantity) || 1, nextSerials.length),
                  });
                  setSerialDraftByRow(prev => ({ ...prev, [rowKey]: '' }));
                };

                return (
                  <div key={rowKey} className="hover:bg-muted/20 transition-colors">
                    <div
                      className="grid grid-cols-[44px_minmax(240px,2fr)_105px_90px_120px_120px_125px_44px] gap-2 items-center px-3.5 py-2"
                    >
                    {/* 1. Row Index */}
                    <div className="text-center font-mono text-xs text-muted-foreground font-semibold">
                      {idx + 1}
                    </div>

                    {/* 2. Item & Barcode with Clean Combobox */}
                    <div className="min-w-0">
                      <PurchaseItemCombobox
                        value={(isAr ? item.nameAr : (item.nameEn || item.nameAr)) || item.sku || ''}
                        barcode={item.barcode}
                        isNewProduct={item.isNewProduct}
                        products={products}
                        placeholder={isAr ? 'ابحث باسم الصنف أو امسح الباركود...' : 'Scan barcode or enter product name...'}
                        isAr={isAr}
                        onSelectProduct={(p) => onSelectProduct(idx, p)}
                        onOpenDefineProduct={(q) => onOpenDefineProduct(idx, q)}
                        onManualTextChange={(val) => onUpdateLineItem(idx, { nameAr: val, sku: val })}
                      />
                    </div>

                    {/* 3. UOM Column */}
                    <div>
                      <select
                        value={item.uom}
                        onChange={(e) => onUpdateLineItem(idx, { uom: e.target.value })}
                        className="h-9 w-full px-2 rounded-lg border border-border/80 bg-background text-foreground text-xs text-center font-medium outline-none focus:border-primary focus:ring-1 focus:ring-primary/20 transition-all cursor-pointer shadow-2xs"
                      >
                        {activeUomOptions.map((u) => (
                          <option key={u} value={u}>{u}</option>
                        ))}
                      </select>
                    </div>

                    {/* 4. Quantity Column */}
                    <div>
                      <input
                        type="number"
                        min="1"
                        value={item.quantity}
                        onChange={(e) => onUpdateLineItem(idx, { quantity: Math.max(1, parseInt(e.target.value) || 1) })}
                        className="h-9 w-full px-2 rounded-lg border border-border/80 bg-background text-foreground text-xs font-mono font-bold text-center outline-none focus:border-primary focus:ring-1 focus:ring-primary/20 transition-all shadow-2xs"
                      />
                    </div>

                    {/* 5. Unit Cost Column */}
                    <div>
                      <input
                        type="number"
                        step="any"
                        min="0"
                        value={item.unitCost || ''}
                        onChange={(e) => onUpdateLineItem(idx, { unitCost: Math.max(0, parseFloat(e.target.value) || 0) })}
                        onKeyDown={(e) => {
                          if (e.key === 'Enter') {
                            e.preventDefault();
                            onAddNewLine();
                          }
                        }}
                        placeholder="0"
                        className="h-9 w-full px-2.5 rounded-lg border border-border/80 bg-background text-foreground text-xs font-mono font-bold text-end outline-none focus:border-primary focus:ring-1 focus:ring-primary/20 transition-all shadow-2xs"
                      />
                    </div>

                    {/* 6. Proposed Selling Price Column */}
                    <div>
                      <input
                        type="number"
                        step="any"
                        min="0"
                        value={item.newSellingPrice || item.currentSellingPrice || ''}
                        onChange={(e) => onUpdateLineItem(idx, { newSellingPrice: Math.max(0, parseFloat(e.target.value) || 0) })}
                        onKeyDown={(e) => {
                          if (e.key === 'Enter') {
                            e.preventDefault();
                            onAddNewLine();
                          }
                        }}
                        placeholder={item.currentSellingPrice ? `${Math.round(item.currentSellingPrice).toLocaleString('en-US')}` : '0'}
                        className={`h-9 w-full px-2.5 rounded-lg border text-xs font-mono font-bold text-end outline-none focus:border-primary focus:ring-1 focus:ring-primary/20 bg-background transition-all shadow-2xs ${
                          isCostHigher ? 'border-destructive text-destructive' : 'border-border/80 text-foreground'
                        }`}
                      />
                      {marginPct && !isCostHigher && (
                        <div className="text-[10px] text-emerald-600 dark:text-emerald-400 font-mono font-semibold text-end leading-none mt-1">
                          +{marginPct}%
                        </div>
                      )}
                      {isCostHigher && (
                        <div className="text-[10px] text-destructive font-bold text-end leading-none mt-1">
                          {isAr ? 'تنبيه: تكلفة أعلى!' : 'Cost exceeds price!'}
                        </div>
                      )}
                    </div>

                    {/* 7. Line Total */}
                    <div className="text-end font-mono font-bold text-foreground text-xs select-all whitespace-nowrap pe-1">
                      {formatCurrencyAmount(item.lineTotal, effectiveSymbol)}
                    </div>

                    {/* 8. Delete Action */}
                    <div className="flex justify-center items-center">
                      <button
                        type="button"
                        onClick={() => onRemoveLine(idx)}
                        className="w-8 h-8 rounded-lg flex items-center justify-center text-muted-foreground hover:text-destructive hover:bg-destructive/10 transition-colors cursor-pointer"
                        title={isAr ? 'حذف هذا السطر' : 'Remove row'}
                      >
                        <Trash2 className="w-3.5 h-3.5" />
                      </button>
                    </div>
                  </div>

                  {/* Inline Batch & Expiry Date Strip for Expiry-Tracked Products */}
                  {showExpiryInput && (
                    <div className="mx-3.5 mb-2.5 px-3 py-2 rounded-lg bg-amber-500/5 border border-amber-500/20 flex flex-col gap-2">
                      <div className="flex flex-wrap items-center justify-between gap-2">
                        <div className="flex items-center gap-1.5 text-[11px] font-bold text-amber-700 dark:text-amber-400">
                          <CalendarClock className="w-3.5 h-3.5" />
                          <span>{getTranslation(langKey, 'inventory.expiry.trackExpiryToggle')}</span>
                          {item.batchSplits && item.batchSplits.length > 1 && (
                            <span className="px-2 py-0.5 rounded-full bg-primary/10 text-primary border border-primary/20 text-[10px]">
                              {item.batchSplits.length} {getTranslation(langKey, 'inventory.expiry.splitBatchBtn')}
                            </span>
                          )}
                        </div>
                        <button
                          type="button"
                          onClick={openSplitModalForRow}
                          className="inline-flex items-center gap-1 px-2.5 py-1 rounded-md border border-border bg-card hover:bg-muted text-foreground text-[11px] font-semibold cursor-pointer"
                        >
                          <Layers className="w-3 h-3 text-primary" />
                          <span>{getTranslation(langKey, 'inventory.expiry.splitBatchBtn')}</span>
                        </button>
                      </div>

                      {(!item.batchSplits || item.batchSplits.length <= 1) ? (
                        <div className="grid grid-cols-1 sm:grid-cols-3 gap-2">
                          <div>
                            <label className="block text-[10px] font-semibold text-muted-foreground mb-0.5">
                              {getTranslation(langKey, 'inventory.expiry.expiryDateLabel')} *
                            </label>
                            <input
                              type="date"
                              dir="ltr"
                              required
                              value={item.expiryDate || item.batchSplits?.[0]?.expiryDate || ''}
                              onChange={(e) => {
                                const val = e.target.value;
                                onUpdateLineItem(idx, {
                                  expiryDate: val,
                                  batchSplits: val
                                    ? [{
                                        batchNumber: item.batchNumber || undefined,
                                        productionDate: item.productionDate || null,
                                        expiryDate: val,
                                        quantity: Number(item.quantity) || 1,
                                        allowExpiredQuarantineOverride: Boolean(item.allowExpiredQuarantineOverride),
                                      }]
                                    : undefined,
                                });
                              }}
                              className="h-8 w-full px-2 rounded-md border border-border bg-background text-foreground text-xs"
                            />
                          </div>
                          <div>
                            <label className="block text-[10px] font-semibold text-muted-foreground mb-0.5">
                              {getTranslation(langKey, 'inventory.expiry.batchNumberLabel')}
                            </label>
                            <input
                              type="text"
                              dir="ltr"
                              placeholder="LOT-..."
                              value={item.batchNumber || ''}
                              onChange={(e) => {
                                const val = e.target.value;
                                onUpdateLineItem(idx, {
                                  batchNumber: val,
                                  batchSplits: item.expiryDate
                                    ? [{
                                        batchNumber: val || undefined,
                                        productionDate: item.productionDate || null,
                                        expiryDate: item.expiryDate,
                                        quantity: Number(item.quantity) || 1,
                                        allowExpiredQuarantineOverride: Boolean(item.allowExpiredQuarantineOverride),
                                      }]
                                    : item.batchSplits,
                                });
                              }}
                              className="h-8 w-full px-2 rounded-md border border-border bg-background text-foreground text-xs"
                            />
                          </div>
                          <div>
                            <label className="block text-[10px] font-semibold text-muted-foreground mb-0.5">
                              {getTranslation(langKey, 'inventory.expiry.productionDateLabel')}
                            </label>
                            <input
                              type="date"
                              dir="ltr"
                              value={item.productionDate || ''}
                              onChange={(e) => {
                                const val = e.target.value || null;
                                onUpdateLineItem(idx, {
                                  productionDate: val,
                                  batchSplits: item.expiryDate
                                    ? [{
                                        batchNumber: item.batchNumber || undefined,
                                        productionDate: val,
                                        expiryDate: item.expiryDate,
                                        quantity: Number(item.quantity) || 1,
                                        allowExpiredQuarantineOverride: Boolean(item.allowExpiredQuarantineOverride),
                                      }]
                                    : item.batchSplits,
                                });
                              }}
                              className="h-8 w-full px-2 rounded-md border border-border bg-background text-foreground text-xs"
                            />
                          </div>
                        </div>
                      ) : (
                        <div className="flex flex-wrap gap-1.5" dir="ltr">
                          {item.batchSplits.map((sp, spIdx) => (
                            <span
                              key={spIdx}
                              className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-md bg-card border border-border text-[11px] font-semibold"
                            >
                              <span>{sp.batchNumber || `LOT #${spIdx + 1}`}</span>
                              <span className="text-muted-foreground">•</span>
                              <span className="text-rose-600 dark:text-rose-400">EXP {sp.expiryDate}</span>
                              <span className="text-muted-foreground">×</span>
                              <span className="text-primary font-bold">{sp.quantity}</span>
                            </span>
                          ))}
                        </div>
                      )}
                    </div>
                  )}

                  {/* Inline Serial / IMEI Scanner Bar for Serialized Products */}
                  {showSerialInput && (
                    <div className="mx-3.5 mb-2.5 px-3 py-2 rounded-lg bg-muted/40 border border-border/70 flex flex-col gap-2">
                      <div className="flex flex-wrap items-center justify-between gap-2">
                        <div className="flex items-center gap-1.5 text-[11px] font-bold text-primary">
                          <Barcode className="w-3.5 h-3.5" />
                          <span>{getTranslation(langKey, 'serialTracking.inlineSerialsTitle')}</span>
                        </div>
                        <span
                          className={`text-[10.5px] font-mono font-bold px-2 py-0.5 rounded-full border ${
                            rowSerials.length === item.quantity
                              ? 'bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border-emerald-500/25'
                              : 'bg-amber-500/10 text-amber-600 dark:text-amber-400 border-amber-500/25'
                          }`}
                        >
                          {getTranslation(langKey, 'serialTracking.serialCountBadge')
                            .replace('{entered}', String(rowSerials.length))
                            .replace('{expected}', String(item.quantity))}
                        </span>
                      </div>

                      <div className="flex items-center gap-2">
                        <input
                          type="text"
                          value={draftVal}
                          onChange={(e) => setSerialDraftByRow(prev => ({ ...prev, [rowKey]: e.target.value }))}
                          onKeyDown={(e) => {
                            if (e.key === 'Enter' || e.key === ',') {
                              e.preventDefault();
                              appendSerialsToRow(draftVal);
                            }
                          }}
                          placeholder={getTranslation(langKey, 'serialTracking.inlineSerialsPlaceholder')}
                          dir="ltr"
                          className="h-8 flex-1 px-2.5 rounded-md border border-border bg-background text-foreground font-mono text-xs outline-none focus:border-primary"
                        />
                        <button
                          type="button"
                          onClick={() => appendSerialsToRow(draftVal)}
                          className="h-8 px-2.5 rounded-md bg-primary text-primary-foreground text-xs font-semibold cursor-pointer"
                        >
                          <Plus className="w-3.5 h-3.5" />
                        </button>
                      </div>

                      {rowSerials.length > 0 && (
                        <div className="flex flex-wrap gap-1.5" dir="ltr">
                          {rowSerials.map(sn => (
                            <span
                              key={sn}
                              className="inline-flex items-center gap-1 px-2 py-0.5 rounded bg-card border border-border text-[11px] font-mono font-semibold text-foreground"
                            >
                              <span>{sn}</span>
                              <button
                                type="button"
                                onClick={() =>
                                  onUpdateLineItem(idx, {
                                    serialNumbers: rowSerials.filter(x => x !== sn),
                                  })
                                }
                                className="text-muted-foreground hover:text-destructive cursor-pointer bg-transparent border-0 p-0"
                              >
                                <X className="w-3 h-3" />
                              </button>
                            </span>
                          ))}
                        </div>
                      )}
                    </div>
                  )}
                </div>
                );
              })}
            </div>
          </div>
        </div>

        {/* 3. Table Footer with Add Line Button & Financial Totals */}
        <div className="px-4 py-3 bg-muted/30 border-t border-border/80 flex flex-wrap items-center justify-between gap-3 w-full">
          <button
            type="button"
            onClick={onAddNewLine}
            className="h-8.5 px-3.5 rounded-lg border border-border bg-background hover:bg-muted text-foreground text-xs font-semibold inline-flex items-center gap-1.5 cursor-pointer transition-colors shadow-2xs"
          >
            <Plus className="w-3.5 h-3.5 text-primary" />
            <span>{isAr ? 'إضافة سطر مادة جديد' : 'Add Item Row'}</span>
          </button>

          <div className="flex items-center gap-3 text-xs font-semibold">
            <span className="text-muted-foreground text-xs">
              {footerEnteredLabel}
            </span>
            <div className="bg-primary/10 text-primary border border-primary/20 px-3 py-1.5 rounded-lg font-mono font-bold text-xs flex items-center gap-2 shadow-2xs">
              <span>{isAr ? 'إجمالي البنود:' : 'Subtotal:'}</span>
              <span className="text-sm font-black">{formatCurrencyAmount(subtotal, effectiveSymbol)}</span>
            </div>
          </div>
        </div>
      </div>

      {/* Multi-Batch Split Modal */}
      {splitModalRowIdx !== null && lineItems[splitModalRowIdx] && (
        <ModalBackdropPortal onClose={() => setSplitModalRowIdx(null)}>
          <div
            onClick={(e) => e.stopPropagation()}
            className="w-full max-w-2xl rounded-2xl border border-border bg-card p-5 shadow-2xl space-y-4"
          >
            <div className="flex items-center justify-between">
              <div>
                <h3 className="text-sm font-bold text-foreground">
                  {getTranslation(langKey, 'inventory.expiry.splitModalTitle')}
                </h3>
                <p className="text-xs text-muted-foreground mt-0.5" dir="auto">
                  {lineItems[splitModalRowIdx].nameAr || lineItems[splitModalRowIdx].sku} •{' '}
                  {getTranslation(langKey, 'inventory.expiry.splitRemaining')}:{' '}
                  <strong dir="ltr">
                    {(Number(lineItems[splitModalRowIdx].quantity) || 0) -
                      splitDrafts.reduce((acc, s) => acc + (Number(s.quantity) || 0), 0)}
                  </strong>
                </p>
              </div>
              <button
                type="button"
                onClick={() => setSplitModalRowIdx(null)}
                className="text-muted-foreground hover:text-foreground"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            <div className="space-y-2 max-h-[300px] overflow-y-auto">
              {splitDrafts.map((sp, spIdx) => (
                <div key={spIdx} className="grid grid-cols-12 gap-2 items-end rounded-xl border border-border bg-muted/30 p-2.5">
                  <div className="col-span-3">
                    <label className="block text-[10px] font-semibold text-muted-foreground mb-0.5">
                      {getTranslation(langKey, 'inventory.expiry.batchNumberLabel')}
                    </label>
                    <input
                      type="text"
                      dir="ltr"
                      placeholder="LOT-..."
                      value={sp.batchNumber || ''}
                      onChange={(e) => {
                        const next = [...splitDrafts];
                        next[spIdx] = { ...next[spIdx], batchNumber: e.target.value };
                        setSplitDrafts(next);
                      }}
                      className="h-8 w-full px-2 rounded-md border border-border bg-background text-xs"
                    />
                  </div>
                  <div className="col-span-3">
                    <label className="block text-[10px] font-semibold text-muted-foreground mb-0.5">
                      {getTranslation(langKey, 'inventory.expiry.productionDateLabel')}
                    </label>
                    <input
                      type="date"
                      dir="ltr"
                      value={sp.productionDate || ''}
                      onChange={(e) => {
                        const next = [...splitDrafts];
                        next[spIdx] = { ...next[spIdx], productionDate: e.target.value || null };
                        setSplitDrafts(next);
                      }}
                      className="h-8 w-full px-2 rounded-md border border-border bg-background text-xs"
                    />
                  </div>
                  <div className="col-span-3">
                    <label className="block text-[10px] font-semibold text-muted-foreground mb-0.5">
                      {getTranslation(langKey, 'inventory.expiry.expiryDateLabel')} *
                    </label>
                    <input
                      type="date"
                      dir="ltr"
                      value={sp.expiryDate || ''}
                      onChange={(e) => {
                        const next = [...splitDrafts];
                        next[spIdx] = { ...next[spIdx], expiryDate: e.target.value };
                        setSplitDrafts(next);
                      }}
                      className="h-8 w-full px-2 rounded-md border border-border bg-background text-xs"
                    />
                  </div>
                  <div className="col-span-2">
                    <label className="block text-[10px] font-semibold text-muted-foreground mb-0.5">
                      {getTranslation(langKey, 'inventory.fields.quantity')}
                    </label>
                    <input
                      type="number"
                      min="1"
                      dir="ltr"
                      value={sp.quantity}
                      onChange={(e) => {
                        const next = [...splitDrafts];
                        next[spIdx] = { ...next[spIdx], quantity: Math.max(1, Number(e.target.value) || 1) };
                        setSplitDrafts(next);
                      }}
                      className="h-8 w-full px-2 rounded-md border border-border bg-background text-xs font-bold"
                    />
                  </div>
                  <div className="col-span-1 flex justify-end">
                    {splitDrafts.length > 1 && (
                      <button
                        type="button"
                        onClick={() => setSplitDrafts(splitDrafts.filter((_, i) => i !== spIdx))}
                        className="h-8 w-8 rounded-md text-destructive hover:bg-destructive/10 flex items-center justify-center"
                      >
                        <Trash2 className="h-3.5 w-3.5" />
                      </button>
                    )}
                  </div>
                </div>
              ))}
            </div>

            <div className="flex items-center justify-between pt-2">
              <button
                type="button"
                onClick={() =>
                  setSplitDrafts([
                    ...splitDrafts,
                    { batchNumber: '', productionDate: null, expiryDate: '', quantity: 1 },
                  ])
                }
                className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg border border-border bg-background hover:bg-muted text-xs font-semibold cursor-pointer"
              >
                <Plus className="h-3.5 w-3.5 text-primary" />
                {getTranslation(langKey, 'inventory.expiry.addBatchSplit')}
              </button>

              <div className="flex items-center gap-2">
                <button
                  type="button"
                  onClick={() => setSplitModalRowIdx(null)}
                  className="px-3 py-1.5 rounded-lg border border-border text-xs font-semibold cursor-pointer"
                >
                  {getTranslation(langKey, 'inventory.expiry.cancel')}
                </button>
                <button
                  type="button"
                  onClick={() => {
                    const valid = splitDrafts.filter((s) => s.expiryDate && Number(s.quantity) > 0);
                    if (valid.length === 0) return;
                    const totalQty = valid.reduce((acc, s) => acc + Number(s.quantity), 0);
                    const unitCost = Number(lineItems[splitModalRowIdx].unitCost) || 0;
                    onUpdateLineItem(splitModalRowIdx, {
                      quantity: totalQty,
                      lineTotal: totalQty * unitCost,
                      expiryDate: valid[0].expiryDate,
                      batchNumber: valid[0].batchNumber || undefined,
                      productionDate: valid[0].productionDate || null,
                      batchSplits: valid,
                    });
                    setSplitModalRowIdx(null);
                  }}
                  className="px-4 py-1.5 rounded-lg bg-primary text-primary-foreground text-xs font-semibold cursor-pointer"
                >
                  {getTranslation(langKey, 'inventory.expiry.confirm')}
                </button>
              </div>
            </div>
          </div>
        </ModalBackdropPortal>
      )}
    </div>
  );
}
