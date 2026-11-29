import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import {
  AlertTriangle,
  ChevronDown,
  Compass,
  Eye,
  LayoutTemplate,
  PencilRuler,
  RefreshCw,
  Ruler,
  Save,
  Search,
  Undo2,
  X,
  ZoomIn
} from 'lucide-react';
import { toast } from 'sonner';
import { Warehouse as WarehouseType } from '../../../types/warehouse';
import { getStoredJwtToken } from '../../../lib/api-client';
import { getTranslation } from '../../../lib/i18n';
import { formatLatinNumber } from '../../../lib/formatters';
import PrintBarcodeLabelsModal from '../../modals/PrintBarcodeLabelsModal';
import { FloorPlanElementNode } from './FloorPlanElementNode';
import { FloorPlanPaletteAndInspector } from './FloorPlanPaletteAndInspector';
import { RackLevelsDrawer } from './RackLevelsDrawer';
import { buildFloorPlanPreset, FloorPlanPresetId } from './floorPlanPresets';
import {
  ApiEnvelope,
  boxesOverlap,
  createClientUuid,
  ElementLevelsDetail,
  findFreeGridPosition,
  FloorElementType,
  FloorPlanBinItem,
  FloorPlanElement,
  FloorPlanLayoutSettings,
  isStorageElementType,
  resolveFloorPlanError,
  WarehouseFloorPlanData
} from './floorPlanTypes';

interface WarehouseFloorPlanViewProps {
  warehouse: WarehouseType;
  lang: 'ar' | 'en';
}

type ZoomLevel = 0.75 | 1 | 1.25;

interface DragInteractionState {
  kind: 'move' | 'resize';
  elementId: string;
  startClientX: number;
  startClientY: number;
  originPosX: number;
  originPosY: number;
  originWidth: number;
  originHeight: number;
}

const DEFAULT_LAYOUT: FloorPlanLayoutSettings = {
  gridCols: 24,
  gridRows: 16,
  cellSizeMeters: 0.5,
  updatedAt: ''
};

const DEFAULT_DIMENSIONS: Record<
  FloorElementType,
  { w: number; h: number; levels: number; prefix: string; labelKey: string }
> = {
  RACK: { w: 3, h: 2, levels: 4, prefix: 'A', labelKey: 'typeRack' },
  SHOWCASE: { w: 3, h: 2, levels: 1, prefix: 'S', labelKey: 'typeShowcase' },
  WORKBENCH: { w: 3, h: 2, levels: 1, prefix: 'W', labelKey: 'typeWorkbench' },
  DOOR: { w: 3, h: 1, levels: 1, prefix: 'D', labelKey: 'typeDoor' },
  WALL: { w: 4, h: 1, levels: 1, prefix: '', labelKey: 'typeWall' },
  AISLE_LABEL: { w: 4, h: 1, levels: 1, prefix: '', labelKey: 'typeAisleLabel' }
};

const BASE_CELL_PX = 42;

export const WarehouseFloorPlanView: React.FC<WarehouseFloorPlanViewProps> = ({
  warehouse,
  lang
}) => {
  const tr = useCallback((key: string) => getTranslation(lang, `ui.warehouseFloorPlan.${key}`), [lang]);

  const [floorData, setFloorData] = useState<WarehouseFloorPlanData | null>(null);
  const [draftLayout, setDraftLayout] = useState<FloorPlanLayoutSettings>(DEFAULT_LAYOUT);
  const [draftElements, setDraftElements] = useState<FloorPlanElement[]>([]);
  const [hasUnsavedChanges, setHasUnsavedChanges] = useState<boolean>(false);

  const [isLoading, setIsLoading] = useState<boolean>(false);
  const [isSavingLayout, setIsSavingLayout] = useState<boolean>(false);
  const [loadError, setLoadError] = useState<string>('');

  const [isDesignMode, setIsDesignMode] = useState<boolean>(false);
  const [zoom, setZoom] = useState<ZoomLevel>(1);
  const [radarQuery, setRadarQuery] = useState<string>('');
  const [selectedElementId, setSelectedElementId] = useState<string | null>(null);
  const [isRoomPopoverOpen, setIsRoomPopoverOpen] = useState<boolean>(false);
  const [isPresetMenuOpen, setIsPresetMenuOpen] = useState<boolean>(false);

  const [activeLevelsDetail, setActiveLevelsDetail] = useState<ElementLevelsDetail | null>(null);
  const [isLoadingLevels, setIsLoadingLevels] = useState<boolean>(false);
  const [isMutatingStock, setIsMutatingStock] = useState<boolean>(false);

  const [isQuickAssignOpen, setIsQuickAssignOpen] = useState<boolean>(false);
  const [quickProductId, setQuickProductId] = useState<string>('');
  const [quickTargetElementId, setQuickTargetElementId] = useState<string>('');
  const [quickTargetLevel, setQuickTargetLevel] = useState<number>(1);
  const [quickQty, setQuickQty] = useState<string>('1');

  const [printLevelsDetail, setPrintLevelsDetail] = useState<ElementLevelsDetail | null>(null);
  const [dragState, setDragState] = useState<DragInteractionState | null>(null);

  const canvasRef = useRef<HTMLDivElement | null>(null);
  const cellPx = Math.round(BASE_CELL_PX * zoom);

  const authHeaders = useCallback(() => {
    const token = getStoredJwtToken();
    return {
      'Content-Type': 'application/json',
      ...(token ? { Authorization: `Bearer ${token}` } : {})
    };
  }, []);

  const fetchFloorPlan = useCallback(async () => {
    if (!warehouse?.id) return;
    setIsLoading(true);
    setLoadError('');
    try {
      const res = await fetch(
        `/api/warehouses/${encodeURIComponent(warehouse.id)}/floor-plan`,
        {
          method: 'GET',
          headers: authHeaders()
        }
      );
      const body: ApiEnvelope<WarehouseFloorPlanData> | null = await res.json().catch(() => null);
      if (!res.ok || !body?.success || !body.data) {
        setLoadError(resolveFloorPlanError(lang, body?.errorCode));
        return;
      }
      setFloorData(body.data);
      setDraftLayout(body.data.layout);
      setDraftElements(body.data.elements);
      setHasUnsavedChanges(false);
    } catch {
      setLoadError(resolveFloorPlanError(lang, 'ERR_NETWORK'));
    } finally {
      setIsLoading(false);
    }
  }, [warehouse?.id, authHeaders, lang]);

  useEffect(() => {
    void fetchFloorPlan();
  }, [fetchFloorPlan]);

  useEffect(() => {
    if (!isRoomPopoverOpen && !isPresetMenuOpen) return;
    const closePopovers = () => {
      setIsRoomPopoverOpen(false);
      setIsPresetMenuOpen(false);
    };
    const handleKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') closePopovers();
    };
    window.addEventListener('click', closePopovers);
    window.addEventListener('keydown', handleKey);
    return () => {
      window.removeEventListener('click', closePopovers);
      window.removeEventListener('keydown', handleKey);
    };
  }, [isRoomPopoverOpen, isPresetMenuOpen]);

  const fetchElementLevels = useCallback(
    async (elementId: string) => {
      setIsLoadingLevels(true);
      try {
        const res = await fetch(`/api/warehouses/elements/${encodeURIComponent(elementId)}/levels`, {
          method: 'GET',
          headers: authHeaders()
        });
        const body: ApiEnvelope<ElementLevelsDetail> | null = await res.json().catch(() => null);
        if (!res.ok || !body?.success || !body.data) {
          toast.error(resolveFloorPlanError(lang, body?.errorCode));
          return;
        }
        setActiveLevelsDetail(body.data);
      } catch {
        toast.error(resolveFloorPlanError(lang, 'ERR_NETWORK'));
      } finally {
        setIsLoadingLevels(false);
      }
    },
    [authHeaders, lang]
  );

  useEffect(() => {
    if (!dragState) return;

    const handlePointerMove = (e: PointerEvent) => {
      const deltaCols = Math.round((e.clientX - dragState.startClientX) / cellPx);
      const deltaRows = Math.round((e.clientY - dragState.startClientY) / cellPx);

      setDraftElements(prev =>
        prev.map(el => {
          if (el.id !== dragState.elementId) return el;
          const others = prev.filter(o => o.id !== el.id);

          if (dragState.kind === 'move') {
            const nextX = Math.max(0, Math.min(draftLayout.gridCols - el.widthCells, dragState.originPosX + deltaCols));
            const nextY = Math.max(0, Math.min(draftLayout.gridRows - el.heightCells, dragState.originPosY + deltaRows));
            const candidate = { ...el, posX: nextX, posY: nextY };
            if (others.some(o => boxesOverlap(candidate, o))) return el;
            return candidate;
          }

          const maxW = Math.max(1, draftLayout.gridCols - el.posX);
          const maxH = Math.max(1, draftLayout.gridRows - el.posY);
          const nextW = Math.max(1, Math.min(maxW, dragState.originWidth + deltaCols));
          const nextH = Math.max(1, Math.min(maxH, dragState.originHeight + deltaRows));
          const candidate = { ...el, widthCells: nextW, heightCells: nextH };
          if (others.some(o => boxesOverlap(candidate, o))) return el;
          return candidate;
        })
      );
      setHasUnsavedChanges(true);
    };

    const handlePointerUp = () => setDragState(null);

    window.addEventListener('pointermove', handlePointerMove);
    window.addEventListener('pointerup', handlePointerUp);
    return () => {
      window.removeEventListener('pointermove', handlePointerMove);
      window.removeEventListener('pointerup', handlePointerUp);
    };
  }, [dragState, cellPx, draftLayout.gridCols, draftLayout.gridRows]);

  useEffect(() => {
    if (!isQuickAssignOpen) return;
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setIsQuickAssignOpen(false);
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [isQuickAssignOpen]);

  const selectedElement = useMemo(
    () => draftElements.find(el => el.id === selectedElementId) || null,
    [draftElements, selectedElementId]
  );

  const storageElements = useMemo(
    () => draftElements.filter(el => isStorageElementType(el.elementType)),
    [draftElements]
  );

  const radarMatchesByElement = useMemo(() => {
    const q = radarQuery.trim().toLowerCase();
    const map = new Map<string, FloorPlanBinItem[]>();
    if (!q) return map;

    draftElements.forEach(el => {
      const matched = el.items.filter(
        it =>
          it.name.toLowerCase().includes(q) ||
          it.sku.toLowerCase().includes(q) ||
          (it.barcode && it.barcode.toLowerCase().includes(q))
      );
      if (matched.length > 0) {
        map.set(el.id, matched);
      }
    });
    return map;
  }, [draftElements, radarQuery]);

  const buildNewElement = (type: FloorElementType, posX: number, posY: number): FloorPlanElement => {
    const spec = DEFAULT_DIMENSIONS[type];
    const nextSeq = draftElements.filter(e => e.elementType === type).length + 1;
    const code = spec.prefix ? `${spec.prefix}-${String(nextSeq).padStart(2, '0')}` : null;
    return {
      id: createClientUuid(),
      elementType: type,
      code,
      label: `${tr(spec.labelKey)} ${formatLatinNumber(nextSeq)}`,
      zoneName: null,
      posX,
      posY,
      widthCells: Math.min(spec.w, draftLayout.gridCols - posX),
      heightCells: Math.min(spec.h, draftLayout.gridRows - posY),
      rotation: 0,
      levelsCount: spec.levels,
      totalItems: 0,
      totalPieces: 0,
      occupancyPercent: 0,
      hasLowStock: false,
      items: []
    };
  };

  const handleAddElementAt = (type: FloorElementType, preferredX?: number, preferredY?: number) => {
    const spec = DEFAULT_DIMENSIONS[type];
    let pos: { posX: number; posY: number } | null = null;

    if (typeof preferredX === 'number' && typeof preferredY === 'number') {
      const x = Math.max(0, Math.min(draftLayout.gridCols - spec.w, preferredX));
      const y = Math.max(0, Math.min(draftLayout.gridRows - spec.h, preferredY));
      const candidate = { posX: x, posY: y, widthCells: spec.w, heightCells: spec.h };
      if (!draftElements.some(o => boxesOverlap(candidate, o))) {
        pos = { posX: x, posY: y };
      }
    }

    if (!pos) {
      pos = findFreeGridPosition(spec.w, spec.h, draftLayout.gridCols, draftLayout.gridRows, draftElements);
    }

    if (!pos) {
      toast.error(resolveFloorPlanError(lang, 'ERR_LAYOUT_COLLISION'));
      return;
    }

    const created = buildNewElement(type, pos.posX, pos.posY);
    setDraftElements(prev => [...prev, created]);
    setSelectedElementId(created.id);
    setHasUnsavedChanges(true);
  };

  const handleUpdateElement = (elementId: string, patch: Partial<FloorPlanElement>) => {
    setDraftElements(prev => {
      const current = prev.find(e => e.id === elementId);
      if (!current) return prev;
      const next = { ...current, ...patch };
      const others = prev.filter(e => e.id !== elementId);
      if (
        next.posX + next.widthCells > draftLayout.gridCols ||
        next.posY + next.heightCells > draftLayout.gridRows
      ) {
        toast.error(resolveFloorPlanError(lang, 'ERR_INVALID_GRID_BOUNDS'));
        return prev;
      }
      if (others.some(o => boxesOverlap(next, o))) {
        toast.error(resolveFloorPlanError(lang, 'ERR_LAYOUT_COLLISION'));
        return prev;
      }
      setHasUnsavedChanges(true);
      return prev.map(e => (e.id === elementId ? next : e));
    });
  };

  const handleRotateElement = (elementId: string) => {
    const target = draftElements.find(e => e.id === elementId);
    if (!target) return;
    handleUpdateElement(elementId, {
      widthCells: target.heightCells,
      heightCells: target.widthCells,
      rotation: target.rotation === 0 ? 90 : 0
    });
  };

  const handleDuplicateElement = (elementId: string) => {
    const source = draftElements.find(e => e.id === elementId);
    if (!source) return;
    const pos = findFreeGridPosition(
      source.widthCells,
      source.heightCells,
      draftLayout.gridCols,
      draftLayout.gridRows,
      draftElements
    );
    if (!pos) {
      toast.error(resolveFloorPlanError(lang, 'ERR_LAYOUT_COLLISION'));
      return;
    }
    const copyNum = draftElements.length + 1;
    const duplicated: FloorPlanElement = {
      ...source,
      id: createClientUuid(),
      code: source.code ? `${source.code}-${formatLatinNumber(copyNum)}` : null,
      posX: pos.posX,
      posY: pos.posY,
      totalItems: 0,
      totalPieces: 0,
      occupancyPercent: 0,
      hasLowStock: false,
      items: []
    };
    setDraftElements(prev => [...prev, duplicated]);
    setSelectedElementId(duplicated.id);
    setHasUnsavedChanges(true);
  };

  const handleDeleteElement = (elementId: string) => {
    const target = draftElements.find(e => e.id === elementId);
    if (!target) return;
    if (target.totalPieces > 0) {
      toast.error(resolveFloorPlanError(lang, 'ERR_RACK_NOT_EMPTY'));
      return;
    }
    setDraftElements(prev => prev.filter(e => e.id !== elementId));
    if (selectedElementId === elementId) setSelectedElementId(null);
    setHasUnsavedChanges(true);
  };

  const handleApplyPreset = (presetId: FloorPlanPresetId) => {
    setIsPresetMenuOpen(false);
    if (draftElements.some(el => el.totalPieces > 0)) {
      toast.error(resolveFloorPlanError(lang, 'ERR_RACK_NOT_EMPTY'));
      return;
    }

    const preset = buildFloorPlanPreset(presetId, lang);
    setDraftLayout(prev => ({
      ...prev,
      gridCols: preset.gridCols,
      gridRows: preset.gridRows,
      cellSizeMeters: preset.cellSizeMeters
    }));
    setDraftElements(preset.elements);
    setSelectedElementId(null);
    setHasUnsavedChanges(true);
    toast.success(tr('presetAppliedSuccess'));
  };

  const handleSaveFloorPlan = async () => {
    if (isSavingLayout) return;
    setIsSavingLayout(true);
    try {
      const payload = {
        gridCols: draftLayout.gridCols,
        gridRows: draftLayout.gridRows,
        cellSizeMeters: draftLayout.cellSizeMeters,
        elements: draftElements.map(el => ({
          id: el.id,
          elementType: el.elementType,
          code: el.code,
          label: el.label,
          zoneName: el.zoneName,
          posX: el.posX,
          posY: el.posY,
          widthCells: el.widthCells,
          heightCells: el.heightCells,
          rotation: el.rotation,
          levelsCount: el.levelsCount
        }))
      };

      const res = await fetch(`/api/warehouses/${encodeURIComponent(warehouse.id)}/floor-plan`, {
        method: 'PUT',
        headers: authHeaders(),
        body: JSON.stringify(payload)
      });
      const body: ApiEnvelope<WarehouseFloorPlanData> | null = await res.json().catch(() => null);
      if (!res.ok || !body?.success || !body.data) {
        toast.error(resolveFloorPlanError(lang, body?.errorCode));
        return;
      }
      setFloorData(body.data);
      setDraftLayout(body.data.layout);
      setDraftElements(body.data.elements);
      setHasUnsavedChanges(false);
      toast.success(tr('layoutSavedSuccess'));
    } catch {
      toast.error(resolveFloorPlanError(lang, 'ERR_NETWORK'));
    } finally {
      setIsSavingLayout(false);
    }
  };

  const handleDiscardChanges = () => {
    if (!floorData) return;
    setDraftLayout(floorData.layout);
    setDraftElements(floorData.elements);
    setHasUnsavedChanges(false);
    setSelectedElementId(null);
  };

  const handleMoveOrAssignStock = async (payload: {
    productId: string;
    quantity: number;
    sourceElementId: string | null;
    sourceLevelNumber: number | null;
    targetElementId: string | null;
    targetLevelNumber: number | null;
  }): Promise<boolean> => {
    const targetWarehouseId = floorData?.warehouseId || warehouse.id;
    setIsMutatingStock(true);
    try {
      const res = await fetch('/api/warehouses/elements/move-stock', {
        method: 'POST',
        headers: authHeaders(),
        body: JSON.stringify({
          warehouseId: targetWarehouseId,
          ...payload
        })
      });
      const body: ApiEnvelope<unknown> | null = await res.json().catch(() => null);
      if (!res.ok || !body?.success) {
        toast.error(resolveFloorPlanError(lang, body?.errorCode));
        return false;
      }

      toast.success(payload.targetElementId ? tr('moveSuccessToast') : tr('unassignSuccessToast'));
      await fetchFloorPlan();
      if (activeLevelsDetail) {
        await fetchElementLevels(activeLevelsDetail.elementId);
      }
      return true;
    } catch {
      toast.error(resolveFloorPlanError(lang, 'ERR_NETWORK'));
      return false;
    } finally {
      setIsMutatingStock(false);
    }
  };

  const openQuickAssign = () => {
    const unassigned = floorData?.unassignedItems || [];
    const firstProd = unassigned[0];
    const firstRack = storageElements[0];
    setQuickProductId(firstProd?.productId || '');
    setQuickQty(firstProd ? String(firstProd.unassignedQuantity) : '1');
    setQuickTargetElementId(firstRack?.id || '');
    setQuickTargetLevel(1);
    setIsQuickAssignOpen(true);
  };

  const handleQuickAssignSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    const qty = Number(quickQty);
    if (!quickProductId || !quickTargetElementId || !Number.isInteger(qty) || qty <= 0) return;
    const ok = await handleMoveOrAssignStock({
      productId: quickProductId,
      quantity: qty,
      sourceElementId: null,
      sourceLevelNumber: null,
      targetElementId: quickTargetElementId,
      targetLevelNumber: quickTargetLevel
    });
    if (ok) {
      setIsQuickAssignOpen(false);
    }
  };

  const unassignedItems = floorData?.unassignedItems || [];
  const selectedQuickProduct = unassignedItems.find(p => p.productId === quickProductId) || null;
  const selectedQuickTarget = storageElements.find(el => el.id === quickTargetElementId) || null;
  const warehouseDisplayName = lang === 'ar' ? warehouse.nameAr : (warehouse.nameEn || warehouse.nameAr);

  const roomWidthMeters = formatLatinNumber(Number((draftLayout.gridCols * draftLayout.cellSizeMeters).toFixed(1)));
  const roomHeightMeters = formatLatinNumber(Number((draftLayout.gridRows * draftLayout.cellSizeMeters).toFixed(1)));
  const roomSizeSummary = tr('roomDimensionsSize')
    .replace('{width}', roomWidthMeters)
    .replace('{height}', roomHeightMeters);

  const presetOptions: { id: FloorPlanPresetId; labelKey: string }[] = [
    { id: 'mobile_shop', labelKey: 'presetMobileShop' },
    { id: 'supermarket', labelKey: 'presetSupermarket' },
    { id: 'warehouse_corridors', labelKey: 'presetWarehouseCorridors' }
  ];

  return (
    <div className="bg-card border border-border rounded-2xl p-6 mt-6 shadow-xs space-y-5">
      {/* Header & Mode Switcher */}
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h4 className="text-lg font-extrabold text-foreground m-0 flex items-center gap-2">
            <Compass size={19} className="text-primary" />
            <span>
              {tr('title')} <bdi dir="auto">{warehouseDisplayName}</bdi>
            </span>
          </h4>
          <p className="text-xs text-muted-foreground mt-1 m-0">{tr('subtitle')}</p>
        </div>

        <div className="inline-flex items-center p-1 rounded-xl bg-muted border border-border">
          <button
            type="button"
            onClick={() => setIsDesignMode(false)}
            className={`h-8 px-3 rounded-lg text-xs font-bold inline-flex items-center gap-1.5 transition-colors ${
              !isDesignMode ? 'bg-card text-primary shadow-xs' : 'text-muted-foreground hover:text-foreground'
            }`}
          >
            <Eye size={13} />
            <span>{tr('liveModeBtn')}</span>
          </button>
          <button
            type="button"
            onClick={() => setIsDesignMode(true)}
            className={`h-8 px-3 rounded-lg text-xs font-bold inline-flex items-center gap-1.5 transition-colors ${
              isDesignMode ? 'bg-card text-primary shadow-xs' : 'text-muted-foreground hover:text-foreground'
            }`}
          >
            <PencilRuler size={13} />
            <span>{tr('designModeBtn')}</span>
          </button>
        </div>
      </div>

      {/* Item Locator Radar + Unassigned KPI + Legend + Zoom */}
      <div className="flex flex-wrap items-center justify-between gap-3 p-3 rounded-2xl bg-muted/40 border border-border">
        <div className="flex flex-wrap items-center gap-2.5 flex-1 min-w-[260px]">
          <div className="relative flex-1 min-w-[220px] max-w-sm">
            <Search
              size={14}
              className="absolute top-1/2 -translate-y-1/2 start-3 text-muted-foreground pointer-events-none"
            />
            <input
              type="text"
              value={radarQuery}
              onChange={e => setRadarQuery(e.target.value)}
              placeholder={tr('searchRadarPlaceholder')}
              className="w-full h-9 ps-8 pe-7 rounded-xl border border-input bg-card text-foreground text-xs focus:outline-none focus:ring-2 focus:ring-ring"
            />
            {radarQuery && (
              <button
                type="button"
                onClick={() => setRadarQuery('')}
                className="absolute top-1/2 -translate-y-1/2 end-2 text-muted-foreground hover:text-foreground"
              >
                <X size={13} />
              </button>
            )}
          </div>

          {radarQuery.trim() && (
            <span className="px-2.5 py-1 rounded-full bg-sky-500/15 border border-sky-500/30 text-sky-700 dark:text-sky-300 text-xs font-bold">
              {tr('radarFoundMatch').replace('{count}', formatLatinNumber(radarMatchesByElement.size))}
            </span>
          )}

          <button
            type="button"
            onClick={openQuickAssign}
            className={`h-9 px-3 rounded-xl border text-xs font-bold inline-flex items-center gap-1.5 transition-colors ${
              (floorData?.unassignedItemsCount || 0) > 0
                ? 'bg-amber-500/10 border-amber-500/30 text-amber-700 dark:text-amber-300 hover:bg-amber-500/15'
                : 'bg-card border-border text-muted-foreground hover:text-foreground'
            }`}
          >
            {(floorData?.unassignedItemsCount || 0) > 0 && <AlertTriangle size={13} />}
            <span>
              {tr('unassignedPill').replace('{count}', formatLatinNumber(floorData?.unassignedItemsCount || 0))}
            </span>
          </button>
        </div>

        <div className="flex flex-wrap items-center gap-3">
          <div className="hidden xl:flex items-center gap-3 text-[11px] font-semibold text-muted-foreground">
            <span className="inline-flex items-center gap-1">
              <span className="w-2.5 h-2.5 rounded-sm bg-card border-2 border-border" />
              {tr('legendEmpty')}
            </span>
            <span className="inline-flex items-center gap-1">
              <span className="w-2.5 h-2.5 rounded-sm bg-primary/20 border-2 border-primary/60" />
              {tr('legendActive')}
            </span>
            <span className="inline-flex items-center gap-1">
              <span className="w-2.5 h-2.5 rounded-sm bg-amber-500/20 border-2 border-amber-500/70" />
              {tr('legendFullOrLow')}
            </span>
          </div>

          <div className="inline-flex items-center p-0.5 rounded-xl bg-card border border-border">
            {([0.75, 1, 1.25] as ZoomLevel[]).map(z => (
              <button
                key={z}
                type="button"
                onClick={() => setZoom(z)}
                className={`h-7 px-2 rounded-lg text-[11px] font-bold tabular-nums transition-colors ${
                  zoom === z ? 'bg-primary text-primary-foreground' : 'text-muted-foreground hover:text-foreground'
                }`}
              >
                <span dir="ltr">{formatLatinNumber(Math.round(z * 100))}%</span>
              </button>
            ))}
          </div>

          <button
            type="button"
            onClick={() => void fetchFloorPlan()}
            disabled={isLoading}
            className="h-9 px-3 rounded-xl border border-border bg-card text-foreground text-xs font-semibold inline-flex items-center gap-1.5 hover:bg-muted"
          >
            <RefreshCw size={13} className={isLoading ? 'animate-spin' : ''} />
          </button>
        </div>
      </div>

      {/* Simplified Design Mode Toolbar: Ready Templates + Room Dimensions Popover + Save */}
      {isDesignMode && (
        <div className="flex flex-wrap items-center justify-between gap-3 p-3 rounded-2xl bg-primary/5 border border-primary/20">
          <div className="flex flex-wrap items-center gap-2">
            {/* 1-Click Ready Templates Dropdown */}
            <div className="relative" onClick={e => e.stopPropagation()}>
              <button
                type="button"
                onClick={() => {
                  setIsRoomPopoverOpen(false);
                  setIsPresetMenuOpen(prev => !prev);
                }}
                className="h-9 px-3 rounded-xl border border-border bg-card text-foreground text-xs font-bold inline-flex items-center gap-1.5 hover:bg-muted transition-colors"
              >
                <LayoutTemplate size={14} className="text-primary" />
                <span>{tr('presetTemplatesBtn')}</span>
                <ChevronDown size={13} className="text-muted-foreground" />
              </button>

              {isPresetMenuOpen && (
                <div className="absolute top-10 start-0 z-40 w-60 rounded-xl bg-popover border border-border shadow-xl p-1.5 space-y-0.5">
                  {presetOptions.map(opt => (
                    <button
                      key={opt.id}
                      type="button"
                      onClick={() => handleApplyPreset(opt.id)}
                      className="w-full px-3 py-2 rounded-lg text-start text-xs font-bold text-foreground hover:bg-muted transition-colors"
                    >
                      {tr(opt.labelKey)}
                    </button>
                  ))}
                </div>
              )}
            </div>

            {/* Room Dimensions Popover Button */}
            <div className="relative" onClick={e => e.stopPropagation()}>
              <button
                type="button"
                onClick={() => {
                  setIsPresetMenuOpen(false);
                  setIsRoomPopoverOpen(prev => !prev);
                }}
                className="h-9 px-3 rounded-xl border border-border bg-card text-foreground text-xs font-bold inline-flex items-center gap-1.5 hover:bg-muted transition-colors"
              >
                <Ruler size={14} className="text-muted-foreground" />
                <span>{tr('roomDimensionsBtn')}</span>
                <span className="px-1.5 py-0.5 rounded-md bg-muted text-[11px] font-bold text-primary tabular-nums">
                  {roomSizeSummary}
                </span>
              </button>

              {isRoomPopoverOpen && (
                <div className="absolute top-10 start-0 z-40 w-64 rounded-2xl bg-popover border border-border shadow-xl p-3.5 space-y-3">
                  <div className="text-xs font-extrabold text-foreground">{tr('gridDimensionsLabel')}</div>
                  <div className="grid grid-cols-3 gap-2">
                    <div>
                      <label className="block text-[10px] font-bold text-muted-foreground mb-1">{tr('colsLabel')}</label>
                      <input
                        type="number"
                        dir="ltr"
                        min={8}
                        max={64}
                        value={draftLayout.gridCols}
                        onChange={e => {
                          const val = Math.max(8, Math.min(64, Number(e.target.value) || 24));
                          setDraftLayout(prev => ({ ...prev, gridCols: val }));
                          setHasUnsavedChanges(true);
                        }}
                        className="w-full h-8 px-2 rounded-lg border border-input bg-muted/60 text-xs tabular-nums"
                      />
                    </div>
                    <div>
                      <label className="block text-[10px] font-bold text-muted-foreground mb-1">{tr('rowsLabel')}</label>
                      <input
                        type="number"
                        dir="ltr"
                        min={8}
                        max={64}
                        value={draftLayout.gridRows}
                        onChange={e => {
                          const val = Math.max(8, Math.min(64, Number(e.target.value) || 16));
                          setDraftLayout(prev => ({ ...prev, gridRows: val }));
                          setHasUnsavedChanges(true);
                        }}
                        className="w-full h-8 px-2 rounded-lg border border-input bg-muted/60 text-xs tabular-nums"
                      />
                    </div>
                    <div>
                      <label className="block text-[10px] font-bold text-muted-foreground mb-1">{tr('cellSizeLabel')}</label>
                      <input
                        type="number"
                        dir="ltr"
                        step="0.1"
                        min="0.2"
                        max="5"
                        value={draftLayout.cellSizeMeters}
                        onChange={e => {
                          const val = Math.max(0.2, Math.min(5, Number(e.target.value) || 0.5));
                          setDraftLayout(prev => ({ ...prev, cellSizeMeters: val }));
                          setHasUnsavedChanges(true);
                        }}
                        className="w-full h-8 px-2 rounded-lg border border-input bg-muted/60 text-xs tabular-nums"
                      />
                    </div>
                  </div>
                </div>
              )}
            </div>
          </div>

          <div className="flex items-center gap-2">
            {hasUnsavedChanges && (
              <span className="text-[11px] font-bold text-amber-600 dark:text-amber-400">
                {tr('unsavedChangesHint')}
              </span>
            )}
            {hasUnsavedChanges && (
              <button
                type="button"
                onClick={handleDiscardChanges}
                className="h-9 px-3 rounded-xl border border-border bg-card text-xs font-bold text-foreground inline-flex items-center gap-1"
              >
                <Undo2 size={12} />
                <span>{tr('discardChangesBtn')}</span>
              </button>
            )}
            <button
              type="button"
              disabled={isSavingLayout}
              onClick={() => void handleSaveFloorPlan()}
              className="btn-add-primary h-9 px-4 rounded-xl text-xs font-bold inline-flex items-center gap-1.5 disabled:opacity-60"
            >
              {isSavingLayout ? <RefreshCw size={12} className="animate-spin" /> : <Save size={12} />}
              <span>{isSavingLayout ? tr('savingLayoutBtn') : tr('saveLayoutBtn')}</span>
            </button>
          </div>
        </div>
      )}

      {loadError && (
        <div className="p-3 rounded-xl bg-rose-500/10 border border-rose-500/20 text-xs font-semibold text-rose-600 dark:text-rose-400">
          {loadError}
        </div>
      )}

      {/* Main Canvas + Design Dock */}
      <div className="flex flex-col lg:flex-row gap-4 items-start">
        {isDesignMode && (
          <FloorPlanPaletteAndInspector
            lang={lang}
            selectedElement={selectedElement}
            gridCols={draftLayout.gridCols}
            gridRows={draftLayout.gridRows}
            onAddElement={type => handleAddElementAt(type)}
            onUpdateElement={handleUpdateElement}
            onRotateElement={handleRotateElement}
            onDuplicateElement={handleDuplicateElement}
            onDeleteElement={handleDeleteElement}
          />
        )}

        <div className="flex-1 w-full min-w-0">
          {isLoading && !floorData ? (
            <div className="h-[440px] rounded-2xl bg-muted border border-border animate-pulse" />
          ) : !isDesignMode && draftElements.length === 0 ? (
            <div className="text-center py-16 px-6 rounded-2xl bg-muted/40 border border-dashed border-border">
              <div className="w-14 h-14 mx-auto mb-3 rounded-2xl bg-card border border-border flex items-center justify-center text-primary">
                <ZoomIn size={24} />
              </div>
              <h5 className="text-sm font-extrabold text-foreground mb-1">{tr('emptyCanvasTitle')}</h5>
              <p className="text-xs text-muted-foreground max-w-md mx-auto mb-4">{tr('emptyCanvasSubtitle')}</p>
              <button
                type="button"
                onClick={() => setIsDesignMode(true)}
                className="btn-add-primary h-9 px-4 rounded-xl text-xs font-bold inline-flex items-center gap-1.5"
              >
                <PencilRuler size={14} />
                <span>{tr('switchToDesignBtn')}</span>
              </button>
            </div>
          ) : (
            <div className="rounded-2xl border border-border bg-muted/30 overflow-auto pt-12 pb-6 px-6 max-h-[700px]">
              {/* Real Architectural Room Wall Frame */}
              <div
                ref={canvasRef}
                dir="ltr"
                onClick={() => setSelectedElementId(null)}
                onDragOver={e => {
                  if (isDesignMode) e.preventDefault();
                }}
                onDrop={e => {
                  if (!isDesignMode || !canvasRef.current) return;
                  const type = e.dataTransfer.getData('application/x-floor-element-type') as FloorElementType;
                  if (!type) return;
                  const rect = canvasRef.current.getBoundingClientRect();
                  const col = Math.floor((e.clientX - rect.left) / cellPx);
                  const row = Math.floor((e.clientY - rect.top) / cellPx);
                  handleAddElementAt(type, col, row);
                }}
                className="relative rounded-lg border-4 border-slate-700 dark:border-slate-500 bg-slate-50 dark:bg-zinc-900/90 shadow-lg mx-auto"
                style={{
                  width: `${draftLayout.gridCols * cellPx}px`,
                  height: `${draftLayout.gridRows * cellPx}px`,
                  backgroundImage:
                    'linear-gradient(to right, rgba(148, 163, 184, 0.22) 1px, transparent 1px), linear-gradient(to bottom, rgba(148, 163, 184, 0.22) 1px, transparent 1px)',
                  backgroundSize: `${cellPx}px ${cellPx}px`
                }}
              >
                {draftElements.map(el => (
                  <FloorPlanElementNode
                    key={el.id}
                    element={el}
                    cellPx={cellPx}
                    lang={lang}
                    isDesignMode={isDesignMode}
                    isSelected={selectedElementId === el.id}
                    radarMatches={radarMatchesByElement.get(el.id) || []}
                    onSelect={clicked => {
                      setSelectedElementId(clicked.id);
                      if (!isDesignMode && isStorageElementType(clicked.elementType)) {
                        void fetchElementLevels(clicked.id);
                      }
                    }}
                    onStartMove={(e, target) => {
                      setSelectedElementId(target.id);
                      setDragState({
                        kind: 'move',
                        elementId: target.id,
                        startClientX: e.clientX,
                        startClientY: e.clientY,
                        originPosX: target.posX,
                        originPosY: target.posY,
                        originWidth: target.widthCells,
                        originHeight: target.heightCells
                      });
                    }}
                    onStartResize={(e, target) => {
                      setSelectedElementId(target.id);
                      setDragState({
                        kind: 'resize',
                        elementId: target.id,
                        startClientX: e.clientX,
                        startClientY: e.clientY,
                        originPosX: target.posX,
                        originPosY: target.posY,
                        originWidth: target.widthCells,
                        originHeight: target.heightCells
                      });
                    }}
                    onRotate={handleRotateElement}
                    onDuplicate={handleDuplicateElement}
                    onDelete={handleDeleteElement}
                  />
                ))}
              </div>
            </div>
          )}
        </div>
      </div>

      {/* Rack Levels Vertical Cross-Section Drawer */}
      <RackLevelsDrawer
        detail={activeLevelsDetail}
        allElements={draftElements}
        unassignedItems={unassignedItems}
        lang={lang}
        isLoading={isLoadingLevels}
        isMutating={isMutatingStock}
        onClose={() => setActiveLevelsDetail(null)}
        onPrintLabels={detail => setPrintLevelsDetail(detail)}
        onMoveOrAssignStock={handleMoveOrAssignStock}
      />

      {/* Quick Assign Modal for Unassigned Warehouse Stock */}
      {isQuickAssignOpen &&
        typeof document !== 'undefined' &&
        createPortal(
          <div
            className="fixed inset-0 z-[10000] bg-black/60 backdrop-blur-xs flex items-center justify-center p-4"
            dir={lang === 'ar' ? 'rtl' : 'ltr'}
            onClick={() => setIsQuickAssignOpen(false)}
          >
            <div
              role="dialog"
              aria-modal="true"
              className="w-full max-w-md rounded-2xl bg-card border border-border shadow-2xl p-5 space-y-4"
              onClick={e => e.stopPropagation()}
            >
              <div className="flex items-start justify-between gap-2">
                <div>
                  <h3 className="text-sm font-extrabold text-foreground m-0">{tr('quickAssignModalTitle')}</h3>
                  <p className="text-xs text-muted-foreground m-0 mt-0.5">{tr('quickAssignModalSubtitle')}</p>
                </div>
                <button
                  type="button"
                  onClick={() => setIsQuickAssignOpen(false)}
                  className="p-1.5 rounded-lg bg-muted border border-border text-muted-foreground hover:text-foreground"
                >
                  <X size={15} />
                </button>
              </div>

              {storageElements.length === 0 ? (
                <div className="p-4 rounded-xl bg-amber-500/10 border border-amber-500/20 text-xs font-semibold text-amber-700 dark:text-amber-300">
                  {tr('noStorageElementsWarning')}
                </div>
              ) : unassignedItems.length === 0 ? (
                <div className="p-4 rounded-xl bg-emerald-500/10 border border-emerald-500/20 text-xs font-semibold text-emerald-600 dark:text-emerald-400">
                  {tr('noUnassignedItems')}
                </div>
              ) : (
                <form onSubmit={handleQuickAssignSubmit} className="space-y-3">
                  <div>
                    <label className="block text-xs font-bold text-foreground mb-1">{tr('productLabel')}</label>
                    <select
                      value={quickProductId}
                      onChange={e => {
                        const pid = e.target.value;
                        setQuickProductId(pid);
                        const found = unassignedItems.find(p => p.productId === pid);
                        if (found) setQuickQty(String(found.unassignedQuantity));
                      }}
                      className="w-full h-9 px-3 rounded-xl border border-input bg-muted/60 text-foreground text-xs font-semibold"
                    >
                      {unassignedItems.map(p => (
                        <option key={p.productId} value={p.productId}>
                          {p.name} ({p.sku}) — {formatLatinNumber(p.unassignedQuantity)}
                        </option>
                      ))}
                    </select>
                  </div>

                  <div className="grid grid-cols-2 gap-2">
                    <div>
                      <label className="block text-xs font-bold text-foreground mb-1">{tr('targetElementLabel')}</label>
                      <select
                        value={quickTargetElementId}
                        onChange={e => {
                          setQuickTargetElementId(e.target.value);
                          setQuickTargetLevel(1);
                        }}
                        className="w-full h-9 px-2.5 rounded-xl border border-input bg-muted/60 text-foreground text-xs font-semibold"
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
                      <label className="block text-xs font-bold text-foreground mb-1">{tr('targetLevelLabel')}</label>
                      <select
                        value={quickTargetLevel}
                        onChange={e => setQuickTargetLevel(Number(e.target.value))}
                        className="w-full h-9 px-2.5 rounded-xl border border-input bg-muted/60 text-foreground text-xs font-semibold"
                      >
                        {Array.from({ length: selectedQuickTarget?.levelsCount || 1 }, (_, i) => i + 1).map(lvl => (
                          <option key={lvl} value={lvl}>
                            {tr('levelTitle').replace('{level}', formatLatinNumber(lvl))}
                          </option>
                        ))}
                      </select>
                    </div>
                  </div>

                  <div>
                    <label className="block text-xs font-bold text-foreground mb-1">{tr('quantityLabel')}</label>
                    <input
                      type="number"
                      dir="ltr"
                      min={1}
                      max={selectedQuickProduct?.unassignedQuantity || 1}
                      value={quickQty}
                      onChange={e => setQuickQty(e.target.value)}
                      className="w-full h-9 px-3 rounded-xl border border-input bg-muted/60 text-foreground text-xs tabular-nums"
                    />
                  </div>

                  <div className="flex items-center justify-end gap-2 pt-2">
                    <button
                      type="button"
                      onClick={() => setIsQuickAssignOpen(false)}
                      className="px-4 h-9 rounded-xl border border-border bg-muted text-foreground text-xs font-bold"
                    >
                      {tr('cancelBtn')}
                    </button>
                    <button
                      type="submit"
                      disabled={isMutatingStock}
                      className="btn-add-primary px-4 h-9 rounded-xl text-xs font-bold inline-flex items-center gap-1.5 disabled:opacity-50"
                    >
                      {isMutatingStock && <RefreshCw size={12} className="animate-spin" />}
                      <span>{tr('confirmMoveBtn')}</span>
                    </button>
                  </div>
                </form>
              )}
            </div>
          </div>,
          document.body
        )}

      {/* Print Rack & Level Barcode Labels */}
      {printLevelsDetail && (
        <PrintBarcodeLabelsModal
          isOpen={Boolean(printLevelsDetail)}
          onClose={() => setPrintLevelsDetail(null)}
          lang={lang}
          billNumber={printLevelsDetail.code || printLevelsDetail.label}
          warehouseName={warehouseDisplayName}
          items={printLevelsDetail.levels.map(lvl => ({
            id: `${printLevelsDetail.elementId}-L${lvl.levelNumber}`,
            sku: `${printLevelsDetail.code || printLevelsDetail.label}-L${lvl.levelNumber}`,
            nameAr: `${printLevelsDetail.label} - ${tr('levelTitle').replace('{level}', formatLatinNumber(lvl.levelNumber))}`,
            nameEn: `${printLevelsDetail.label} - Level ${lvl.levelNumber}`,
            quantity: 1,
            barcode: `${printLevelsDetail.code || printLevelsDetail.label}-L${lvl.levelNumber}`,
            unitCost: 0,
            currentSellingPrice: 0,
            sellingPrice: 0,
            lineTotal: 0,
            uom: tr('piecesUnit'),
            category: printLevelsDetail.zoneName || tr('typeRack')
          }))}
        />
      )}
    </div>
  );
};
