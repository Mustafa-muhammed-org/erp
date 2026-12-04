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
} from '@/components/shared/icons';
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
  isPanMode?: boolean;
  radarMatches: FloorPlanBinItem[];
  onSelect: (element: FloorPlanElement) => void;
  onHoverChange?: (elementId: string | null) => void;
  onStartMove: (e: React.PointerEvent, element: FloorPlanElement) => void;
}

interface FloorPlanElementOverlayProps {
  element: FloorPlanElement;
  cellPx: number;
  gridCols: number;
  gridRows: number;
  lang: 'ar' | 'en';
  isDesignMode: boolean;
  isSelected: boolean;
  isHovered: boolean;
  isPanMode?: boolean;
  radarMatches: FloorPlanBinItem[];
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

function buildElementMeta(element: FloorPlanElement, lang: 'ar' | 'en') {
  const tr = (key: string) => getTranslation(lang, `ui.warehouseFloorPlan.${key}`);
  const isStorage = isStorageElementType(element.elementType);
  const shortBadge =
    element.code ||
    element.elementType.slice(0, 1) + '-' + formatLatinNumber(element.posX + 1);
  const tooltipSummary = isStorage
    ? `${element.label}${element.code ? ` (${element.code})` : ''} • ${tr('levelsTag').replace('{count}', formatLatinNumber(element.levelsCount))} • ${tr('piecesTag').replace('{count}', formatLatinNumber(element.totalPieces))}`
    : `${element.label}${element.code ? ` (${element.code})` : ''}`;

  const codeBadgeClass =
    element.elementType === 'SHOWCASE'
      ? 'bg-sky-500/20 text-sky-800 dark:text-sky-200'
      : element.elementType === 'WORKBENCH'
        ? 'bg-amber-500/20 text-amber-900 dark:text-amber-200'
        : 'bg-primary/15 text-primary';

  return { tr, isStorage, shortBadge, tooltipSummary, codeBadgeClass };
}

export const FloorPlanElementNode: React.FC<FloorPlanElementNodeProps> = ({
  element,
  cellPx,
  lang,
  isDesignMode,
  isPanMode = false,
  radarMatches,
  onSelect,
  onHoverChange,
  onStartMove
}) => {
  const { tr, isStorage, shortBadge, tooltipSummary, codeBadgeClass } = buildElementMeta(element, lang);
  const isOccupied = element.totalPieces > 0;
  const hasRadarHit = radarMatches.length > 0;

  const leftPx = element.posX * cellPx;
  const topPx = element.posY * cellPx;
  const widthPx = element.widthCells * cellPx;
  const heightPx = element.heightCells * cellPx;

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

  const isSingleRowHorizontal = element.heightCells === 1 && element.widthCells >= 2;
  const isSingleCellSquare = element.heightCells === 1 && element.widthCells === 1;
  const isNarrowVertical = element.widthCells === 1 && element.heightCells >= 2;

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
      onMouseEnter={() => onHoverChange?.(element.id)}
      onMouseLeave={() => onHoverChange?.(null)}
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
      className={`group absolute box-border border-2 transition-shadow select-none overflow-hidden ${getVisualClasses()} ${
        isPanMode
          ? 'cursor-grab'
          : isDesignMode
            ? 'cursor-grab active:cursor-grabbing'
            : isStorage
              ? 'cursor-pointer hover:shadow-md'
              : 'cursor-default'
      } ${hasRadarHit ? 'z-20 shadow-lg' : 'z-10'}`}
    >
      {element.elementType === 'WALL' ? (
        <div className="w-full h-full" />
      ) : element.elementType === 'DOOR' ? (
        <div className="w-full h-full flex items-center justify-center gap-1.5 overflow-hidden px-1">
          <svg viewBox="0 0 40 40" className="w-5 h-5 shrink-0 opacity-90" aria-hidden="true">
            <path d="M 6 34 L 6 6" stroke="currentColor" strokeWidth="3.5" fill="none" strokeLinecap="round" />
            <path d="M 6 6 A 28 28 0 0 1 34 34" stroke="currentColor" strokeWidth="2.2" strokeDasharray="3 3" fill="none" />
            <path d="M 6 34 L 34 34" stroke="currentColor" strokeWidth="1.5" fill="none" />
          </svg>
          {element.widthCells >= 2 && (
            <span className="px-1.5 py-0.5 rounded-full bg-emerald-600 text-white text-[10px] font-extrabold shrink-0 leading-none">
              {tr('doorEntranceBadge')}
            </span>
          )}
        </div>
      ) : element.elementType === 'AISLE_LABEL' ? (
        <div
          className="w-full h-full flex items-center justify-center overflow-hidden px-1.5"
          dir={lang === 'ar' ? 'rtl' : 'ltr'}
        >
          {isSingleCellSquare || (element.widthCells === 1 && element.heightCells >= 1) ? (
            <span dir="ltr" className="text-[10px] font-extrabold leading-none truncate">
              {shortBadge}
            </span>
          ) : (
            <span className="text-[11px] font-extrabold truncate text-center leading-none">
              <bdi dir="auto">{element.label}</bdi>
            </span>
          )}
        </div>
      ) : isSingleCellSquare ? (
        <div className="w-full h-full flex items-center justify-center overflow-hidden px-0.5">
          {heightPx >= 36 && widthPx >= 36 && element.code ? (
            <div className="flex flex-col items-center justify-center gap-0.5 overflow-hidden max-w-full">
              {renderTypeIcon(11)}
              <span dir="ltr" className={`px-1 rounded text-[9px] font-extrabold leading-none truncate max-w-full ${codeBadgeClass}`}>
                {shortBadge}
              </span>
            </div>
          ) : element.code ? (
            <span dir="ltr" className={`px-1 rounded text-[9px] font-extrabold leading-none truncate max-w-full ${codeBadgeClass}`}>
              {shortBadge}
            </span>
          ) : (
            renderTypeIcon(13)
          )}
        </div>
      ) : isSingleRowHorizontal ? (
        /* Single horizontal compact row for heightCells === 1 & widthCells >= 2 (adapts cleanly to zoomed-out widthPx) */
        <div
          dir={lang === 'ar' ? 'rtl' : 'ltr'}
          className={`w-full h-full flex items-center min-w-0 overflow-hidden ${
            widthPx < 76 ? 'justify-center px-0.5 gap-1' : 'px-1.5 gap-1.5'
          }`}
        >
          {widthPx >= 64 && renderTypeIcon(12)}
          {element.code ? (
            <span
              dir="ltr"
              className={`px-1 py-0.5 rounded text-[10px] font-extrabold leading-none truncate max-w-full ${
                widthPx >= 105 ? 'shrink-0' : ''
              } ${codeBadgeClass}`}
            >
              {element.code}
            </span>
          ) : (
            <span className="text-[10px] font-bold text-foreground truncate min-w-0 flex-1 leading-none text-center">
              <bdi dir="auto">{element.label}</bdi>
            </span>
          )}
          {element.code && widthPx >= 105 && (
            <span className="text-[11px] font-bold text-foreground truncate min-w-0 flex-1 leading-none text-start">
              <bdi dir="auto">{element.label}</bdi>
            </span>
          )}
          {isStorage && element.widthCells >= 4 && widthPx >= 155 && (
            <span className="px-1.5 py-0.5 rounded-full bg-muted border border-border/70 text-[9px] font-bold text-muted-foreground shrink-0 leading-none tabular-nums">
              {tr('levelsTag').replace('{count}', formatLatinNumber(element.levelsCount))}
            </span>
          )}
        </div>
      ) : isNarrowVertical ? (
        /* Narrow 1-col vertical strip */
        <div className="w-full h-full flex flex-col items-center justify-center gap-1 overflow-hidden p-0.5">
          {heightPx >= 42 && renderTypeIcon(12)}
          <span
            dir="ltr"
            className={`px-1 py-0.5 rounded text-[9px] font-extrabold tracking-tight leading-none max-w-full truncate ${codeBadgeClass}`}
          >
            {shortBadge}
          </span>
        </div>
      ) : (
        /* Multi-cell (>= 2x2): clean Header row + Label row + optional bottom occupancy footer */
        <div
          className="w-full h-full flex flex-col justify-between p-1.5 min-w-0 overflow-hidden"
          dir={lang === 'ar' ? 'rtl' : 'ltr'}
        >
          <div className="flex items-center justify-between gap-1 min-w-0 shrink-0">
            <div className="flex items-center gap-1 min-w-0">
              {widthPx >= 56 && renderTypeIcon(12)}
              {element.code && (
                <span
                  dir="ltr"
                  className={`px-1 py-0.5 rounded text-[10px] font-extrabold tracking-wide leading-none truncate max-w-full ${codeBadgeClass}`}
                >
                  {element.code}
                </span>
              )}
            </div>
            {element.hasLowStock && widthPx >= 56 && (
              <AlertTriangle size={11} className="text-amber-500 shrink-0" />
            )}
          </div>

          <div className="text-[11px] font-bold text-foreground truncate leading-tight text-start min-w-0">
            <bdi dir="auto">{element.label}</bdi>
          </div>

          {isStorage && heightPx >= 56 ? (
            <div className="space-y-0.5 shrink-0">
              <div className="flex items-center justify-between gap-1 text-[9px] font-semibold text-muted-foreground tabular-nums">
                <span className="px-1.5 py-0.5 rounded-full bg-muted border border-border/70 text-[9px] font-bold leading-none">
                  {tr('levelsTag').replace('{count}', formatLatinNumber(element.levelsCount))}
                </span>
                <span dir="ltr">{formatLatinNumber(element.totalPieces)}</span>
              </div>
              <div className="w-full h-1 rounded-full bg-muted overflow-hidden">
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
          ) : null}
        </div>
      )}
    </div>
  );
};

export const FloorPlanElementOverlay: React.FC<FloorPlanElementOverlayProps> = ({
  element,
  cellPx,
  gridCols,
  gridRows,
  lang,
  isDesignMode,
  isSelected,
  isHovered,
  isPanMode = false,
  radarMatches,
  onStartResize,
  onRotate,
  onDuplicate,
  onDelete
}) => {
  const { tr, tooltipSummary } = buildElementMeta(element, lang);
  const hasRadarHit = radarMatches.length > 0;
  const isCompactElement = element.widthCells < 2 || element.heightCells < 2 || element.elementType === 'WALL';

  const leftPx = element.posX * cellPx;
  const topPx = element.posY * cellPx;
  const widthPx = element.widthCells * cellPx;
  const heightPx = element.heightCells * cellPx;

  if (!isSelected && !hasRadarHit && !(isHovered && isCompactElement)) {
    return null;
  }

  const totalFloorW = gridCols * cellPx;
  const totalFloorH = gridRows * cellPx;
  const centerX = leftPx + widthPx / 2;

  const horizontalAlignClass =
    centerX < 150
      ? 'left-0'
      : totalFloorW - centerX < 150
        ? 'right-0'
        : 'left-1/2 -translate-x-1/2';

  const placeActionBarBelow = topPx < 48 && topPx + heightPx + 48 <= totalFloorH;
  const placePillBelow = topPx < 36 && topPx + heightPx + 36 <= totalFloorH;

  return (
    <div
      style={{
        left: `${leftPx}px`,
        top: `${topPx}px`,
        width: `${widthPx}px`,
        height: `${heightPx}px`
      }}
      className={`pointer-events-none absolute rounded-xl ${
        isSelected ? 'ring-2 ring-primary ring-offset-1 ring-offset-background z-40 shadow-lg' : ''
      } ${hasRadarHit ? 'ring-4 ring-sky-500 animate-pulse z-30 shadow-xl' : ''}`}
    >
      {/* Floating Quick-Action Bar on Selection in Design Mode */}
      {isDesignMode && isSelected && !isPanMode && (
        <div
          dir={lang === 'ar' ? 'rtl' : 'ltr'}
          onPointerDown={e => e.stopPropagation()}
          onClick={e => e.stopPropagation()}
          className={`pointer-events-auto absolute z-[60] flex items-center gap-1 px-1.5 py-1 rounded-xl bg-popover border border-border shadow-xl whitespace-nowrap ${horizontalAlignClass} ${
            placeActionBarBelow ? '-bottom-11' : '-top-10'
          }`}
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

      {/* Unclipped Hover Floating Tooltip Pill for Compact Elements */}
      {!isSelected && !hasRadarHit && isHovered && isCompactElement && (
        <div
          dir={lang === 'ar' ? 'rtl' : 'ltr'}
          className={`pointer-events-none absolute z-40 whitespace-nowrap px-2.5 py-1 rounded-full bg-slate-900 text-white text-[10px] font-bold shadow-lg ${horizontalAlignClass} ${
            placePillBelow ? '-bottom-8' : '-top-8'
          }`}
        >
          <bdi dir="auto">{tooltipSummary}</bdi>
        </div>
      )}

      {/* Floating Radar Locator Pin */}
      {hasRadarHit && (
        <div
          dir={lang === 'ar' ? 'rtl' : 'ltr'}
          className={`pointer-events-none absolute whitespace-nowrap px-2.5 py-0.5 rounded-full bg-sky-600 text-white text-[10px] font-bold shadow-md flex items-center gap-1 z-40 ${horizontalAlignClass} ${
            placePillBelow ? '-bottom-7' : '-top-7'
          }`}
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

      {/* 8-Point Image-Style Resize Handles */}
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
            className={`pointer-events-auto absolute z-50 bg-white border-2 border-primary shadow-md transition-transform hover:scale-125 ${
              handle.isCorner ? 'w-3 h-3 rounded-full' : 'w-2.5 h-2.5 rounded-[3px]'
            } ${handle.positionClass}`}
          />
        ))}
    </div>
  );
};
