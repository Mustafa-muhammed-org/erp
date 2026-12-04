import React, { useEffect, useMemo, useState } from 'react';
import { createPortal } from 'react-dom';
import { AlertTriangle, Check, RefreshCw, Search, X } from '@/components/shared/icons';
import { Product } from '../../types/warehouse';
import { getTranslation } from '../../lib/i18n';
import { formatLatinNumber } from '../../lib/formatters';
import { getDisplayProductName, RackBayItem } from './shelfTypes';

interface QuickAssignModalProps {
  isOpen: boolean;
  lang: 'ar' | 'en';
  shelves: RackBayItem[];
  unassignedItems: Product[];
  isSubmitting: boolean;
  errorMessage: string;
  onClose: () => void;
  onAssign: (targetShelfId: string, productIds: string[]) => Promise<boolean>;
}

export const QuickAssignModal: React.FC<QuickAssignModalProps> = ({
  isOpen,
  lang,
  shelves,
  unassignedItems,
  isSubmitting,
  errorMessage,
  onClose,
  onAssign
}) => {
  const tr = (key: string) => getTranslation(lang, `ui.warehouseRacks.${key}`);
  const realShelves = useMemo(
    () => shelves.filter(s => !s.id.startsWith('shelf-')),
    [shelves]
  );

  const [targetShelfId, setTargetShelfId] = useState<string>('');
  const [searchQuery, setSearchQuery] = useState<string>('');
  const [selectedIds, setSelectedIds] = useState<string[]>([]);

  useEffect(() => {
    if (!isOpen) return;
    setTargetShelfId(prev => {
      if (prev && realShelves.some(s => s.id === prev)) return prev;
      return realShelves[0]?.id || '';
    });
    setSelectedIds([]);
    setSearchQuery('');
  }, [isOpen, realShelves]);

  useEffect(() => {
    if (!isOpen) return;
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [isOpen, onClose]);

  const filteredItems = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    if (!q) return unassignedItems;
    return unassignedItems.filter(p =>
      (p.nameAr && p.nameAr.toLowerCase().includes(q)) ||
      (p.nameEn && p.nameEn.toLowerCase().includes(q)) ||
      (p.sku && p.sku.toLowerCase().includes(q)) ||
      (p.barcode && p.barcode.toLowerCase().includes(q))
    );
  }, [unassignedItems, searchQuery]);

  if (!isOpen || typeof document === 'undefined') return null;

  const handleConfirm = async () => {
    if (!targetShelfId || selectedIds.length === 0 || isSubmitting) return;
    const ok = await onAssign(targetShelfId, selectedIds);
    if (ok) {
      setSelectedIds([]);
      onClose();
    }
  };

  return createPortal(
    <div
      className="fixed inset-0 z-[10000] bg-black/60 backdrop-blur-xs flex items-center justify-center p-4"
      dir={lang === 'ar' ? 'rtl' : 'ltr'}
      onClick={onClose}
    >
      <div
        role="dialog"
        aria-modal="true"
        className="w-full max-w-xl max-h-[86vh] rounded-2xl bg-card border border-border shadow-2xl flex flex-col overflow-hidden"
        onClick={e => e.stopPropagation()}
      >
        <div className="p-4 border-b border-border bg-muted/50 flex items-start justify-between gap-3">
          <div className="flex items-start gap-2.5">
            <div className="w-9 h-9 rounded-xl bg-amber-500/10 border border-amber-500/20 text-amber-600 dark:text-amber-400 flex items-center justify-center shrink-0">
              <AlertTriangle size={18} />
            </div>
            <div>
              <h3 className="text-sm font-extrabold text-foreground m-0">{tr('quickAssignTitle')}</h3>
              <p className="text-xs text-muted-foreground m-0 mt-0.5">{tr('quickAssignSubtitle')}</p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            aria-label={tr('cancelBtn')}
            className="p-1.5 rounded-lg bg-card border border-border text-muted-foreground hover:text-foreground"
          >
            <X size={16} />
          </button>
        </div>

        <div className="p-4 space-y-3 overflow-y-auto flex-1">
          {errorMessage && (
            <div className="p-2.5 rounded-xl bg-rose-500/10 border border-rose-500/20 text-xs font-semibold text-rose-600 dark:text-rose-400">
              {errorMessage}
            </div>
          )}

          {realShelves.length === 0 ? (
            <div className="p-6 rounded-xl bg-muted border border-dashed border-border text-center text-xs text-muted-foreground">
              {tr('noShelvesForAssign')}
            </div>
          ) : unassignedItems.length === 0 ? (
            <div className="p-6 rounded-xl bg-emerald-500/10 border border-emerald-500/20 text-center text-xs font-semibold text-emerald-600 dark:text-emerald-400">
              {tr('allItemsAssigned')}
            </div>
          ) : (
            <>
              <div>
                <label className="block text-xs font-bold text-foreground mb-1">{tr('targetShelfLabel')}</label>
                <select
                  value={targetShelfId}
                  onChange={e => setTargetShelfId(e.target.value)}
                  className="w-full h-10 px-3 rounded-xl border border-input bg-muted/60 text-foreground text-xs font-semibold focus:outline-none focus:ring-2 focus:ring-ring"
                >
                  <option value="">{tr('selectShelfPlaceholder')}</option>
                  {realShelves.map(shelf => (
                    <option key={shelf.id} value={shelf.id}>
                      {shelf.name}
                      {shelf.code ? ` (${shelf.code})` : ''}
                      {shelf.zone ? ` - ${shelf.zone}` : ''}
                    </option>
                  ))}
                </select>
              </div>

              <div className="relative">
                <Search
                  size={13}
                  className="absolute top-1/2 -translate-y-1/2 start-3 text-muted-foreground pointer-events-none"
                />
                <input
                  type="text"
                  value={searchQuery}
                  onChange={e => setSearchQuery(e.target.value)}
                  placeholder={tr('assignItemsPlaceholder')}
                  className="w-full h-9 ps-8 pe-3 rounded-xl border border-input bg-muted/60 text-foreground text-xs focus:outline-none focus:ring-2 focus:ring-ring"
                />
              </div>

              <div className="max-h-64 overflow-y-auto space-y-1.5">
                {filteredItems.map(prod => {
                  const checked = selectedIds.includes(prod.id);
                  return (
                    <label
                      key={prod.id}
                      className="px-3 py-2 rounded-xl bg-muted/70 border border-border flex items-center justify-between gap-2 cursor-pointer hover:bg-muted transition-colors"
                    >
                      <div className="flex items-center gap-2.5 min-w-0 flex-1">
                        <input
                          type="checkbox"
                          checked={checked}
                          onChange={() =>
                            setSelectedIds(prev =>
                              prev.includes(prod.id)
                                ? prev.filter(id => id !== prod.id)
                                : [...prev, prod.id]
                            )
                          }
                          className="rounded border-border"
                        />
                        <div className="min-w-0">
                          <div className="text-xs font-bold text-foreground truncate">
                            <bdi dir="auto">{getDisplayProductName(lang, prod)}</bdi>
                          </div>
                          {prod.sku && (
                            <div dir="ltr" className="text-[10px] text-muted-foreground tracking-wide">
                              {prod.sku}
                            </div>
                          )}
                        </div>
                      </div>
                      <span dir="ltr" className="text-xs font-bold text-primary tabular-nums shrink-0">
                        {formatLatinNumber(prod.currentStock)} {tr('piecesUnit')}
                      </span>
                    </label>
                  );
                })}
              </div>
            </>
          )}
        </div>

        <div className="p-4 border-t border-border bg-muted/30 flex items-center justify-end gap-2">
          <button
            type="button"
            onClick={onClose}
            className="px-4 h-9 rounded-xl border border-border bg-card text-foreground text-xs font-bold"
          >
            {tr('cancelBtn')}
          </button>
          {realShelves.length > 0 && unassignedItems.length > 0 && (
            <button
              type="button"
              disabled={!targetShelfId || selectedIds.length === 0 || isSubmitting}
              onClick={() => void handleConfirm()}
              className="btn-add-primary px-4 h-9 rounded-xl text-xs font-bold inline-flex items-center gap-1.5 disabled:opacity-50"
            >
              {isSubmitting ? <RefreshCw size={13} className="animate-spin" /> : <Check size={13} />}
              <span>
                {tr('assignToShelfBtn').replace('{count}', formatLatinNumber(selectedIds.length))}
              </span>
            </button>
          )}
        </div>
      </div>
    </div>,
    document.body
  );
};
