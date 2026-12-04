import React, { useEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import {
  ArrowRightLeft,
  Barcode,
  Box,
  Check,
  Edit3,
  Layers,
  MapPin,
  Plus,
  Printer,
  Search,
  Trash2,
  X
} from '@/components/shared/icons';
import { Product } from '../../types/warehouse';
import { getTranslation } from '../../lib/i18n';
import { formatLatinNumber } from '../../lib/formatters';
import { getDisplayProductName, RackBayItem } from './shelfTypes';

interface ShelfDetailsDrawerProps {
  shelf: RackBayItem | null;
  allShelves: RackBayItem[];
  availableItems: Product[];
  warehouseName: string;
  lang: 'ar' | 'en';
  isMutating: boolean;
  errorMessage: string;
  focusAssignSection: boolean;
  onClose: () => void;
  onEditShelf: (shelf: RackBayItem) => void;
  onPrintLabel: (shelf: RackBayItem) => void;
  onAssignItems: (targetShelfId: string, productIds: string[]) => Promise<boolean>;
  onMoveItem: (targetShelfId: string, productId: string) => Promise<boolean>;
  onUnassignItem: (shelfId: string, productId: string) => Promise<boolean>;
}

export const ShelfDetailsDrawer: React.FC<ShelfDetailsDrawerProps> = ({
  shelf,
  allShelves,
  availableItems,
  warehouseName,
  lang,
  isMutating,
  errorMessage,
  focusAssignSection,
  onClose,
  onEditShelf,
  onPrintLabel,
  onAssignItems,
  onMoveItem,
  onUnassignItem
}) => {
  const tr = (key: string) => getTranslation(lang, `ui.warehouseRacks.${key}`);

  const [itemSearch, setItemSearch] = useState<string>('');
  const [assignSearch, setAssignSearch] = useState<string>('');
  const [selectedAssignIds, setSelectedAssignIds] = useState<string[]>([]);
  const [isAssignOpen, setIsAssignOpen] = useState<boolean>(false);
  const assignSectionRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    setItemSearch('');
    setAssignSearch('');
    setSelectedAssignIds([]);
    setIsAssignOpen(focusAssignSection);
  }, [shelf?.id, focusAssignSection]);

  useEffect(() => {
    if (isAssignOpen && focusAssignSection) {
      assignSectionRef.current?.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
    }
  }, [isAssignOpen, focusAssignSection]);

  useEffect(() => {
    if (!shelf) return;
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [shelf, onClose]);

  const filteredShelfItems = useMemo(() => {
    if (!shelf) return [];
    const q = itemSearch.trim().toLowerCase();
    if (!q) return shelf.items;
    return shelf.items.filter(item =>
      (item.nameAr && item.nameAr.toLowerCase().includes(q)) ||
      (item.nameEn && item.nameEn.toLowerCase().includes(q)) ||
      (item.sku && item.sku.toLowerCase().includes(q)) ||
      (item.barcode && item.barcode.toLowerCase().includes(q))
    );
  }, [shelf, itemSearch]);

  const filteredAvailableItems = useMemo(() => {
    const q = assignSearch.trim().toLowerCase();
    if (!q) return availableItems;
    return availableItems.filter(p =>
      (p.nameAr && p.nameAr.toLowerCase().includes(q)) ||
      (p.nameEn && p.nameEn.toLowerCase().includes(q)) ||
      (p.sku && p.sku.toLowerCase().includes(q)) ||
      (p.barcode && p.barcode.toLowerCase().includes(q))
    );
  }, [availableItems, assignSearch]);

  const otherShelves = useMemo(
    () => allShelves.filter(s => shelf && s.id !== shelf.id && !s.id.startsWith('shelf-')),
    [allShelves, shelf]
  );

  if (!shelf || typeof document === 'undefined') return null;

  const isVirtualShelf = shelf.id.startsWith('shelf-');
  const isFull = shelf.status === 'Full';

  const handleAssignSelected = async () => {
    if (selectedAssignIds.length === 0) return;
    const ok = await onAssignItems(shelf.id, selectedAssignIds);
    if (ok) {
      setSelectedAssignIds([]);
    }
  };

  return createPortal(
    <div
      className="fixed inset-0 z-[9999] bg-black/55 backdrop-blur-xs flex justify-end"
      dir={lang === 'ar' ? 'rtl' : 'ltr'}
      onClick={onClose}
    >
      <div
        role="dialog"
        aria-modal="true"
        className="w-full max-w-xl h-full bg-card border-s border-border shadow-2xl flex flex-col overflow-hidden"
        onClick={e => e.stopPropagation()}
      >
        {/* Drawer Header */}
        <div className="p-4 border-b border-border bg-muted/50 flex flex-wrap items-start justify-between gap-3">
          <div className="flex items-start gap-3 min-w-0">
            <div className="w-10 h-10 rounded-xl bg-card border border-border flex items-center justify-center text-primary shrink-0">
              <Layers size={18} />
            </div>
            <div className="min-w-0">
              <div className="flex items-center gap-2 flex-wrap">
                <h3 className="text-base font-extrabold text-foreground m-0 truncate">
                  {tr('shelfDrawerTitle')} <bdi dir="auto">{shelf.name}</bdi>
                </h3>
                {shelf.code && (
                  <span
                    dir="ltr"
                    className="px-2 py-0.5 rounded-full bg-primary/10 border border-primary/20 text-xs font-bold text-primary"
                  >
                    {shelf.code}
                  </span>
                )}
                {shelf.zone && (
                  <span className="px-2 py-0.5 rounded-full bg-muted border border-border text-[11px] font-semibold text-muted-foreground inline-flex items-center gap-1">
                    <MapPin size={10} />
                    <bdi dir="auto">{shelf.zone}</bdi>
                  </span>
                )}
                <span
                  className={`px-2 py-0.5 rounded-full text-[11px] font-semibold border ${
                    isFull
                      ? 'bg-amber-500/10 border-amber-500/20 text-amber-600 dark:text-amber-400'
                      : 'bg-emerald-500/10 border-emerald-500/20 text-emerald-600 dark:text-emerald-400'
                  }`}
                >
                  {isFull ? tr('statusFull') : tr('statusAvailable')}
                </span>
              </div>
              <p className="text-xs text-muted-foreground m-0 mt-1">
                {tr('warehousePrefix').replace('{name}', warehouseName)}
              </p>
            </div>
          </div>

          <div className="flex items-center gap-1.5 shrink-0">
            {!isVirtualShelf && (
              <button
                type="button"
                onClick={() => {
                  setIsAssignOpen(true);
                  setTimeout(() => {
                    assignSectionRef.current?.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
                  }, 50);
                }}
                className="btn-add-primary h-8 px-2.5 rounded-lg text-xs font-bold inline-flex items-center gap-1"
              >
                <Plus size={13} />
                <span>{tr('addItemToShelfBtn').replace(/^\+\s*/, '')}</span>
              </button>
            )}
            {!isVirtualShelf && (
              <button
                type="button"
                onClick={() => onEditShelf(shelf)}
                title={tr('editShelfBtn')}
                className="h-8 px-2.5 rounded-lg bg-card border border-border text-xs font-bold text-foreground inline-flex items-center gap-1 hover:bg-muted"
              >
                <Edit3 size={13} />
              </button>
            )}
            <button
              type="button"
              onClick={() => onPrintLabel(shelf)}
              title={tr('printLabelBtn')}
              className="h-8 px-2.5 rounded-lg bg-card border border-border text-xs font-bold text-foreground inline-flex items-center gap-1 hover:bg-muted"
            >
              <Printer size={13} />
            </button>
            <button
              type="button"
              onClick={onClose}
              aria-label={tr('cancelBtn')}
              className="w-8 h-8 rounded-lg bg-card border border-border flex items-center justify-center text-muted-foreground hover:text-foreground"
            >
              <X size={16} />
            </button>
          </div>
        </div>

        {/* Drawer Body */}
        <div className="p-4 overflow-y-auto space-y-5 flex-1">
          {errorMessage && (
            <div className="p-2.5 rounded-xl bg-rose-500/10 border border-rose-500/20 text-xs font-semibold text-rose-600 dark:text-rose-400">
              {errorMessage}
            </div>
          )}

          {/* Stored items section */}
          <div>
            <div className="flex items-center justify-between gap-2 mb-2.5">
              <h4 className="text-sm font-extrabold text-foreground flex items-center gap-1.5 m-0">
                <Box size={15} className="text-primary" />
                <span>{tr('storedItemsTitle')}</span>
              </h4>
              <span className="text-xs font-bold text-muted-foreground tabular-nums">
                <span dir="ltr">{formatLatinNumber(shelf.items.length)}</span> {tr('itemsUnit')} •{' '}
                <span dir="ltr">{formatLatinNumber(shelf.usedCapacity)}</span> {tr('piecesUnit')}
              </span>
            </div>

            {shelf.items.length > 0 && (
              <div className="relative mb-3">
                <Search
                  size={13}
                  className="absolute top-1/2 -translate-y-1/2 start-3 text-muted-foreground pointer-events-none"
                />
                <input
                  type="text"
                  value={itemSearch}
                  onChange={e => setItemSearch(e.target.value)}
                  placeholder={tr('drawerSearchPlaceholder')}
                  className="w-full h-9 ps-8 pe-3 rounded-xl border border-input bg-muted/60 text-foreground text-xs focus:outline-none focus:ring-2 focus:ring-ring"
                />
              </div>
            )}

            {shelf.items.length === 0 ? (
              <div className="p-6 rounded-2xl bg-muted/50 border border-dashed border-border text-center text-xs text-muted-foreground">
                {tr('noItemsOnShelf')}
              </div>
            ) : filteredShelfItems.length === 0 ? (
              <div className="p-5 rounded-2xl bg-muted/50 border border-border text-center text-xs text-muted-foreground">
                {tr('noMatchingShelfItems')}
              </div>
            ) : (
              <div className="space-y-2">
                {filteredShelfItems.map(item => (
                  <div
                    key={item.id}
                    className="p-3 rounded-xl bg-muted/50 border border-border space-y-2"
                  >
                    <div className="flex items-start justify-between gap-2">
                      <div className="min-w-0 flex-1">
                        <div className="text-xs font-bold text-foreground truncate">
                          <bdi dir="auto">{getDisplayProductName(lang, item)}</bdi>
                        </div>
                        <div className="flex items-center gap-2 text-[11px] text-muted-foreground mt-0.5 flex-wrap">
                          {item.sku && (
                            <span dir="ltr" className="tracking-wide">
                              {item.sku}
                            </span>
                          )}
                          {item.barcode && (
                            <span dir="ltr" className="inline-flex items-center gap-1 tracking-wide">
                              <Barcode size={11} />
                              {item.barcode}
                            </span>
                          )}
                        </div>
                      </div>
                      <span
                        dir="ltr"
                        className="px-2.5 py-1 rounded-lg bg-card border border-border text-xs font-extrabold text-primary tabular-nums shrink-0"
                      >
                        {formatLatinNumber(item.currentStock)} {tr('piecesUnit')}
                      </span>
                    </div>

                    {!isVirtualShelf && (
                      <div className="flex flex-wrap items-center justify-between gap-2 pt-2 border-t border-border/60">
                        {otherShelves.length > 0 ? (
                          <div className="flex items-center gap-1.5">
                            <ArrowRightLeft size={12} className="text-muted-foreground shrink-0" />
                            <select
                              value=""
                              disabled={isMutating}
                              aria-label={tr('moveToShelfLabel')}
                              onChange={e => {
                                const targetId = e.target.value;
                                if (targetId) void onMoveItem(targetId, item.id);
                              }}
                              className="h-8 px-2 rounded-lg border border-input bg-card text-foreground text-xs font-semibold focus:outline-none focus:ring-2 focus:ring-ring"
                            >
                              <option value="">{tr('selectTargetShelf')}</option>
                              {otherShelves.map(os => (
                                <option key={os.id} value={os.id}>
                                  {os.name}
                                  {os.code ? ` (${os.code})` : ''}
                                </option>
                              ))}
                            </select>
                          </div>
                        ) : (
                          <span />
                        )}

                        <button
                          type="button"
                          disabled={isMutating}
                          onClick={() => void onUnassignItem(shelf.id, item.id)}
                          className="h-8 px-2.5 rounded-lg bg-rose-500/10 border border-rose-500/20 text-rose-600 dark:text-rose-400 text-xs font-semibold inline-flex items-center gap-1 hover:bg-rose-500/15 disabled:opacity-50"
                        >
                          <Trash2 size={12} />
                          <span>{tr('unassignFromShelfBtn')}</span>
                        </button>
                      </div>
                    )}
                  </div>
                ))}
              </div>
            )}
          </div>

          {/* Multi-assign panel */}
          {!isVirtualShelf && isAssignOpen && (
            <div ref={assignSectionRef} className="border-t border-border pt-4">
              <div className="flex flex-wrap items-center justify-between gap-2 mb-2.5">
                <h4 className="text-sm font-extrabold text-foreground m-0">{tr('assignItemsTitle')}</h4>
                {selectedAssignIds.length > 0 && (
                  <button
                    type="button"
                    disabled={isMutating}
                    onClick={() => void handleAssignSelected()}
                    className="btn-add-primary h-8 px-3 rounded-lg text-xs font-bold inline-flex items-center gap-1.5"
                  >
                    <Check size={13} />
                    <span>
                      {tr('assignSelectedBtn').replace('{count}', formatLatinNumber(selectedAssignIds.length))}
                    </span>
                  </button>
                )}
              </div>

              <div className="relative mb-2.5">
                <Search
                  size={13}
                  className="absolute top-1/2 -translate-y-1/2 start-3 text-muted-foreground pointer-events-none"
                />
                <input
                  type="text"
                  value={assignSearch}
                  onChange={e => setAssignSearch(e.target.value)}
                  placeholder={tr('assignItemsPlaceholder')}
                  className="w-full h-9 ps-8 pe-3 rounded-xl border border-input bg-muted/60 text-foreground text-xs focus:outline-none focus:ring-2 focus:ring-ring"
                />
              </div>

              {filteredAvailableItems.length === 0 ? (
                <div className="p-4 rounded-xl bg-muted/50 border border-border text-center text-xs text-muted-foreground">
                  {tr('noUnassignedItems')}
                </div>
              ) : (
                <div className="max-h-56 overflow-y-auto space-y-1.5">
                  {filteredAvailableItems.slice(0, 40).map(prod => {
                    const checked = selectedAssignIds.includes(prod.id);
                    return (
                      <div
                        key={prod.id}
                        className="px-3 py-2 rounded-xl bg-muted/50 border border-border flex items-center justify-between gap-2"
                      >
                        <label className="flex items-center gap-2.5 min-w-0 flex-1 cursor-pointer">
                          <input
                            type="checkbox"
                            checked={checked}
                            onChange={() =>
                              setSelectedAssignIds(prev =>
                                prev.includes(prod.id)
                                  ? prev.filter(id => id !== prod.id)
                                  : [...prev, prod.id]
                              )
                            }
                            className="rounded border-border"
                          />
                          <span className="text-xs font-bold text-foreground truncate">
                            <bdi dir="auto">{getDisplayProductName(lang, prod)}</bdi>
                          </span>
                          <span dir="ltr" className="text-[11px] text-muted-foreground tabular-nums shrink-0">
                            ({formatLatinNumber(prod.currentStock)})
                          </span>
                        </label>
                        <button
                          type="button"
                          disabled={isMutating}
                          onClick={() => void onAssignItems(shelf.id, [prod.id])}
                          className="h-7 px-2.5 rounded-lg bg-card border border-border text-[11px] font-bold text-primary hover:bg-primary/10 shrink-0"
                        >
                          {tr('assignOneBtn')}
                        </button>
                      </div>
                    );
                  })}
                </div>
              )}
            </div>
          )}
        </div>
      </div>
    </div>,
    document.body
  );
};
