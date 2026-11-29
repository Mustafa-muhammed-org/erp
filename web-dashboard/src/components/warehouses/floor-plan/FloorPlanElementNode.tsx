import React from 'react';
import { AlertTriangle, MapPin } from 'lucide-react';
import { getTranslation } from '../../../lib/i18n';
import { formatLatinNumber } from '../../../lib/formatters';
import { FloorPlanBinItem, FloorPlanElement, isStorageElementType } from './floorPlanTypes';

interface FloorPlanElementNodeProps {
  element: FloorPlanElement;
  cellPx: number;
  lang: 'ar' | 'en';
  isDesignMode: boolean;
  isSelected: boolean;
  radarMatches: FloorPlanBinItem[];
  onSelect: (element: FloorPlanElement) => void;
  onStartMove: (e: React.PointerEvent, element: FloorPlanElement) => void;
  onStartResize: (e: React.PointerEvent, element: FloorPlanElement) => void;
}

export const FloorPlanElementNode: React.FC<FloorPlanElementNodeProps> = ({
  element,
  cellPx,
  lang,
  isDesignMode,
  isSelected,
  radarMatches,
  onSelect,
  onStartMove,
  onStartResize
}) => {
  const tr = (key: string) => getTranslation(lang, `ui.warehouseFloorPlan.${key}`);
  const isStorage = isStorageElementType(element.elementType);
  const isOccupied = element.totalPieces > 0;
  const hasRadarHit = radarMatches.length > 0;

  const leftPx = element.posX * cellPx;
  const topPx = element.posY * cellPx;
  const widthPx = element.widthCells * cellPx;
  const heightPx = element.heightCells * cellPx;

  const getVisualClasses = () => {
    if (element.elementType === 'WALL') {
      return 'bg-zinc-700/80 dark:bg-zinc-400/35 border-zinc-800/80 dark:border-zinc-400/50 text-white';
    }
    if (element.elementType === 'AISLE_LABEL') {
      return 'bg-muted/85 border-dashed border-border text-muted-foreground';
    }
    if (element.elementType === 'DOOR') {
      return 'bg-emerald-500/10 border-emerald-500/40 text-emerald-700 dark:text-emerald-300';
    }
    if (element.elementType === 'WORKBENCH') {
      return 'bg-amber-500/10 border-amber-500/40 text-amber-800 dark:text-amber-300';
    }
    if (element.elementType === 'SHOWCASE') {
      return isOccupied
        ? 'bg-sky-500/15 border-sky-500/60 text-foreground'
        : 'bg-sky-500/5 border-sky-400/50 text-foreground';
    }
    // RACK
    if (element.hasLowStock || element.occupancyPercent >= 100) {
      return 'bg-amber-500/10 border-amber-500/55 text-foreground';
    }
    if (isOccupied) {
      return 'bg-primary/10 border-primary/45 text-foreground';
    }
    return 'bg-card border-border text-foreground';
  };

  return (
    <div
      style={{
        left: `${leftPx}px`,
        top: `${topPx}px`,
        width: `${widthPx}px`,
        height: `${heightPx}px`
      }}
      onPointerDown={e => {
        if (isDesignMode) {
          onStartMove(e, element);
        }
      }}
      onClick={e => {
        e.stopPropagation();
        onSelect(element);
      }}
      className={`absolute rounded-xl border-2 transition-shadow select-none flex flex-col justify-between p-1.5 overflow-visible ${getVisualClasses()} ${
        isDesignMode ? 'cursor-grab active:cursor-grabbing' : isStorage ? 'cursor-pointer hover:shadow-md' : 'cursor-default'
      } ${isSelected ? 'ring-2 ring-primary ring-offset-1 ring-offset-background z-20 shadow-lg' : 'z-10'} ${
        hasRadarHit ? 'ring-4 ring-sky-500 animate-pulse z-30 shadow-xl' : ''
      }`}
    >
      {/* Floating Radar Locator Pin */}
      {hasRadarHit && (
        <div
          dir={lang === 'ar' ? 'rtl' : 'ltr'}
          className="absolute -top-7 start-1/2 -translate-x-1/2 whitespace-nowrap px-2 py-0.5 rounded-full bg-sky-600 text-white text-[10px] font-bold shadow-md flex items-center gap-1 z-40 pointer-events-none"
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

      {element.elementType === 'DOOR' ? (
        <div className="w-full h-full flex items-center justify-center gap-1 relative overflow-hidden">
          <svg viewBox="0 0 40 40" className="w-6 h-6 shrink-0 opacity-80" aria-hidden="true">
            <path d="M 6 34 L 6 6" stroke="currentColor" strokeWidth="3" fill="none" strokeLinecap="round" />
            <path d="M 6 6 A 28 28 0 0 1 34 34" stroke="currentColor" strokeWidth="2" strokeDasharray="3 3" fill="none" />
            <path d="M 6 34 L 34 34" stroke="currentColor" strokeWidth="1.5" fill="none" />
          </svg>
          {widthPx >= 64 && (
            <span className="text-[10px] font-bold truncate">
              <bdi dir="auto">{element.label}</bdi>
            </span>
          )}
        </div>
      ) : element.elementType === 'WALL' ? (
        <div className="w-full h-full flex items-center justify-center overflow-hidden">
          {widthPx >= 70 && heightPx >= 28 && (
            <span className="text-[9px] font-bold opacity-75 truncate">
              <bdi dir="auto">{element.label}</bdi>
            </span>
          )}
        </div>
      ) : element.elementType === 'AISLE_LABEL' ? (
        <div className="w-full h-full flex items-center justify-center overflow-hidden px-1">
          <span className="text-[11px] font-extrabold truncate text-center">
            <bdi dir="auto">{element.label}</bdi>
          </span>
        </div>
      ) : (
        <>
          {/* Top row: Code + Low stock indicator */}
          <div className="flex items-center justify-between gap-1 min-w-0">
            {element.code ? (
              <span
                dir="ltr"
                className={`px-1.5 py-0.2 rounded text-[10px] font-extrabold tracking-wide shrink-0 ${
                  element.elementType === 'SHOWCASE'
                    ? 'bg-sky-500/20 text-sky-700 dark:text-sky-300'
                    : 'bg-primary/15 text-primary'
                }`}
              >
                {element.code}
              </span>
            ) : (
              <span className="text-[10px] font-bold text-muted-foreground truncate">
                <bdi dir="auto">{element.label}</bdi>
              </span>
            )}
            {element.hasLowStock && (
              <AlertTriangle size={11} className="text-amber-500 shrink-0" />
            )}
          </div>

          {/* Label */}
          {element.code && heightPx >= 46 && (
            <div className="text-[10px] font-bold text-foreground truncate leading-tight">
              <bdi dir="auto">{element.label}</bdi>
            </div>
          )}

          {/* Footer: Levels & Occupancy Bar for RACK/SHOWCASE */}
          {isStorage && (
            <div className="space-y-0.5 mt-auto">
              {heightPx >= 52 && (
                <div className="flex items-center justify-between gap-1 text-[9px] font-semibold text-muted-foreground tabular-nums">
                  <span>{tr('levelsTag').replace('{count}', formatLatinNumber(element.levelsCount))}</span>
                  <span dir="ltr">{formatLatinNumber(element.totalPieces)}</span>
                </div>
              )}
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
          )}
        </>
      )}

      {/* Design Mode Corner Resize Handle */}
      {isDesignMode && (
        <div
          onPointerDown={e => {
            e.stopPropagation();
            onStartResize(e, element);
          }}
          className="absolute bottom-0 right-0 w-3.5 h-3.5 cursor-nwse-resize flex items-end justify-end p-0.5"
        >
          <span className="w-2 h-2 rounded-br bg-primary/80 block" />
        </div>
      )}
    </div>
  );
};
