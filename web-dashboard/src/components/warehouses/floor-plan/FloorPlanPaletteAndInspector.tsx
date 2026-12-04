import React from 'react';
import {
  Copy,
  DoorOpen,
  Layers,
  Minus,
  MonitorSmartphone,
  RotateCw,
  Tag,
  Trash2,
  Wrench
} from '@/components/shared/icons';
import { toast } from 'sonner';
import { getTranslation } from '../../../lib/i18n';
import { formatLatinNumber } from '../../../lib/formatters';
import {
  FloorElementType,
  FloorPlanElement,
  isStorageElementType,
  resolveFloorPlanError,
  UnplacedWarehouseShelf
} from './floorPlanTypes';
import { NumericDraftInput } from './NumericDraftInput';

interface FloorPlanPaletteAndInspectorProps {
  lang: 'ar' | 'en';
  selectedElement: FloorPlanElement | null;
  unplacedShelves?: UnplacedWarehouseShelf[];
  gridCols: number;
  gridRows: number;
  onAddElement: (type: FloorElementType) => void;
  onPlaceShelf?: (shelf: UnplacedWarehouseShelf) => void;
  onUpdateElement: (elementId: string, patch: Partial<FloorPlanElement>) => void;
  onRotateElement: (elementId: string) => void;
  onDuplicateElement: (elementId: string) => void;
  onDeleteElement: (elementId: string) => void;
}

const PALETTE_ITEMS: {
  type: FloorElementType;
  labelKey: string;
  accentClass: string;
  icon: React.ReactNode;
}[] = [
  {
    type: 'RACK',
    labelKey: 'typeRack',
    accentClass: 'text-primary bg-primary/10 border-primary/20',
    icon: <Layers size={15} />
  },
  {
    type: 'SHOWCASE',
    labelKey: 'typeShowcase',
    accentClass: 'text-sky-600 dark:text-sky-400 bg-sky-500/10 border-sky-500/20',
    icon: <MonitorSmartphone size={15} />
  },
  {
    type: 'WORKBENCH',
    labelKey: 'typeWorkbench',
    accentClass: 'text-amber-600 dark:text-amber-400 bg-amber-500/10 border-amber-500/20',
    icon: <Wrench size={15} />
  },
  {
    type: 'DOOR',
    labelKey: 'typeDoor',
    accentClass: 'text-emerald-600 dark:text-emerald-400 bg-emerald-500/10 border-emerald-500/20',
    icon: <DoorOpen size={15} />
  },
  {
    type: 'WALL',
    labelKey: 'typeWall',
    accentClass: 'text-muted-foreground bg-muted border-border',
    icon: <Minus size={15} />
  },
  {
    type: 'AISLE_LABEL',
    labelKey: 'typeAisleLabel',
    accentClass: 'text-foreground bg-muted/70 border-border',
    icon: <Tag size={15} />
  }
];

export const FloorPlanPaletteAndInspector: React.FC<FloorPlanPaletteAndInspectorProps> = ({
  lang,
  selectedElement,
  unplacedShelves = [],
  gridCols,
  gridRows,
  onAddElement,
  onPlaceShelf,
  onUpdateElement,
  onRotateElement,
  onDuplicateElement,
  onDeleteElement
}) => {
  const tr = (key: string) => getTranslation(lang, `ui.warehouseFloorPlan.${key}`);

  return (
    <div className="w-full lg:w-72 shrink-0 space-y-4">
      {/* Unplaced Real Warehouse Shelves Synced from بطاقات الرفوف */}
      {unplacedShelves.length > 0 && (
        <div className="rounded-2xl bg-card border border-primary/30 p-4 shadow-xs space-y-2.5">
          <div className="flex items-center justify-between gap-2">
            <h5 className="text-xs font-extrabold text-primary m-0">{tr('unplacedShelvesTitle')}</h5>
            <span dir="ltr" className="px-2 py-0.5 rounded-full bg-primary/10 text-primary text-[10px] font-extrabold tabular-nums">
              {formatLatinNumber(unplacedShelves.length)}
            </span>
          </div>
          <p className="text-[11px] text-muted-foreground m-0">{tr('unplacedShelvesHint')}</p>
          <div className="space-y-1.5 max-h-48 overflow-y-auto">
            {unplacedShelves.map(shelf => (
              <button
                key={shelf.shelfId}
                type="button"
                draggable
                onDragStart={e => {
                  e.dataTransfer.setData('application/x-floor-shelf-id', shelf.shelfId);
                }}
                onClick={() => onPlaceShelf?.(shelf)}
                className="w-full p-2.5 rounded-xl border border-primary/20 bg-primary/5 hover:bg-primary/10 text-start flex items-center justify-between gap-2 transition-colors cursor-pointer"
              >
                <div className="min-w-0">
                  <div className="flex items-center gap-1.5">
                    {shelf.code && (
                      <span dir="ltr" className="px-1.5 py-0.5 rounded bg-primary text-primary-foreground text-[10px] font-extrabold tabular-nums">
                        {shelf.code}
                      </span>
                    )}
                    <span className="text-xs font-bold text-foreground truncate">
                      <bdi dir="auto">{shelf.name}</bdi>
                    </span>
                  </div>
                  {shelf.zone && (
                    <div className="text-[10px] text-muted-foreground truncate mt-0.5">
                      <bdi dir="auto">{shelf.zone}</bdi>
                    </div>
                  )}
                </div>
                <span dir="ltr" className="text-[10px] font-bold text-muted-foreground tabular-nums shrink-0">
                  {tr('unplacedShelfItems').replace('{count}', formatLatinNumber(shelf.itemCount))}
                </span>
              </button>
            ))}
          </div>
        </div>
      )}

      {/* Shape Palette */}
      <div className="rounded-2xl bg-card border border-border p-4 shadow-xs">
        <h5 className="text-xs font-extrabold text-foreground m-0">{tr('paletteTitle')}</h5>
        <p className="text-[11px] text-muted-foreground mt-0.5 mb-3">{tr('paletteHint')}</p>

        <div className="grid grid-cols-2 lg:grid-cols-1 gap-2">
          {PALETTE_ITEMS.map(item => (
            <button
              key={item.type}
              type="button"
              draggable
              onDragStart={e => {
                e.dataTransfer.setData('application/x-floor-element-type', item.type);
              }}
              onClick={() => onAddElement(item.type)}
              className="w-full p-2.5 rounded-xl border border-border bg-muted/40 hover:bg-muted text-start flex items-center gap-2.5 transition-colors cursor-pointer"
            >
              <span className={`w-8 h-8 rounded-lg border flex items-center justify-center shrink-0 ${item.accentClass}`}>
                {item.icon}
              </span>
              <span className="text-xs font-bold text-foreground truncate">{tr(item.labelKey)}</span>
            </button>
          ))}
        </div>
      </div>

      {/* Selected Element Inspector */}
      {selectedElement && (
        <div className="rounded-2xl bg-card border border-border p-4 shadow-xs space-y-3">
          <div className="flex items-center justify-between gap-2">
            <h5 className="text-xs font-extrabold text-foreground m-0">{tr('selectedElementTitle')}</h5>
            <span dir="ltr" className="text-[10px] font-bold text-muted-foreground tabular-nums">
              ({formatLatinNumber(selectedElement.posX)},{formatLatinNumber(selectedElement.posY)})
            </span>
          </div>

          <div>
            <label className="block text-[11px] font-bold text-muted-foreground mb-1">
              {tr('elementLabelField')}
            </label>
            <input
              type="text"
              value={selectedElement.label}
              onChange={e => onUpdateElement(selectedElement.id, { label: e.target.value })}
              className="w-full h-9 px-2.5 rounded-xl border border-input bg-muted/60 text-foreground text-xs focus:outline-none focus:ring-2 focus:ring-ring"
            />
          </div>

          <div className="grid grid-cols-2 gap-2">
            <div>
              <label className="block text-[11px] font-bold text-muted-foreground mb-1">
                {tr('elementCodeField')}
              </label>
              <input
                type="text"
                dir="ltr"
                value={selectedElement.code || ''}
                onChange={e => onUpdateElement(selectedElement.id, { code: e.target.value || null })}
                className="w-full h-9 px-2.5 rounded-xl border border-input bg-muted/60 text-foreground text-xs tracking-wide focus:outline-none focus:ring-2 focus:ring-ring"
              />
            </div>
            <div>
              <label className="block text-[11px] font-bold text-muted-foreground mb-1">
                {tr('elementZoneField')}
              </label>
              <input
                type="text"
                value={selectedElement.zoneName || ''}
                onChange={e => onUpdateElement(selectedElement.id, { zoneName: e.target.value || null })}
                className="w-full h-9 px-2.5 rounded-xl border border-input bg-muted/60 text-foreground text-xs focus:outline-none focus:ring-2 focus:ring-ring"
              />
            </div>
          </div>

          <div className="grid grid-cols-2 gap-2">
            <div>
              <label className="block text-[11px] font-bold text-muted-foreground mb-1">
                {tr('elementWidthField')}
              </label>
              <NumericDraftInput
                key={`${selectedElement.id}-width`}
                value={selectedElement.widthCells}
                min={1}
                max={Math.max(1, gridCols - selectedElement.posX)}
                onCommit={val => onUpdateElement(selectedElement.id, { widthCells: val })}
                onReject={() => toast.error(resolveFloorPlanError(lang, 'ERR_INVALID_GRID_BOUNDS'))}
                className="w-full h-9 px-2.5 rounded-xl border border-input bg-muted/60 text-foreground text-xs tabular-nums focus:outline-none focus:ring-2 focus:ring-ring"
              />
            </div>
            <div>
              <label className="block text-[11px] font-bold text-muted-foreground mb-1">
                {tr('elementHeightField')}
              </label>
              <NumericDraftInput
                key={`${selectedElement.id}-height`}
                value={selectedElement.heightCells}
                min={1}
                max={Math.max(1, gridRows - selectedElement.posY)}
                onCommit={val => onUpdateElement(selectedElement.id, { heightCells: val })}
                onReject={() => toast.error(resolveFloorPlanError(lang, 'ERR_INVALID_GRID_BOUNDS'))}
                className="w-full h-9 px-2.5 rounded-xl border border-input bg-muted/60 text-foreground text-xs tabular-nums focus:outline-none focus:ring-2 focus:ring-ring"
              />
            </div>
          </div>

          {isStorageElementType(selectedElement.elementType) && (
            <div>
              <label className="block text-[11px] font-bold text-muted-foreground mb-1">
                {tr('elementLevelsField')}
              </label>
              <NumericDraftInput
                key={`${selectedElement.id}-levels`}
                value={selectedElement.levelsCount}
                min={1}
                max={20}
                onCommit={val => onUpdateElement(selectedElement.id, { levelsCount: val })}
                onReject={() => toast.error(resolveFloorPlanError(lang, 'ERR_INVALID_GRID_BOUNDS'))}
                className="w-full h-9 px-2.5 rounded-xl border border-input bg-muted/60 text-foreground text-xs tabular-nums focus:outline-none focus:ring-2 focus:ring-ring"
              />
            </div>
          )}

          <div className="flex flex-wrap items-center gap-1.5 pt-2 border-t border-border">
            <button
              type="button"
              onClick={() => onRotateElement(selectedElement.id)}
              className="flex-1 h-8 px-2 rounded-lg bg-muted border border-border text-xs font-bold text-foreground inline-flex items-center justify-center gap-1 hover:bg-muted/70"
            >
              <RotateCw size={12} />
              <span>{tr('rotateBtn')}</span>
            </button>
            <button
              type="button"
              onClick={() => onDuplicateElement(selectedElement.id)}
              className="flex-1 h-8 px-2 rounded-lg bg-muted border border-border text-xs font-bold text-foreground inline-flex items-center justify-center gap-1 hover:bg-muted/70"
            >
              <Copy size={12} />
              <span>{tr('duplicateBtn')}</span>
            </button>
            <button
              type="button"
              disabled={selectedElement.totalPieces > 0}
              title={selectedElement.totalPieces > 0 ? tr('deleteBlockedTooltip') : undefined}
              onClick={() => onDeleteElement(selectedElement.id)}
              className={`h-8 px-2.5 rounded-lg border text-xs font-bold inline-flex items-center justify-center gap-1 ${
                selectedElement.totalPieces > 0
                  ? 'bg-muted/40 border-border text-muted-foreground/50 cursor-not-allowed'
                  : 'bg-rose-500/10 border-rose-500/20 text-rose-600 dark:text-rose-400 hover:bg-rose-500/15'
              }`}
            >
              <Trash2 size={12} />
              <span>{tr('deleteElementBtn')}</span>
            </button>
          </div>
        </div>
      )}
    </div>
  );
};
