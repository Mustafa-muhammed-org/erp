import { toLatinDigits } from './formatters';
import type { ActiveShift } from '../services/storageService';
import type { Warehouse } from '../types/warehouse';

export function isStoreInternalWarehouse(wh: Partial<Warehouse> | null | undefined): boolean {
  if (!wh) return false;
  return Boolean(wh.isStoreInternal || wh.locationType === 'StoreInternal');
}

export function partitionSalesWarehouses(
  warehouses: Warehouse[],
  activeBranchId?: string | null
) {
  const active = (warehouses || []).filter(
    (w) => (w as { isActive?: boolean }).isActive !== false && w.status !== 'maintenance'
  );
  const realWarehouses = active.filter((w) => !isStoreInternalWarehouse(w));
  const branchWarehouses = active.filter((w) => isStoreInternalWarehouse(w));

  const cleanBranchId = activeBranchId && activeBranchId !== 'ALL' ? activeBranchId : null;
  const branchMatch = cleanBranchId
    ? branchWarehouses.find(
        (w) => w.ownerBranchId === cleanBranchId || w.branchId === cleanBranchId || w.id === cleanBranchId
      )
    : undefined;

  const defaultInStoreId =
    branchMatch?.id ||
    branchWarehouses[0]?.id ||
    active[0]?.id ||
    '';

  const defaultDispatchId =
    realWarehouses[0]?.id ||
    defaultInStoreId;

  return {
    activeWarehouses: active,
    realWarehouses,
    branchWarehouses,
    defaultInStoreId,
    defaultDispatchId,
  };
}

export function formatSalesWarehouseLabel(
  wh: Warehouse,
  lang: 'ar' | 'en',
  realPrefix: string
): string {
  const rawName = (lang === 'ar' ? wh.nameAr : (wh.nameEn || wh.nameAr)) || wh.nameAr || wh.nameEn || wh.code || wh.id;
  const code = wh.code?.trim();
  const displayName = code ? `${rawName} (${code})` : rawName;
  if (!isStoreInternalWarehouse(wh) && realPrefix) {
    return `${realPrefix}: ${displayName}`;
  }
  return displayName;
}

export function formatActiveShiftLabel(shift: ActiveShift | null | undefined): string {
  if (!shift) return '';
  const candidate =
    (shift as { shiftCode?: string; code?: string }).shiftCode ||
    (shift as { code?: string }).code ||
    shift.id ||
    '';
  return toLatinDigits(String(candidate).trim());
}
