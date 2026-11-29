import { Warehouse } from '../types/warehouse';
import { getTenantAuthHeaders } from '../lib/api-client';

const GUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/**
 * Identifier the server can resolve for a warehouse. Warehouses created in the dashboard keep
 * local ids such as "WH-02"; the server only knows them by their (per-tenant unique) code.
 */
export function warehouseApiRef(warehouse: Pick<Warehouse, 'id' | 'code'>): string {
  if (warehouse.id && GUID_PATTERN.test(warehouse.id)) return warehouse.id;
  return warehouse.code || warehouse.id;
}

export interface WarehouseSyncResult {
  ok: boolean;
  status?: number;
  errorCode?: string;
}

/**
 * Saves a locally stored warehouse to the server (creating it there if the server has not seen
 * it yet). `previousRef` is the server ref before a code change, so the right row gets renamed.
 */
export async function syncWarehouseToServer(
  warehouse: Warehouse,
  previousRef?: string
): Promise<WarehouseSyncResult> {
  const ref = previousRef || warehouseApiRef(warehouse);
  try {
    const res = await fetch(`/api/warehouses/${encodeURIComponent(ref)}`, {
      method: 'PUT',
      headers: { ...getTenantAuthHeaders(), 'Content-Type': 'application/json' },
      body: JSON.stringify({
        code: warehouse.code,
        name: warehouse.nameAr || warehouse.nameEn,
        location: warehouse.cityAr || warehouse.city || null,
        manager: warehouse.manager || null,
        phone: warehouse.phone || null,
        storageType: warehouse.storageType || null,
        type: warehouse.type || null,
        capacity: warehouse.capacity || null
      })
    });
    if (res.ok) return { ok: true, status: res.status };
    const body = await res.json().catch(() => null);
    return { ok: false, status: res.status, errorCode: body?.errorCode || `HTTP_${res.status}` };
  } catch {
    return { ok: false, errorCode: 'ERR_NETWORK' };
  }
}
