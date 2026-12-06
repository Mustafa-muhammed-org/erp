import React, { useState, useEffect } from 'react';
import { 
  X, 
  Plus, 
  Minus, 
  Trash2, 
  CheckCircle2, 
  AlertTriangle, 
  Building2, 
  User, 
  Phone, 
  Tag, 
  CreditCard, 
  Banknote, 
  Clock, 
  ShoppingCart,
  Check,
  Zap,
  Package,
  Wallet,
  Lock,
  Unlock
} from '@/components/shared/icons';
import type { Product, Warehouse, SalesInvoice, InvoiceLineItem, WarehouseDispatchOrder } from '../../types/warehouse';
import { useSettings } from '../../context/settings-context';
import { useActiveShift, refreshActiveShift } from '../../services/activeShiftStore';
import { resolveShiftErrorMessage } from '../../services/shiftService';
import {
  getStoredWarehouses,
  getStoredAuthSession,
  getStoredDispatchOrders,
  saveStoredDispatchOrders,
  resolveQuantityUnitPrice,
  getStoredProductBundles,
  getEffectiveProductStock,
  getStoredCustomers,
  resolveOrCreateLocalCustomer,
  getStoredLoyaltySettings,
  calculateLoyaltyCurrencyEquivalent,
  calculateProfitBasedEarnedPoints,
  resolveProductUnitCost
} from '../../services/storageService';
import SmartCustomerCombobox from '../SmartCustomerCombobox';
import LoyaltyCheckoutWidget from '../LoyaltyCheckoutWidget';
import { getTranslation } from '../../lib/i18n';
import { ModalBackdropPortal } from '../ui/dialog';
import { useBranch } from '../../context/BranchContext';
import { syncWarehousesFromServer } from '../../services/purchasesService';
import {
  fetchTreasuryAccountsList,
  formatTreasuryErrorMessage,
  TreasuryAccountRecord
} from '../../services/treasuryService';
import { getStoredJwtToken } from '../../lib/api-client';
import { toLatinDigits } from '../../lib/formatters';
import {
  partitionSalesWarehouses,
  formatSalesWarehouseLabel
} from '../../lib/salesWarehouseUtils';

interface CreateInvoiceModalProps {
  isOpen: boolean;
  onClose: () => void;
  products: Product[];
  warehouses?: Warehouse[];
  lang: 'ar' | 'en';
  onCreateInvoice: (invoice: SalesInvoice) => void | Promise<boolean | void>;
  onNavigateToShifts?: () => void;
}

export default function CreateInvoiceModal({
  isOpen,
  onClose,
  products,
  warehouses: propWarehouses,
  lang,
  onCreateInvoice,
  onNavigateToShifts
}: CreateInvoiceModalProps) {
  const isAr = lang === 'ar';
  const { settings, formatMoney, currencySymbol } = useSettings();
  const { activeBranchId } = useBranch();
  const currentSession = getStoredAuthSession();
  const isMultiWarehouse = currentSession?.features?.multiWarehouse !== false;
  // The shift comes only from the server; the server binds the invoice to it again when saving.
  const shiftState = useActiveShift();
  const activeShift = shiftState.activeShift;
  const isShiftActive = Boolean(activeShift && activeShift.status === 'ACTIVE');

  const formatCurrency = (amount: number) => formatMoney(amount);

  // Dynamic warehouses scoped strictly to the current tenant + RealWarehouses
  const [availableWarehouses, setAvailableWarehouses] = useState<Warehouse[]>(() => {
    if (propWarehouses && propWarehouses.length > 0) return propWarehouses;
    return getStoredWarehouses();
  });

  const {
    activeWarehouses,
    realWarehouses,
    branchWarehouses,
    defaultInStoreId,
    defaultDispatchId
  } = React.useMemo(
    () => partitionSalesWarehouses(availableWarehouses, activeBranchId),
    [availableWarehouses, activeBranchId]
  );

  const [selectedInStoreWarehouseId, setSelectedInStoreWarehouseId] = useState<string>(() => defaultInStoreId);
  const [warehouseName, setWarehouseName] = useState<string>(() => {
    const first = activeWarehouses.find(w => w.id === defaultInStoreId) || activeWarehouses[0];
    return first ? (isAr ? (first.nameAr || first.nameEn) : (first.nameEn || first.nameAr)) : '';
  });

  const [dispenseMode, setDispenseMode] = useState<'IN_STORE' | 'WAREHOUSE_DISPATCH'>('IN_STORE');
  const [targetDispatchWarehouseId, setTargetDispatchWarehouseId] = useState<string>(() => defaultDispatchId);
  const [isSubmitting, setIsSubmitting] = useState(false);

  // Dynamic Tax configuration: Default 0% in Iraq / countries without general VAT
  const taxRatePercent = typeof settings?.taxRate === 'number' 
    ? settings.taxRate 
    : (settings?.tenantCountryCode === 'SA' ? 15 : 0);
  const [applyTax, setApplyTax] = useState<boolean>(() => Boolean(settings?.isTaxEnabled && taxRatePercent > 0));

  const [customersList, setCustomersList] = useState<any[]>(() => getStoredCustomers());
  const [selectedCustomerId, setSelectedCustomerId] = useState<string | undefined>(undefined);
  const [customerName, setCustomerName] = useState('');
  const [customerPhone, setCustomerPhone] = useState('');
  const [customerAddress, setCustomerAddress] = useState('');
  const [paymentMethod, setPaymentMethod] = useState<'cash' | 'card' | 'credit'>('cash');
  const [treasuryAccounts, setTreasuryAccounts] = useState<TreasuryAccountRecord[]>([]);
  const [selectedTreasuryAccountId, setSelectedTreasuryAccountId] = useState<string>('');
  const [selectedProductId, setSelectedProductId] = useState<string>(products[0]?.id || '');
  const [itemQty, setItemQty] = useState<number>(1);
  const [discount, setDiscount] = useState<number>(0);
  const [redeemPoints, setRedeemPoints] = useState<number>(0);
  const [lineItems, setLineItems] = useState<InvoiceLineItem[]>([]);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const loyaltySettings = settings.loyaltySettings || getStoredLoyaltySettings();
  const selectedCustomerObj = selectedCustomerId ? (customersList.find(c => c && c.id === selectedCustomerId) || null) : null;
  const isWalkInCustomer = !selectedCustomerObj || Boolean(selectedCustomerObj.isDefaultCashCustomer) || selectedCustomerId === 'CUST-WALKIN';

  // Sync prop warehouses
  useEffect(() => {
    if (propWarehouses && propWarehouses.length > 0) {
      setAvailableWarehouses(propWarehouses);
    }
  }, [propWarehouses]);

  // Real-time backend query for tenant warehouses including accessible RealWarehouses
  useEffect(() => {
    if (!isOpen) return;
    let isMounted = true;
    const token = getStoredJwtToken();
    if (!token) return;
    syncWarehousesFromServer({ includeRealWarehouses: true })
      .then((mapped) => {
        if (isMounted && Array.isArray(mapped) && mapped.length > 0) {
          setAvailableWarehouses(mapped);
        }
      })
      .catch(() => {
        if (isMounted) {
          setErrorMsg(getTranslation(lang, 'ui.salesInvoiceForm.warehousesLoadFailed'));
        }
      });
    return () => { isMounted = false; };
  }, [isOpen, activeBranchId, lang]);

  useEffect(() => {
    if (activeWarehouses.length === 0) return;
    setSelectedInStoreWarehouseId((prev) => {
      const nextId = activeWarehouses.some((w) => w.id === prev) ? prev : defaultInStoreId;
      const wh = activeWarehouses.find((w) => w.id === nextId);
      if (wh) setWarehouseName(isAr ? (wh.nameAr || wh.nameEn) : (wh.nameEn || wh.nameAr));
      return nextId;
    });
    setTargetDispatchWarehouseId((prev) =>
      activeWarehouses.some((w) => w.id === prev) ? prev : defaultDispatchId
    );
  }, [activeWarehouses, defaultInStoreId, defaultDispatchId, isAr]);

  useEffect(() => {
    if (!isOpen) return;
    let cancelled = false;
    fetchTreasuryAccountsList(false)
      .then(rows => {
        if (cancelled) return;
        setTreasuryAccounts(rows);
        setSelectedTreasuryAccountId(prev => {
          if (prev && rows.some(a => a.id === prev)) return prev;
          return (rows.find(a => a.isDefaultPos) || rows.find(a => a.accountType === 'Cashbox') || rows[0])?.id || '';
        });
      })
      .catch(err => {
        if (cancelled) return;
        setTreasuryAccounts([]);
        setSelectedTreasuryAccountId('');
        setErrorMsg(formatTreasuryErrorMessage(err, lang));
      });
    return () => {
      cancelled = true;
    };
  }, [isOpen, lang]);

  if (!isOpen) return null;

  const storedBundles = getStoredProductBundles();
  const selectedProduct = products.find(p => p.id === selectedProductId) || products[0];
  const selectedProductStock = selectedProduct
    ? getEffectiveProductStock(selectedProduct, products, storedBundles)
    : 0;

  const handleAddItemFromSelector = () => {
    if (!selectedProduct) return;
    if (itemQty <= 0) {
      setErrorMsg(isAr ? 'يرجى إدخال كمية صحيحة أكبر من الصفر' : 'Quantity must be greater than zero');
      return;
    }
    if (itemQty > selectedProductStock) {
      setErrorMsg(isAr ? `الكمية المطلوبة (${itemQty}) تتجاوز الرصيد المتاح (${selectedProductStock}) في المخزن!` : `Requested quantity exceeds stock (${selectedProductStock})`);
      return;
    }

    setErrorMsg(null);

    const existingIndex = lineItems.findIndex(i => i.productId === selectedProduct.id);
    if (existingIndex >= 0) {
      const updated = [...lineItems];
      const newQty = updated[existingIndex].quantity + itemQty;
      if (newQty > selectedProductStock) {
        setErrorMsg(isAr ? `إجمالي الكمية المطلوبة تتجاوز الرصيد المتاح بالمخزن (${selectedProductStock})` : 'Total item quantity exceeds stock');
        return;
      }
      const tierRes = resolveQuantityUnitPrice(selectedProduct, newQty);
      updated[existingIndex].quantity = newQty;
      updated[existingIndex].unitPrice = tierRes.unitPrice;
      updated[existingIndex].baseUnitPrice = tierRes.basePrice;
      updated[existingIndex].isQuantityTierApplied = tierRes.isTierApplied;
      updated[existingIndex].total = newQty * tierRes.unitPrice;
      setLineItems(updated);
    } else {
      const tierRes = resolveQuantityUnitPrice(selectedProduct, itemQty);
      const newItem: InvoiceLineItem = {
        id: `LI-${Date.now()}-${Math.floor(Math.random() * 1000)}`,
        productId: selectedProduct.id,
        sku: selectedProduct.sku,
        nameAr: selectedProduct.nameAr,
        nameEn: selectedProduct.nameEn,
        quantity: itemQty,
        unitPrice: tierRes.unitPrice,
        baseUnitPrice: tierRes.basePrice,
        isQuantityTierApplied: tierRes.isTierApplied,
        unit: selectedProduct.unit,
        total: itemQty * tierRes.unitPrice
      };
      setLineItems([...lineItems, newItem]);
    }

    setItemQty(1);
  };

  const handleUpdateItemQty = (index: number, delta: number) => {
    const updated = [...lineItems];
    const item = updated[index];
    const product = products.find(p => p.id === item.productId);
    const maxStock = product ? getEffectiveProductStock(product, products, storedBundles) : 999;
    const newQty = item.quantity + delta;

    if (newQty <= 0) {
      handleRemoveItem(index);
      return;
    }

    if (newQty > maxStock) {
      setErrorMsg(isAr ? `الكمية لا يمكن أن تتجاوز الرصيد المتاح بالمخزن (${maxStock})` : `Cannot exceed stock (${maxStock})`);
      return;
    }

    const tierRes = resolveQuantityUnitPrice(
      product || { id: item.productId, sellingPrice: item.baseUnitPrice ?? item.unitPrice },
      newQty
    );

    setErrorMsg(null);
    item.quantity = newQty;
    item.unitPrice = tierRes.unitPrice;
    item.baseUnitPrice = tierRes.basePrice;
    item.isQuantityTierApplied = tierRes.isTierApplied;
    item.total = newQty * tierRes.unitPrice;
    setLineItems(updated);
  };

  const handleRemoveItem = (index: number) => {
    setLineItems(lineItems.filter((_, i) => i !== index));
  };

  const getProductFloor = (prodId: string): number => {
    const prod = products.find(p => p.id === prodId);
    if (!prod) return 0;
    return prod.minSellingPrice !== undefined ? prod.minSellingPrice : Math.round(prod.sellingPrice * 0.88);
  };

  const subtotal = lineItems.reduce((sum, item) => sum + item.total, 0);

  // Check if any individual line item is below its floor price (quantity tiers bypass manual floor error)
  const hasLineItemFloorBreach = lineItems.some(item => {
    if (item.isQuantityTierApplied) return false;
    const floor = getProductFloor(item.productId);
    return item.unitPrice < floor;
  });

  // Total floor minimum cost of all items in invoice
  const invoiceFloorTotal = lineItems.reduce((sum, item) => {
    const floor = item.isQuantityTierApplied ? item.unitPrice : getProductFloor(item.productId);
    return sum + (floor * item.quantity);
  }, 0);

  // Check if total discount causes invoice to breach total floor
  const isDiscountBreachingFloor = subtotal > 0 && (subtotal - discount) < invoiceFloorTotal;

  const isFloorBreached = hasLineItemFloorBreach || isDiscountBreachingFloor;
  const isDiscountExceedingSubtotal = discount > subtotal;
  const isDiscountBlocked = isDiscountExceedingSubtotal || isFloorBreached;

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

  const taxableAmount = Math.max(0, subtotal - manualDiscount - loyaltyDiscountAmount);
  const taxRate = taxRatePercent / 100;
  const tax = applyTax ? taxableAmount * taxRate : 0;
  const total = Math.max(0, taxableAmount + tax);
  const totalUnits = lineItems.reduce((acc, i) => acc + i.quantity, 0);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    const latestShift = await refreshActiveShift();
    if (latestShift.status === 'error') {
      setErrorMsg(resolveShiftErrorMessage(lang, latestShift.error));
      return;
    }
    const liveShift = latestShift.status === 'ready' ? latestShift.data.activeShift : null;
    if (!liveShift || liveShift.status !== 'ACTIVE') {
      setErrorMsg(getTranslation(lang, 'ui.invoiceShiftGate.shiftClosedWhileEditing'));
      return;
    }

    if (lineItems.length === 0) {
      setErrorMsg(isAr ? 'يرجى إضافة صنف واحد على الأقل إلى الفاتورة' : 'Please add at least one line item');
      return;
    }

    if (paymentMethod !== 'credit' && !treasuryAccounts.some(a => a.id === selectedTreasuryAccountId)) {
      setErrorMsg(formatTreasuryErrorMessage({ errorCode: 'ERR_TREASURY_ACCOUNT_REQUIRED' }, lang));
      return;
    }

    let resolvedCustomer;
    try {
      resolvedCustomer = resolveOrCreateLocalCustomer({
        customerId: selectedCustomerId,
        customerName: customerName.trim(),
        customerPhone: customerPhone.trim(),
        customerAddress: customerAddress.trim(),
        isCreditOrInstallment: paymentMethod === 'credit',
        saleAmount: total
      });
      if (resolvedCustomer.createdNew) {
        setCustomersList(getStoredCustomers());
      }
    } catch (custErr: any) {
      if (custErr?.message === 'ERR_CREDIT_LIMIT_EXCEEDED') {
        setErrorMsg(getTranslation(lang, 'ui.customerPicker.creditLimitExceeded').replace('{limit}', ''));
      } else {
        setErrorMsg(getTranslation(lang, 'ui.customerPicker.creditRequiresCustomer'));
      }
      return;
    }
    if (isDiscountExceedingSubtotal) {
      setErrorMsg(isAr 
        ? `خطأ مالي فادح: قيمة الخصم (${formatCurrency(discount)}) لا يمكن أن تتجاوز إجمالي الفاتورة (${formatCurrency(subtotal)})!` 
        : `Discount (${formatCurrency(discount)}) cannot exceed invoice subtotal (${formatCurrency(subtotal)})!`);
      return;
    }
    if (isFloorBreached) {
      setErrorMsg(isAr 
        ? 'تجاوزت الحد المسموح به للخصم على هذه المادة' 
        : 'Discount exceeds allowed floor limit for this item');
      return;
    }

    const session = getStoredAuthSession();
    const nextInvoiceNumber = `INV-${new Date().getFullYear()}-${Math.floor(1000 + Math.random() * 9000)}`;
    const invoiceId = `INV-${Date.now()}`;

    const isWarehouseDispatch = dispenseMode === 'WAREHOUSE_DISPATCH';
    const effectiveWarehouseId = (isWarehouseDispatch ? targetDispatchWarehouseId : selectedInStoreWarehouseId) || defaultInStoreId;
    const targetWh = activeWarehouses.find(w => w.id === effectiveWarehouseId);
    const resolvedWarehouseName = targetWh
      ? (isAr ? (targetWh.nameAr || targetWh.nameEn) : (targetWh.nameEn || targetWh.nameAr))
      : warehouseName;

    let dispatchOrder: WarehouseDispatchOrder | undefined;
    if (isWarehouseDispatch) {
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
              unitPrice: compProd?.sellingPrice ?? bc.componentSellingPrice ?? 0,
              totalPrice: (compProd?.sellingPrice ?? bc.componentSellingPrice ?? 0) * reqQty,
              shelfLocation: compProd?.shelf || 'A-01'
            });
          }
        } else {
          expandedDispatchItems.push({
            productId: it.productId,
            productName: it.productName || it.nameAr || it.nameEn,
            sku: prod?.sku || 'SKU',
            quantity: it.quantity,
            unitPrice: it.unitPrice,
            totalPrice: it.total,
            shelfLocation: prod?.shelf || 'A-01'
          });
        }
      }

      dispatchOrder = {
        id: `DISP-${Date.now()}-${Math.floor(100 + Math.random() * 900)}`,
        invoiceId,
        invoiceNumber: nextInvoiceNumber,
        warehouseId: targetWh?.id || 'WH-01',
        warehouseName: resolvedWarehouseName,
        customerName: resolvedCustomer.customerName,
        cashierName: session?.fullName?.trim() || session?.username?.trim() || (isAr ? 'أمين الصندوق' : 'Cashier'),
        items: expandedDispatchItems,
        totalQuantity: totalUnits,
        status: 'PENDING',
        notes: isAr ? 'طلب صرف وتجهيز صادر مع فاتورة المبيعات' : 'Warehouse dispatch order issued with sales invoice',
        createdAt: new Date().toISOString()
      };

      const currentOrders = getStoredDispatchOrders();
      saveStoredDispatchOrders([dispatchOrder, ...currentOrders]);
    }

    const chosenTreasury = treasuryAccounts.find(a => a.id === selectedTreasuryAccountId);
    const newInvoice: SalesInvoice = {
      id: invoiceId,
      invoiceNo: nextInvoiceNumber,
      customerId: resolvedCustomer.customerId,
      customerName: resolvedCustomer.customerName,
      customerPhone: customerPhone.trim() || resolvedCustomer.customerPhone || '',
      customerAddress: customerAddress.trim(),
      branchId: activeBranchId && activeBranchId !== 'ALL' ? activeBranchId : undefined,
      warehouseId: effectiveWarehouseId,
      targetWarehouseId: isWarehouseDispatch ? effectiveWarehouseId : undefined,
      warehouseName: resolvedWarehouseName,
      shiftId: liveShift.id,
      sourceModule: 'STANDARD_INVOICE',
      treasuryAccountId: paymentMethod !== 'credit' ? selectedTreasuryAccountId : undefined,
      treasuryAccountName: paymentMethod !== 'credit' ? chosenTreasury?.name : undefined,
      dispenseMode,
      fulfillmentStatus: isWarehouseDispatch && !getStoredJwtToken() ? 'PENDING_DISPATCH' : 'FULFILLED',
      dispatchOrderId: dispatchOrder?.id,
      receiptDispenseNotice: isWarehouseDispatch && !getStoredJwtToken()
        ? (isAr ? 'قيد التجهيز من المستودع - يرجى مراجعة أمين المستودع للاستلام' : 'Pending warehouse dispatch - please collect from warehouse')
        : (isAr ? 'مستلمة ومصروفة مباشرة' : 'Direct in-store fulfillment'),
      items: lineItems,
      itemsCount: totalUnits,
      subtotal,
      discount: manualDiscount + loyaltyDiscountAmount,
      tax,
      total,
      loyaltyPointsEarned: estimatedEarnedPoints,
      loyaltyPointsRedeemed: redeemPoints,
      loyaltyDiscountAmount,
      paymentMethod,
      status: paymentMethod === 'credit' ? 'credit' : 'paid',
      date: new Date().toISOString().split('T')[0],
      dueDate: new Date(Date.now() + 30 * 24 * 60 * 60 * 1000).toISOString().split('T')[0],
      operator: session?.fullName?.trim() || session?.username?.trim() || (isAr ? 'أمين الصندوق' : 'Cashier')
    };

    if (isSubmitting) return;
    setIsSubmitting(true);
    try {
      const ok = await onCreateInvoice(newInvoice);
      if (ok !== false) {
        onClose();
      }
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <>
      <ModalBackdropPortal onClose={onClose} dir={isAr ? 'rtl' : 'ltr'}>
        <div 
          className="invoice-clean-modal" 
          onClick={(e) => e.stopPropagation()}
        >
        {/* Sleek Minimalist Header */}
        <div className="invoice-modal-header">
          <div className="invoice-header-info">
            <div className="invoice-header-title-wrap">
              <h3 className="invoice-modal-title">
                {isAr ? 'إصدار فاتورة مبيعات جديدة' : 'New Sales Invoice'}
              </h3>
              <span className="invoice-ref-tag">
                INV-{new Date().getFullYear()}-AUTO
              </span>
            </div>
            <p className="invoice-modal-desc">
              {isAr 
                ? 'تجهيز البضائع وحسم الرصيد الفوري من المخزن واحتساب الحركات المالية' 
                : 'Fulfill items, deduct inventory balance automatically, and ledger financial totals'}
            </p>
          </div>

          <button 
            type="button" 
            className="invoice-close-btn" 
            onClick={onClose} 
            aria-label="Close"
          >
            <X size={18} />
          </button>
        </div>

        <form onSubmit={handleSubmit} className="invoice-modal-form">
          {!isShiftActive && shiftState.status !== 'loading' && (
            <div className="invoice-alert-banner fade-in" style={{ background: 'rgba(239,68,68,0.08)', borderColor: 'rgba(239,68,68,0.35)', flexWrap: 'wrap', gap: '0.75rem' }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: '0.5rem', flex: 1 }}>
                <Lock size={15} />
                <span style={{ fontWeight: 600 }}>
                  {shiftState.status === 'error'
                    ? resolveShiftErrorMessage(lang, shiftState.error)
                    : getTranslation(lang, 'ui.invoiceShiftGate.noActiveShiftMessage')}
                </span>
              </div>
              {onNavigateToShifts && (
                <button
                  type="button"
                  onClick={() => {
                    onClose();
                    onNavigateToShifts();
                  }}
                  style={{
                    display: 'inline-flex',
                    alignItems: 'center',
                    gap: '0.35rem',
                    padding: '0.35rem 0.75rem',
                    borderRadius: '6px',
                    background: '#dc2626',
                    color: '#fff',
                    fontSize: '0.75rem',
                    fontWeight: 700,
                    border: 'none',
                    cursor: 'pointer'
                  }}
                >
                  <Unlock size={13} />
                  <span>{getTranslation(lang, 'ui.invoiceShiftGate.openShiftActionBtn')}</span>
                </button>
              )}
            </div>
          )}

          {errorMsg && (
            <div className="invoice-alert-banner fade-in">
              <span>{errorMsg}</span>
              <button type="button" onClick={() => setErrorMsg(null)} className="alert-dismiss-btn">
                <X size={14} />
              </button>
            </div>
          )}

          {/* Customer & Dispatch Section */}
          <div className="invoice-section-grid">
            {/* Smart Creatable Customer Combobox */}
            <div className="invoice-field">
              <SmartCustomerCombobox
                lang={lang}
                customers={customersList}
                selectedCustomerId={selectedCustomerId}
                customerName={customerName}
                onChange={({ customerId, customerName: nextName, customer }) => {
                  setSelectedCustomerId(customerId);
                  setCustomerName(nextName);
                  setRedeemPoints(0);
                  setErrorMsg(null);
                  if (customer) {
                    setCustomerPhone(customer.phone && customer.phone !== '—' ? customer.phone : '');
                    setCustomerAddress(customer.city || customer.address || '');
                  } else if (!nextName.trim()) {
                    setCustomerPhone('');
                    setCustomerAddress('');
                  }
                }}
                isCreditMode={paymentMethod === 'credit'}
                highlightError={Boolean(errorMsg && paymentMethod === 'credit' && !customerName.trim() && !selectedCustomerId)}
                compact
                inputId="modal-smart-customer"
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
                formatMoney={formatCurrency}
                compact
              />
            </div>

            {/* Customer Phone */}
            <div className="invoice-field">
              <div className="invoice-field-label">
                <Phone size={13} />
                <span>{isAr ? 'رقم الهاتف' : 'Pho\u200Cne'}</span>
              </div>
              <input
                type="tel"
                dir={customerPhone ? 'ltr' : (isAr ? 'rtl' : 'ltr')}
                autoComplete="new-password"
                className="invoice-text-input font-sans text-start"
                placeholder={getTranslation(lang, 'ui.salesInvoiceForm.phonePlaceholder')}
                value={customerPhone}
                onChange={(e) => setCustomerPhone(toLatinDigits(e.target.value))}
              />
            </div>

            {/* Payment Method Segments */}
            <div className="invoice-field">
              <label className="invoice-field-label">
                <span>{isAr ? 'طريقة السداد' : 'Payment Method'}</span>
              </label>
              <div className="invoice-seg-control">
                <button 
                  type="button" 
                  className={`seg-btn ${paymentMethod === 'cash' ? 'active' : ''}`}
                  onClick={() => setPaymentMethod('cash')}
                >
                  <Banknote size={13} />
                  <span>{isAr ? 'نقدي' : 'Cash'}</span>
                </button>
                <button 
                  type="button" 
                  className={`seg-btn ${paymentMethod === 'card' ? 'active' : ''}`}
                  onClick={() => setPaymentMethod('card')}
                >
                  <CreditCard size={13} />
                  <span>{isAr ? 'بطاقة' : 'Card'}</span>
                </button>
                <button 
                  type="button" 
                  className={`seg-btn ${paymentMethod === 'credit' ? 'active' : ''}`}
                  onClick={() => setPaymentMethod('credit')}
                >
                  <Clock size={13} />
                  <span>{isAr ? 'آجل' : 'Credit'}</span>
                </button>
              </div>
            </div>

            {/* Safe / Bank Account Selector (Standard Invoice -> Treasury Direct) */}
            {paymentMethod !== 'credit' && (
              <div className="invoice-field">
                <label className="invoice-field-label">
                  <Wallet size={13} />
                  <span>{getTranslation(lang, 'ui.invoiceTreasury.safeBankLabel')}</span>
                </label>
                <select
                  className="invoice-text-input"
                  value={selectedTreasuryAccountId}
                  onChange={(e) => setSelectedTreasuryAccountId(e.target.value)}
                >
                  {treasuryAccounts.map(acc => (
                    <option key={acc.id} value={acc.id}>
                      {acc.name}
                    </option>
                  ))}
                </select>
              </div>
            )}

            {/* Dispense Mode Segmented Control (Hidden if single warehouse) */}
            {isMultiWarehouse && (
              <div className="invoice-field">
                <label className="invoice-field-label">
                  <Package size={13} />
                  <span>{isAr ? 'طريقة الصرف والتسليم' : 'Dispense Mode'}</span>
                </label>
                <div className="invoice-seg-control">
                  <button 
                    type="button" 
                    className={`seg-btn ${dispenseMode === 'IN_STORE' ? 'active' : ''}`}
                    onClick={() => setDispenseMode('IN_STORE')}
                  >
                    <Zap size={13} style={{ color: dispenseMode === 'IN_STORE' ? '#eab308' : undefined }} />
                    <span>{isAr ? 'صرف مباشر' : 'Direct In-Store'}</span>
                  </button>
                  <button 
                    type="button" 
                    className={`seg-btn ${dispenseMode === 'WAREHOUSE_DISPATCH' ? 'active' : ''}`}
                    onClick={() => setDispenseMode('WAREHOUSE_DISPATCH')}
                  >
                    <Package size={13} style={{ color: dispenseMode === 'WAREHOUSE_DISPATCH' ? '#2563eb' : undefined }} />
                    <span>{isAr ? 'تجهيز مستودع' : 'Warehouse Dispatch'}</span>
                  </button>
                </div>
              </div>
            )}
          </div>

          {/* Target Fulfillment Hub / Warehouse Banner */}
          {isMultiWarehouse ? (
            dispenseMode === 'WAREHOUSE_DISPATCH' ? (
              <div style={{
                margin: '6px 0 12px 0',
                padding: '10px 14px',
                borderRadius: '10px',
                background: 'var(--badge-blue-bg)',
                border: '1px solid var(--badge-blue-border)',
                display: 'flex',
                alignItems: 'center',
                justifyContent: 'space-between',
                gap: '12px'
              }}>
                <div style={{
                  display: 'flex',
                  alignItems: 'center',
                  gap: '8px',
                  color: 'var(--badge-blue-fg)',
                  fontSize: '12px',
                  fontWeight: 700,
                  flexShrink: 0
                }}>
                  <Building2 size={16} />
                  <span>{isAr ? 'مستودع التجهيز والشحن المستهدف (Target Fulfillment Hub):' : 'Target Fulfillment Hub:'}</span>
                </div>
                <select
                  value={targetDispatchWarehouseId}
                  onChange={(e) => {
                    setTargetDispatchWarehouseId(e.target.value);
                    const selWh = availableWarehouses.find(w => w.id === e.target.value);
                    if (selWh) {
                      setWarehouseName(isAr ? (selWh.nameAr || selWh.nameEn) : (selWh.nameEn || selWh.nameAr));
                    }
                  }}
                  style={{
                    flex: 1,
                    maxWidth: '360px',
                    height: '36px',
                    padding: '0 10px',
                    borderRadius: '8px',
                    border: '1px solid var(--border)',
                    background: 'var(--background)',
                    fontSize: '13px',
                    fontWeight: 600,
                    color: 'var(--foreground)',
                    outline: 'none'
                  }}
                >
                  {realWarehouses.length > 0 && (
                    <optgroup label={getTranslation(lang, 'ui.salesInvoiceForm.realWarehousesGroup')}>
                      {realWarehouses.map((wh) => (
                        <option key={wh.id} value={wh.id}>
                          {formatSalesWarehouseLabel(wh, lang, getTranslation(lang, 'ui.salesInvoiceForm.realWarehousePrefix'))}
                        </option>
                      ))}
                    </optgroup>
                  )}
                  {branchWarehouses.length > 0 && (
                    <optgroup label={getTranslation(lang, 'ui.salesInvoiceForm.branchWarehousesGroup')}>
                      {branchWarehouses.map((wh) => (
                        <option key={wh.id} value={wh.id}>
                          {formatSalesWarehouseLabel(wh, lang, '')}
                        </option>
                      ))}
                    </optgroup>
                  )}
                </select>
              </div>
            ) : (
              <div style={{
                margin: '4px 0 10px 0',
                padding: '6px 12px',
                borderRadius: '8px',
                background: 'var(--muted)',
                border: '1px solid var(--border)',
                display: 'flex',
                alignItems: 'center',
                justifyContent: 'space-between',
                gap: '12px'
              }}>
                <div style={{
                  display: 'flex',
                  alignItems: 'center',
                  gap: '6px',
                  color: 'var(--muted-foreground)',
                  fontSize: '12px',
                  fontWeight: 600,
                  flexShrink: 0
                }}>
                  <Building2 size={14} />
                  <span>{isAr ? 'مستودع الصرف المباشر:' : 'Direct In-Store Warehouse:'}</span>
                </div>
                <select
                  className="invoice-select-input"
                  style={{ maxWidth: '300px', height: '32px', fontSize: '12px' }}
                  value={selectedInStoreWarehouseId}
                  onChange={(e) => {
                    const nextId = e.target.value;
                    setSelectedInStoreWarehouseId(nextId);
                    const selWh = activeWarehouses.find(w => w.id === nextId);
                    if (selWh) {
                      setWarehouseName(isAr ? (selWh.nameAr || selWh.nameEn) : (selWh.nameEn || selWh.nameAr));
                    }
                  }}
                >
                  {branchWarehouses.length > 0 && (
                    <optgroup label={getTranslation(lang, 'ui.salesInvoiceForm.branchWarehousesGroup')}>
                      {branchWarehouses.map((wh) => (
                        <option key={wh.id} value={wh.id}>
                          {formatSalesWarehouseLabel(wh, lang, '')}
                        </option>
                      ))}
                    </optgroup>
                  )}
                  {realWarehouses.length > 0 && (
                    <optgroup label={getTranslation(lang, 'ui.salesInvoiceForm.realWarehousesGroup')}>
                      {realWarehouses.map((wh) => (
                        <option key={wh.id} value={wh.id}>
                          {formatSalesWarehouseLabel(wh, lang, getTranslation(lang, 'ui.salesInvoiceForm.realWarehousePrefix'))}
                        </option>
                      ))}
                    </optgroup>
                  )}
                </select>
              </div>
            )
          ) : (
            <div style={{
              margin: '4px 0 10px 0',
              padding: '8px 12px',
              borderRadius: '8px',
              background: 'var(--muted)',
              border: '1px solid var(--border)',
              display: 'flex',
              alignItems: 'center',
              gap: '8px',
              color: 'var(--foreground)',
              fontSize: '12px',
              fontWeight: 600
            }}>
              <Building2 size={15} style={{ color: '#059669' }} />
              <span>{isAr ? 'المستودع الرئيسي (اعتماد تلقائي في الخلفية)' : 'Main Warehouse (Auto-assigned default)'}</span>
            </div>
          )}

          {/* Product Fast Insertion Action Bar */}
          <div className="invoice-action-bar">
            <div className="bar-select-col">
              <label className="invoice-field-label">
                <span>{isAr ? 'اختر مادة من المخزن' : 'Select Product from Warehouse'}</span>
              </label>
              <select 
                className="invoice-select-input"
                value={selectedProductId}
                onChange={(e) => {
                  setSelectedProductId(e.target.value);
                  setItemQty(1);
                  setErrorMsg(null);
                }}
              >
                {products.map(p => {
                  const effStock = getEffectiveProductStock(p, products, storedBundles);
                  const isOutOfStock = effStock <= 0;
                  return (
                    <option key={p.id} value={p.id} disabled={isOutOfStock}>
                      {isOutOfStock ? (isAr ? '[نافد] ' : '[Out of Stock] ') : ''}
                      {p.isBundle ? `[${getTranslation(lang, 'bundles.bundleBadge')}] ` : ''}
                      {p.nameAr} — {formatCurrency(p.sellingPrice)}
                    </option>
                  );
                })}
              </select>
            </div>

            {selectedProduct && (
              <div className="bar-preview-badge">
                <div className="preview-label">{isAr ? 'الرصيد المتاح' : 'Stock'}</div>
                <div className={`preview-value ${selectedProductStock <= 0 ? 'out' : selectedProductStock <= selectedProduct.minStockAlert ? 'low' : ''}`}>
                  {selectedProductStock} {selectedProduct.unit}
                </div>
              </div>
            )}

            <div className="bar-qty-col">
              <label className="invoice-field-label">
                <span>{isAr ? 'الكمية' : 'Qty'}</span>
              </label>
              <div className="invoice-stepper">
                <button 
                  type="button" 
                  className="step-btn"
                  onClick={() => setItemQty(Math.max(1, itemQty - 1))}
                  title={isAr ? 'إنقاص' : 'Minus'}
                >
                  <Minus size={13} />
                </button>
                <input 
                  type="text" 
                  inputMode="numeric"
                  className="step-input"
                  value={itemQty}
                  onChange={(e) => {
                    const val = e.target.value.replace(/[^0-9]/g, '');
                    setItemQty(val ? Math.min(selectedProduct?.currentStock || 999, Math.max(1, parseInt(val, 10))) : 1);
                  }}
                />
                <button 
                  type="button" 
                  className="step-btn"
                  onClick={() => setItemQty(Math.min(selectedProduct?.currentStock || 999, itemQty + 1))}
                  title={isAr ? 'زيادة' : 'Plus'}
                >
                  <Plus size={13} />
                </button>
              </div>
            </div>

            <div className="bar-action-col">
              <label className="invoice-field-label" style={{ opacity: 0 }}>
                <span>&nbsp;</span>
              </label>
              <button 
                type="button" 
                className="invoice-add-btn"
                onClick={handleAddItemFromSelector}
                disabled={!selectedProduct || selectedProduct.currentStock <= 0}
              >
                <Plus size={15} />
                <span>{isAr ? 'إدراج الصنف' : 'Add Item'}</span>
              </button>
            </div>
          </div>

          {/* Line Items Accounting Ledger Table */}
          <div className="invoice-table-container">
            <table className="invoice-clean-table">
              <thead>
                <tr>
                  <th style={{ width: '44%' }}>{isAr ? 'الصنف والمواصفات' : 'Item Description'}</th>
                  <th style={{ width: '18%' }}>{isAr ? 'سعر الوحدة' : 'Unit Price'}</th>
                  <th style={{ width: '16%' }}>{isAr ? 'الكمية' : 'Quantity'}</th>
                  <th style={{ width: '16%' }}>{isAr ? 'الإجمالي' : 'Total'}</th>
                  <th style={{ width: '6%', textAlign: 'center' }}></th>
                </tr>
              </thead>
              <tbody>
                {lineItems.length === 0 ? (
                  <tr>
                    <td colSpan={5} className="table-empty-message">
                      <ShoppingCart size={28} className="empty-cart-icon" />
                      <div>{isAr ? 'الفاتورة فارغة حالياً' : 'No items added yet'}</div>
                      <span className="empty-hint">{isAr ? 'اختر صنفاً من القائمة أعلاه وانقر إدراج الصنف' : 'Choose an item above and click Add Item'}</span>
                    </td>
                  </tr>
                ) : (
                  lineItems.map((item, idx) => (
                    <tr key={item.id} className="invoice-table-row">
                      <td>
                        <div className="row-item-title" dir="auto">{item.nameAr}</div>
                        <div className="row-item-sub">
                          <span className="sku-text">{item.sku}</span>
                          <span className="dot-divider">•</span>
                          <span className="unit-text">{item.unit}</span>
                        </div>
                      </td>
                      <td className="price-cell">
                        {(() => {
                          const itemFloor = getProductFloor(item.productId);
                          const isItemBreached = !item.isQuantityTierApplied && item.unitPrice < itemFloor;

                          return (
                            <div style={{ display: 'flex', flexDirection: 'column', gap: '2px' }}>
                              <div style={{ display: 'flex', alignItems: 'center', gap: '4px' }}>
                                <span style={{ color: '#94a3b8', fontSize: '11px', marginInlineEnd: 2 }}>{currencySymbol}</span>
                                <input
                                  type="number"
                                  inputMode="decimal"
                                  step="0.01"
                                  min="0"
                                  value={item.unitPrice}
                                  onChange={(e) => {
                                    const val = parseFloat(e.target.value) || 0;
                                    const updated = [...lineItems];
                                    updated[idx].unitPrice = val;
                                    updated[idx].isQuantityTierApplied = false;
                                    updated[idx].total = val * updated[idx].quantity;
                                    setLineItems(updated);
                                  }}
                                  style={{
                                    width: '85px',
                                    padding: '2px 6px',
                                    borderRadius: '5px',
                                    fontSize: '12px',
                                    fontWeight: 700,
                                    background: isItemBreached ? 'rgba(239, 68, 68, 0.15)' : 'rgba(255, 255, 255, 0.05)',
                                    border: isItemBreached ? '1px solid #ef4444' : '1px solid rgba(255, 255, 255, 0.15)',
                                    color: isItemBreached ? '#ef4444' : '#10b981'
                                  }}
                                />
                              </div>
                              {item.isQuantityTierApplied && (
                                <span style={{ fontSize: '9.5px', color: '#818cf8', fontWeight: 700 }}>
                                  {getTranslation(lang, 'quantityPricing.tierAppliedBadge')}
                                </span>
                              )}
                              {isItemBreached && (
                                <span style={{ fontSize: '9px', color: '#ef4444', fontWeight: 700 }}>
                                  {isAr ? 'دون حد الأمان' : 'Below floor'}
                                </span>
                              )}
                            </div>
                          );
                        })()}
                      </td>
                      <td>
                        <div className="table-row-stepper">
                          <button 
                            type="button" 
                            className="row-step-btn"
                            onClick={() => handleUpdateItemQty(idx, -1)}
                          >
                            <Minus size={11} />
                          </button>
                          <span className="row-step-val">{item.quantity}</span>
                          <button 
                            type="button" 
                            className="row-step-btn"
                            onClick={() => handleUpdateItemQty(idx, 1)}
                          >
                            <Plus size={11} />
                          </button>
                        </div>
                      </td>
                      <td className="total-cell">
                        {formatCurrency(item.total)}
                      </td>
                      <td style={{ textAlign: 'center' }}>
                        <button 
                          type="button" 
                          className="row-del-btn"
                          onClick={() => handleRemoveItem(idx)}
                          title={isAr ? 'حذف' : 'Remove'}
                        >
                          <Trash2 size={15} />
                        </button>
                      </td>
                    </tr>
                  ))
                )}
              </tbody>
            </table>
          </div>

          {/* Financial Summary Ledger Panel */}
          <div className="invoice-summary-bar">
            {/* Left Controls: Discount & Tax */}
            <div className="summary-left-tools">
              <div className="discount-input-row" style={{ flexDirection: 'column', alignItems: 'flex-start', gap: '6px' }}>
                <div style={{ display: 'flex', alignItems: 'center', gap: '8px', width: '100%' }}>
                  <span className="tool-label">
                    <Tag size={13} />
                    <span>{isAr ? 'خصم الفاتورة التفاوضي:' : 'Discount:'}</span>
                  </span>
                  <div className="discount-input-box" style={{ flex: 1, borderColor: isDiscountBlocked ? '#ef4444' : undefined }}>
                    <span className="currency-sign">{currencySymbol}</span>
                    <input 
                      type="number" 
                      inputMode="decimal"
                      min="0" 
                      max={subtotal > 0 ? subtotal : undefined}
                      step="0.01"
                      className="discount-field"
                      value={discount || ''}
                      placeholder="0"
                      onChange={(e) => {
                        const val = parseFloat(e.target.value) || 0;
                        setDiscount(val);
                      }}
                    />
                  </div>
                </div>

                {/* Real-time Floor Price Protection Indicators */}
                {isDiscountExceedingSubtotal ? (
                  <div style={{ background: 'rgba(239, 68, 68, 0.15)', border: '1px solid rgba(239, 68, 68, 0.3)', padding: '4px 8px', borderRadius: '6px', color: '#f87171', fontSize: '11px', fontWeight: 700, display: 'flex', alignItems: 'center', gap: '6px' }}>
                    <AlertTriangle size={13} />
                    <span>{isAr ? `خطأ: الخصم (${formatCurrency(discount)}) لا يمكن أن يتجاوز قيمة الفاتورة (${formatCurrency(subtotal)})!` : `Error: Discount exceeds invoice subtotal!`}</span>
                  </div>
                ) : isFloorBreached ? (
                  <div style={{ background: 'rgba(239, 68, 68, 0.18)', border: '1px solid rgba(239, 68, 68, 0.5)', padding: '5px 8px', borderRadius: '6px', color: '#fca5a5', fontSize: '11px', fontWeight: 700, display: 'flex', alignItems: 'center', gap: '6px' }}>
                    <AlertTriangle size={14} style={{ color: '#ef4444', flexShrink: 0 }} />
                    <span>{isAr ? 'تجاوزت الحد المسموح به للخصم على هذه المادة' : 'Discount exceeds allowed floor limit for this item'}</span>
                  </div>
                ) : discount > 0 ? (
                  <div style={{ background: 'rgba(16, 185, 129, 0.15)', border: '1px solid rgba(16, 185, 129, 0.3)', padding: '4px 8px', borderRadius: '6px', color: '#34d399', fontSize: '11px', fontWeight: 700, display: 'flex', alignItems: 'center', gap: '6px' }}>
                    <Check size={13} />
                    <span>{isAr ? 'تم قبول الخصم التفاوضي ضمن حد الأمان المالي' : 'Discount accepted within safety floor'}</span>
                  </div>
                ) : null}
              </div>

              {/* Dynamic VAT Checkbox: Default 0% / unchecked in non-VAT regions */}
              <label className="vat-checkbox-label" style={{ marginTop: '6px', opacity: taxRatePercent > 0 ? 1 : 0.65 }}>
                <input 
                  type="checkbox" 
                  checked={applyTax}
                  disabled={taxRatePercent <= 0}
                  onChange={(e) => setApplyTax(e.target.checked)}
                  className="vat-check"
                />
                <span>
                  {taxRatePercent > 0 
                    ? (isAr ? `احتساب ضريبة القيمة المضافة (${taxRatePercent}% VAT)` : `Apply ${taxRatePercent}% VAT`)
                    : (isAr ? 'ضريبة القيمة المضافة (معفاة / 0%)' : 'Tax Exempt / 0%')}
                </span>
              </label>
            </div>

            {/* Right Totals: Clean Financial Summary */}
            <div className="summary-right-totals">
              <div className="calc-row">
                <span className="calc-label">{isAr ? 'المجموع الفرعي:' : 'Subtotal:'}</span>
                <span className="calc-val">{formatCurrency(subtotal)}</span>
              </div>
              {manualDiscount > 0 && (
                <div className="calc-row discount">
                  <span className="calc-label">{isAr ? 'الخصم الممنوح:' : 'Discount:'}</span>
                  <span className="calc-val discount-val tabular-nums">-{formatCurrency(manualDiscount)}</span>
                </div>
              )}
              {loyaltyDiscountAmount > 0 && (
                <div className="calc-row discount">
                  <span className="calc-label tabular-nums">{getTranslation(lang, 'ui.loyalty.redeemDiscountApplied').replace('{points}', redeemPoints.toLocaleString('en-US'))}:</span>
                  <span className="calc-val discount-val tabular-nums">-{formatCurrency(loyaltyDiscountAmount)}</span>
                </div>
              )}
              {estimatedEarnedPoints > 0 && (
                <div className="calc-row" style={{ color: '#059669', fontWeight: 700 }}>
                  <span className="calc-label">{getTranslation(lang, 'ui.loyalty.pointsEarnedSummary')}:</span>
                  <span className="calc-val tabular-nums">{getTranslation(lang, 'ui.loyalty.pointsEarnedBadge').replace('{points}', estimatedEarnedPoints.toLocaleString('en-US'))}</span>
                </div>
              )}
              {applyTax && taxRatePercent > 0 && (
                <div className="calc-row">
                  <span className="calc-label">{isAr ? `الضريبة (${taxRatePercent}%):` : `VAT (${taxRatePercent}%):`}</span>
                  <span className="calc-val">{formatCurrency(tax)}</span>
                </div>
              )}
              <div className="grand-total-row">
                <div className="grand-label-wrap">
                  <span className="grand-text">{isAr ? 'المبلغ المستحق' : 'Total Due'}</span>
                  {totalUnits > 0 && (
                    <span className="grand-units">({totalUnits} {isAr ? 'قطعة' : 'units'})</span>
                  )}
                </div>
                <div className="grand-amount">
                  {formatCurrency(total)}
                </div>
              </div>
            </div>
          </div>

          {/* Modal Bottom Actions */}
          <div className="invoice-bottom-actions">
            <button 
              type="submit" 
              className="invoice-btn-confirm"
              disabled={lineItems.length === 0 || isDiscountBlocked || !isShiftActive}
              style={{
                opacity: (lineItems.length === 0 || isDiscountBlocked || !isShiftActive) ? 0.5 : 1,
                cursor: (lineItems.length === 0 || isDiscountBlocked || !isShiftActive) ? 'not-allowed' : 'pointer'
              }}
            >
              <CheckCircle2 size={17} />
              <span>{isAr ? 'حفظ وإصدار الفاتورة' : 'Save & Issue Invoice'}</span>
            </button>
            <button 
              type="button" 
              className="invoice-btn-cancel" 
              onClick={onClose}
            >
              {isAr ? 'إلغاء' : 'Cancel'}
            </button>
          </div>
        </form>
      </div>
    </ModalBackdropPortal>
  </>
  );
}
