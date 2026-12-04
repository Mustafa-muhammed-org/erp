export type BatchStatus =
  | 'Active'
  | 'NearExpiry'
  | 'Expired'
  | 'Quarantined'
  | 'Depleted'
  | 'WrittenOff';

export type ExpiryAlertLevel = 'Safe' | 'Warning' | 'Critical' | 'Expired';

export interface BatchSplitInput {
  batchNumber?: string;
  barcode?: string;
  productionDate?: string | null;
  expiryDate: string;
  quantity: number;
  allowExpiredQuarantineOverride?: boolean;
  notes?: string;
}

export interface InventoryBatchItem {
  id: string;
  warehouseId: string;
  warehouseName: string;
  branchId?: string | null;
  productId: string;
  productSku: string;
  productName: string;
  productBarcode?: string | null;
  productSellingPrice: number;
  batchNumber: string;
  barcode?: string | null;
  productionDate?: string | null;
  expiryDate: string;
  daysRemaining: number;
  initialQuantity: number;
  remainingQuantity: number;
  reservedQuantity: number;
  availableQuantity: number;
  unitCost: number;
  costValueAtRisk: number;
  status: BatchStatus | string;
  alertLevel: ExpiryAlertLevel | string;
  clearanceDiscountPercent?: number | null;
  clearanceBundleTag?: string | null;
  sourceType?: string | null;
  sourceId?: string | null;
  supplierId?: string | null;
  supplierName?: string | null;
  notes?: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface ExpiryRadarSummary {
  expiringWarningCount: number;
  criticalCount: number;
  expiredCount: number;
  quarantinedCount: number;
  warningValueAtRisk: number;
  criticalValueAtRisk: number;
  expiredLossValue: number;
  totalValueAtRisk: number;
  generatedAtUtc: string;
}

export interface BatchScanResult {
  scannedBatches: number;
  newlyNearExpiryCount: number;
  newlyCriticalCount: number;
  newlyExpiredCount: number;
  summary: ExpiryRadarSummary;
}

export interface AllocatedBatchDetail {
  batchId: string;
  batchNumber: string;
  expiryDate: string;
  quantity: number;
  clearanceDiscountPercent?: number | null;
  clearanceBundleTag?: string | null;
  alertLevel: string;
  daysRemaining: number;
}
