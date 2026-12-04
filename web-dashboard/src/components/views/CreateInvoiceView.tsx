import React, { useState, useEffect } from 'react';
import {
  FileText,
  Plus,
  Trash2,
  AlertTriangle,
  CheckCircle2,
  ArrowRight,
  ArrowLeft,
  Barcode,
  Search,
  Building2,
  User,
  CreditCard,
  Banknote,
  ShoppingBag,
  Zap,
  Package,
  Phone,
  MapPin,
  Tag,
  Receipt,
  Store,
  Wallet,
  Lock,
  Unlock,
  Truck
} from '@/components/shared/icons';
import type { Product, Warehouse, SalesInvoice, InvoiceLineItem, WarehouseDispatchOrder } from '../../types/warehouse';
import {
  fetchDeliveryDrivers,
  fetchDeliveryProviders,
  type DeliveryFeeBearer,
  type DeliveryMode,
  type DeliveryProviderDto,
  type DriverSummaryDto
} from '../../services/deliveryService';
import { UserProfile } from '../../types/rbac';
import {
  ActiveShift,
  getStoredActiveShift,
  getStoredCustomers,
  getStoredWarehouses,
  getStoredDispatchOrders,
  saveStoredDispatchOrders,
  createInstallmentContract,
  resolveQuantityUnitPrice,
  getStoredProductBundles,
  getEffectiveProductStock,
  resolveOrCreateLocalCustomer,
  getStoredTreasuryAccounts,
  getStoredLoyaltySettings,
  calculateLoyaltyCurrencyEquivalent,
  calculateProfitBasedEarnedPoints,
  resolveProductUnitCost
} from '../../services/storageService';
import SmartCustomerCombobox from '../SmartCustomerCombobox';
import LoyaltyCheckoutWidget from '../LoyaltyCheckoutWidget';
import { getTranslation } from '../../lib/i18n';
import { useSettings } from '../../context/settings-context';
import { useBranch } from '../../context/BranchContext';
import { syncWarehousesFromServer } from '../../services/purchasesService';
import { getStoredJwtToken, getTenantAuthHeaders } from '../../lib/api-client';
import { toLatinDigits } from '../../lib/formatters';
import {
  partitionSalesWarehouses,
  formatSalesWarehouseLabel,
  formatActiveShiftLabel
} from '../../lib/salesWarehouseUtils';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { Label } from '../ui/label';
import {
  Select,
  SelectTrigger,
  SelectValue,
  SelectContent,
  SelectItem,
  SelectGroup,
  SelectLabel
} from '../ui/select';

export interface CreateInvoiceViewProps {
  products: Product[];
  warehouses: Warehouse[];
  lang: 'ar' | 'en';
  currentUser: UserProfile;
  onInvoiceCreated: (invoice: SalesInvoice) => void | Promise<boolean | void>;
  onCancel: () => void;
  onNavigateToShifts?: () => void;
}

export default function CreateInvoiceView({
  products,
  warehouses: propWarehouses,
  lang,
  currentUser,
  onInvoiceCreated,
  onCancel,
  onNavigateToShifts
}: CreateInvoiceViewProps) {
  const isAr = lang === 'ar';
  const { settings, formatMoney, tenantCountryCode } = useSettings();
  const isIraqTenant = (tenantCountryCode === 'IQ' || settings?.tenantCountryCode === 'IQ');

  const [activeShift, setActiveShift] = useState<ActiveShift | null>(() => getStoredActiveShift());
  const isShiftActive = Boolean(activeShift && activeShift.status === 'ACTIVE');

  useEffect(() => {
    const syncShift = () => setActiveShift(getStoredActiveShift());
    syncShift();
    window.addEventListener('storage', syncShift);
    window.addEventListener('focus', syncShift);
    const interval = setInterval(syncShift, 2000);
    return () => {
      window.removeEventListener('storage', syncShift);
      window.removeEventListener('focus', syncShift);
      clearInterval(interval);
    };
  }, []);

  const [customersList, setCustomersList] = useState<any[]>(() => getStoredCustomers());
  const { activeBranchId } = useBranch();
  const [warehousesList, setWarehousesList] = useState<Warehouse[]>(() => {
    if (propWarehouses && propWarehouses.length > 0) return propWarehouses;
    return getStoredWarehouses();
  });

  useEffect(() => {
    if (propWarehouses && propWarehouses.length > 0) {
      setWarehousesList((prev) => {
        if (prev.length === 0) return propWarehouses;
        const map = new Map<string, Warehouse>();
        for (const w of propWarehouses) map.set(w.id, w);
        for (const w of prev) {
          if (!map.has(w.id)) map.set(w.id, w);
        }
        return Array.from(map.values());
      });
    }
  }, [propWarehouses]);

  useEffect(() => {
    let active = true;
    const token = getStoredJwtToken();
    if (!token) return;
    syncWarehousesFromServer({ includeRealWarehouses: true })
      .then((synced) => {
        if (active && Array.isArray(synced) && synced.length > 0) {
          setWarehousesList(synced);
        }
      })
      .catch(() => {
        if (active) {
          setFormError(getTranslation(lang, 'ui.salesInvoiceForm.warehousesLoadFailed'));
        }
      });
    return () => { active = false; };
  }, [activeBranchId, lang]);

  const {
    activeWarehouses,
    realWarehouses,
    branchWarehouses,
    defaultInStoreId,
    defaultDispatchId
  } = React.useMemo(
    () => partitionSalesWarehouses(warehousesList, activeBranchId),
    [warehousesList, activeBranchId]
  );

  // Pre-default to empty (= Walk-in Cash Customer "عميل نقدي")
  const [selectedCustomerId, setSelectedCustomerId] = useState<string | undefined>(undefined);
  const [customerName, setCustomerName] = useState<string>('');
  const [customerPhone, setCustomerPhone] = useState<string>('');
  const [customerAddress, setCustomerAddress] = useState<string>('');
  const [isSubmitting, setIsSubmitting] = useState<boolean>(false);

  // Warehouse & Fulfillment States (strictly resolve real warehouse IDs, never raw branch ID or WH-01 fallback)
  const [selectedWarehouseId, setSelectedWarehouseId] = useState<string>(() => defaultInStoreId);

  const isMultiWarehouse = currentUser?.features?.multiWarehouse !== false;

  const [dispenseMode, setDispenseMode] = useState<'IN_STORE' | 'WAREHOUSE_DISPATCH'>('IN_STORE');
  const [targetDispatchWarehouseId, setTargetDispatchWarehouseId] = useState<string>(() => defaultDispatchId);
  const activeWarehouseId = dispenseMode === 'WAREHOUSE_DISPATCH' ? targetDispatchWarehouseId : selectedWarehouseId;

  const [liveWarehouseStockMap, setLiveWarehouseStockMap] = useState<Record<string, number>>({});
  const [loadedStockWarehouseId, setLoadedStockWarehouseId] = useState<string>('');

  useEffect(() => {
    if (!activeWarehouseId || !getStoredJwtToken()) {
      return;
    }
    let cancelled = false;
    fetch(`/api/inventory/warehouse-stock?warehouseId=${encodeURIComponent(activeWarehouseId)}`, {
      headers: getTenantAuthHeaders()
    })
      .then(res => (res.ok ? res.json() : null))
      .then((rows: any[] | null) => {
        if (cancelled || !Array.isArray(rows)) return;
        const map: Record<string, number> = {};
        for (const r of rows) {
          const pid = String(r?.productId || r?.id || '').trim().toLowerCase();
          if (pid) {
            map[pid] = Math.max(0, Number(r?.availableQuantity ?? r?.quantity ?? 0));
          }
        }
        setLiveWarehouseStockMap(map);
        setLoadedStockWarehouseId(activeWarehouseId);
      })
      .catch(() => {
        // Keep product warehouseStocks fallback if offline
      });
    return () => {
      cancelled = true;
    };
  }, [activeWarehouseId, products.length]);

  useEffect(() => {
    if (activeWarehouses.length === 0) return;
    setSelectedWarehouseId((prev) =>
      activeWarehouses.some((w) => w.id === prev) ? prev : defaultInStoreId
    );
    setTargetDispatchWarehouseId((prev) =>
      activeWarehouses.some((w) => w.id === prev) ? prev : defaultDispatchId
    );
  }, [activeWarehouses, defaultInStoreId, defaultDispatchId]);

  // Auto-Behavior: When multiWarehouse is disabled, automatically enforce main default warehouse
  useEffect(() => {
    if (!isMultiWarehouse) {
      if (defaultInStoreId && selectedWarehouseId !== defaultInStoreId) {
        setSelectedWarehouseId(defaultInStoreId);
      }
      if (dispenseMode !== 'IN_STORE') {
        setDispenseMode('IN_STORE');
      }
    }
  }, [isMultiWarehouse, defaultInStoreId, selectedWarehouseId, dispenseMode]);

  // Product Selection & Line Items
  const [selectedProductId, setSelectedProductId] = useState<string>('');
  const [itemQtyInput, setItemQtyInput] = useState<string>('1');
  const itemQty = Math.max(0, parseInt(itemQtyInput, 10) || 0);
  const [barcodeQuery, setBarcodeQuery] = useState<string>('');
  const [lineItems, setLineItems] = useState<InvoiceLineItem[]>([]);

  // Financials & Payment (Strictly decoupled from POS shifts: routes to Safe / Bank Account)
  const [paymentMethod, setPaymentMethod] = useState<'cash' | 'credit' | 'card' | 'bank_transfer' | 'electronic' | 'installment' | 'cod'>('cash');
  const [includeDelivery, setIncludeDelivery] = useState<boolean>(false);
  const [deliveryMode, setDeliveryMode] = useState<DeliveryMode>('INTERNAL_DRIVER');
  const [selectedDriverId, setSelectedDriverId] = useState<string>('');
  const [selectedProviderId, setSelectedProviderId] = useState<string>('');
  const [deliverySecondaryPhone, setDeliverySecondaryPhone] = useState<string>('');
  const [deliveryGovernorate, setDeliveryGovernorate] = useState<string>(isAr ? 'بغداد' : 'Baghdad');
  const [deliveryDistrict, setDeliveryDistrict] = useState<string>('');
  const [deliveryAddress, setDeliveryAddress] = useState<string>('');
  const [deliveryLandmark, setDeliveryLandmark] = useState<string>('');
  const [deliveryNotes, setDeliveryNotes] = useState<string>('');
  const [deliveryFeeInput, setDeliveryFeeInput] = useState<string>('5000');
  const [deliveryFeeBearer, setDeliveryFeeBearer] = useState<DeliveryFeeBearer>('CUSTOMER');
  const [driversOptions, setDriversOptions] = useState<DriverSummaryDto[]>([]);
  const [providersOptions, setProvidersOptions] = useState<DeliveryProviderDto[]>([]);
  const [treasuryAccounts] = useState<any[]>(() => getStoredTreasuryAccounts());
  const [selectedTreasuryAccountId, setSelectedTreasuryAccountId] = useState<string>(() => {
    const accounts = getStoredTreasuryAccounts();
    return accounts.find(a => a.id === 'ACC-01' || a.type === 'CASH')?.id || accounts[0]?.id || 'ACC-01';
  });
  const [downPayment, setDownPayment] = useState<number>(0);
  const [installmentCount, setInstallmentCount] = useState<number>(6);
  const [guarantorName, setGuarantorName] = useState<string>('');
  const [guarantorPhone, setGuarantorPhone] = useState<string>('');
  const [discount, setDiscount] = useState<number>(0);
  const [redeemPoints, setRedeemPoints] = useState<number>(0);
  const [notes, setNotes] = useState<string>('');
  const [formError, setFormError] = useState<string>('');

  const loyaltySettings = settings.loyaltySettings || getStoredLoyaltySettings();
  const selectedCustomerObj = selectedCustomerId ? (customersList.find(c => c && c.id === selectedCustomerId) || null) : null;
  const isWalkInCustomer = !selectedCustomerObj || Boolean(selectedCustomerObj.isDefaultCashCustomer) || selectedCustomerId === 'CUST-WALKIN';

  // Automatically reset payment method to cash if user is not in Iraq and had electronic selected
  useEffect(() => {
    if (!isIraqTenant && paymentMethod === 'electronic') {
      setPaymentMethod('cash');
    }
  }, [isIraqTenant, paymentMethod]);

  useEffect(() => {
    if (!includeDelivery || !getStoredJwtToken()) return;
    let active = true;
    Promise.all([fetchDeliveryDrivers(lang), fetchDeliveryProviders(lang)])
      .then(([driversList, providersList]) => {
        if (!active) return;
        setDriversOptions(driversList || []);
        setProvidersOptions((providersList || []).filter((p) => p.isActive));
      })
      .catch((err: unknown) => {
        if (!active) return;
        const msg = err instanceof Error ? err.message : getTranslation(lang, 'errors.COMMON.ERR_NETWORK');
        setFormError(msg);
      });
    return () => {
      active = false;
    };
  }, [includeDelivery, lang]);

  // Auto-select sensible default Treasury account (Safe vs Bank) when payment method switches
  useEffect(() => {
    if (treasuryAccounts.length === 0) return;
    if (paymentMethod === 'card' || paymentMethod === 'bank_transfer' || paymentMethod === 'electronic') {
      const bankAcc = treasuryAccounts.find(a => a.type === 'BANK');
      if (bankAcc) {
        setSelectedTreasuryAccountId(bankAcc.id);
        return;
      }
    }
    if (paymentMethod === 'cash') {
      const cashSafe = treasuryAccounts.find(a => a.id === 'ACC-01' || a.type === 'CASH');
      if (cashSafe) setSelectedTreasuryAccountId(cashSafe.id);
    }
  }, [paymentMethod, treasuryAccounts]);

  // Tax calculation from settings
  const taxRatePercent = typeof settings?.taxRate === 'number' ? settings.taxRate : 0;
  const [applyTax] = useState<boolean>(() => Boolean(settings?.isTaxEnabled && taxRatePercent > 0));

  // Sync customer selection without confusing the user
  const handleCustomerSelect = (id: string) => {
    setSelectedCustomerId(id);
    if (id === 'WALK_IN') {
      setCustomerName(isAr ? 'عميل نقدي عام' : 'Walk-in Cash Customer');
      setCustomerPhone('');
      setCustomerAddress('');
      return;
    }
    const found = customersList.find(c => c.id === id);
    if (found) {
      setCustomerName(found.name || '');
      setCustomerPhone(found.phone || '');
      setCustomerAddress(found.city || found.address || '');
    }
  };

  // Barcode / SKU Fast Lookup
  const handleBarcodeLookup = (query: string) => {
    setBarcodeQuery(query);
    const clean = query.trim().toLowerCase();
    if (!clean) return;

    const matched = products.find(p => 
      p.barcode?.toLowerCase() === clean || 
      p.sku?.toLowerCase() === clean
    );

    if (matched) {
      setSelectedProductId(matched.id);
    }
  };

  const storedBundles = getStoredProductBundles();

  const resolveInvoiceAvailableStock = React.useCallback((product: Product): number => {
    if (!product) return 0;
    if (!product.isBundle && loadedStockWarehouseId && loadedStockWarehouseId === activeWarehouseId) {
      return Math.max(0, liveWarehouseStockMap[product.id.toLowerCase()] ?? 0);
    }
    return getEffectiveProductStock(product, products, storedBundles, activeWarehouseId);
  }, [loadedStockWarehouseId, activeWarehouseId, liveWarehouseStockMap, products, storedBundles]);

  // Add Item to Invoice
  const handleAddItem = () => {
    setFormError('');
    if (!selectedProductId) {
      setFormError(isAr ? 'يرجى اختيار مادة من القائمة أو مسح الباركود' : 'Please select an item or scan barcode');
      return;
    }

    const product = products.find(p => p.id === selectedProductId);
    if (!product) {
      setFormError(isAr ? 'المادة المحددة غير موجودة في النظام' : 'Selected product not found');
      return;
    }

    if (product.sellingPrice <= 0) {
      setFormError(isAr ? 'سعر بيع المادة غير صالح' : 'Product selling price must be greater than zero');
      return;
    }

    if (itemQty <= 0) {
      setFormError(isAr ? 'يرجى إدخال كمية صحيحة أكبر من الصفر' : 'Quantity must be greater than zero');
      return;
    }

    const availableStock = resolveInvoiceAvailableStock(product);
    if (availableStock <= 0) {
      setFormError(isAr ? `نفد رصيد هذه المادة في المخزن (${product.nameAr})` : `Item is out of stock (${product.nameEn || product.nameAr})`);
      return;
    }

    const existingIndex = lineItems.findIndex(i => i.productId === product.id);
    if (existingIndex >= 0) {
      const updated = [...lineItems];
      const newQty = updated[existingIndex].quantity + itemQty;
      if (newQty > availableStock) {
        setFormError(isAr 
          ? `الكمية الإجمالية (${newQty}) تتجاوز الرصيد المتوفر بالمخزن (${availableStock})` 
          : `Requested quantity exceeds available stock (${availableStock})`);
        return;
      }
      const tierRes = resolveQuantityUnitPrice(product, newQty);
      updated[existingIndex].quantity = newQty;
      updated[existingIndex].unitPrice = tierRes.unitPrice;
      updated[existingIndex].baseUnitPrice = tierRes.basePrice;
      updated[existingIndex].isQuantityTierApplied = tierRes.isTierApplied;
      updated[existingIndex].total = newQty * tierRes.unitPrice;
      setLineItems(updated);
    } else {
      if (itemQty > availableStock) {
        setFormError(isAr 
          ? `الكمية المطلوبة (${itemQty}) تتجاوز الرصيد المتوفر بالمخزن (${availableStock})` 
          : `Requested quantity exceeds available stock (${availableStock})`);
        return;
      }

      const tierRes = resolveQuantityUnitPrice(product, itemQty);
      const newItem: InvoiceLineItem = {
        id: `LI-${Date.now()}-${Math.floor(Math.random() * 1000)}`,
        productId: product.id,
        sku: product.sku,
        nameAr: product.nameAr,
        nameEn: product.nameEn || product.nameAr,
        quantity: itemQty,
        unitPrice: tierRes.unitPrice,
        baseUnitPrice: tierRes.basePrice,
        isQuantityTierApplied: tierRes.isTierApplied,
        unit: product.unit || (isAr ? 'قطعة' : 'pcs'),
        total: itemQty * tierRes.unitPrice
      };
      setLineItems([...lineItems, newItem]);
    }

    // Reset selection input
    setSelectedProductId('');
    setItemQtyInput('1');
    setBarcodeQuery('');
  };

  const handleUpdateQty = (index: number, delta: number) => {
    const updated = [...lineItems];
    const item = updated[index];
    const product = products.find(p => p.id === item.productId);
    const maxStock = product ? resolveInvoiceAvailableStock(product) : 999;
    const nextQty = item.quantity + delta;

    if (nextQty <= 0) {
      setLineItems(lineItems.filter((_, i) => i !== index));
      return;
    }

    if (nextQty > maxStock) {
      setFormError(isAr ? `الكمية لا يمكن أن تتجاوز الرصيد المتوفر (${maxStock})` : `Cannot exceed available stock (${maxStock})`);
      return;
    }

    const tierRes = resolveQuantityUnitPrice(
      product || { id: item.productId, sellingPrice: item.baseUnitPrice ?? item.unitPrice },
      nextQty
    );

    setFormError('');
    item.quantity = nextQty;
    item.unitPrice = tierRes.unitPrice;
    item.baseUnitPrice = tierRes.basePrice;
    item.isQuantityTierApplied = tierRes.isTierApplied;
    item.total = nextQty * tierRes.unitPrice;
    setLineItems(updated);
  };

  const handleRemoveLine = (index: number) => {
    setLineItems(lineItems.filter((_, i) => i !== index));
  };

  // Calculations
  const subtotal = lineItems.reduce((acc, i) => acc + i.total, 0);
  const totalUnits = lineItems.reduce((acc, i) => acc + i.quantity, 0);

  const manualDiscount = Math.min(discount, subtotal);
  const maxRedeemDiscountCap = Math.max(0, subtotal - manualDiscount);
  const loyaltyDiscountAmount = (redeemPoints > 0 && loyaltySettings.isLoyaltyEnabled && !isWalkInCustomer)
    ? Math.min(calculateLoyaltyCurrencyEquivalent(redeemPoints, loyaltySettings), maxRedeemDiscountCap)
    : 0;

  const estimatedEarnedPoints = (loyaltySettings.isLoyaltyEnabled && !isWalkInCustomer && lineItems.length > 0)
    ? (() => {
        const lineProfits = lineItems.reduce((sum, item) => {
          const prod = products.find(p => p.id === item.productId);
          const unitCost = resolveProductUnitCost(prod, products, storedBundles);
          return sum + (Number(item.unitPrice) - unitCost) * Number(item.quantity);
        }, 0);
        return calculateProfitBasedEarnedPoints(Math.max(0, lineProfits - manualDiscount - loyaltyDiscountAmount), loyaltySettings);
      })()
    : 0;

  // Financial safety validation
  const taxableAmount = Math.max(0, subtotal - manualDiscount - loyaltyDiscountAmount);
  const taxRate = taxRatePercent / 100;
  const taxAmount = applyTax ? taxableAmount * taxRate : 0;
  const grandTotal = Math.max(0, taxableAmount + taxAmount);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isSubmitting) return;
    setFormError('');

    const liveShift = getStoredActiveShift();
    setActiveShift(liveShift);
    if (!liveShift || liveShift.status !== 'ACTIVE') {
      setFormError(getTranslation(lang, 'ui.invoiceShiftGate.shiftClosedWhileEditing'));
      return;
    }

    const isCreditOrInstallment = paymentMethod === 'credit' || paymentMethod === 'installment';

    if (lineItems.length === 0) {
      setFormError(isAr ? 'يرجى إضافة مادة واحدة على الأقل إلى الفاتورة' : 'Please add at least one item to the invoice');
      return;
    }

    let resolvedCustomer;
    try {
      resolvedCustomer = resolveOrCreateLocalCustomer({
        customerId: selectedCustomerId,
        customerName: customerName.trim(),
        customerPhone: customerPhone.trim(),
        customerAddress: customerAddress.trim(),
        isCreditOrInstallment,
        saleAmount: grandTotal
      });
      if (resolvedCustomer.createdNew) {
        setCustomersList(getStoredCustomers());
      }
    } catch (custErr: any) {
      const code = custErr?.message;
      if (code === 'ERR_CREDIT_LIMIT_EXCEEDED') {
        setFormError(getTranslation(lang, 'ui.customerPicker.creditLimitExceeded').replace('{limit}', ''));
      } else {
        setFormError(getTranslation(lang, 'ui.customerPicker.creditRequiresCustomer'));
      }
      return;
    }

    if (discount > subtotal) {
      setFormError(isAr ? 'قيمة الخصم لا يمكن أن تتجاوز إجمالي الفاتورة' : 'Discount cannot exceed subtotal');
      return;
    }

    const parsedDeliveryFee = Math.max(0, Number(toLatinDigits(deliveryFeeInput || '0')) || 0);
    if (includeDelivery || paymentMethod === 'cod') {
      const effectivePhone = toLatinDigits(customerPhone.trim() || resolvedCustomer.customerPhone || '');
      const effectiveAddr = deliveryAddress.trim() || customerAddress.trim();
      if (!effectivePhone) {
        setFormError(getTranslation(lang, 'errors.DELIVERY.ERR_DELIVERY_PHONE_REQUIRED'));
        return;
      }
      if (!deliveryGovernorate.trim()) {
        setFormError(getTranslation(lang, 'errors.DELIVERY.ERR_DELIVERY_GOVERNORATE_REQUIRED'));
        return;
      }
      if (!effectiveAddr) {
        setFormError(getTranslation(lang, 'errors.DELIVERY.ERR_DELIVERY_ADDRESS_REQUIRED'));
        return;
      }
      if (deliveryMode === 'EXTERNAL_PROVIDER' && !selectedProviderId) {
        setFormError(getTranslation(lang, 'errors.DELIVERY.ERR_DELIVERY_PROVIDER_REQUIRED'));
        return;
      }
    }

    const isWarehouseDispatch = dispenseMode === 'WAREHOUSE_DISPATCH';
    const effectiveWarehouseId = (isWarehouseDispatch ? targetDispatchWarehouseId : selectedWarehouseId) || defaultInStoreId;
    const warehouseObj = activeWarehouses.find(w => w.id === effectiveWarehouseId) || activeWarehouses[0];
    const resolvedWarehouseName = warehouseObj
      ? (isAr ? warehouseObj.nameAr : (warehouseObj.nameEn || warehouseObj.nameAr))
      : '';

    const nextInvoiceNumber = `INV-${new Date().getFullYear()}-${Math.floor(1000 + Math.random() * 9000)}`;
    const invoiceId = `INV-${Date.now()}`;

    let dispatchOrder: WarehouseDispatchOrder | undefined;
    if (isWarehouseDispatch && !getStoredJwtToken()) {
      const expandedDispatchItems: WarehouseDispatchOrder['items'] = [];
      for (const it of lineItems) {
        const prod = products.find(p => p.id === it.productId);
        const bundleComps = storedBundles.filter(b => b.parentProductId === it.productId);
        if (prod?.isBundle || bundleComps.length > 0) {
          for (const bc of bundleComps) {
            const compProd = products.find(p => p.id === bc.childProductId || (bc.childProductSku && p.sku === bc.childProductSku));
            const reqQty = Math.ceil((Number(bc.quantity) || 1) * it.quantity);
            expandedDispatchItems.push({
              productId: bc.childProductId,
              productName: `${compProd?.nameAr || bc.childProductName} (${it.productName || it.nameAr || it.nameEn})`,
              sku: compProd?.sku || bc.childProductSku,
              quantity: reqQty,
              unitPrice: 0,
              totalPrice: 0,
              shelfLocation: compProd?.shelf || 'A-01'
            });
          }
        } else {
          expandedDispatchItems.push({
            productId: it.productId,
            productName: it.productName || it.nameAr || it.nameEn,
            sku: prod?.sku || 'SKU',
            quantity: it.quantity,
            unitPrice: 0,
            totalPrice: 0,
            shelfLocation: prod?.shelf || 'A-01'
          });
        }
      }

      dispatchOrder = {
        id: `DISP-${Date.now()}-${Math.floor(100 + Math.random() * 900)}`,
        invoiceId,
        invoiceNumber: nextInvoiceNumber,
        warehouseId: effectiveWarehouseId || 'WH-01',
        warehouseName: resolvedWarehouseName,
        customerName: resolvedCustomer.customerName,
        cashierName: currentUser.fullName || (isAr ? 'أمين الصندوق' : 'Cashier'),
        items: expandedDispatchItems,
        totalQuantity: totalUnits,
        status: 'PENDING',
        notes: isAr ? 'طلب صرف وتجهيز صادر مع فاتورة المبيعات' : 'Warehouse dispatch order issued with sales invoice',
        createdAt: new Date().toISOString()
      };

      const currentOrders = getStoredDispatchOrders();
      saveStoredDispatchOrders([dispatchOrder, ...currentOrders]);
    }

    let installmentContractId: string | undefined = undefined;
    if (paymentMethod === 'installment') {
      const remainingInstallment = Math.max(0, grandTotal - downPayment);
      const monthlyAmount = installmentCount > 0 ? Math.round(remainingInstallment / installmentCount) : 0;
      const contract = createInstallmentContract({
        invoiceId,
        customerId: resolvedCustomer.customerId,
        customerName: resolvedCustomer.customerName,
        guarantorName: guarantorName.trim(),
        guarantorPhone: guarantorPhone.trim(),
        totalCashPrice: subtotal,
        totalInstallmentPrice: grandTotal,
        downPayment,
        remainingAmount: remainingInstallment,
        installmentCount,
        monthlyAmount,
        startDate: new Date().toISOString(),
        notes: notes.trim()
      });
      installmentContractId = contract.id;
    }

    const chosenTreasury = treasuryAccounts.find(a => a.id === selectedTreasuryAccountId);
    const liveShiftForStamp = getStoredActiveShift();
    const shouldAttachDelivery = includeDelivery || paymentMethod === 'cod';
    const computedDeliveryCod = shouldAttachDelivery
      ? (paymentMethod === 'cod' ? grandTotal : 0) + (deliveryFeeBearer === 'CUSTOMER' ? parsedDeliveryFee : 0)
      : 0;

    const newInvoice: SalesInvoice = {
      id: invoiceId,
      invoiceNo: nextInvoiceNumber,
      customerId: resolvedCustomer.customerId,
      customerName: resolvedCustomer.customerName,
      customerPhone: customerPhone.trim() || resolvedCustomer.customerPhone || '',
      customerAddress: deliveryAddress.trim() || customerAddress.trim(),
      branchId: activeBranchId && activeBranchId !== 'ALL' ? activeBranchId : undefined,
      warehouseId: effectiveWarehouseId,
      targetWarehouseId: isWarehouseDispatch ? effectiveWarehouseId : undefined,
      warehouseName: resolvedWarehouseName,
      shiftId: liveShiftForStamp?.id || activeShift?.id || null,
      sourceModule: 'STANDARD_INVOICE',
      treasuryAccountId: paymentMethod !== 'credit' && paymentMethod !== 'cod' ? (selectedTreasuryAccountId || 'ACC-01') : undefined,
      treasuryAccountName: paymentMethod !== 'credit' && paymentMethod !== 'cod' ? (chosenTreasury?.nameAr || chosenTreasury?.name) : undefined,
      dispenseMode,
      fulfillmentStatus: isWarehouseDispatch ? 'PENDING_DISPATCH' : 'FULFILLED',
      dispatchOrderId: dispatchOrder?.id,
      receiptDispenseNotice: isWarehouseDispatch
        ? (isAr ? 'قيد التجهيز من المخزن - يرجى مراجعة أمين المخزن للاستلام' : 'Pending warehouse dispatch - please collect from warehouse')
        : (isAr ? 'مستلمة ومصروفة مباشرة' : 'Direct in-store fulfillment'),
      items: lineItems,
      itemsCount: totalUnits,
      subtotal,
      discount: manualDiscount + loyaltyDiscountAmount,
      tax: taxAmount,
      total: grandTotal,
      loyaltyPointsEarned: estimatedEarnedPoints,
      loyaltyPointsRedeemed: redeemPoints,
      loyaltyDiscountAmount,
      paymentMethod: paymentMethod === 'electronic' ? 'card' : paymentMethod,
      delivery: shouldAttachDelivery
        ? {
            deliveryMode,
            driverUserId: deliveryMode === 'INTERNAL_DRIVER' && selectedDriverId ? selectedDriverId : null,
            providerId: deliveryMode === 'EXTERNAL_PROVIDER' && selectedProviderId ? selectedProviderId : null,
            customerName: resolvedCustomer.customerName,
            primaryPhone: toLatinDigits(customerPhone.trim() || resolvedCustomer.customerPhone || ''),
            secondaryPhone: deliverySecondaryPhone ? toLatinDigits(deliverySecondaryPhone.trim()) : null,
            governorate: deliveryGovernorate.trim(),
            district: deliveryDistrict.trim() || null,
            address: (deliveryAddress.trim() || customerAddress.trim()),
            nearestLandmark: deliveryLandmark.trim() || null,
            deliveryNotes: deliveryNotes.trim() || null,
            deliveryFee: parsedDeliveryFee,
            feeBearer: deliveryFeeBearer,
            codAmountOverride: computedDeliveryCod
          }
        : undefined,
      installmentContractId,
      status: paymentMethod === 'credit' ? 'credit' : (paymentMethod === 'cod' ? 'pending' : 'paid'),
      date: new Date().toISOString().split('T')[0],
      dueDate: new Date(Date.now() + 30 * 24 * 60 * 60 * 1000).toISOString().split('T')[0],
      operator: currentUser.fullName || (isAr ? 'أمين الصندوق' : 'Cashier'),
      notes: notes.trim() || undefined
    };

    setIsSubmitting(true);
    try {
      await onInvoiceCreated(newInvoice);
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <div className="view-content-wrapper fade-in space-y-4" dir={isAr ? 'rtl' : 'ltr'}>
      {/* Top Header Bar - Clean & Minimalist */}
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3 pb-3 border-b border-border/60">
        <div className="flex items-center gap-3">
          <Button
            type="button"
            variant="outline"
            size="sm"
            onClick={onCancel}
            className="h-9 px-3 gap-1.5 rounded-lg border-border/80 text-foreground hover:bg-muted font-medium text-xs"
          >
            {isAr ? <ArrowRight size={15} /> : <ArrowLeft size={15} />}
            <span>{isAr ? 'العودة لسجل الفواتير' : 'Back to Invoices'}</span>
          </Button>

          <div className="flex items-center gap-2.5">
            <div className="w-8 h-8 rounded-lg bg-primary/10 text-primary flex items-center justify-center shrink-0">
              <Receipt className="w-4 h-4" />
            </div>
            <div>
              <h1 className="text-base font-bold text-foreground m-0 tracking-tight leading-tight">
                {isAr ? 'فاتورة مبيعات جديدة' : 'New Sales Invoice'}
              </h1>
              <span className="text-[11px] text-muted-foreground">
                {isAr ? 'إصدار فوري، خصم المخزون، وتوثيق المدفوعات' : 'Direct issuance, stock deduction, and billing'}
              </span>
            </div>
          </div>
        </div>

        {/* Tenant & Shift Scope Badges */}
        <div className="flex items-center gap-2 flex-wrap self-start sm:self-center">
          <span className={`inline-flex items-center gap-1.5 px-2.5 py-1 rounded-md text-xs font-bold border ${
            isShiftActive
              ? 'bg-emerald-500/10 text-emerald-700 dark:text-emerald-400 border-emerald-500/30'
              : 'bg-destructive/10 text-destructive border-destructive/30'
          }`}>
            {isShiftActive ? <Unlock size={12} /> : <Lock size={12} />}
            <span>
              {isShiftActive
                ? getTranslation(lang, 'ui.invoiceShiftGate.activeShiftLinkedBadge').replace('{shiftId}', formatActiveShiftLabel(activeShift))
                : getTranslation(lang, 'ui.invoiceShiftGate.noActiveShiftBadge')}
            </span>
          </span>
          <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-md text-xs font-medium bg-muted text-muted-foreground border border-border/70">
            <Store size={12} className="text-primary" />
            <span>{currentUser.tenantSlug ? `@${currentUser.tenantSlug}` : (isAr ? 'الفرع المباشر' : 'Direct Branch')}</span>
          </span>
        </div>
      </div>

      {/* Strict Shift Blocking Banner */}
      {!isShiftActive && (
        <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3 p-4 rounded-xl bg-destructive/10 border border-destructive/30 text-destructive animate-in fade-in duration-200">
          <div className="flex items-start gap-3">
            <div className="w-9 h-9 rounded-lg bg-destructive/15 flex items-center justify-center shrink-0 mt-0.5">
              <Lock className="w-4 h-4 text-destructive" />
            </div>
            <div className="space-y-1">
              <div className="text-sm font-bold">
                {getTranslation(lang, 'ui.invoiceShiftGate.noActiveShiftTitle')}
              </div>
              <p className="text-xs text-destructive/90 leading-relaxed m-0">
                {getTranslation(lang, 'ui.invoiceShiftGate.noActiveShiftMessage')}
              </p>
            </div>
          </div>
          {onNavigateToShifts && (
            <Button
              type="button"
              size="sm"
              onClick={onNavigateToShifts}
              className="h-9 px-4 text-xs font-bold bg-destructive text-destructive-foreground hover:bg-destructive/90 rounded-lg shrink-0 gap-1.5 cursor-pointer"
            >
              <Unlock size={14} />
              <span>{getTranslation(lang, 'ui.invoiceShiftGate.openShiftActionBtn')}</span>
            </Button>
          )}
        </div>
      )}

      {/* Error Alert Banner */}
      {formError && (
        <div className="flex items-center justify-between p-3 text-xs rounded-lg bg-destructive/10 border border-destructive/20 text-destructive animate-in fade-in duration-200">
          <div className="flex items-center gap-2">
            <AlertTriangle className="w-4 h-4 shrink-0" />
            <span className="font-semibold">{formError}</span>
          </div>
          <button
            type="button"
            onClick={() => setFormError('')}
            className="text-destructive/70 hover:text-destructive text-xs font-bold px-2 py-0.5 rounded cursor-pointer"
          >
            {isAr ? 'إغلاق' : 'Dismiss'}
          </button>
        </div>
      )}

      {/* Main Grid: Clean 75% Document Workspace vs 25% Cohesive Sidebar */}
      <form onSubmit={handleSubmit}>
        <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 items-start">
          
          {/* PRIMARY WORKSPACE: Customer & Items (75% on XL, 67% on LG) */}
          <div className="lg:col-span-8 xl:col-span-9 space-y-4 min-w-0">
            
            {/* Card 1: Customer & Fulfillment - Flat, Intuitive, No Nested Boxes */}
            <div className="bg-card border border-border/80 rounded-xl p-4 shadow-xs space-y-3.5">
              <div className="flex items-center justify-between border-b border-border/40 pb-2.5">
                <span className="text-xs font-bold text-foreground flex items-center gap-2">
                  <User size={14} className="text-primary" />
                  <span>{isAr ? 'بيانات العميل والتسليم' : 'Customer & Delivery'}</span>
                </span>
                <span className="text-[11px] text-muted-foreground">
                  {isAr ? 'افتراضي: عميل نقدي عام' : 'Default: Walk-in Cash'}
                </span>
              </div>

              {/* Row 1: Smart Creatable Customer Autocomplete */}
              <div>
                <SmartCustomerCombobox
                  lang={lang}
                  customers={customersList}
                  selectedCustomerId={selectedCustomerId}
                  customerName={customerName}
                  onChange={({ customerId, customerName: nextName, customer }) => {
                    setSelectedCustomerId(customerId);
                    setCustomerName(nextName);
                    setRedeemPoints(0);
                    if (customer) {
                      setCustomerPhone(customer.phone && customer.phone !== '—' ? customer.phone : '');
                      setCustomerAddress(customer.city || customer.address || '');
                    } else if (!nextName.trim()) {
                      setCustomerPhone('');
                      setCustomerAddress('');
                    }
                  }}
                  isCreditMode={paymentMethod === 'credit' || paymentMethod === 'installment'}
                  highlightError={Boolean(formError && (paymentMethod === 'credit' || paymentMethod === 'installment') && !customerName.trim() && !selectedCustomerId)}
                  inputId="invoice-smart-customer"
                />
                <LoyaltyCheckoutWidget
                  lang={lang}
                  customer={selectedCustomerObj}
                  isWalkIn={isWalkInCustomer}
                  loyaltySettings={loyaltySettings}
                  maxDiscountCap={maxRedeemDiscountCap}
                  appliedRedeemPoints={redeemPoints}
                  appliedDiscountAmount={loyaltyDiscountAmount}
                  onApplyRedeemPoints={setRedeemPoints}
                  estimatedEarnedPoints={estimatedEarnedPoints}
                  formatMoney={formatMoney}
                />
              </div>

              {/* Row 2: Phone Number & Fulfillment Switcher */}
              <div className="grid grid-cols-1 sm:grid-cols-2 gap-3.5 pt-0.5">
                {/* Phone Number */}
                <div className="space-y-1">
                  <Label htmlFor="custPhone" className="text-xs font-semibold text-foreground/80 flex items-center gap-1.5">
                    <Phone size={12} className="text-muted-foreground" />
                    <span>{isAr ? 'رقم الهاتف' : 'Phone Number'}</span>
                    <span className="text-[10px] text-muted-foreground font-normal">{isAr ? '(اختياري)' : '(Optional)'}</span>
                  </Label>
                  <Input
                    id="custPhone"
                    type="tel"
                    dir={customerPhone ? 'ltr' : (isAr ? 'rtl' : 'ltr')}
                    value={customerPhone}
                    onChange={(e) => setCustomerPhone(toLatinDigits(e.target.value))}
                    placeholder={getTranslation(lang, 'ui.salesInvoiceForm.phonePlaceholder')}
                    className="h-9 rounded-lg border border-border/80 bg-background text-xs font-sans text-start"
                  />
                </div>

                {/* Fulfillment / Dispense Toggle & Selectable Warehouse */}
                <div className="space-y-1.5">
                  <Label className="text-xs font-semibold text-foreground/80 flex items-center gap-1.5">
                    <Building2 size={12} className="text-muted-foreground" />
                    <span>{isAr ? 'طريقة الاستلام والمستودع' : 'Fulfillment & Warehouse'}</span>
                  </Label>

                  <div className="flex flex-col sm:flex-row sm:items-center gap-2">
                    {isMultiWarehouse && (
                      <div className="inline-flex p-0.5 bg-muted rounded-lg border border-border/60 shrink-0 w-fit">
                        <button
                          type="button"
                          onClick={() => {
                            setDispenseMode('IN_STORE');
                            setFormError('');
                          }}
                          className={`px-3 py-1.5 text-xs font-semibold rounded-md transition-all flex items-center gap-1 cursor-pointer ${
                            dispenseMode === 'IN_STORE'
                              ? 'bg-background text-foreground shadow-2xs font-bold'
                              : 'text-muted-foreground hover:text-foreground'
                          }`}
                        >
                          <Zap size={12} className={dispenseMode === 'IN_STORE' ? 'text-amber-500 fill-amber-500' : ''} />
                          <span>{isAr ? 'صرف مباشر' : 'Direct In-Store'}</span>
                        </button>
                        <button
                          type="button"
                          onClick={() => {
                            setDispenseMode('WAREHOUSE_DISPATCH');
                            setFormError('');
                          }}
                          className={`px-3 py-1.5 text-xs font-semibold rounded-md transition-all flex items-center gap-1 cursor-pointer ${
                            dispenseMode === 'WAREHOUSE_DISPATCH'
                              ? 'bg-background text-blue-600 shadow-2xs font-bold'
                              : 'text-muted-foreground hover:text-foreground'
                          }`}
                        >
                          <Package size={12} className={dispenseMode === 'WAREHOUSE_DISPATCH' ? 'text-blue-600' : ''} />
                          <span>{isAr ? 'تجهيز مستودع' : 'Warehouse Dispatch'}</span>
                        </button>
                      </div>
                    )}

                    {/* Clean Full-Name Selectable Warehouse Dropdown */}
                    <div className="flex-1 min-w-[230px]">
                      {dispenseMode === 'WAREHOUSE_DISPATCH' && isMultiWarehouse ? (
                        <Select
                          value={targetDispatchWarehouseId}
                          onValueChange={(val) => {
                            setTargetDispatchWarehouseId(val);
                            setFormError('');
                          }}
                        >
                          <SelectTrigger className="w-full min-h-9 border-blue-300 dark:border-blue-800 bg-blue-50/50 dark:bg-blue-950/20 text-blue-950 dark:text-blue-100 font-semibold text-xs rounded-lg">
                            <SelectValue placeholder={getTranslation(lang, 'ui.salesInvoiceForm.selectDispatchPlaceholder')} />
                          </SelectTrigger>
                          <SelectContent className="bg-popover text-popover-foreground border-border shadow-xl">
                            {realWarehouses.length > 0 && (
                              <SelectGroup>
                                <SelectLabel>{getTranslation(lang, 'ui.salesInvoiceForm.realWarehousesGroup')}</SelectLabel>
                                {realWarehouses.map((wh) => (
                                  <SelectItem key={wh.id} value={wh.id}>
                                    {formatSalesWarehouseLabel(wh, lang, '')}
                                  </SelectItem>
                                ))}
                              </SelectGroup>
                            )}
                            {branchWarehouses.length > 0 && (
                              <SelectGroup>
                                <SelectLabel>{getTranslation(lang, 'ui.salesInvoiceForm.branchWarehousesGroup')}</SelectLabel>
                                {branchWarehouses.map((wh) => (
                                  <SelectItem key={wh.id} value={wh.id}>
                                    {formatSalesWarehouseLabel(wh, lang, '')}
                                  </SelectItem>
                                ))}
                              </SelectGroup>
                            )}
                          </SelectContent>
                        </Select>
                      ) : (
                        <Select
                          value={selectedWarehouseId}
                          onValueChange={(val) => {
                            setSelectedWarehouseId(val);
                            setFormError('');
                          }}
                          disabled={activeWarehouses.length <= 1 && currentUser.role === 'BranchManager'}
                        >
                          <SelectTrigger className="w-full min-h-9 border-border/80 bg-background text-xs rounded-lg font-semibold">
                            <SelectValue placeholder={getTranslation(lang, 'ui.salesInvoiceForm.selectWarehousePlaceholder')} />
                          </SelectTrigger>
                          <SelectContent className="bg-popover text-popover-foreground border-border shadow-xl">
                            {branchWarehouses.length > 0 && (
                              <SelectGroup>
                                <SelectLabel>{getTranslation(lang, 'ui.salesInvoiceForm.branchWarehousesGroup')}</SelectLabel>
                                {branchWarehouses.map((wh) => (
                                  <SelectItem key={wh.id} value={wh.id}>
                                    {formatSalesWarehouseLabel(wh, lang, '')}
                                  </SelectItem>
                                ))}
                              </SelectGroup>
                            )}
                            {realWarehouses.length > 0 && (
                              <SelectGroup>
                                <SelectLabel>{getTranslation(lang, 'ui.salesInvoiceForm.realWarehousesGroup')}</SelectLabel>
                                {realWarehouses.map((wh) => (
                                  <SelectItem key={wh.id} value={wh.id}>
                                    {formatSalesWarehouseLabel(wh, lang, getTranslation(lang, 'ui.salesInvoiceForm.realWarehousePrefix'))}
                                  </SelectItem>
                                ))}
                              </SelectGroup>
                            )}
                          </SelectContent>
                        </Select>
                      )}
                    </div>
                  </div>
                </div>
              </div>
            </div>

            {/* Card 2: Items Table & Quick Insertion Bar */}
            <div className="bg-card border border-border/80 rounded-xl p-4 shadow-xs space-y-3.5">
              <div className="flex items-center justify-between border-b border-border/40 pb-2.5">
                <span className="text-xs font-bold text-foreground flex items-center gap-2">
                  <ShoppingBag size={14} className="text-primary" />
                  <span>{isAr ? 'أصناف ومواد الفاتورة' : 'Invoice Items'}</span>
                </span>
                <span className="text-xs font-semibold text-primary bg-primary/10 px-2 py-0.5 rounded-md font-mono">
                  {lineItems.length} {isAr ? 'أصناف' : 'items'} • {totalUnits} {isAr ? 'قطع' : 'units'}
                </span>
              </div>

              {/* Fast Item Insertion Bar - Smooth & Natural */}
              <div className="p-3 rounded-lg bg-muted/30 border border-border/60">
                <div className="grid grid-cols-1 sm:grid-cols-12 gap-2.5 items-end">
                  {/* Product Catalog Dropdown */}
                  <div className="sm:col-span-6 space-y-1">
                    <Label htmlFor="productSelect" className="text-xs font-semibold text-foreground/80 flex items-center gap-1.5">
                      <Tag size={12} className="text-muted-foreground" />
                      <span>{isAr ? 'اختيار المادة من الكتالوج' : 'Product Catalog'}</span>
                    </Label>
                    <Select
                      value={selectedProductId}
                      onValueChange={setSelectedProductId}
                    >
                      <SelectTrigger id="productSelect" className="h-9 rounded-lg border border-border/80 bg-background text-xs font-medium">
                        <SelectValue placeholder={isAr ? 'ابحث أو اختر الصنف...' : 'Select product...'} />
                      </SelectTrigger>
                      <SelectContent className="bg-popover text-popover-foreground border-border shadow-xl max-h-60">
                        {products.map((p) => {
                          const effStock = resolveInvoiceAvailableStock(p);
                          return (
                            <SelectItem key={p.id} value={p.id}>
                              {p.isBundle ? `[${getTranslation(lang, 'bundles.bundleBadge')}] ` : ''}
                              {isAr ? p.nameAr : (p.nameEn || p.nameAr)} — {formatMoney(p.sellingPrice)} ({isAr ? 'متاح:' : 'Avail:'} {toLatinDigits(effStock)})
                            </SelectItem>
                          );
                        })}
                      </SelectContent>
                    </Select>
                  </div>

                  {/* Barcode Quick Scan */}
                  <div className="sm:col-span-3 space-y-1">
                    <Label htmlFor="barcodeInput" className="text-xs font-semibold text-foreground/80 flex items-center gap-1.5">
                      <Barcode size={12} className="text-muted-foreground" />
                      <span>{isAr ? 'مسح الباركود / SKU' : 'Barcode / SKU'}</span>
                    </Label>
                    <Input
                      id="barcodeInput"
                      dir={barcodeQuery ? 'ltr' : (isAr ? 'rtl' : 'ltr')}
                      value={barcodeQuery}
                      onChange={(e) => handleBarcodeLookup(toLatinDigits(e.target.value))}
                      placeholder={getTranslation(lang, 'ui.salesInvoiceForm.barcodePlaceholder')}
                      className="h-9 rounded-lg border border-border/80 bg-background text-xs font-sans text-start"
                    />
                  </div>

                  {/* Quantity */}
                  <div className="sm:col-span-1 space-y-1">
                    <Label htmlFor="itemQty" className="text-xs font-semibold text-foreground/80">
                      {isAr ? 'الكمية' : 'Qty'}
                    </Label>
                    <Input
                      id="itemQty"
                      type="text"
                      inputMode="numeric"
                      dir="ltr"
                      value={itemQtyInput}
                      onChange={(e) => {
                        const western = e.target.value
                          .replace(/[\u0660-\u0669]/g, (c) => String(c.charCodeAt(0) - 0x0660))
                          .replace(/[\u06F0-\u06F9]/g, (c) => String(c.charCodeAt(0) - 0x06F0))
                          .replace(/\D/g, '');
                        setItemQtyInput(western);
                      }}
                      onBlur={() => {
                        const parsed = parseInt(itemQtyInput, 10);
                        if (!itemQtyInput || isNaN(parsed) || parsed < 1) {
                          setItemQtyInput('1');
                        }
                      }}
                      className="h-9 text-center font-bold font-mono rounded-lg border border-border/80 bg-background text-xs"
                    />
                  </div>

                  {/* Add Button */}
                  <div className="sm:col-span-2">
                    <Button
                      type="button"
                      onClick={handleAddItem}
                      className="w-full h-9 rounded-lg bg-primary text-primary-foreground shadow-xs hover:bg-primary/90 font-bold text-xs gap-1.5 cursor-pointer"
                    >
                      <Plus size={15} />
                      <span>{isAr ? 'إضافة' : 'Add Item'}</span>
                    </Button>
                  </div>
                </div>
              </div>

              {/* Items Table - Clean, Compact & Calming */}
              <div className="overflow-x-auto border border-border/80 rounded-lg bg-background">
                <table className="w-full text-xs text-start">
                  <thead>
                    <tr className="bg-muted/60 border-b border-border/80 text-muted-foreground font-semibold text-[11px]">
                      <th className="py-2 px-3 text-start">{isAr ? 'الصنف والرمز' : 'Item & SKU'}</th>
                      <th className="py-2 px-3 text-center">{isAr ? 'السعر' : 'Unit Price'}</th>
                      <th className="py-2 px-3 text-center">{isAr ? 'الكمية' : 'Quantity'}</th>
                      <th className="py-2 px-3 text-center">{isAr ? 'الإجمالي' : 'Total'}</th>
                      <th className="py-2 px-3 text-center w-10">{isAr ? 'إجراء' : 'Action'}</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-border/50">
                    {lineItems.length === 0 ? (
                      <tr>
                        <td colSpan={5} className="py-6 px-4 text-center">
                          <div className="flex flex-col items-center justify-center gap-1.5 text-muted-foreground">
                            <ShoppingBag className="w-5 h-5 opacity-40" />
                            <p className="text-xs font-medium text-foreground m-0">
                              {isAr ? 'لم تتم إضافة أي مادة للفاتورة بعد' : 'No items added to invoice yet'}
                            </p>
                            <span className="text-[11px] text-muted-foreground">
                              {isAr ? 'اختر مادة من القائمة أعلاه أو امسح الباركود لإضافتها مباشرة' : 'Select an item above or scan a barcode to add'}
                            </span>
                          </div>
                        </td>
                      </tr>
                    ) : (
                      lineItems.map((item, idx) => (
                        <tr key={item.id} className="hover:bg-muted/20 transition-colors">
                          <td className="py-2 px-3">
                            <strong className="block text-foreground font-semibold text-xs leading-snug">
                              {isAr ? item.nameAr : (item.nameEn || item.nameAr)}
                            </strong>
                            <span className="text-[10px] text-muted-foreground font-mono">{item.sku}</span>
                          </td>
                          <td className="py-2 px-3 text-center font-mono font-medium text-xs tabular-nums">
                            <div className="inline-flex flex-col items-center gap-0.5">
                              <span>{formatMoney(item.unitPrice)}</span>
                              {item.isQuantityTierApplied && (
                                <span className="inline-flex items-center gap-1 px-1.5 py-0.5 rounded text-[9.5px] font-sans font-bold bg-indigo-500/12 text-indigo-600 dark:text-indigo-400 border border-indigo-500/25">
                                  {getTranslation(lang === 'en' ? 'en' : 'ar', 'quantityPricing.tierAppliedBadge')}
                                </span>
                              )}
                            </div>
                          </td>
                          <td className="py-2 px-3 text-center">
                            <div className="inline-flex items-center gap-1.5 border border-border rounded-md px-1.5 py-0.5 bg-background shadow-2xs">
                              <button
                                type="button"
                                onClick={() => handleUpdateQty(idx, -1)}
                                className="w-4 h-4 flex items-center justify-center rounded text-muted-foreground hover:bg-muted font-bold text-xs cursor-pointer"
                              >
                                -
                              </button>
                              <span className="font-bold text-xs min-w-[18px] text-center font-mono">
                                {item.quantity}
                              </span>
                              <button
                                type="button"
                                onClick={() => handleUpdateQty(idx, 1)}
                                className="w-4 h-4 flex items-center justify-center rounded text-muted-foreground hover:bg-muted font-bold text-xs cursor-pointer"
                              >
                                +
                              </button>
                            </div>
                          </td>
                          <td className="py-2 px-3 text-center font-mono font-bold text-foreground text-xs">
                            {formatMoney(item.total)}
                          </td>
                          <td className="py-2 px-3 text-center">
                            <button
                              type="button"
                              onClick={() => handleRemoveLine(idx)}
                              className="text-destructive/70 hover:text-destructive p-1 rounded hover:bg-destructive/10 transition-colors cursor-pointer"
                              title={isAr ? 'حذف البند' : 'Remove item'}
                            >
                              <Trash2 size={14} />
                            </button>
                          </td>
                        </tr>
                      ))
                    )}
                  </tbody>
                </table>
              </div>
            </div>
          </div>

          {/* SIDEBAR: Unified Single Cohesive Card (Payment + Summary + Issue Action) */}
          <div className="lg:col-span-4 xl:col-span-3 space-y-4 lg:sticky lg:top-4">
            
            <div className="bg-card border border-border/80 rounded-xl p-4 shadow-xs space-y-4">
              <div className="flex items-center justify-between border-b border-border/40 pb-2.5">
                <span className="text-xs font-bold text-foreground flex items-center gap-2">
                  <CreditCard size={14} className="text-primary" />
                  <span>{isAr ? 'السداد والملخص المالي' : 'Payment & Summary'}</span>
                </span>
                <span className="text-[11px] text-muted-foreground font-mono">
                  {lineItems.length > 0 ? `${totalUnits} ${isAr ? 'قطع' : 'units'}` : ''}
                </span>
              </div>

              {/* Payment Mode Selector - No Emojis */}
              <div className="space-y-1">
                <Label htmlFor="paymentMethodSelect" className="text-xs font-semibold text-foreground/80 flex items-center gap-1">
                  <span>{isAr ? 'طريقة السداد' : 'Payment Method'}</span>
                  <span className="text-destructive font-bold">*</span>
                </Label>
                <Select
                  value={paymentMethod}
                  onValueChange={(val) => {
                    const next = val as typeof paymentMethod;
                    setPaymentMethod(next);
                    if (next === 'cod') {
                      setIncludeDelivery(true);
                    }
                  }}
                >
                  <SelectTrigger id="paymentMethodSelect" className="h-9 rounded-lg border border-border/80 bg-background text-xs font-medium">
                    <SelectValue placeholder={isAr ? 'اختر طريقة الدفع' : 'Select Payment Method'} />
                  </SelectTrigger>
                  <SelectContent className="bg-popover text-popover-foreground border-border shadow-xl">
                    <SelectItem value="cash">
                      {isAr ? 'نقداً (Cash)' : 'Cash Payment'}
                    </SelectItem>
                    <SelectItem value="credit">
                      {isAr ? 'آجل / ذمم مدينة (Credit Account)' : 'Credit / Receivables'}
                    </SelectItem>
                    <SelectItem value="card">
                      {isAr ? 'بطاقة مصرفية / جهاز POS' : 'POS Bank Card'}
                    </SelectItem>
                    <SelectItem value="bank_transfer">
                      {isAr ? 'حوالة / تحويل بنكي' : 'Bank Transfer'}
                    </SelectItem>
                    <SelectItem value="installment">
                      {isAr ? 'بيع بالتقسيط (Installment Plan)' : 'Installment Plan'}
                    </SelectItem>
                    <SelectItem value="cod">
                      {isAr ? 'الدفع عند الاستلام (توصيل COD)' : 'Cash on Delivery (COD)'}
                    </SelectItem>
                    {isIraqTenant && (
                      <SelectItem value="electronic">
                        {isAr ? 'دفع إلكتروني (زين كاش / كي كارد)' : 'E-Wallet (ZainCash / Qi)'}
                      </SelectItem>
                    )}
                  </SelectContent>
                </Select>
              </div>

              {/* Safe / Bank Account Selector for Paid Standard Sales Invoices */}
              {paymentMethod !== 'credit' && paymentMethod !== 'cod' && (
                <div className="space-y-1.5">
                  <div className="flex items-center justify-between gap-2">
                    <Label htmlFor="treasuryAccountSelect" className="text-xs font-semibold text-foreground/80 flex items-center gap-1.5 m-0">
                      <Wallet size={13} className="text-emerald-600" />
                      <span>{getTranslation(lang, 'ui.invoiceTreasury.safeBankLabel')}</span>
                    </Label>
                    <span className="inline-flex items-center px-2 py-0.5 rounded-full text-[10px] font-semibold bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border border-emerald-500/20">
                      {getTranslation(lang, 'ui.invoiceTreasury.independentBadge')}
                    </span>
                  </div>
                  <Select
                    value={selectedTreasuryAccountId}
                    onValueChange={setSelectedTreasuryAccountId}
                  >
                    <SelectTrigger id="treasuryAccountSelect" className="h-9 rounded-lg border border-border/80 bg-background text-xs font-medium">
                      <SelectValue placeholder={getTranslation(lang, 'ui.invoiceTreasury.selectTreasuryPlaceholder')} />
                    </SelectTrigger>
                    <SelectContent className="bg-popover text-popover-foreground border-border shadow-xl">
                      {treasuryAccounts.map((acc) => (
                        <SelectItem key={acc.id} value={acc.id}>
                          {isAr ? (acc.nameAr || acc.name) : (acc.nameEn || acc.name)}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                  <p className="text-[10.5px] text-muted-foreground m-0">
                    {getTranslation(lang, 'ui.invoiceTreasury.defaultMainSafeHint')}
                  </p>
                </div>
              )}

              {/* Installment Plan Configuration Box */}
              {paymentMethod === 'installment' && (
                <div className="p-3 rounded-xl bg-primary/5 border border-primary/20 space-y-2.5">
                  <div className="flex items-center justify-between">
                    <span className="text-xs font-bold text-foreground">
                      {isAr ? 'بيانات عقد البيع بالتقسيط' : 'Installment Contract Details'}
                    </span>
                    <span className="text-[11px] font-semibold text-primary font-mono">
                      {isAr ? 'القسط الشهري:' : 'Monthly:'} {formatMoney(installmentCount > 0 ? Math.round(Math.max(0, grandTotal - downPayment) / installmentCount) : 0)}
                    </span>
                  </div>

                  <div className="grid grid-cols-2 gap-2">
                    <div className="space-y-1">
                      <Label className="text-[11px] font-medium text-muted-foreground">
                        {isAr ? 'الدفعة الأولى (المقدمة)' : 'Down Payment'}
                      </Label>
                      <Input
                        type="number"
                        min={0}
                        max={grandTotal}
                        value={downPayment === 0 ? '' : downPayment}
                        onChange={(e) => setDownPayment(Math.max(0, parseFloat(e.target.value) || 0))}
                        placeholder="0.00"
                        className="h-8 rounded-lg border-border/80 bg-background text-xs font-mono"
                      />
                    </div>

                    <div className="space-y-1">
                      <Label className="text-[11px] font-medium text-muted-foreground">
                        {isAr ? 'مدة التقسيط' : 'Duration'}
                      </Label>
                      <Select
                        value={String(installmentCount)}
                        onValueChange={(val) => setInstallmentCount(parseInt(val, 10) || 6)}
                      >
                        <SelectTrigger className="h-8 rounded-lg border-border/80 bg-background text-xs font-medium">
                          <SelectValue />
                        </SelectTrigger>
                        <SelectContent className="bg-popover text-popover-foreground border-border shadow-xl">
                          <SelectItem value="3">{isAr ? '3 أشهر' : '3 Months'}</SelectItem>
                          <SelectItem value="6">{isAr ? '6 أشهر' : '6 Months'}</SelectItem>
                          <SelectItem value="12">{isAr ? '12 شهراً (سنة)' : '12 Months'}</SelectItem>
                          <SelectItem value="24">{isAr ? '24 شهراً (سنتان)' : '24 Months'}</SelectItem>
                        </SelectContent>
                      </Select>
                    </div>
                  </div>

                  <div className="grid grid-cols-2 gap-2">
                    <div className="space-y-1">
                      <Label className="text-[11px] font-medium text-muted-foreground">
                        {isAr ? 'اسم الكفيل / الضامن' : 'Guarantor Name'}
                      </Label>
                      <Input
                        value={guarantorName}
                        onChange={(e) => setGuarantorName(e.target.value)}
                        placeholder={isAr ? 'اسم الكفيل الثلاثي...' : 'Guarantor full name...'}
                        className="h-8 rounded-lg border-border/80 bg-background text-xs"
                      />
                    </div>
                    <div className="space-y-1">
                      <Label className="text-[11px] font-medium text-muted-foreground">
                        {isAr ? 'هاتف الكفيل' : 'Guarantor Phone'}
                      </Label>
                      <Input
                        type="tel"
                        dir={guarantorPhone ? 'ltr' : (isAr ? 'rtl' : 'ltr')}
                        inputMode="numeric"
                        value={guarantorPhone}
                        onChange={(e) => setGuarantorPhone(toLatinDigits(e.target.value))}
                        placeholder="07xxxxxxxxx"
                        className="h-8 rounded-lg border-border/80 bg-background text-xs font-sans text-start"
                      />
                    </div>
                  </div>
                </div>
              )}

              {/* Discount & Notes in Clean Grid */}
              <div className="grid grid-cols-2 gap-2.5 pt-0.5">
                <div className="space-y-1">
                  <Label htmlFor="discountInput" className="text-xs font-semibold text-foreground/80">
                    {isAr ? 'الخصم' : 'Discount'}
                  </Label>
                  <Input
                    id="discountInput"
                    type="number"
                    min={0}
                    max={subtotal}
                    value={discount === 0 ? '' : discount}
                    onChange={(e) => setDiscount(Math.max(0, parseFloat(e.target.value) || 0))}
                    placeholder="0.00"
                    className="h-8 rounded-lg border border-border/80 bg-background text-xs font-mono"
                  />
                </div>

                <div className="space-y-1">
                  <Label htmlFor="notesInput" className="text-xs font-semibold text-foreground/80">
                    {isAr ? 'ملاحظات' : 'Notes'}
                  </Label>
                  <Input
                    id="notesInput"
                    value={notes}
                    onChange={(e) => setNotes(e.target.value)}
                    placeholder={isAr ? 'اختياري...' : 'Optional...'}
                    className="h-8 rounded-lg border border-border/80 bg-background text-xs"
                  />
                </div>
              </div>

              <div className="border-t border-border/50 pt-2 space-y-2 text-xs">
                {/* Financial Breakdown */}
                <div className="flex justify-between text-muted-foreground">
                  <span>{isAr ? 'المجموع الفرعي:' : 'Subtotal:'}</span>
                  <span className="font-mono font-semibold text-foreground">{formatMoney(subtotal)}</span>
                </div>

                {manualDiscount > 0 && (
                  <div className="flex justify-between text-amber-600 dark:text-amber-400 font-medium">
                    <span>{isAr ? 'الخصم الممنوح:' : 'Discount:'}</span>
                    <span className="font-mono font-bold tabular-nums">-{formatMoney(manualDiscount)}</span>
                  </div>
                )}

                {loyaltyDiscountAmount > 0 && (
                  <div className="flex justify-between text-amber-600 dark:text-amber-400 font-bold">
                    <span className="tabular-nums">{getTranslation(lang, 'ui.loyalty.redeemDiscountApplied').replace('{points}', redeemPoints.toLocaleString('en-US'))}:</span>
                    <span className="font-mono tabular-nums">-{formatMoney(loyaltyDiscountAmount)}</span>
                  </div>
                )}

                {estimatedEarnedPoints > 0 && (
                  <div className="flex justify-between items-center text-emerald-600 dark:text-emerald-400 font-bold">
                    <span>{getTranslation(lang, 'ui.loyalty.pointsEarnedSummary')}:</span>
                    <span className="px-2 py-0.5 rounded-full bg-emerald-500/15 text-[10.5px] tabular-nums">
                      {getTranslation(lang, 'ui.loyalty.pointsEarnedBadge').replace('{points}', estimatedEarnedPoints.toLocaleString('en-US'))}
                    </span>
                  </div>
                )}

                {taxRatePercent > 0 && (
                  <div className="flex justify-between text-muted-foreground">
                    <span>{isAr ? `ضريبة القيمة المضافة (${taxRatePercent}%):` : `VAT (${taxRatePercent}%):`}</span>
                    <span className="font-mono font-semibold text-foreground">{formatMoney(taxAmount)}</span>
                  </div>
                )}
              </div>

              {/* Delivery & COD Dispatch Toggle + Fields */}
              <div className="p-3 rounded-xl border border-border/80 bg-muted/20 space-y-2.5">
                <label className="flex items-center justify-between cursor-pointer select-none">
                  <span className="flex items-center gap-2 text-xs font-bold text-foreground">
                    <Truck size={14} className="text-primary" />
                    <span>{getTranslation(lang, 'deliveryModule.attachDelivery')}</span>
                  </span>
                  <input
                    type="checkbox"
                    checked={includeDelivery || paymentMethod === 'cod'}
                    disabled={paymentMethod === 'cod'}
                    onChange={(e) => setIncludeDelivery(e.target.checked)}
                    className="h-4 w-4 accent-primary cursor-pointer"
                  />
                </label>

                {(includeDelivery || paymentMethod === 'cod') && (
                  <div className="space-y-2.5 pt-2 border-t border-border/60">
                    <div className="grid grid-cols-2 gap-1.5">
                      <button
                        type="button"
                        onClick={() => setDeliveryMode('INTERNAL_DRIVER')}
                        className={`px-2.5 py-1.5 rounded-lg text-[11px] font-bold border transition-all cursor-pointer ${
                          deliveryMode === 'INTERNAL_DRIVER'
                            ? 'bg-primary text-primary-foreground border-primary'
                            : 'bg-background text-muted-foreground border-border/80'
                        }`}
                      >
                        {getTranslation(lang, 'deliveryModule.internalDriver')}
                      </button>
                      <button
                        type="button"
                        onClick={() => setDeliveryMode('EXTERNAL_PROVIDER')}
                        className={`px-2.5 py-1.5 rounded-lg text-[11px] font-bold border transition-all cursor-pointer ${
                          deliveryMode === 'EXTERNAL_PROVIDER'
                            ? 'bg-primary text-primary-foreground border-primary'
                            : 'bg-background text-muted-foreground border-border/80'
                        }`}
                      >
                        {getTranslation(lang, 'deliveryModule.externalProvider')}
                      </button>
                    </div>

                    {deliveryMode === 'INTERNAL_DRIVER' ? (
                      <Select value={selectedDriverId || 'UNASSIGNED'} onValueChange={(v) => setSelectedDriverId(v === 'UNASSIGNED' ? '' : v)}>
                        <SelectTrigger className="h-8 rounded-lg border border-border/80 bg-background text-xs">
                          <SelectValue placeholder={getTranslation(lang, 'deliveryModule.selectDriver')} />
                        </SelectTrigger>
                        <SelectContent className="bg-popover text-popover-foreground border-border shadow-xl">
                          <SelectItem value="UNASSIGNED">{getTranslation(lang, 'deliveryModule.statuses.pending_preparation')}</SelectItem>
                          {driversOptions.map((drv) => (
                            <SelectItem key={drv.userId} value={drv.userId}>
                              {drv.fullName}
                            </SelectItem>
                          ))}
                        </SelectContent>
                      </Select>
                    ) : (
                      <Select
                        value={selectedProviderId}
                        onValueChange={(v) => {
                          setSelectedProviderId(v);
                          const matched = providersOptions.find((p) => p.id === v);
                          if (matched) setDeliveryFeeInput(String(matched.defaultFee ?? 0));
                        }}
                      >
                        <SelectTrigger className="h-8 rounded-lg border border-border/80 bg-background text-xs">
                          <SelectValue placeholder={getTranslation(lang, 'deliveryModule.selectProvider')} />
                        </SelectTrigger>
                        <SelectContent className="bg-popover text-popover-foreground border-border shadow-xl">
                          {providersOptions.map((prov) => (
                            <SelectItem key={prov.id} value={prov.id}>
                              {prov.name}
                            </SelectItem>
                          ))}
                        </SelectContent>
                      </Select>
                    )}

                    <div className="grid grid-cols-2 gap-2">
                      <Input
                        value={deliveryGovernorate}
                        onChange={(e) => setDeliveryGovernorate(e.target.value)}
                        placeholder={getTranslation(lang, 'deliveryModule.governorate')}
                        className="h-8 rounded-lg border-border/80 bg-background text-xs"
                      />
                      <Input
                        value={deliveryDistrict}
                        onChange={(e) => setDeliveryDistrict(e.target.value)}
                        placeholder={getTranslation(lang, 'deliveryModule.district')}
                        className="h-8 rounded-lg border-border/80 bg-background text-xs"
                      />
                    </div>

                    <Input
                      value={deliveryAddress}
                      onChange={(e) => setDeliveryAddress(e.target.value)}
                      placeholder={getTranslation(lang, 'deliveryModule.address')}
                      className="h-8 rounded-lg border-border/80 bg-background text-xs"
                    />

                    <div className="grid grid-cols-2 gap-2">
                      <Input
                        value={deliverySecondaryPhone}
                        dir={deliverySecondaryPhone ? 'ltr' : (isAr ? 'rtl' : 'ltr')}
                        onChange={(e) => setDeliverySecondaryPhone(toLatinDigits(e.target.value))}
                        placeholder={getTranslation(lang, 'deliveryModule.secondaryPhone')}
                        className="h-8 rounded-lg border-border/80 bg-background text-xs"
                      />
                      <Input
                        value={deliveryLandmark}
                        onChange={(e) => setDeliveryLandmark(e.target.value)}
                        placeholder={getTranslation(lang, 'deliveryModule.nearestLandmark')}
                        className="h-8 rounded-lg border-border/80 bg-background text-xs"
                      />
                    </div>

                    <div className="grid grid-cols-2 gap-2">
                      <div className="space-y-1">
                        <Label className="text-[11px] text-muted-foreground">{getTranslation(lang, 'deliveryModule.deliveryFee')}</Label>
                        <Input
                          type="number"
                          min={0}
                          dir="ltr"
                          value={deliveryFeeInput}
                          onChange={(e) => setDeliveryFeeInput(toLatinDigits(e.target.value))}
                          className="h-8 rounded-lg border-border/80 bg-background text-xs font-mono"
                        />
                      </div>
                      <div className="space-y-1">
                        <Label className="text-[11px] text-muted-foreground">{getTranslation(lang, 'deliveryModule.feeBearer')}</Label>
                        <Select value={deliveryFeeBearer} onValueChange={(v) => setDeliveryFeeBearer(v as DeliveryFeeBearer)}>
                          <SelectTrigger className="h-8 rounded-lg border-border/80 bg-background text-xs">
                            <SelectValue />
                          </SelectTrigger>
                          <SelectContent className="bg-popover text-popover-foreground border-border shadow-xl">
                            <SelectItem value="CUSTOMER">{getTranslation(lang, 'deliveryModule.feeBearers.CUSTOMER')}</SelectItem>
                            <SelectItem value="FREE">{getTranslation(lang, 'deliveryModule.feeBearers.FREE')}</SelectItem>
                            <SelectItem value="MERCHANT">{getTranslation(lang, 'deliveryModule.feeBearers.MERCHANT')}</SelectItem>
                          </SelectContent>
                        </Select>
                      </div>
                    </div>

                    <Input
                      value={deliveryNotes}
                      onChange={(e) => setDeliveryNotes(e.target.value)}
                      placeholder={getTranslation(lang, 'deliveryModule.deliveryNotes')}
                      className="h-8 rounded-lg border-border/80 bg-background text-xs"
                    />

                    <div className="flex items-center justify-between pt-1 text-[11px] font-bold">
                      <span className="text-muted-foreground">{getTranslation(lang, 'deliveryModule.codAmount')}:</span>
                      <span className="text-primary font-mono tabular-nums" dir="ltr">
                        {formatMoney(
                          (paymentMethod === 'cod' ? grandTotal : 0) +
                            (deliveryFeeBearer === 'CUSTOMER' ? Math.max(0, Number(toLatinDigits(deliveryFeeInput || '0')) || 0) : 0)
                        )}
                      </span>
                    </div>
                  </div>
                )}
              </div>

              {/* Grand Total Box - High Contrast, Clear & Focused */}
              <div className="p-3.5 rounded-lg bg-primary/5 border border-primary/25 space-y-0.5">
                <div className="flex items-center justify-between text-[11px] font-semibold text-muted-foreground">
                  <span>{isAr ? 'المبلغ الإجمالي المستحق' : 'Total Amount Due'}</span>
                  <span className={`px-2 py-0.5 rounded text-[10px] font-bold ${
                    paymentMethod === 'credit' 
                      ? 'bg-amber-500/15 text-amber-600 dark:text-amber-400' 
                      : paymentMethod === 'installment'
                      ? 'bg-blue-500/15 text-blue-600 dark:text-blue-400'
                      : paymentMethod === 'cod'
                      ? 'bg-purple-500/15 text-purple-600 dark:text-purple-400'
                      : 'bg-emerald-500/15 text-emerald-600 dark:text-emerald-400'
                  }`}>
                    {paymentMethod === 'credit' 
                      ? (isAr ? 'آجل' : 'Credit') 
                      : paymentMethod === 'installment'
                      ? (isAr ? 'أقساط مجدولة' : 'Installments')
                      : paymentMethod === 'cod'
                      ? 'COD'
                      : (isAr ? 'نقدي فوري' : 'Due Now')}
                  </span>
                </div>
                <div className="text-2xl font-black font-mono tracking-tight text-primary">
                  {formatMoney(grandTotal)}
                </div>
              </div>

              {/* Action Buttons */}
              <div className="pt-1 space-y-2">
                <Button
                  type="submit"
                  disabled={lineItems.length === 0 || !isShiftActive || isSubmitting}
                  className="w-full h-11 text-xs font-bold bg-primary text-primary-foreground shadow-xs hover:bg-primary/90 transition-all rounded-lg gap-2 disabled:opacity-40 cursor-pointer"
                >
                  <CheckCircle2 size={16} />
                  <span>
                    {isSubmitting
                      ? getTranslation(lang, 'ui.salesInvoiceForm.issuingBtn')
                      : (isAr ? 'إصدار وحفظ الفاتورة' : 'Issue Invoice')}
                  </span>
                </Button>

                <Button
                  type="button"
                  variant="outline"
                  onClick={onCancel}
                  className="w-full h-8 text-xs font-medium rounded-lg text-muted-foreground hover:text-foreground border-border/80"
                >
                  {isAr ? 'إلغاء والعودة' : 'Cancel & Return'}
                </Button>
              </div>
            </div>

          </div>

        </div>
      </form>
    </div>
  );
}
