import React, { useEffect, useMemo, useState } from 'react';
import { createPortal } from 'react-dom';
import {
  ArrowRightLeft,
  Barcode,
  Layers,
  MapPin,
  Plus,
  Printer,
  RefreshCw,
  Trash2,
  X
} from '@/components/shared/icons';
import { getTranslation } from '../../../lib/i18n';
import { formatLatinNumber } from '../../../lib/formatters';
import {
  ElementLevelsDetail,
  FloorPlanBinItem,
  FloorPlanElement,
  FloorPlanUnassignedProduct,
  isStorageElementType
} from './floorPlanTypes';

interface RackLevelsDrawerProps {
  detail: ElementLevelsDetail | null;
  allElements: FloorPlanElement[];
  unassignedItems: FloorPlanUnassignedProduct[];
  lang: 'ar' | 'en';
  isLoading: boolean;
  isMutating: boolean;
  onClose: () => void;
  onPrintLabels: (detail: ElementLevelsDetail) => void;
  onMoveOrAssignStock: (payload: {
    productId: string;
    quantity: number;
    sourceElementId: string | null;
    sourceLevelNumber: number | null;
    targetElementId: string | null;
    targetLevelNumber: number | null;
  }) => Promise<boolean>;
}

export const RackLevelsDrawer: React.FC<RackLevelsDrawerProps> = ({
  detail,
  allElements,
  unassignedItems,
  lang,
  isLoading,
  isMutating,
  onClose,
  onPrintLabels,
  onMoveOrAssignStock
}) => {
  const tr = (key: string) => getTranslation(lang, `ui.warehouseFloorPlan.${key}`);

  const [assignLevel, setAssignLevel] = useState<number | null>(null);
  const [assignProductId, setAssignProductId] = useState<string>('');
  const [assignQty, setAssignQty] = useState<string>('1');

  const [moveSourceItem, setMoveSourceItem] = useState<FloorPlanBinItem | null>(null);
  const [moveTargetElementId, setMoveTargetElementId] = useState<string>('');
  const [moveTargetLevel, setMoveTargetLevel] = useState<number>(1);
  const [moveQty, setMoveQty] = useState<string>('1');

  useEffect(() => {
    setAssignLevel(null);
    setMoveSourceItem(null);
  }, [detail?.elementId]);

  useEffect(() => {
    if (!detail) return;
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [detail, onClose]);

  const storageElements = useMemo(
    () => allElements.filter(el => isStorageElementType(el.elementType)),
    [allElements]
  );

  const selectedMoveTarget = useMemo(
    () => storageElements.find(el => el.id === moveTargetElementId) || null,
    [storageElements, moveTargetElementId]
  );

  const selectedAssignProduct = useMemo(
    () => unassignedItems.find(p => p.productId === assignProductId) || null,
    [unassignedItems, assignProductId]
  );

  if (!detail || typeof document === 'undefined') return null;

  // Render from top level down to Level 1
  const orderedLevels = [...detail.levels].sort((a, b) => b.levelNumber - a.levelNumber);

  const openAssignForLevel = (levelNum: number) => {
    setMoveSourceItem(null);
    setAssignLevel(levelNum);
    const first = unassignedItems[0];
    setAssignProductId(first?.productId || '');
    setAssignQty(first ? String(first.unassignedQuantity) : '1');
  };

  const openMoveForItem = (item: FloorPlanBinItem) => {
    setAssignLevel(null);
    setMoveSourceItem(item);
    setMoveTargetElementId(detail.elementId);
    const fallbackLvl = item.levelNumber < detail.levelsCount ? item.levelNumber + 1 : 1;
    setMoveTargetLevel(fallbackLvl);
    setMoveQty(String(item.quantity));
  };

  const handleConfirmAssign = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!assignLevel || !assignProductId) return;
    const qty = Number(assignQty);
    if (!Number.isInteger(qty) || qty <= 0) return;
    const ok = await onMoveOrAssignStock({
      productId: assignProductId,
      quantity: qty,
      sourceElementId: null,
      sourceLevelNumber: null,
      targetElementId: detail.elementId,
      targetLevelNumber: assignLevel
    });
    if (ok) {
      setAssignLevel(null);
    }
  };

  const handleConfirmMove = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!moveSourceItem || !moveTargetElementId) return;
    const qty = Number(moveQty);
    if (!Number.isInteger(qty) || qty <= 0) return;
    const ok = await onMoveOrAssignStock({
      productId: moveSourceItem.productId,
      quantity: qty,
      sourceElementId: detail.elementId,
      sourceLevelNumber: moveSourceItem.levelNumber,
      targetElementId: moveTargetElementId,
      targetLevelNumber: moveTargetLevel
    });
    if (ok) {
      setMoveSourceItem(null);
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
        {/* Header */}
        <div className="p-4 border-b border-border bg-muted/50 flex flex-wrap items-start justify-between gap-3">
          <div className="flex items-start gap-3 min-w-0">
            <div className="w-10 h-10 rounded-xl bg-card border border-border flex items-center justify-center text-primary shrink-0">
              <Layers size={18} />
            </div>
            <div className="min-w-0">
              <div className="flex items-center gap-2 flex-wrap">
                <h3 className="text-base font-extrabold text-foreground m-0 truncate">
                  {tr('drawerTitle')} <bdi dir="auto">{detail.label}</bdi>
                </h3>
                {detail.code && (
                  <span
                    dir="ltr"
                    className="px-2 py-0.5 rounded-full bg-primary/10 border border-primary/20 text-xs font-bold text-primary"
                  >
                    {detail.code}
                  </span>
                )}
                {detail.zoneName && (
                  <span className="px-2 py-0.5 rounded-full bg-muted border border-border text-[11px] font-semibold text-muted-foreground inline-flex items-center gap-1">
                    <MapPin size={10} />
                    <bdi dir="auto">{detail.zoneName}</bdi>
                  </span>
                )}
                {typeof detail.maxCapacity === 'number' && detail.maxCapacity > 0 && (
                  <span dir="ltr" className="px-2 py-0.5 rounded-full bg-emerald-500/10 border border-emerald-500/20 text-[11px] font-bold text-emerald-700 dark:text-emerald-300 tabular-nums">
                    {tr('shelfCapacityTag').replace('{capacity}', formatLatinNumber(detail.maxCapacity))}
                  </span>
                )}
              </div>
              <p className="text-xs text-muted-foreground m-0 mt-1">
                {tr('levelsTag').replace('{count}', formatLatinNumber(detail.levelsCount))}
              </p>
            </div>
          </div>

          <div className="flex items-center gap-1.5 shrink-0">
            <button
              type="button"
              onClick={() => onPrintLabels(detail)}
              className="h-8 px-2.5 rounded-lg bg-card border border-border text-xs font-bold text-foreground inline-flex items-center gap-1 hover:bg-muted"
            >
              <Printer size={13} />
              <span>{tr('printRackLabelsBtn')}</span>
            </button>
            <button
              type="button"
              onClick={onClose}
              aria-label={tr('closeBtn')}
              className="w-8 h-8 rounded-lg bg-card border border-border flex items-center justify-center text-muted-foreground hover:text-foreground"
            >
              <X size={16} />
            </button>
          </div>
        </div>

        {/* Body */}
        <div className="p-4 overflow-y-auto space-y-4 flex-1">
          {/* Inline Assign-to-Level Form */}
          {assignLevel !== null && (
            <form
              onSubmit={handleConfirmAssign}
              className="p-3.5 rounded-2xl bg-primary/5 border border-primary/25 space-y-3"
            >
              <div className="flex items-center justify-between">
                <span className="text-xs font-extrabold text-primary">
                  {tr('levelTitle').replace('{level}', formatLatinNumber(assignLevel))} — {tr('assignToLevelBtn').replace(/^\+\s*/, '')}
                </span>
                <button
                  type="button"
                  onClick={() => setAssignLevel(null)}
                  className="text-muted-foreground hover:text-foreground"
                >
                  <X size={14} />
                </button>
              </div>

              {unassignedItems.length === 0 ? (
                <div className="text-xs text-muted-foreground">{tr('noUnassignedItems')}</div>
              ) : (
                <>
                  <div>
                    <label className="block text-[11px] font-bold text-foreground mb-1">{tr('productLabel')}</label>
                    <select
                      value={assignProductId}
                      onChange={e => {
                        const pid = e.target.value;
                        setAssignProductId(pid);
                        const found = unassignedItems.find(p => p.productId === pid);
                        if (found) setAssignQty(String(found.unassignedQuantity));
                      }}
                      className="w-full h-9 px-2.5 rounded-xl border border-input bg-card text-foreground text-xs font-semibold"
                    >
                      <option value="">{tr('selectProductPlaceholder')}</option>
                      {unassignedItems.map(p => (
                        <option key={p.productId} value={p.productId}>
                          {p.name} ({p.sku}) — {formatLatinNumber(p.unassignedQuantity)}
                        </option>
                      ))}
                    </select>
                  </div>

                  <div className="flex items-end gap-2">
                    <div className="w-32">
                      <label className="block text-[11px] font-bold text-foreground mb-1">{tr('quantityLabel')}</label>
                      <input
                        type="number"
                        dir="ltr"
                        min={1}
                        max={selectedAssignProduct?.unassignedQuantity || 1}
                        value={assignQty}
                        onChange={e => setAssignQty(e.target.value)}
                        className="w-full h-9 px-2.5 rounded-xl border border-input bg-card text-foreground text-xs tabular-nums"
                      />
                    </div>
                    <button
                      type="submit"
                      disabled={isMutating || !assignProductId}
                      className="btn-add-primary h-9 px-4 rounded-xl text-xs font-bold inline-flex items-center gap-1.5 disabled:opacity-50"
                    >
                      {isMutating && <RefreshCw size={12} className="animate-spin" />}
                      <span>{tr('confirmMoveBtn')}</span>
                    </button>
                  </div>
                </>
              )}
            </form>
          )}

          {/* Inline Move-Item Form */}
          {moveSourceItem && (
            <form
              onSubmit={handleConfirmMove}
              className="p-3.5 rounded-2xl bg-sky-500/10 border border-sky-500/25 space-y-3"
            >
              <div className="flex items-center justify-between gap-2">
                <span className="text-xs font-extrabold text-sky-700 dark:text-sky-300 truncate">
                  {tr('moveModalTitle')}: <bdi dir="auto">{moveSourceItem.name}</bdi>
                </span>
                <button
                  type="button"
                  onClick={() => setMoveSourceItem(null)}
                  className="text-muted-foreground hover:text-foreground shrink-0"
                >
                  <X size={14} />
                </button>
              </div>

              <div className="grid grid-cols-1 sm:grid-cols-2 gap-2">
                <div>
                  <label className="block text-[11px] font-bold text-foreground mb-1">{tr('targetElementLabel')}</label>
                  <select
                    value={moveTargetElementId}
                    onChange={e => {
                      setMoveTargetElementId(e.target.value);
                      setMoveTargetLevel(1);
                    }}
                    className="w-full h-9 px-2.5 rounded-xl border border-input bg-card text-foreground text-xs font-semibold"
                  >
                    {storageElements.map(el => (
                      <option key={el.id} value={el.id}>
                        {el.code ? `${el.code} - ` : ''}
                        {el.label}
                      </option>
                    ))}
                  </select>
                </div>
                <div>
                  <label className="block text-[11px] font-bold text-foreground mb-1">{tr('targetLevelLabel')}</label>
                  <select
                    value={moveTargetLevel}
                    onChange={e => setMoveTargetLevel(Number(e.target.value))}
                    className="w-full h-9 px-2.5 rounded-xl border border-input bg-card text-foreground text-xs font-semibold"
                  >
                    {Array.from({ length: selectedMoveTarget?.levelsCount || 1 }, (_, i) => i + 1).map(lvl => (
                      <option key={lvl} value={lvl}>
                        {tr('levelTitle').replace('{level}', formatLatinNumber(lvl))}
                      </option>
                    ))}
                  </select>
                </div>
              </div>

              <div className="flex items-end gap-2">
                <div className="w-32">
                  <label className="block text-[11px] font-bold text-foreground mb-1">{tr('quantityLabel')}</label>
                  <input
                    type="number"
                    dir="ltr"
                    min={1}
                    max={moveSourceItem.quantity}
                    value={moveQty}
                    onChange={e => setMoveQty(e.target.value)}
                    className="w-full h-9 px-2.5 rounded-xl border border-input bg-card text-foreground text-xs tabular-nums"
                  />
                </div>
                <button
                  type="submit"
                  disabled={isMutating}
                  className="btn-add-primary h-9 px-4 rounded-xl text-xs font-bold inline-flex items-center gap-1.5 disabled:opacity-50"
                >
                  {isMutating && <RefreshCw size={12} className="animate-spin" />}
                  <span>{tr('confirmMoveBtn')}</span>
                </button>
              </div>
            </form>
          )}

          {/* Vertical Cross-Section Levels */}
          {isLoading ? (
            <div className="space-y-3">
              {[1, 2, 3].map(n => (
                <div key={n} className="h-24 rounded-2xl bg-muted border border-border animate-pulse" />
              ))}
            </div>
          ) : (
            <div className="space-y-3">
              {orderedLevels.map(lvl => (
                <div
                  key={lvl.levelNumber}
                  className="rounded-2xl border-2 border-border bg-muted/35 overflow-hidden"
                >
                  {/* Level Cross-Section Header */}
                  <div className="px-3.5 py-2.5 bg-muted/70 border-b border-border flex flex-wrap items-center justify-between gap-2">
                    <div className="flex items-center gap-2">
                      <span className="px-2 py-0.5 rounded-lg bg-card border border-border text-xs font-extrabold text-primary tabular-nums">
                        {tr('levelTitle').replace('{level}', formatLatinNumber(lvl.levelNumber))}
                      </span>
                      <span className="text-[11px] font-semibold text-muted-foreground tabular-nums">
                        <span dir="ltr">{formatLatinNumber(lvl.totalItems)}</span> {tr('itemsUnit')} •{' '}
                        <span dir="ltr">{formatLatinNumber(lvl.totalPieces)}</span> {tr('piecesUnit')}
                      </span>
                    </div>

                    <button
                      type="button"
                      onClick={() => openAssignForLevel(lvl.levelNumber)}
                      className="h-7 px-2.5 rounded-lg bg-card border border-border text-[11px] font-bold text-primary hover:bg-primary/10 inline-flex items-center gap-1"
                    >
                      <Plus size={12} />
                      <span>{tr('assignToLevelBtn').replace(/^\+\s*/, '')}</span>
                    </button>
                  </div>

                  {/* Level Items */}
                  <div className="p-3 space-y-2">
                    {lvl.items.length === 0 ? (
                      <div className="py-3 text-center text-xs text-muted-foreground">{tr('levelEmpty')}</div>
                    ) : (
                      lvl.items.map(item => (
                        <div
                          key={`${lvl.levelNumber}-${item.productId}`}
                          className="p-2.5 rounded-xl bg-card border border-border flex flex-wrap items-center justify-between gap-2"
                        >
                          <div className="min-w-0 flex-1">
                            <div className="text-xs font-bold text-foreground truncate">
                              <bdi dir="auto">{item.name}</bdi>
                            </div>
                            <div className="flex items-center gap-2 text-[11px] text-muted-foreground mt-0.5 flex-wrap">
                              {item.sku && <span dir="ltr">{item.sku}</span>}
                              {item.barcode && (
                                <span dir="ltr" className="inline-flex items-center gap-1">
                                  <Barcode size={10} />
                                  {item.barcode}
                                </span>
                              )}
                            </div>
                          </div>

                          <div className="flex items-center gap-1.5 shrink-0">
                            <span
                              dir="ltr"
                              className="px-2 py-0.5 rounded-lg bg-primary/10 border border-primary/20 text-xs font-extrabold text-primary tabular-nums"
                            >
                              {formatLatinNumber(item.quantity)} {tr('piecesUnit')}
                            </span>

                            <button
                              type="button"
                              disabled={isMutating}
                              title={tr('moveQtyBtn')}
                              onClick={() => openMoveForItem(item)}
                              className="h-7 px-2 rounded-lg bg-muted border border-border text-[11px] font-semibold text-foreground hover:bg-muted/70 inline-flex items-center gap-1"
                            >
                              <ArrowRightLeft size={11} />
                              <span>{tr('moveQtyBtn')}</span>
                            </button>

                            <button
                              type="button"
                              disabled={isMutating}
                              title={tr('unassignQtyBtn')}
                              onClick={() =>
                                void onMoveOrAssignStock({
                                  productId: item.productId,
                                  quantity: item.quantity,
                                  sourceElementId: detail.elementId,
                                  sourceLevelNumber: item.levelNumber,
                                  targetElementId: null,
                                  targetLevelNumber: null
                                })
                              }
                              className="h-7 px-2 rounded-lg bg-rose-500/10 border border-rose-500/20 text-rose-600 dark:text-rose-400 text-[11px] font-semibold hover:bg-rose-500/15 inline-flex items-center gap-1"
                            >
                              <Trash2 size={11} />
                            </button>
                          </div>
                        </div>
                      ))
                    )}
                  </div>
                </div>
              ))}
            </div>
          )}
        </div>
      </div>
    </div>,
    document.body
  );
};
