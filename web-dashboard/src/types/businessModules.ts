export type ExpensePaymentMethod = 'Cash' | 'BankTransfer' | 'Check';
export type ExpensePaymentSource = 'CashDrawer' | 'BankAccount' | 'EWallet' | 'OwnerLoan' | 'External';
export type ExpenseGroupType = 'Fixed' | 'Variable' | 'Marketing' | 'HiddenLoss';
export type ExpenseStatus = 'Draft' | 'Pending' | 'Approved' | 'Posted' | 'Rejected' | 'Voided' | 'Reversed' | 'Reversal';

export interface ExpenseAllocation {
  id?: string;
  branchId: string;
  branchName?: string;
  allocatedAmount: number;
  allocationPercentage: number;
}

export interface ExpenseBudgetStatus {
  categoryId: string;
  categoryCode: string;
  categoryName: string;
  groupType: ExpenseGroupType | string;
  branchId?: string | null;
  branchName?: string | null;
  limitAmount: number;
  warningThresholdPercent: number;
  spentThisMonth: number;
  utilizationPercent: number;
  isWarning: boolean;
  isExceeded: boolean;
}

export interface ExpenseCategory {
  id: string;
  tenantId: string;
  code: string;
  name: string;
  nameAr?: string;
  groupType?: ExpenseGroupType | string;
  isDefault?: boolean;
  description?: string;
  monthlyBudgetCap?: number;
  budgetLimit?: number;
  totalSpent?: number;
  isActive: boolean;
  createdAt: string;
  updatedAt?: string;
}

export interface ExpenseVoucher {
  id: string;
  tenantId: string;
  voucherNo: string;
  categoryId: string;
  categoryCode?: string;
  categoryName?: string;
  groupType?: ExpenseGroupType | string;
  branchId?: string | null;
  treasuryAccountId: string;
  treasuryAccountName?: string;
  amount: number;
  currency: string;
  exchangeRate: number;
  recipient: string;
  paymentMethod: ExpensePaymentMethod;
  paymentSource?: ExpensePaymentSource | string;
  shiftId?: string | null;
  reversalOfExpenseId?: string | null;
  allocations?: ExpenseAllocation[] | null;
  budgetAlert?: ExpenseBudgetStatus | null;
  notes?: string;
  attachmentUrl?: string;
  status: ExpenseStatus;
  approvedBy?: string;
  approvedAt?: string;
  voidedAt?: string;
  voidedByUserId?: string;
  voidReason?: string;
  recurringExpenseId?: string;
  createdAt: string;
  createdBy?: string;
}

export interface ProfitabilityGroupBreakdown {
  groupType: string;
  amount: number;
  sharePercent: number;
  entryCount: number;
}

export interface ProfitabilityTopCategory {
  categoryId?: string | null;
  categoryCode: string;
  categoryName: string;
  groupType: string;
  amount: number;
  sharePercent: number;
}

export interface ProfitabilityBranchBreakdown {
  branchId?: string | null;
  branchName: string;
  allocatedAmount: number;
  unallocatedDirectAmount: number;
  totalAmount: number;
}

export interface ProfitabilityReport {
  periodStartUtc: string;
  periodEndUtc: string;
  periodDays: number;
  branchId?: string | null;
  grossSales: number;
  netSalesExclTax: number;
  collectedSales: number;
  creditAndInstallmentSales: number;
  totalReturnsDeducted: number;
  totalCogs: number;
  grossProfit: number;
  grossMarginPercent: number;
  fixedExpenses: number;
  variableExpenses: number;
  marketingExpenses: number;
  hiddenLossExpenses: number;
  quickCashExpenses: number;
  totalOperatingExpenses: number;
  unlinkedExpiryWriteOffLoss: number;
  unlinkedShrinkageLoss: number;
  unlinkedDamagedWriteOffLoss: number;
  totalUnlinkedLosses: number;
  trueNetProfit: number;
  netProfitMarginPercent: number;
  dailyBurnRate: number;
  monthlyBurnRate: number;
  contributionMarginRatioPercent: number;
  breakEvenRevenueTarget?: number | null;
  breakEvenProgressPercent: number;
  isBreakEvenReached: boolean;
  totalTreasuryLiquidity: number;
  cacheHit: boolean;
  groupBreakdown: ProfitabilityGroupBreakdown[];
  topExpenseCategories: ProfitabilityTopCategory[];
  branchBreakdown: ProfitabilityBranchBreakdown[];
  budgetStatuses: ExpenseBudgetStatus[];
  repairRevenue?: number;
  repairPartsCost?: number;
  repairLaborRevenue?: number;
}

export interface ProfitabilitySimulationRequest {
  fromDate?: string | null;
  toDate?: string | null;
  branchId?: string | null;
  fixedOverheadDelta: number;
  variableRatioDeltaPercent: number;
  marginDeltaPercent: number;
  salesGrowthDeltaPercent: number;
}

export interface ProfitabilitySimulationResult {
  baselineNetSales: number;
  baselineGrossProfit: number;
  baselineFixedExpenses: number;
  baselineVariableAndMarketing: number;
  baselineTrueNetProfit: number;
  baselineBreakEvenRevenue?: number | null;
  simulatedNetSales: number;
  simulatedCogs: number;
  simulatedGrossProfit: number;
  simulatedGrossMarginPercent: number;
  simulatedFixedExpenses: number;
  simulatedVariableAndMarketing: number;
  simulatedTotalExpenses: number;
  simulatedTrueNetProfit: number;
  simulatedNetProfitDelta: number;
  simulatedBreakEvenRevenue?: number | null;
  simulatedDailyBurnRate: number;
  simulatedMonthlyBurnRate: number;
  isProfitable: boolean;
}

export interface ProfitabilityInsightItem {
  code: string;
  severity: 'INFO' | 'WARNING' | 'CRITICAL' | string;
  categoryCode: string;
  branchName?: string | null;
  metrics: Record<string, string | number>;
}

export interface ProfitabilityInsightsResponse {
  periodStartUtc: string;
  periodEndUtc: string;
  currentTrueNetProfit: number;
  previousTrueNetProfit: number;
  dailyBurnRate: number;
  breakEvenRevenueTarget?: number | null;
  insights: ProfitabilityInsightItem[];
  narrativeSummary?: string | null;
  usedAiEnhancement: boolean;
}

export type RecurringFrequency = 'Monthly' | 'Weekly' | 'Yearly' | 'CustomDays';
export type RecurringExecutionMode = 'AutoPost' | 'RemindAndConfirm';

export interface RecurringExpenseRule {
  id: string;
  title: string;
  category: string;
  categoryId?: string | null;
  branchId?: string | null;
  cashBoxId?: string | null;
  paymentSource?: ExpensePaymentSource | string;
  autoPostEnabled?: boolean;
  amount: number;
  frequency: RecurringFrequency | string;
  dayOfMonth?: number | null;
  dayOfWeek?: number | null;
  intervalDays?: number | null;
  nextDueDate: string;
  lastExecutedDate?: string | null;
  lastRunDate?: string | null;
  executionMode: RecurringExecutionMode | string;
  isActive: boolean;
  isDue: boolean;
  projectedMonthlyAmount?: number;
  categoryMonthlyBudgetCap?: number | null;
  exceedsMonthlyCap?: boolean;
  notes?: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface UpsertRecurringExpensePayload {
  title: string;
  category: string;
  categoryId?: string | null;
  branchId?: string | null;
  cashBoxId?: string | null;
  paymentSource?: ExpensePaymentSource;
  autoPostEnabled?: boolean;
  amount: number;
  frequency: RecurringFrequency;
  dayOfMonth?: number | null;
  dayOfWeek?: number | null;
  intervalDays?: number | null;
  nextDueDate?: string | null;
  executionMode: RecurringExecutionMode;
  isActive: boolean;
  notes?: string | null;
}

export interface ConfirmRecurringExpensePayload {
  actualAmount?: number;
  cashBoxId?: string | null;
  paymentSource?: ExpensePaymentSource;
  shiftId?: string | null;
  notes?: string | null;
}

export type QuotationStatus = 'Draft' | 'Sent' | 'Accepted' | 'Expired' | 'Converted';

export interface SalesQuotationItem {
  id: string;
  quotationId: string;
  productId: string;
  productName: string;
  productSku: string;
  unit: string;
  quantity: number;
  unitPrice: number;
  discountPercent: number;
  discountAmount: number;
  taxPercent: number;
  taxAmount: number;
  total: number;
}

export interface SalesQuotation {
  id: string;
  tenantId: string;
  quotationNo: string;
  customerId?: string;
  customerName: string;
  customerPhone?: string;
  warehouseId: string;
  warehouseName?: string;
  date: string;
  validUntil: string;
  subtotal: number;
  discountTotal: number;
  taxTotal: number;
  total: number;
  currency: string;
  exchangeRate: number;
  notes?: string;
  terms?: string;
  status: QuotationStatus;
  convertedInvoiceId?: string;
  convertedInvoiceNo?: string;
  convertedAt?: string;
  createdAt: string;
  createdBy?: string;
  items: SalesQuotationItem[];
}

export interface PriceListItem {
  id: string;
  priceListId: string;
  productId: string;
  productName?: string;
  productSku?: string;
  basePrice: number;
  customPrice?: number;
  discountPercent: number;
  minQuantity: number;
  maxQuantity?: number;
}

export interface PriceList {
  id: string;
  tenantId: string;
  code: string;
  name: string;
  nameAr?: string;
  currency: string;
  isDefault: boolean;
  isActive: boolean;
  customerTier?: string;
  description?: string;
  createdAt: string;
  items: PriceListItem[];
}

export interface ProductQuantityTier {
  id: string;
  productId: string;
  productSku?: string;
  productName?: string;
  baseSellingPrice?: number;
  minQty: number;
  maxQty?: number | null;
  unitPrice: number;
  updatedAt?: string;
}

export interface ProductBundleItem {
  id: string;
  parentProductId: string;
  parentProductName?: string;
  parentProductSku?: string;
  parentBarcode?: string;
  parentSellingPrice?: number;
  childProductId: string;
  childProductName: string;
  childProductSku: string;
  quantity: number;
  unitPriceRatio: number;
  componentCostPrice?: number;
  componentSellingPrice?: number;
  availableStock?: number;
}

export interface ProductBundleRecord {
  bundleId: string;
  bundleSku: string;
  barcode?: string;
  bundleName: string;
  bundleSellingPrice: number;
  totalComponentsCost: number;
  totalComponentsRetailPrice: number;
  availableQuantity: number;
  components: Array<{
    id: string;
    componentProductId: string;
    componentProductName: string;
    componentProductSku: string;
    quantity: number;
    componentCostPrice: number;
    componentSellingPrice: number;
    availableStock: number;
  }>;
}

export type PurchaseReturnStatus = 'Draft' | 'Approved' | 'Rejected';
export type RefundMethod = 'SupplierCredit' | 'CashRefund';

export interface PurchaseReturnItem {
  id: string;
  returnId: string;
  productId: string;
  productName: string;
  productSku: string;
  returnedQty: number;
  purchasedQty: number;
  previouslyReturnedQty: number;
  unitCost: number;
  totalCost: number;
  reason?: string;
  batchNumber?: string;
}

export interface PurchaseReturn {
  id: string;
  tenantId: string;
  returnNo: string;
  originalBillId: string;
  originalBillNo: string;
  supplierId: string;
  supplierName: string;
  warehouseId: string;
  warehouseName?: string;
  treasuryAccountId?: string;
  treasuryAccountName?: string;
  totalAmount: number;
  currency: string;
  exchangeRate: number;
  refundMethod: RefundMethod;
  notes?: string;
  status: PurchaseReturnStatus;
  approvedBy?: string;
  approvedAt?: string;
  createdAt: string;
  createdBy?: string;
  items: PurchaseReturnItem[];
}

export type ProductSerialStatus = 'InStock' | 'Sold' | 'Returned' | 'Defective' | 'Transferred';
export type SerialWarrantyStatus = 'NotStarted' | 'NoWarranty' | 'Active' | 'Expired';

export interface ProductSerial {
  id: string;
  tenantId: string;
  productId: string;
  productName: string;
  productSku: string;
  serialNumber: string;
  warehouseId?: string;
  warehouseName?: string;
  supplierId?: string;
  supplierName?: string;
  purchaseBillId?: string;
  purchaseBillNo?: string;
  purchaseBillNumber?: string;
  purchaseDate?: string;
  customerId?: string;
  customerName?: string;
  salesInvoiceId?: string;
  salesInvoiceNo?: string;
  salesInvoiceNumber?: string;
  saleDate?: string;
  soldDate?: string;
  warrantyMonths: number;
  warrantyStartDate?: string;
  warrantyEndDate?: string;
  warrantyStatus?: SerialWarrantyStatus;
  isWarrantyActive?: boolean;
  remainingWarrantyDays?: number | null;
  status: ProductSerialStatus;
  notes?: string;
  createdAt: string;
  updatedAt?: string;
}

export interface SerialLookupResult {
  id?: string;
  serialNumber: string;
  productId: string;
  productName: string;
  productSku: string;
  status: ProductSerialStatus;
  warehouseName?: string;
  supplierName?: string;
  purchaseBillNo?: string;
  purchaseDate?: string;
  customerName?: string;
  salesInvoiceNo?: string;
  saleDate?: string;
  warrantyMonths: number;
  warrantyEndDate?: string;
  warrantyStatus?: SerialWarrantyStatus;
  isWarrantyActive: boolean;
  warrantyDaysRemaining: number;
}
