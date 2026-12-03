import { getTenantAuthHeaders } from '../lib/api-client';
import { getTranslation } from '../lib/i18n';

export interface OpeningBalanceLineInput {
  productId?: string | null;
  sku?: string;
  barcode?: string;
  name?: string;
  unitOfMeasure?: string;
  categoryName?: string;
  quantity: number;
  costPrice: number;
  sellingPrice: number;
  shelfId?: string | null;
  shelfCode?: string | null;
  minStockLevel?: number;
}

export interface CreateOpeningBalanceRequest {
  warehouseId: string;
  effectiveDate?: string;
  notes?: string;
  sourceMode?: 'MANUAL' | 'EXCEL_IMPORT';
  items: OpeningBalanceLineInput[];
}

export interface OpeningBalanceDetectedColumn {
  columnIndex: number;
  headerName: string;
  mappedField?: string | null;
  autoMatched: boolean;
}

export interface OpeningBalancePreviewRow {
  rowNumber: number;
  existingProductId?: string | null;
  sku: string;
  barcode?: string | null;
  name: string;
  unitOfMeasure: string;
  categoryName: string;
  isNewProduct: boolean;
  existingQuantity: number;
  previousUnitCost: number;
  quantity: number;
  unitCost: number;
  resultingWeightedCost: number;
  sellingPrice: number;
  lineTotal: number;
  shelfId?: string | null;
  shelfCode?: string | null;
  isValid: boolean;
  errors: string[];
}

export interface OpeningBalanceBatchItem {
  id: string;
  productId: string;
  sku: string;
  barcode?: string | null;
  productName: string;
  unitOfMeasure: string;
  isNewProduct: boolean;
  quantity: number;
  previousQuantity: number;
  previousUnitCost: number;
  unitCost: number;
  resultingWeightedCost: number;
  sellingPrice: number;
  lineTotal: number;
  shelfId?: string | null;
  shelfCode?: string | null;
}

export interface OpeningBalanceBatch {
  id: string;
  referenceNumber: string;
  warehouseId: string;
  warehouseName: string;
  effectiveDate: string;
  status: string;
  sourceMode: 'MANUAL' | 'EXCEL_IMPORT' | string;
  totalItemsCount: number;
  totalUnitsCount: number;
  totalValuation: number;
  equityAccountCode: string;
  notes?: string | null;
  createdByUserId?: string | null;
  createdByName: string;
  createdAtUtc: string;
  items: OpeningBalanceBatchItem[];
}

export interface OpeningBalanceSummaryResponse {
  totalBatches: number;
  totalUnits: number;
  totalEquityValuation: number;
  batches: OpeningBalanceBatch[];
}

export interface OpeningBalanceImportResponse {
  dryRun: boolean;
  warehouseId: string;
  warehouseName: string;
  totalRows: number;
  validRows: number;
  invalidRows: number;
  totalUnitsCount: number;
  totalValuation: number;
  detectedColumns?: OpeningBalanceDetectedColumn[];
  rows: OpeningBalancePreviewRow[];
  batch?: OpeningBalanceBatch | null;
}

export interface WarehouseShelfOption {
  id: string;
  warehouseId: string;
  name: string;
  code?: string | null;
  zone?: string | null;
  isActive: boolean;
}

export function translateOpeningBalanceError(lang: 'ar' | 'en', code?: string | null, fallbackMsg?: string): string {
  if (!code) {
    return fallbackMsg || getTranslation(lang, 'errors.ERR_UNKNOWN');
  }
  const fromInventory = getTranslation(lang, `errors.ERR.INVENTORY.${code}`, '');
  if (fromInventory) return fromInventory;
  const fromRoot = getTranslation(lang, `errors.${code}`, '');
  if (fromRoot) return fromRoot;
  return fallbackMsg || code;
}

async function parseErrorOrThrow(res: Response, lang: 'ar' | 'en'): Promise<never> {
  let code: string | undefined;
  let msg: string | undefined;
  try {
    const payload = await res.json();
    code = payload?.errorCode || payload?.code;
    msg = payload?.message;
  } catch {
    msg = res.statusText;
  }
  const translated = translateOpeningBalanceError(lang, code, msg);
  const err = new Error(translated) as Error & { errorCode?: string; status?: number };
  err.errorCode = code;
  err.status = res.status;
  throw err;
}

export async function fetchOpeningBalanceBatches(
  lang: 'ar' | 'en',
  warehouseId?: string
): Promise<OpeningBalanceSummaryResponse> {
  const qs = new URLSearchParams();
  if (warehouseId && warehouseId !== 'ALL') {
    qs.set('warehouseId', warehouseId);
  }
  const url = `/api/inventory/opening-balances${qs.toString() ? `?${qs.toString()}` : ''}`;
  const res = await fetch(url, { headers: getTenantAuthHeaders() });
  if (!res.ok) {
    await parseErrorOrThrow(res, lang);
  }
  const body = await res.json();
  return body.data as OpeningBalanceSummaryResponse;
}

export async function createManualOpeningBalance(
  lang: 'ar' | 'en',
  request: CreateOpeningBalanceRequest
): Promise<OpeningBalanceBatch> {
  const res = await fetch('/api/inventory/opening-balances', {
    method: 'POST',
    headers: getTenantAuthHeaders(),
    body: JSON.stringify(request)
  });
  if (!res.ok) {
    await parseErrorOrThrow(res, lang);
  }
  const body = await res.json();
  return body.data as OpeningBalanceBatch;
}

export async function uploadOpeningBalanceExcel(
  lang: 'ar' | 'en',
  params: {
    warehouseId: string;
    file: File;
    dryRun: boolean;
    effectiveDate?: string;
    notes?: string;
    columnMapping?: Record<number, string>;
  }
): Promise<OpeningBalanceImportResponse> {
  const headers = getTenantAuthHeaders();
  delete headers['Content-Type'];

  const formData = new FormData();
  formData.append('warehouseId', params.warehouseId);
  formData.append('file', params.file);
  if (params.effectiveDate) {
    formData.append('effectiveDate', params.effectiveDate);
  }
  if (params.notes) {
    formData.append('notes', params.notes);
  }
  if (params.columnMapping && Object.keys(params.columnMapping).length > 0) {
    formData.append('columnMappingJson', JSON.stringify(params.columnMapping));
  }

  const res = await fetch(`/api/inventory/opening-balances/import-excel?dryRun=${params.dryRun ? 'true' : 'false'}`, {
    method: 'POST',
    headers,
    body: formData
  });
  if (!res.ok) {
    await parseErrorOrThrow(res, lang);
  }
  const body = await res.json();
  return body.data as OpeningBalanceImportResponse;
}

export async function downloadOpeningBalanceTemplate(
  lang: 'ar' | 'en',
  format: 'xlsx' | 'csv'
): Promise<void> {
  const headers = getTenantAuthHeaders();
  delete headers['Content-Type'];
  const res = await fetch(`/api/inventory/opening-balances/import-template?format=${format}`, {
    headers
  });
  if (!res.ok) {
    await parseErrorOrThrow(res, lang);
  }
  const blob = await res.blob();
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = format === 'csv'
    ? 'zilox-opening-balance-template.csv'
    : 'zilox-opening-balance-template.xlsx';
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  URL.revokeObjectURL(url);
}

export async function fetchWarehouseShelvesForOpeningBalance(
  warehouseId: string
): Promise<WarehouseShelfOption[]> {
  if (!warehouseId || warehouseId === 'ALL') return [];
  const res = await fetch(`/api/warehouses/${warehouseId}/shelves`, {
    headers: getTenantAuthHeaders()
  });
  if (!res.ok) return [];
  const rows = await res.json();
  if (!Array.isArray(rows)) return [];
  return rows
    .filter((s: WarehouseShelfOption) => s.isActive !== false)
    .map((s: WarehouseShelfOption) => ({
      id: String(s.id),
      warehouseId: String(s.warehouseId),
      name: String(s.name || ''),
      code: s.code ? String(s.code) : null,
      zone: s.zone ? String(s.zone) : null,
      isActive: s.isActive !== false
    }));
}
