import React from 'react';
import {
  AlertTriangle,
  Copy,
  Layers,
  MapPin,
  MonitorSmartphone,
  RotateCw,
  Trash2,
  Wrench
} from 'lucide-react';
import { getTranslation } from '../../../lib/i18n';
import { formatLatinNumber } from '../../../lib/formatters';
import {
  FloorPlanBinItem,
  FloorPlanElement,
  isStorageElementType,
  ResizeHandleDirection
} from './floorPlanTypes';

interface FloorPlanElementNodeProps {
  element: FloorPlanElement;
  cellPx: number;
  lang: 'ar' | 'en';
  isDesignMode: boolean;
  isSelected: boolean;
  isPanMode?: boolean;
  radarMatches: FloorPlanBinItem[];
  onSelect: (element: FloorPlanElement) => void;
  onStartMove: (e: React.PointerEvent, element: FloorPlanElement) => void;
  onStartResize: (e: React.PointerEvent, element: FloorPlanElement, handle: ResizeHandleDirection) => void;
  onRotate: (elementId: string) => void;
  onDuplicate: (elementId: string) => void;
  onDelete: (elementId: string) => void;
}

const RESIZE_HANDLES: {
  dir: ResizeHandleDirection;
  positionClass: string;
  isCorner: boolean;
}[] = [
  { dir: 'nw', positionClass: '-top-1.5 -left-1.5 cursor-nwse-resize', isCorner: true },
  { dir: 'n', positionClass: '-top-1.5 left-1/2 -translate-x-1/2 cursor-ns-resize', isCorner: false },
  { dir: 'ne', positionClass: '-top-1.5 -right-1.5 cursor-nesw-resize', isCorner: true },
  { dir: 'e', positionClass: 'top-1/2 -right-1.5 -translate-y-1/2 cursor-ew-resize', isCorner: false },
  { dir: 'se', positionClass: '-bottom-1.5 -right-1.5 cursor-nwse-resize', isCorner: true },
  { dir: 's', positionClass: '-bottom-1.5 left-1/2 -translate-x-1/2 cursor-ns-resize', isCorner: false },
  { dir: 'sw', positionClass: '-bottom-1.5 -left-1.5 cursor-nesw-resize', isCorner: true },
  { dir: 'w', positionClass: 'top-1/2 -left-1.5 -translate-y-1/2 cursor-ew-resize', isCorner: false }
];

export const FloorPlanElementNode: React.FC<FloorPlanElementNodeProps> = ({
  element,
  cellPx,
  lang,
  isDesignMode,
  isSelected,
  isPanMode = false,
  radarMatches,
  onSelect,
  onStartMove,
  onStartResize,
  onRotate,
  onDuplicate,
  onDelete
}) => {
  const tr = (key: string) => getTranslation(lang, `ui.warehouseFloorPlan.${key}`);
  const isStorage = isStorageElementType(element.elementType);
  const isOccupied = element.totalPieces > 0;
  const hasRadarHit = radarMatches.length > 0;
  const isNarrow = element.widthCells < 2 || element.heightCells < 2;

  const leftPx = element.posX * cellPx;
  const topPx = element.posY * cellPx;
  const widthPx = element.widthCells * cellPx;
  const heightPx = element.heightCells * cellPx;

  const shortBadge =
    element.code ||
    element.elementType.slice(0, 1) + '-' + formatLatinNumber(element.posX + 1);

  const getVisualClasses = () => {
    if (element.elementType === 'WALL') {
      return 'bg-slate-700 dark:bg-slate-500 border-slate-800 dark:border-slate-400 text-white rounded-md';
    }
    if (element.elementType === 'AISLE_LABEL') {
      return 'bg-card/85 border-dashed border-slate-400/70 text-slate-700 dark:text-slate-200 rounded-xl';
    }
    if (element.elementType === 'DOOR') {
      return 'bg-emerald-500/10 border-emerald-600/60 text-emerald-800 dark:text-emerald-300 rounded-xl';
    }
    if (element.elementType === 'WORKBENCH') {
      return 'bg-amber-500/15 border-amber-500/70 text-amber-900 dark:text-amber-200 rounded-xl';
    }
    if (element.elementType === 'SHOWCASE') {
      return 'bg-sky-500/10 border-sky-500/75 text-foreground rounded-xl';
    }
    if (element.hasLowStock || element.occupancyPercent >= 100) {
      return 'bg-amber-500/10 border-amber-500/70 text-foreground rounded-xl';
    }
    return 'bg-card border-primary/65 text-foreground rounded-xl';
  };

  const getInlinePattern = (): React.CSSProperties => {
    if (element.elementType === 'RACK') {
      return {
        backgroundImage:
          'repeating-linear-gradient(to bottom, transparent 0px, transparent 11px, rgba(79, 70, 229, 0.11) 11px, rgba(79, 70, 229, 0.11) 12px)'
      };
    }
    if (element.elementType === 'SHOWCASE') {
      return {
        backgroundImage:
          'repeating-linear-gradient(135deg, rgba(14, 165, 233, 0.10) 0px, rgba(14, 165, 233, 0.10) 6px, transparent 6px, transparent 14px)'
      };
    }
    return {};
  };

  const renderTypeIcon = (size = 13) => {
    if (element.elementType === 'SHOWCASE') {
      return <MonitorSmartphone size={size} className="text-sky-600 dark:text-sky-400 shrink-0" />;
    }
    if (element.elementType === 'WORKBENCH') {
      return <Wrench size={size} className="text-amber-600 dark:text-amber-400 shrink-0" />;
    }
    return <Layers size={size} className="text-primary shrink-0" />;
  };

  const tooltipSummary = isStorage
    ? `${element.label}${element.code ? ` (${element.code})` : ''} • ${tr('levelsTag').replace('{count}', formatLatinNumber(element.levelsCount))} • ${tr('piecesTag').replace('{count}', formatLatinNumber(element.totalPieces))}`
    : `${element.label}${element.code ? ` (${element.code})` : ''}`;

  return (
    <div
      title={tooltipSummary}
      style={{
        left: `${leftPx}px`,
        top: `${topPx}px`,
        width: `${widthPx}px`,
        height: `${heightPx}px`,
        ...getInlinePattern()
      }}
      onPointerDown={e => {
        if (isDesignMode && !isPanMode && e.button === 0) {
          onStartMove(e, element);
        }
      }}
      onClick={e => {
        if (isPanMode) return;
        e.stopPropagation();
        onSelect(element);
      }}
      className={`group absolute border-2 transition-shadow select-none flex flex-col justify-between p-1.5 overflow-visible ${getVisualClasses()} ${
        isPanMode
          ? 'cursor-grab'
          : isDesignMode
            ? 'cursor-grab active:cursor-grabbing'
            : isStorage
              ? 'cursor-pointer hover:shadow-md'
              : 'cursor-default'
      } ${isSelected ? 'ring-2 ring-primary ring-offset-1 ring-offset-background z-30 shadow-lg' : 'z-10'} ${
        hasRadarHit ? 'ring-4 ring-sky-500 animate-pulse z-30 shadow-xl' : ''
      }`}
    >
      {/* Floating Quick-Action Bar on Selection in Design Mode */}
      {isDesignMode && isSelected && (
        <div
          dir={lang === 'ar' ? 'rtl' : 'ltr'}
          onPointerDown={e => e.stopPropagation()}
          onClick={e => e.stopPropagation()}
          className="absolute -top-10 left-1/2 -translate-x-1/2 z-50 flex items-center gap-1 px-1.5 py-1 rounded-xl bg-popover border border-border shadow-xl whitespace-nowrap"
        >
          <button
            type="button"
            title={tr('rotateBtn')}
            onClick={() => onRotate(element.id)}
            className="h-7 px-2 rounded-lg text-[11px] font-bold text-foreground hover:bg-muted inline-flex items-center gap-1"
          >
            <RotateCw size={12} />
            <span>{tr('rotateBtn')}</span>
          </button>
          <button
            type="button"
            title={tr('duplicateBtn')}
            onClick={() => onDuplicate(element.id)}
            className="h-7 px-2 rounded-lg text-[11px] font-bold text-foreground hover:bg-muted inline-flex items-center gap-1"
          >
            <Copy size={12} />
            <span>{tr('duplicateBtn')}</span>
          </button>
          <button
            type="button"
            disabled={element.totalPieces > 0}
            title={element.totalPieces > 0 ? tr('deleteBlockedTooltip') : tr('deleteElementBtn')}
            onClick={() => onDelete(element.id)}
            className={`h-7 px-2 rounded-lg text-[11px] font-bold inline-flex items-center gap-1 ${
              element.totalPieces > 0
                ? 'text-muted-foreground/45 cursor-not-allowed'
                : 'text-rose-600 dark:text-rose-400 hover:bg-rose-500/10'
            }`}
          >
            <Trash2 size={12} />
            <span>{tr('deleteElementBtn')}</span>
          </button>
        </div>
      )}

      {/* Hover Floating Tooltip Pill for Narrow / Non-Labeled Blocks */}
      {!isSelected && !hasRadarHit && (isNarrow || element.elementType === 'WALL') && (
        <div
          dir={lang === 'ar' ? 'rtl' : 'ltr'}
          className="opacity-0 group-hover:opacity-100 transition-opacity pointer-events-none absolute -top-8 left-1/2 -translate-x-1/2 z-40 whitespace-nowrap px-2.5 py-1 rounded-full bg-slate-900 text-white text-[10px] font-bold shadow-lg"
        >
          <bdi dir="auto">{tooltipSummary}</bdi>
        </div>
      )}

      {/* Floating Radar Locator Pin */}
      {hasRadarHit && (
        <div
          dir={lang === 'ar' ? 'rtl' : 'ltr'}
          className="absolute -top-7 left-1/2 -translate-x-1/2 whitespace-nowrap px-2.5 py-0.5 rounded-full bg-sky-600 text-white text-[10px] font-bold shadow-md flex items-center gap-1 z-40 pointer-events-none"
        >
          <MapPin size={10} />
          <span>
            {radarMatches
              .slice(0, 2)
              .map(m =>
                tr('radarLevelBadge')
                  .replace('{level}', formatLatinNumber(m.levelNumber))
                  .replace('{qty}', formatLatinNumber(m.quantity))
              )
              .join(' | ')}
          </span>
        </div>
      )}

      {/* Element Body by Type */}
      {element.elementType === 'WALL' ? (
        <div className="w-full h-full" />
      ) : element.elementType === 'DOOR' ? (
        <div className="w-full h-full flex items-center justify-center gap-1.5 overflow-hidden px-1">
          <svg viewBox="0 0 40 40" className="w-6 h-6 shrink-0 opacity-90" aria-hidden="true">
            <path d="M 6 34 L 6 6" stroke="currentColor" strokeWidth="3.5" fill="none" strokeLinecap="round" />
            <path d="M 6 6 A 28 28 0 0 1 34 34" stroke="currentColor" strokeWidth="2.2" strokeDasharray="3 3" fill="none" />
            <path d="M 6 34 L 34 34" stroke="currentColor" strokeWidth="1.5" fill="none" />
          </svg>
          {element.widthCells >= 2 && (
            <span className="px-1.5 py-0.5 rounded-full bg-emerald-600 text-white text-[10px] font-extrabold shrink-0">
              {tr('doorEntranceBadge')}
            </span>
          )}
        </div>
      ) : element.elementType === 'AISLE_LABEL' ? (
        <div className="w-full h-full flex items-center justify-center overflow-hidden px-1.5" dir={lang === 'ar' ? 'rtl' : 'ltr'}>
          {isNarrow && element.widthCells < 2 ? (
            <span dir="ltr" className="text-[10px] font-extrabold">
              {shortBadge}
            </span>
          ) : (
            <span className="text-[11px] font-extrabold truncate text-center">
              <bdi dir="auto">{element.label}</bdi>
            </span>
          )}
        </div>
      ) : isNarrow ? (
        /* Narrow 1-cell block: clean centered Icon + Short Code Badge (no cut-off Arabic text) */
        <div className="w-full h-full flex flex-col items-center justify-center gap-0.5 overflow-hidden">
          {renderTypeIcon(13)}
          <span
            dir="ltr"
            className={`px-1 py-0 rounded text-[9px] font-extrabold tracking-tight leading-tight ${
              element.elementType === 'SHOWCASE'
                ? 'bg-sky-500/20 text-sky-800 dark:text-sky-200'
                : element.elementType === 'WORKBENCH'
                  ? 'bg-amber-500/20 text-amber-900 dark:text-amber-200'
                  : 'bg-primary/15 text-primary'
            }`}
          >
            {shortBadge}
          </span>
        </div>
      ) : (
        /* Wide/Multi-cell block (>= 2x2): [Code Badge] + Full Name + Levels Pill + Occupancy */
        <div className="w-full h-full flex flex-col justify-between min-w-0" dir={lang === 'ar' ? 'rtl' : 'ltr'}>
          <div className="flex items-center justify-between gap-1 min-w-0">
            <div className="flex items-center gap-1 min-w-0">
              {renderTypeIcon(12)}
              {element.code && (
                <span
                  dir="ltr"
                  className={`px-1.5 py-0.2 rounded text-[10px] font-extrabold tracking-wide shrink-0 ${
                    element.elementType === 'SHOWCASE'
                      ? 'bg-sky-500/20 text-sky-700 dark:text-sky-300'
                      : element.elementType === 'WORKBENCH'
                        ? 'bg-amber-500/20 text-amber-800 dark:text-amber-200'
                        : 'bg-primary/15 text-primary'
                  }`}
                >
                  {element.code}
                </span>
              )}
            </div>
            {element.hasLowStock && (
              <AlertTriangle size={11} className="text-amber-500 shrink-0" />
            )}
          </div>

          <div className="text-[11px] font-bold text-foreground truncate leading-tight text-start">
            <bdi dir="auto">{element.label}</bdi>
          </div>

          {isStorage ? (
            <div className="space-y-0.5">
              <div className="flex items-center justify-between gap-1 text-[9px] font-semibold text-muted-foreground tabular-nums">
                <span className="px-1.5 py-0 rounded-full bg-muted border border-border/70 text-[9px] font-bold">
                  {tr('levelsTag').replace('{count}', formatLatinNumber(element.levelsCount))}
                </span>
                <span dir="ltr">{formatLatinNumber(element.totalPieces)}</span>
              </div>
              <div className="w-full h-1.5 rounded-full bg-muted overflow-hidden">
                <div
                  className={`h-full rounded-full transition-all ${
                    element.hasLowStock || element.occupancyPercent >= 100
                      ? 'bg-amber-500'
                      : isOccupied
                        ? 'bg-emerald-500'
                        : 'bg-transparent'
                  }`}
                  style={{ width: `${Math.min(100, Math.max(0, element.occupancyPercent))}%` }}
                />
              </div>
            </div>
          ) : (
            <div className="h-1" />
          )}
        </div>
      )}

      {/* 8-Point Image-Style Resize Handles on Selected Element in Design Mode */}
      {isDesignMode && isSelected && !isPanMode &&
        RESIZE_HANDLES.map(handle => (
          <div
            key={handle.dir}
            role="presentation"
            onPointerDown={e => {
              if (e.button !== 0) return;
              e.stopPropagation();
              onStartResize(e, element, handle.dir);
            }}
            onClick={e => e.stopPropagation()}
            className={`absolute z-50 bg-white border-2 border-primary shadow-md transition-transform hover:scale-125 ${
              handle.isCorner ? 'w-3 h-3 rounded-full' : 'w-2.5 h-2.5 rounded-[3px]'
            } ${handle.positionClass}`}
          />
        ))}
    </div>
  );
};
