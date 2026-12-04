import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import {
  AlertTriangle,
  ChevronDown,
  Compass,
  Eye,
  LayoutTemplate,
  Maximize,
  Maximize2,
  Minimize,
  Minus,
  PencilRuler,
  Plus,
  RefreshCw,
  Ruler,
  Save,
  Search,
  Undo2,
  X,
  ZoomIn
} from '@/components/shared/icons';
import { toast } from 'sonner';
import { Warehouse as WarehouseType } from '../../../types/warehouse';
import { getStoredJwtToken } from '../../../lib/api-client';
import { getTranslation } from '../../../lib/i18n';
import { formatLatinNumber } from '../../../lib/formatters';
import PrintBarcodeLabelsModal from '../../modals/PrintBarcodeLabelsModal';
import { FloorPlanElementNode, FloorPlanElementOverlay } from './FloorPlanElementNode';
import { FloorPlanPaletteAndInspector } from './FloorPlanPaletteAndInspector';
import { NumericDraftInput } from './NumericDraftInput';
import { RackLevelsDrawer } from './RackLevelsDrawer';
import { buildFloorPlanPreset, FloorPlanPresetId } from './floorPlanPresets';
import {
  ApiEnvelope,
  boxesOverlap,
  clampElementToGrid,
  createClientUuid,
  ElementLevelsDetail,
  findFreeGridPosition,
  FloorElementType,
  FloorPlanBinItem,
  FloorPlanElement,
  FloorPlanLayoutSettings,
  generateNextSequencedCode,
  isStorageElementType,
  MAX_GRID_CELLS,
  MIN_GRID_CELLS,
  ResizeHandleDirection,
  resolveFloorPlanError,
  UnplacedWarehouseShelf,
  WarehouseFloorPlanData
} from './floorPlanTypes';

interface WarehouseFloorPlanViewProps {
  warehouse: WarehouseType;
  lang: 'ar' | 'en';
}

interface DragInteractionState {
  kind: 'move' | 'resize';
  elementId: string;
  handle?: ResizeHandleDirection;
  startClientX: number;
  startClientY: number;
  currentClientX: number;
  currentClientY: number;
  originPosX: number;
  originPosY: number;
  originWidth: number;
  originHeight: number;
}

interface PanInteractionState {
  startClientX: number;
  startClientY: number;
  startScrollLeft: number;
  startScrollTop: number;
}

const MIN_ZOOM = 0.15;
const MAX_ZOOM = 2.0;
const ZOOM_STEP = 0.1;

const DEFAULT_LAYOUT: FloorPlanLayoutSettings = {
  gridCols: 24,
  gridRows: 16,
  cellSizeMeters: 0.5,
  lengthMeters: 12,
  widthMeters: 8,
  updatedAt: ''
};

function normalizeLayoutSettings(layout: FloorPlanLayoutSettings): FloorPlanLayoutSettings {
  const cellSizeMeters = layout.cellSizeMeters > 0 ? layout.cellSizeMeters : 0.5;
  const lengthMeters =
    typeof layout.lengthMeters === 'number' && layout.lengthMeters > 0
      ? layout.lengthMeters
      : Number((layout.gridCols * cellSizeMeters).toFixed(2));
  const widthMeters =
    typeof layout.widthMeters === 'number' && layout.widthMeters > 0
      ? layout.widthMeters
      : Number((layout.gridRows * cellSizeMeters).toFixed(2));
  return { ...layout, cellSizeMeters, lengthMeters, widthMeters };
}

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
  const [zoom, setZoom] = useState<number>(0.85);
  const [isAutoFitActive, setIsAutoFitActive] = useState<boolean>(true);
  const [isFullscreen, setIsFullscreen] = useState<boolean>(false);
  const [isSpacePressed, setIsSpacePressed] = useState<boolean>(false);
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
  const [hoveredElementId, setHoveredElementId] = useState<string | null>(null);
  const [dragState, setDragState] = useState<DragInteractionState | null>(null);
  const [dragCursorPos, setDragCursorPos] = useState<{ x: number; y: number } | null>(null);
  const [panState, setPanState] = useState<PanInteractionState | null>(null);

  const viewportRef = useRef<HTMLDivElement | null>(null);
  const canvasRef = useRef<HTMLDivElement | null>(null);
  const cellPx = Math.max(10, Math.floor(BASE_CELL_PX * zoom));

  const computeFitZoom = useCallback(
    (containerWidth: number, containerHeight: number): number => {
      const availW = Math.max(220, containerWidth - 96);
      const availH = Math.max(200, containerHeight - 132);
      const baseW = draftLayout.gridCols * BASE_CELL_PX + 8;
      const baseH = draftLayout.gridRows * BASE_CELL_PX + 8;
      const ratio = Math.min(availW / baseW, availH / baseH, 1.25);
      return Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, Number(ratio.toFixed(2))));
    },
    [draftLayout.gridCols, draftLayout.gridRows]
  );

  const handleFitToScreen = useCallback(() => {
    const vp = viewportRef.current;
    if (!vp) return;
    const nextZoom = computeFitZoom(vp.clientWidth, vp.clientHeight);
    setIsAutoFitActive(true);
    setZoom(nextZoom);
    vp.scrollTo({ left: 0, top: 0, behavior: 'smooth' });
  }, [computeFitZoom]);

  const adjustZoom = useCallback((delta: number) => {
    setIsAutoFitActive(false);
    setZoom(prev => Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, Number((prev + delta).toFixed(2)))));
  }, []);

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
      const normalizedLayout = normalizeLayoutSettings(body.data.layout);
      setFloorData({ ...body.data, layout: normalizedLayout });
      setDraftLayout(normalizedLayout);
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
    const onShelvesChanged = () => {
      void fetchFloorPlan();
    };
    window.addEventListener('zilox_shelves_updated', onShelvesChanged);
    window.addEventListener('zilox_realtime_inventory', onShelvesChanged);
    return () => {
      window.removeEventListener('zilox_shelves_updated', onShelvesChanged);
      window.removeEventListener('zilox_realtime_inventory', onShelvesChanged);
    };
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
      setDragCursorPos({ x: e.clientX, y: e.clientY });
      const deltaCols = Math.round((e.clientX - dragState.startClientX) / cellPx);
      const deltaRows = Math.round((e.clientY - dragState.startClientY) / cellPx);
      let didModify = false;

      setDraftElements(prev =>
        prev.map(el => {
          if (el.id !== dragState.elementId) return el;
          const others = prev.filter(o => o.id !== el.id);

          if (dragState.kind === 'move') {
            const nextX = Math.max(0, Math.min(draftLayout.gridCols - el.widthCells, dragState.originPosX + deltaCols));
            const nextY = Math.max(0, Math.min(draftLayout.gridRows - el.heightCells, dragState.originPosY + deltaRows));
            if (nextX === el.posX && nextY === el.posY) return el;
            const candidate = { ...el, posX: nextX, posY: nextY };
            if (others.some(o => boxesOverlap(candidate, o))) return el;
            didModify = true;
            return candidate;
          }

          const handle = dragState.handle || 'se';
          const originRight = dragState.originPosX + dragState.originWidth;
          const originBottom = dragState.originPosY + dragState.originHeight;

          let nextPosX = dragState.originPosX;
          let nextWidth = dragState.originWidth;
          if (handle.includes('w')) {
            nextPosX = Math.max(0, Math.min(originRight - 1, dragState.originPosX + deltaCols));
            nextWidth = originRight - nextPosX;
          } else if (handle.includes('e')) {
            const maxW = Math.max(1, draftLayout.gridCols - dragState.originPosX);
            nextWidth = Math.max(1, Math.min(maxW, dragState.originWidth + deltaCols));
          }

          let nextPosY = dragState.originPosY;
          let nextHeight = dragState.originHeight;
          if (handle.includes('n')) {
            nextPosY = Math.max(0, Math.min(originBottom - 1, dragState.originPosY + deltaRows));
            nextHeight = originBottom - nextPosY;
          } else if (handle.includes('s')) {
            const maxH = Math.max(1, draftLayout.gridRows - dragState.originPosY);
            nextHeight = Math.max(1, Math.min(maxH, dragState.originHeight + deltaRows));
          }

          const fullCandidate = {
            ...el,
            posX: nextPosX,
            posY: nextPosY,
            widthCells: nextWidth,
            heightCells: nextHeight
          };
          if (!others.some(o => boxesOverlap(fullCandidate, o))) {
            if (
              fullCandidate.posX !== el.posX ||
              fullCandidate.posY !== el.posY ||
              fullCandidate.widthCells !== el.widthCells ||
              fullCandidate.heightCells !== el.heightCells
            ) {
              didModify = true;
              return fullCandidate;
            }
            return el;
          }

          const horizCandidate = { ...el, posX: nextPosX, widthCells: nextWidth };
          if (!others.some(o => boxesOverlap(horizCandidate, o)) && (horizCandidate.posX !== el.posX || horizCandidate.widthCells !== el.widthCells)) {
            didModify = true;
            return horizCandidate;
          }

          const vertCandidate = { ...el, posY: nextPosY, heightCells: nextHeight };
          if (!others.some(o => boxesOverlap(vertCandidate, o)) && (vertCandidate.posY !== el.posY || vertCandidate.heightCells !== el.heightCells)) {
            didModify = true;
            return vertCandidate;
          }

          return el;
        })
      );
      if (didModify) {
        setHasUnsavedChanges(true);
      }
    };

    const handlePointerUp = () => {
      setDragState(null);
      setDragCursorPos(null);
    };

    window.addEventListener('pointermove', handlePointerMove);
    window.addEventListener('pointerup', handlePointerUp);
    return () => {
      window.removeEventListener('pointermove', handlePointerMove);
      window.removeEventListener('pointerup', handlePointerUp);
    };
  }, [dragState, cellPx, draftLayout.gridCols, draftLayout.gridRows]);

  useEffect(() => {
    const vp = viewportRef.current;
    if (!vp || typeof ResizeObserver === 'undefined') return;

    const updateFit = () => {
      if (!isAutoFitActive) return;
      const nextZoom = computeFitZoom(vp.clientWidth, vp.clientHeight);
      setZoom(prev => (Math.abs(prev - nextZoom) >= 0.01 ? nextZoom : prev));
    };

    updateFit();
    const observer = new ResizeObserver(updateFit);
    observer.observe(vp);
    return () => observer.disconnect();
  }, [isAutoFitActive, computeFitZoom, isFullscreen, isDesignMode, floorData, draftElements.length]);

  useEffect(() => {
    const vp = viewportRef.current;
    if (!vp) return;
    const handleWheel = (e: WheelEvent) => {
      if (!e.ctrlKey && !e.metaKey) return;
      e.preventDefault();
      adjustZoom(e.deltaY < 0 ? ZOOM_STEP : -ZOOM_STEP);
    };
    vp.addEventListener('wheel', handleWheel, { passive: false });
    return () => vp.removeEventListener('wheel', handleWheel);
  }, [adjustZoom, isFullscreen, isLoading, floorData, isDesignMode, draftElements.length]);

  useEffect(() => {
    const isTypingTarget = (target: EventTarget | null): boolean => {
      if (!(target instanceof HTMLElement)) return false;
      const tag = target.tagName;
      return tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || target.isContentEditable;
    };

    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.code === 'Space' && !isTypingTarget(e.target)) {
        e.preventDefault();
        setIsSpacePressed(true);
      } else if (
        e.key === 'Escape' &&
        isFullscreen &&
        !isQuickAssignOpen &&
        !activeLevelsDetail &&
        !printLevelsDetail &&
        !isRoomPopoverOpen &&
        !isPresetMenuOpen
      ) {
        setIsFullscreen(false);
        setIsAutoFitActive(true);
      }
    };

    const handleKeyUp = (e: KeyboardEvent) => {
      if (e.code === 'Space') setIsSpacePressed(false);
    };

    const handleWindowBlur = () => setIsSpacePressed(false);

    window.addEventListener('keydown', handleKeyDown);
    window.addEventListener('keyup', handleKeyUp);
    window.addEventListener('blur', handleWindowBlur);
    return () => {
      window.removeEventListener('keydown', handleKeyDown);
      window.removeEventListener('keyup', handleKeyUp);
      window.removeEventListener('blur', handleWindowBlur);
    };
  }, [isFullscreen, isQuickAssignOpen, activeLevelsDetail, printLevelsDetail, isRoomPopoverOpen, isPresetMenuOpen]);

  useEffect(() => {
    if (!panState) return;
    const handlePointerMove = (e: PointerEvent) => {
      const vp = viewportRef.current;
      if (!vp) return;
      vp.scrollLeft = panState.startScrollLeft - (e.clientX - panState.startClientX);
      vp.scrollTop = panState.startScrollTop - (e.clientY - panState.startClientY);
    };
    const handlePointerUp = () => setPanState(null);
    window.addEventListener('pointermove', handlePointerMove);
    window.addEventListener('pointerup', handlePointerUp);
    return () => {
      window.removeEventListener('pointermove', handlePointerMove);
      window.removeEventListener('pointerup', handlePointerUp);
    };
  }, [panState]);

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

  const availableUnplacedShelves = useMemo(() => {
    const raw = floorData?.unplacedShelves || [];
    if (raw.length === 0) return [];
    return raw.filter(shelf => {
      const shCode = shelf.code?.trim().toLowerCase();
      const shName = shelf.name.trim().toLowerCase();
      return !storageElements.some(el => {
        const elCode = el.code?.trim().toLowerCase();
        const elLabel = el.label.trim().toLowerCase();
        return (Boolean(shCode) && (elCode === shCode || elLabel === shCode)) ||
          elCode === shName ||
          elLabel === shName;
      });
    });
  }, [floorData?.unplacedShelves, storageElements]);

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

  const handlePlaceUnplacedShelf = (
    shelf: UnplacedWarehouseShelf,
    preferredX?: number,
    preferredY?: number
  ) => {
    const spec = DEFAULT_DIMENSIONS.RACK;
    const effW = Math.min(spec.w, draftLayout.gridCols);
    const effH = Math.min(spec.h, draftLayout.gridRows);
    let pos: { posX: number; posY: number } | null = null;

    if (typeof preferredX === 'number' && typeof preferredY === 'number') {
      const x = Math.max(0, Math.min(draftLayout.gridCols - effW, preferredX));
      const y = Math.max(0, Math.min(draftLayout.gridRows - effH, preferredY));
      const candidate = { posX: x, posY: y, widthCells: effW, heightCells: effH };
      if (!draftElements.some(o => boxesOverlap(candidate, o))) {
        pos = { posX: x, posY: y };
      }
    }

    if (!pos) {
      pos = findFreeGridPosition(effW, effH, draftLayout.gridCols, draftLayout.gridRows, draftElements);
    }

    if (!pos) {
      toast.error(resolveFloorPlanError(lang, 'ERR_LAYOUT_COLLISION'));
      return;
    }

    const placedElement: FloorPlanElement = clampElementToGrid(
      {
        id: createClientUuid(),
        elementType: 'RACK',
        code: (shelf.code || shelf.name).trim().toUpperCase(),
        label: shelf.name,
        zoneName: shelf.zone,
        posX: pos.posX,
        posY: pos.posY,
        widthCells: effW,
        heightCells: effH,
        rotation: 0,
        levelsCount: spec.levels,
        totalItems: shelf.itemCount,
        totalPieces: shelf.totalPieces,
        occupancyPercent: shelf.itemCount > 0 ? 25 : 0,
        hasLowStock: false,
        items: [],
        maxCapacity: shelf.maxCapacity
      },
      draftLayout.gridCols,
      draftLayout.gridRows
    );

    setDraftElements(prev => [...prev, placedElement]);
    setSelectedElementId(placedElement.id);
    setHasUnsavedChanges(true);
    setIsDesignMode(true);
  };

  const handlePlaceAllUnplacedShelves = () => {
    if (availableUnplacedShelves.length === 0) return;
    const spec = DEFAULT_DIMENSIONS.RACK;
    const effW = Math.min(spec.w, draftLayout.gridCols);
    const effH = Math.min(spec.h, draftLayout.gridRows);
    const nextElements = [...draftElements];
    let placedCount = 0;

    for (const shelf of availableUnplacedShelves) {
      const pos = findFreeGridPosition(effW, effH, draftLayout.gridCols, draftLayout.gridRows, nextElements);
      if (!pos) break;
      nextElements.push(
        clampElementToGrid(
          {
            id: createClientUuid(),
            elementType: 'RACK',
            code: (shelf.code || shelf.name).trim().toUpperCase(),
            label: shelf.name,
            zoneName: shelf.zone,
            posX: pos.posX,
            posY: pos.posY,
            widthCells: effW,
            heightCells: effH,
            rotation: 0,
            levelsCount: spec.levels,
            totalItems: shelf.itemCount,
            totalPieces: shelf.totalPieces,
            occupancyPercent: shelf.itemCount > 0 ? 25 : 0,
            hasLowStock: false,
            items: [],
            maxCapacity: shelf.maxCapacity
          },
          draftLayout.gridCols,
          draftLayout.gridRows
        )
      );
      placedCount++;
    }

    if (placedCount === 0) {
      toast.error(resolveFloorPlanError(lang, 'ERR_LAYOUT_COLLISION'));
      return;
    }

    setDraftElements(nextElements);
    setHasUnsavedChanges(true);
    setIsDesignMode(true);
  };

  const handleAddElementAt = (type: FloorElementType, preferredX?: number, preferredY?: number) => {
    const spec = DEFAULT_DIMENSIONS[type];
    const effW = Math.min(spec.w, draftLayout.gridCols);
    const effH = Math.min(spec.h, draftLayout.gridRows);
    let pos: { posX: number; posY: number } | null = null;

    if (typeof preferredX === 'number' && typeof preferredY === 'number') {
      const x = Math.max(0, Math.min(draftLayout.gridCols - effW, preferredX));
      const y = Math.max(0, Math.min(draftLayout.gridRows - effH, preferredY));
      const candidate = { posX: x, posY: y, widthCells: effW, heightCells: effH };
      if (!draftElements.some(o => boxesOverlap(candidate, o))) {
        pos = { posX: x, posY: y };
      }
    }

    if (!pos) {
      pos = findFreeGridPosition(effW, effH, draftLayout.gridCols, draftLayout.gridRows, draftElements);
    }

    if (!pos) {
      toast.error(resolveFloorPlanError(lang, 'ERR_LAYOUT_COLLISION'));
      return;
    }

    const created = clampElementToGrid(
      buildNewElement(type, pos.posX, pos.posY),
      draftLayout.gridCols,
      draftLayout.gridRows
    );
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
        next.posX < 0 ||
        next.posY < 0 ||
        next.widthCells < 1 ||
        next.heightCells < 1 ||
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
    const duplicated: FloorPlanElement = {
      ...source,
      id: createClientUuid(),
      code: generateNextSequencedCode(
        source.code,
        draftElements.map(e => e.code)
      ),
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

  const applyLayoutDimensions = (params: {
    lengthMeters?: number;
    widthMeters?: number;
    gridCols?: number;
    gridRows?: number;
    cellSizeMeters?: number;
  }) => {
    const nextCellSize = params.cellSizeMeters ?? draftLayout.cellSizeMeters;
    const nextCols =
      params.gridCols ??
      (params.lengthMeters !== undefined
        ? Math.round(params.lengthMeters / nextCellSize)
        : draftLayout.gridCols);
    const nextRows =
      params.gridRows ??
      (params.widthMeters !== undefined
        ? Math.round(params.widthMeters / nextCellSize)
        : draftLayout.gridRows);

    if (
      nextCellSize <= 0 ||
      nextCols < MIN_GRID_CELLS ||
      nextCols > MAX_GRID_CELLS ||
      nextRows < MIN_GRID_CELLS ||
      nextRows > MAX_GRID_CELLS
    ) {
      toast.error(resolveFloorPlanError(lang, 'ERR_INVALID_GRID_BOUNDS'));
      return;
    }

    if (draftElements.some(el => el.posX + el.widthCells > nextCols || el.posY + el.heightCells > nextRows)) {
      toast.error(resolveFloorPlanError(lang, 'ERR_DIMENSIONS_BELOW_ELEMENTS'));
      return;
    }

    const nextLengthMeters =
      params.lengthMeters ?? Number((nextCols * nextCellSize).toFixed(2));
    const nextWidthMeters =
      params.widthMeters ?? Number((nextRows * nextCellSize).toFixed(2));

    setDraftLayout(prev => ({
      ...prev,
      gridCols: nextCols,
      gridRows: nextRows,
      cellSizeMeters: nextCellSize,
      lengthMeters: nextLengthMeters,
      widthMeters: nextWidthMeters
    }));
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
      cellSizeMeters: preset.cellSizeMeters,
      lengthMeters: preset.lengthMeters,
      widthMeters: preset.widthMeters
    }));
    setDraftElements(preset.elements.map(el => clampElementToGrid(el, preset.gridCols, preset.gridRows)));
    setSelectedElementId(null);
    setHasUnsavedChanges(true);
    setIsAutoFitActive(true);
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
        lengthMeters: draftLayout.lengthMeters,
        widthMeters: draftLayout.widthMeters,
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
      const normalizedLayout = normalizeLayoutSettings(body.data.layout);
      setFloorData({ ...body.data, layout: normalizedLayout });
      setDraftLayout(normalizedLayout);
      setDraftElements(body.data.elements);
      setHasUnsavedChanges(false);
      window.dispatchEvent(new CustomEvent('zilox_shelves_updated'));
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

  const roomLengthValue = Number(draftLayout.lengthMeters.toFixed(1));
  const roomWidthValue = Number(draftLayout.widthMeters.toFixed(1));
  const roomLengthDisplay = formatLatinNumber(roomLengthValue);
  const roomWidthDisplay = formatLatinNumber(roomWidthValue);
  const roomAreaDisplay = formatLatinNumber(Number((draftLayout.lengthMeters * draftLayout.widthMeters).toFixed(1)));
  const roomSizeSummary = tr('roomDimensionsSize')
    .replace('{width}', roomLengthDisplay)
    .replace('{height}', roomWidthDisplay);
  const floorWidthPx = draftLayout.gridCols * cellPx;
  const floorHeightPx = draftLayout.gridRows * cellPx;

  const presetOptions: { id: FloorPlanPresetId; labelKey: string }[] = [
    { id: 'mobile_shop', labelKey: 'presetMobileShop' },
    { id: 'supermarket', labelKey: 'presetSupermarket' },
    { id: 'warehouse_corridors', labelKey: 'presetWarehouseCorridors' }
  ];

  const draggedResizeElement =
    dragState?.kind === 'resize' ? draftElements.find(el => el.id === dragState.elementId) || null : null;

  const studioCard = (
    <div
      className={`bg-card border border-border flex flex-col ${
        isFullscreen
          ? 'w-full h-full rounded-2xl p-4 sm:p-5 shadow-2xl space-y-3 overflow-hidden'
          : 'rounded-2xl p-6 mt-6 shadow-xs space-y-4'
      }`}
    >
      {/* Header, Mode Switcher & Fullscreen Studio Toggle */}
      <div className="flex flex-wrap items-center justify-between gap-3 shrink-0">
        <div>
          <h4 className="text-lg font-extrabold text-foreground m-0 flex items-center gap-2">
            <Compass size={19} className="text-primary" />
            <span>
              {tr('title')} <bdi dir="auto">{warehouseDisplayName}</bdi>
            </span>
          </h4>
          {!isFullscreen && <p className="text-xs text-muted-foreground mt-1 m-0">{tr('subtitle')}</p>}
        </div>

        <div className="flex flex-wrap items-center gap-2">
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

          <button
            type="button"
            onClick={() => {
              setIsFullscreen(prev => !prev);
              setIsAutoFitActive(true);
            }}
            className={`h-10 px-3.5 rounded-xl border text-xs font-bold inline-flex items-center gap-1.5 transition-colors ${
              isFullscreen
                ? 'bg-primary text-primary-foreground border-primary shadow-xs'
                : 'bg-card text-foreground border-border hover:bg-muted'
            }`}
          >
            {isFullscreen ? <Minimize size={14} /> : <Maximize size={14} />}
            <span>{isFullscreen ? tr('fullscreenExitBtn') : tr('fullscreenEnterBtn')}</span>
          </button>
        </div>
      </div>

      {/* Item Locator Radar + Unassigned KPI + Legend + Refresh */}
      <div className="flex flex-wrap items-center justify-between gap-3 p-3 rounded-2xl bg-muted/40 border border-border shrink-0">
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

      {/* Simplified Design Mode Toolbar: Ready Templates + Meter Dimensions + Grid Popover + Save */}
      {isDesignMode && (
        <div className="flex flex-wrap items-center justify-between gap-3 p-3 rounded-2xl bg-primary/5 border border-primary/20 shrink-0">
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

            {/* Physical Meter Dimensions Controls + Total Area Badge */}
            <div className="inline-flex flex-wrap items-center gap-1.5 px-2.5 py-1 rounded-xl border border-border bg-card">
              <label className="inline-flex items-center gap-1.5 text-[11px] font-bold text-muted-foreground">
                <span>{tr('lengthMetersLabel')}</span>
                <NumericDraftInput
                  value={draftLayout.lengthMeters}
                  min={Number((MIN_GRID_CELLS * draftLayout.cellSizeMeters).toFixed(2))}
                  max={Number((MAX_GRID_CELLS * draftLayout.cellSizeMeters).toFixed(2))}
                  step={0.5}
                  integerOnly={false}
                  onCommit={val => applyLayoutDimensions({ lengthMeters: val })}
                  onReject={() => toast.error(resolveFloorPlanError(lang, 'ERR_INVALID_GRID_BOUNDS'))}
                  className="w-16 h-7 px-2 rounded-lg border border-input bg-muted/60 text-foreground text-xs font-bold tabular-nums text-center"
                />
              </label>

              <span className="text-muted-foreground text-xs font-bold">×</span>

              <label className="inline-flex items-center gap-1.5 text-[11px] font-bold text-muted-foreground">
                <span>{tr('widthMetersLabel')}</span>
                <NumericDraftInput
                  value={draftLayout.widthMeters}
                  min={Number((MIN_GRID_CELLS * draftLayout.cellSizeMeters).toFixed(2))}
                  max={Number((MAX_GRID_CELLS * draftLayout.cellSizeMeters).toFixed(2))}
                  step={0.5}
                  integerOnly={false}
                  onCommit={val => applyLayoutDimensions({ widthMeters: val })}
                  onReject={() => toast.error(resolveFloorPlanError(lang, 'ERR_INVALID_GRID_BOUNDS'))}
                  className="w-16 h-7 px-2 rounded-lg border border-input bg-muted/60 text-foreground text-xs font-bold tabular-nums text-center"
                />
              </label>

              <span className="px-2 py-0.5 rounded-md bg-primary/10 text-[11px] font-extrabold text-primary tabular-nums">
                {tr('areaBadge').replace('{area}', roomAreaDisplay)}
              </span>
            </div>

            {/* Secondary Grid Resolution Popover Button */}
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
                      <NumericDraftInput
                        value={draftLayout.gridCols}
                        min={MIN_GRID_CELLS}
                        max={MAX_GRID_CELLS}
                        onCommit={val => applyLayoutDimensions({ gridCols: val })}
                        onReject={() => toast.error(resolveFloorPlanError(lang, 'ERR_INVALID_GRID_BOUNDS'))}
                        className="w-full h-8 px-2 rounded-lg border border-input bg-muted/60 text-xs tabular-nums"
                      />
                    </div>
                    <div>
                      <label className="block text-[10px] font-bold text-muted-foreground mb-1">{tr('rowsLabel')}</label>
                      <NumericDraftInput
                        value={draftLayout.gridRows}
                        min={MIN_GRID_CELLS}
                        max={MAX_GRID_CELLS}
                        onCommit={val => applyLayoutDimensions({ gridRows: val })}
                        onReject={() => toast.error(resolveFloorPlanError(lang, 'ERR_INVALID_GRID_BOUNDS'))}
                        className="w-full h-8 px-2 rounded-lg border border-input bg-muted/60 text-xs tabular-nums"
                      />
                    </div>
                    <div>
                      <label className="block text-[10px] font-bold text-muted-foreground mb-1">{tr('cellSizeLabel')}</label>
                      <NumericDraftInput
                        value={draftLayout.cellSizeMeters}
                        min={0.2}
                        max={5}
                        step={0.1}
                        integerOnly={false}
                        onCommit={val => applyLayoutDimensions({ cellSizeMeters: val })}
                        onReject={() => toast.error(resolveFloorPlanError(lang, 'ERR_INVALID_GRID_BOUNDS'))}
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

      {!isDesignMode && availableUnplacedShelves.length > 0 && (
        <div className="p-3 rounded-xl bg-primary/5 border border-primary/25 flex flex-wrap items-center justify-between gap-3 shrink-0">
          <div className="text-xs font-bold text-foreground">
            {tr('unplacedBannerText').replace('{count}', formatLatinNumber(availableUnplacedShelves.length))}
            <span className="ms-2 text-muted-foreground font-semibold">
              ({availableUnplacedShelves.map(s => s.code || s.name).join(' • ')})
            </span>
          </div>
          <button
            type="button"
            onClick={handlePlaceAllUnplacedShelves}
            className="btn-add-primary h-8 px-3 rounded-lg text-xs font-bold inline-flex items-center gap-1.5 cursor-pointer"
          >
            <Plus size={13} />
            <span>{tr('placeAllShelvesBtn')}</span>
          </button>
        </div>
      )}

      {/* Main Canvas + Design Dock */}
      <div className={`flex flex-col lg:flex-row gap-4 items-stretch ${isFullscreen ? 'flex-1 min-h-0' : ''}`}>
        {isDesignMode && (
          <div className={isFullscreen ? 'lg:h-full lg:overflow-y-auto shrink-0' : 'shrink-0'}>
            <FloorPlanPaletteAndInspector
              lang={lang}
              selectedElement={selectedElement}
              unplacedShelves={availableUnplacedShelves}
              gridCols={draftLayout.gridCols}
              gridRows={draftLayout.gridRows}
              onAddElement={type => handleAddElementAt(type)}
              onPlaceShelf={shelf => handlePlaceUnplacedShelf(shelf)}
              onUpdateElement={handleUpdateElement}
              onRotateElement={handleRotateElement}
              onDuplicateElement={handleDuplicateElement}
              onDeleteElement={handleDeleteElement}
            />
          </div>
        )}

        <div className={`flex-1 w-full min-w-0 flex flex-col ${isFullscreen ? 'h-full min-h-0' : ''}`}>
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
            <div className={`relative rounded-2xl border border-border bg-muted/30 overflow-hidden ${isFullscreen ? 'flex-1 min-h-0' : ''}`}>
              <div
                ref={viewportRef}
                onPointerDown={e => {
                  const shouldPan = e.button === 1 || (isSpacePressed && e.button === 0);
                  if (!shouldPan || !viewportRef.current) return;
                  e.preventDefault();
                  e.stopPropagation();
                  setPanState({
                    startClientX: e.clientX,
                    startClientY: e.clientY,
                    startScrollLeft: viewportRef.current.scrollLeft,
                    startScrollTop: viewportRef.current.scrollTop
                  });
                }}
                className={`w-full overflow-auto pt-16 pb-16 ps-6 pe-16 flex ${
                  isFullscreen ? 'h-full' : 'h-[min(68vh,660px)] min-h-[420px]'
                } ${panState ? 'cursor-grabbing select-none' : isSpacePressed ? 'cursor-grab select-none' : ''}`}
              >
                {/* Architectural Blueprint Wrapper with Top & Right Dimension Rulers */}
                <div
                  dir="ltr"
                  className="relative m-auto shrink-0"
                  style={{
                    width: `${floorWidthPx + 8}px`,
                    height: `${floorHeightPx + 8}px`
                  }}
                >
                  {/* Top Outer Wall Dimension Ruler (Length in Meters) */}
                  <div
                    dir={lang === 'ar' ? 'rtl' : 'ltr'}
                    className="pointer-events-none select-none absolute left-0 right-0 -top-8 z-10 flex items-center"
                  >
                    <span className="w-[1.5px] h-3 bg-slate-500/80 dark:bg-slate-400/80 shrink-0" />
                    <span className="flex-1 h-[1.5px] bg-slate-400/70 dark:bg-slate-500/70" />
                    <span
                      dir="ltr"
                      className="mx-1.5 px-2 py-0.5 rounded-full bg-card/95 border border-border text-[11px] font-extrabold text-foreground tabular-nums shadow-xs whitespace-nowrap"
                    >
                      {tr('meterValue').replace('{val}', roomLengthDisplay)}
                    </span>
                    <span className="flex-1 h-[1.5px] bg-slate-400/70 dark:bg-slate-500/70" />
                    <span className="w-[1.5px] h-3 bg-slate-500/80 dark:bg-slate-400/80 shrink-0" />
                  </div>

                  {/* Right Outer Wall Dimension Ruler (Width in Meters) */}
                  <div
                    dir={lang === 'ar' ? 'rtl' : 'ltr'}
                    className="pointer-events-none select-none absolute top-0 bottom-0 -right-12 z-10 w-10 flex flex-col items-center"
                  >
                    <span className="h-[1.5px] w-3 bg-slate-500/80 dark:bg-slate-400/80 shrink-0" />
                    <span className="flex-1 w-[1.5px] bg-slate-400/70 dark:bg-slate-500/70" />
                    <span
                      dir="ltr"
                      className="my-1.5 px-1.5 py-0.5 rounded-full bg-card/95 border border-border text-[11px] font-extrabold text-foreground tabular-nums shadow-xs whitespace-nowrap"
                    >
                      {tr('meterValue').replace('{val}', roomWidthDisplay)}
                    </span>
                    <span className="flex-1 w-[1.5px] bg-slate-400/70 dark:bg-slate-500/70" />
                    <span className="h-[1.5px] w-3 bg-slate-500/80 dark:bg-slate-400/80 shrink-0" />
                  </div>

                  {/* Outer Architectural Room Wall Frame (border sits cleanly outside exact floor dimensions) */}
                  <div className="relative w-full h-full rounded-xl border-4 border-slate-700 dark:border-slate-500 bg-slate-50 dark:bg-zinc-900/90 shadow-lg">
                    {/* Inner Clipped Floor Grid Surface */}
                    <div
                      ref={canvasRef}
                      onClick={() => {
                        if (!isSpacePressed) setSelectedElementId(null);
                      }}
                      onDragOver={e => {
                        if (isDesignMode) e.preventDefault();
                      }}
                      onDrop={e => {
                        if (!isDesignMode || !canvasRef.current) return;
                        const rect = canvasRef.current.getBoundingClientRect();
                        const col = Math.floor((e.clientX - rect.left) / cellPx);
                        const row = Math.floor((e.clientY - rect.top) / cellPx);
                        const shelfId = e.dataTransfer.getData('application/x-floor-shelf-id');
                        if (shelfId) {
                          const targetShelf = availableUnplacedShelves.find(s => s.shelfId === shelfId);
                          if (targetShelf) {
                            handlePlaceUnplacedShelf(targetShelf, col, row);
                          }
                          return;
                        }
                        const type = e.dataTransfer.getData('application/x-floor-element-type') as FloorElementType;
                        if (!type) return;
                        handleAddElementAt(type, col, row);
                      }}
                      className="relative w-full h-full overflow-hidden rounded-[6px]"
                      style={{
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
                          isPanMode={isSpacePressed || Boolean(panState)}
                          radarMatches={radarMatchesByElement.get(el.id) || []}
                          onSelect={clicked => {
                            setSelectedElementId(clicked.id);
                            if (!isDesignMode && isStorageElementType(clicked.elementType)) {
                              void fetchElementLevels(clicked.id);
                            }
                          }}
                          onHoverChange={setHoveredElementId}
                          onStartMove={(e, target) => {
                            setSelectedElementId(target.id);
                            setDragCursorPos({ x: e.clientX, y: e.clientY });
                            setDragState({
                              kind: 'move',
                              elementId: target.id,
                              startClientX: e.clientX,
                              startClientY: e.clientY,
                              currentClientX: e.clientX,
                              currentClientY: e.clientY,
                              originPosX: target.posX,
                              originPosY: target.posY,
                              originWidth: target.widthCells,
                              originHeight: target.heightCells
                            });
                          }}
                        />
                      ))}
                    </div>

                    {/* Unclipped Floating Overlay (8-Point Resize Handles, Quick Action Bar, Radar Pins, Tooltips) */}
                    <div className="pointer-events-none absolute inset-0 z-30">
                      {draftElements.map(el => (
                        <FloorPlanElementOverlay
                          key={el.id}
                          element={el}
                          cellPx={cellPx}
                          gridCols={draftLayout.gridCols}
                          gridRows={draftLayout.gridRows}
                          lang={lang}
                          isDesignMode={isDesignMode}
                          isSelected={selectedElementId === el.id}
                          isHovered={hoveredElementId === el.id}
                          isPanMode={isSpacePressed || Boolean(panState)}
                          radarMatches={radarMatchesByElement.get(el.id) || []}
                          onStartResize={(e, target, handle) => {
                            setSelectedElementId(target.id);
                            setDragCursorPos({ x: e.clientX, y: e.clientY });
                            setDragState({
                              kind: 'resize',
                              elementId: target.id,
                              handle,
                              startClientX: e.clientX,
                              startClientY: e.clientY,
                              currentClientX: e.clientX,
                              currentClientY: e.clientY,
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
                </div>
              </div>

              {/* Bottom-Left Floating Canvas Viewport Controls Pill */}
              <div
                dir="ltr"
                onClick={e => e.stopPropagation()}
                onPointerDown={e => e.stopPropagation()}
                className="absolute bottom-3 left-3 z-40 inline-flex items-center gap-1 px-1.5 py-1 rounded-full bg-card/95 backdrop-blur-sm border border-border shadow-lg"
              >
                <button
                  type="button"
                  onClick={handleFitToScreen}
                  className={`h-7 px-2.5 rounded-full text-[11px] font-bold inline-flex items-center gap-1.5 transition-colors ${
                    isAutoFitActive
                      ? 'bg-primary text-primary-foreground'
                      : 'text-foreground hover:bg-muted'
                  }`}
                >
                  <Maximize2 size={12} />
                  <span>{tr('fitToScreenBtn')}</span>
                </button>

                <span className="h-4 w-px bg-border mx-0.5" />

                <button
                  type="button"
                  aria-label={tr('zoomOutBtn')}
                  title={tr('zoomOutBtn')}
                  disabled={zoom <= MIN_ZOOM}
                  onClick={() => adjustZoom(-ZOOM_STEP)}
                  className="w-7 h-7 rounded-full inline-flex items-center justify-center text-foreground hover:bg-muted disabled:opacity-40"
                >
                  <Minus size={12} />
                </button>

                <span className="min-w-[44px] text-center text-[11px] font-extrabold text-foreground tabular-nums">
                  {formatLatinNumber(Math.round(zoom * 100))}%
                </span>

                <button
                  type="button"
                  aria-label={tr('zoomInBtn')}
                  title={tr('zoomInBtn')}
                  disabled={zoom >= MAX_ZOOM}
                  onClick={() => adjustZoom(ZOOM_STEP)}
                  className="w-7 h-7 rounded-full inline-flex items-center justify-center text-foreground hover:bg-muted disabled:opacity-40"
                >
                  <Plus size={12} />
                </button>
              </div>

              {/* Subtle Pan Hint Pill */}
              <div
                dir={lang === 'ar' ? 'rtl' : 'ltr'}
                className="pointer-events-none hidden md:flex items-center px-2.5 py-1 rounded-full bg-card/85 backdrop-blur-xs border border-border/70 text-[10px] font-semibold text-muted-foreground absolute bottom-3 right-3 z-30"
              >
                {tr('panHint')}
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  );

  return (
    <>
      {isFullscreen && typeof document !== 'undefined'
        ? createPortal(
            <div
              dir={lang === 'ar' ? 'rtl' : 'ltr'}
              className="fixed inset-0 z-[9000] bg-background p-3 sm:p-5 flex flex-col overflow-hidden"
            >
              {studioCard}
            </div>,
            document.body
          )
        : studioCard}

      {/* Live Drag-to-Resize Physical Dimension Tooltip */}
      {draggedResizeElement && dragCursorPos && typeof document !== 'undefined' &&
        createPortal(
          <div
            dir="ltr"
            style={{
              left: `${dragCursorPos.x + 16}px`,
              top: `${Math.max(8, dragCursorPos.y - 36)}px`
            }}
            className="fixed z-[9500] pointer-events-none px-2.5 py-1 rounded-full bg-slate-900 text-white text-[11px] font-extrabold tabular-nums shadow-xl border border-white/15 whitespace-nowrap"
          >
            {tr('dimensionTooltipMeters')
              .replace(
                '{width}',
                formatLatinNumber(Number((draggedResizeElement.widthCells * draftLayout.cellSizeMeters).toFixed(1)))
              )
              .replace(
                '{height}',
                formatLatinNumber(Number((draggedResizeElement.heightCells * draftLayout.cellSizeMeters).toFixed(1)))
              )
              .replace('{cols}', formatLatinNumber(draggedResizeElement.widthCells))
              .replace('{rows}', formatLatinNumber(draggedResizeElement.heightCells))}
          </div>,
          document.body
        )}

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
    </>
  );
};
