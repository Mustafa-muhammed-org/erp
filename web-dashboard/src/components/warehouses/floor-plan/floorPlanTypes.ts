import { getTranslation } from '../../../lib/i18n';

export type FloorElementType =
  | 'RACK'
  | 'SHOWCASE'
  | 'WORKBENCH'
  | 'DOOR'
  | 'WALL'
  | 'AISLE_LABEL';

export type ResizeHandleDirection = 'nw' | 'n' | 'ne' | 'e' | 'se' | 's' | 'sw' | 'w';

export const MIN_GRID_CELLS = 6;
export const MAX_GRID_CELLS = 120;

export interface FloorPlanLayoutSettings {
  gridCols: number;
  gridRows: number;
  cellSizeMeters: number;
  lengthMeters: number;
  widthMeters: number;
  updatedAt: string;
}

export interface FloorPlanBinItem {
  productId: string;
  sku: string;
  name: string;
  barcode: string;
  quantity: number;
  levelNumber: number;
  warehouseStockQuantity: number;
  minStockLevel: number;
}

export interface FloorPlanElement {
  id: string;
  elementType: FloorElementType;
  code: string | null;
  label: string;
  zoneName: string | null;
  posX: number;
  posY: number;
  widthCells: number;
  heightCells: number;
  rotation: 0 | 90;
  levelsCount: number;
  totalItems: number;
  totalPieces: number;
  occupancyPercent: number;
  hasLowStock: boolean;
  items: FloorPlanBinItem[];
  maxCapacity?: number | null;
}

export interface UnplacedWarehouseShelf {
  shelfId: string;
  code: string | null;
  name: string;
  zone: string | null;
  maxCapacity: number | null;
  itemCount: number;
  totalPieces: number;
}

export interface FloorPlanUnassignedProduct {
  productId: string;
  sku: string;
  name: string;
  barcode: string;
  totalStockQuantity: number;
  allocatedQuantity: number;
  unassignedQuantity: number;
}

export interface WarehouseFloorPlanData {
  warehouseId: string;
  warehouseCode: string;
  warehouseName: string;
  layout: FloorPlanLayoutSettings;
  elements: FloorPlanElement[];
  unassignedItemsCount: number;
  unassignedItems: FloorPlanUnassignedProduct[];
  unplacedShelves?: UnplacedWarehouseShelf[];
}

export interface ElementLevelBreakdown {
  levelNumber: number;
  totalItems: number;
  totalPieces: number;
  items: FloorPlanBinItem[];
}

export interface ElementLevelsDetail {
  elementId: string;
  warehouseId: string;
  elementType: FloorElementType;
  code: string | null;
  label: string;
  zoneName: string | null;
  levelsCount: number;
  levels: ElementLevelBreakdown[];
  maxCapacity?: number | null;
}

export interface ApiEnvelope<T> {
  success: boolean;
  data?: T;
  errorCode?: string;
  domain?: string;
}

export function resolveFloorPlanError(lang: 'ar' | 'en', errorCode?: string | null): string {
  const code = errorCode || 'ERR_UNKNOWN';
  const lookupKeys = [
    `errors.ERR.INVENTORY.${code}`,
    `errors.ERR.AUTH.${code}`,
    `errors.ERR.COMMON.${code}`,
    `errors.${code}`
  ];
  for (const key of lookupKeys) {
    const msg = getTranslation(lang, key);
    if (msg && msg !== key) return msg;
  }
  return getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN');
}

export function clampElementToGrid(
  el: FloorPlanElement,
  gridCols: number,
  gridRows: number
): FloorPlanElement {
  const widthCells = Math.max(1, Math.min(gridCols, el.widthCells));
  const heightCells = Math.max(1, Math.min(gridRows, el.heightCells));
  const posX = Math.max(0, Math.min(gridCols - widthCells, el.posX));
  const posY = Math.max(0, Math.min(gridRows - heightCells, el.posY));
  return { ...el, posX, posY, widthCells, heightCells };
}

export function isStorageElementType(type: FloorElementType): boolean {
  return type === 'RACK' || type === 'SHOWCASE';
}

export function boxesOverlap(
  a: Pick<FloorPlanElement, 'posX' | 'posY' | 'widthCells' | 'heightCells'>,
  b: Pick<FloorPlanElement, 'posX' | 'posY' | 'widthCells' | 'heightCells'>
): boolean {
  return (
    a.posX < b.posX + b.widthCells &&
    a.posX + a.widthCells > b.posX &&
    a.posY < b.posY + b.heightCells &&
    a.posY + a.heightCells > b.posY
  );
}

export function findFreeGridPosition(
  widthCells: number,
  heightCells: number,
  gridCols: number,
  gridRows: number,
  existing: FloorPlanElement[]
): { posX: number; posY: number } | null {
  for (let y = 0; y <= gridRows - heightCells; y++) {
    for (let x = 0; x <= gridCols - widthCells; x++) {
      const candidate = { posX: x, posY: y, widthCells, heightCells };
      if (!existing.some(other => boxesOverlap(candidate, other))) {
        return { posX: x, posY: y };
      }
    }
  }
  return null;
}

export function generateNextSequencedCode(
  sourceCode: string | null,
  existingCodes: Iterable<string | null>
): string | null {
  if (!sourceCode || !sourceCode.trim()) return null;
  const trimmed = sourceCode.trim();
  const used = new Set<string>();
  for (const code of existingCodes) {
    if (code && code.trim()) {
      used.add(code.trim().toUpperCase());
    }
  }

  const trailingDigits = /^(.*?)(\d+)$/.exec(trimmed);
  if (trailingDigits) {
    const prefix = trailingDigits[1];
    const numStr = trailingDigits[2];
    const padLen = numStr.length;
    let nextNum = Number(numStr) + 1;
    let candidate = `${prefix}${String(nextNum).padStart(padLen, '0')}`;
    while (used.has(candidate.toUpperCase())) {
      nextNum += 1;
      candidate = `${prefix}${String(nextNum).padStart(padLen, '0')}`;
    }
    return candidate;
  }

  let suffixNum = 2;
  let candidate = `${trimmed}-${suffixNum}`;
  while (used.has(candidate.toUpperCase())) {
    suffixNum += 1;
    candidate = `${trimmed}-${suffixNum}`;
  }
  return candidate;
}

export function createClientUuid(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  const hex = '0123456789abcdef';
  let out = '';
  for (let i = 0; i < 36; i++) {
    if (i === 8 || i === 13 || i === 18 || i === 23) out += '-';
    else if (i === 14) out += '4';
    else out += hex[Math.floor(Math.random() * 16)];
  }
  return out;
}
