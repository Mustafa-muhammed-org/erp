import React, { useState, useEffect, useMemo } from 'react';
import { 
  X, Plus, Package, Barcode, Warehouse, ArrowDownToLine, 
  CheckCircle2, Sparkles, RefreshCw, Layers, DollarSign, 
  TrendingUp, Truck, FileText, Check, Search, Tag, AlertTriangle
} from '@/components/shared/icons';
import { Product, Warehouse as WarehouseType } from '../types/warehouse';
import BarcodeSvg from './BarcodeSvg';
import { localizeCategory, localizeWarehouse, localizeUnit } from '../lib/localeHelpers';
import { useSettings } from '../context/settings-context';
import { useTenantFeatures } from '../hooks/useAuth';
import { usePermissions } from '../hooks/usePermissions';
import { validateProductPricing } from '../schemas/ProductValidationSchema';
import {
  getStoredCategories,
  saveStoredCategories,
  saveProductQuantityTiers,
  validateQuantityTierRanges
} from '../services/storageService';
import { getTranslation } from '../lib/i18n';
import { apiClient, getStoredJwtToken, getTenantAuthHeaders } from '../lib/api-client';
import { fetchNextSequencePreviews } from '../services/sequenceService';
import { toLatinDigits } from '../lib/formatters';
import { ChevronDown, Trash2 } from '@/components/shared/icons';
import { ModalBackdropPortal } from './ui/dialog';
import { toast } from 'sonner';

interface AddProductModalProps {
  isOpen: boolean;
  onClose: () => void;
  warehouses: WarehouseType[];
  products?: Product[];
  lang: string;
  initialMode?: 'new_product' | 'restock';
  initialWarehouseId?: string;
  onAddProduct: (product: Product) => void;
  onRestockProduct?: (productId: string, qtyToAdd: number, warehouseId: string, supplier: string, poRef: string) => void;
}

export default function AddProductModal({
  isOpen,
  onClose,
  warehouses,
  products = [],
  lang,
  initialMode = 'new_product',
  initialWarehouseId,
  onAddProduct,
  onRestockProduct
}: AddProductModalProps) {
  const isAr = lang === 'ar';
  const localeKey: 'ar' | 'en' = lang === 'en' ? 'en' : 'ar';
  const { currencySymbol } = useSettings();
  const { isFeatureEnabled } = useTenantFeatures();
  const { canViewCostPrice, canViewPrices, canApproveStockAdjustments } = usePermissions();
  const isSerialModuleEnabled = isFeatureEnabled('enableSerialNumbers');
  const [activeTab, setActiveTab] = useState<'new_product' | 'restock'>('new_product');

  // Sync mode: direct restock tab is disabled outside purchases / approved stocktakes
  useEffect(() => {
    setActiveTab('new_product');
  }, [initialMode, isOpen]);

  // Dynamic Categories: Loaded from user storage + active products
  const [categoriesList, setCategoriesList] = useState<string[]>(() => {
    const fromStorage = getStoredCategories().map(c => c.name?.trim()).filter(Boolean);
    const fromProducts = Array.from(new Set((products || []).map(p => p.category?.trim()).filter(Boolean)));
    const merged = Array.from(new Set([...fromStorage, ...fromProducts]));
    return merged.length > 0 ? merged : [isAr ? 'عام' : 'General'];
  });

  const [isAddingNewCat, setIsAddingNewCat] = useState(false);
  const [newCatInput, setNewCatInput] = useState('');

  // ---------------- New Product Form State ----------------
  const [nameAr, setNameAr] = useState('');
  const [nameEn, setNameEn] = useState('');
  const [autoSkuPreview, setAutoSkuPreview] = useState('PRD-1001');
  const [barcode, setBarcode] = useState('');
  const [isSavingProduct, setIsSavingProduct] = useState(false);
  const [category, setCategory] = useState<string>(() => {
    const fromStorage = getStoredCategories().map(c => c.name?.trim()).filter(Boolean);
    const fromProducts = Array.from(new Set((products || []).map(p => p.category?.trim()).filter(Boolean)));
    return fromStorage[0] || fromProducts[0] || (isAr ? 'عام' : 'General');
  });

  // Keep categories updated if changed in database/storage
  useEffect(() => {
    const refreshCategories = () => {
      const fromStorage = getStoredCategories().map(c => c.name?.trim()).filter(Boolean);
      const fromProducts = Array.from(new Set((products || []).map(p => p.category?.trim()).filter(Boolean)));
      const merged = Array.from(new Set([...fromStorage, ...fromProducts]));
      if (merged.length > 0) {
        setCategoriesList(merged);
        setCategory(prev => (prev && merged.includes(prev) ? prev : merged[0]));
      }
    };

    refreshCategories();
    window.addEventListener('erp_categories_updated', refreshCategories);
    return () => window.removeEventListener('erp_categories_updated', refreshCategories);
  }, [products, isOpen, isAr]);

  const handleAddNewCategory = () => {
    const trimmed = newCatInput.trim();
    if (!trimmed) {
      setIsAddingNewCat(false);
      return;
    }
    if (!categoriesList.some(c => c.toLowerCase() === trimmed.toLowerCase())) {
      const updated = [...categoriesList, trimmed];
      setCategoriesList(updated);
      try {
        const stored = getStoredCategories();
        saveStoredCategories([...stored, { id: `CAT-${Date.now().toString().slice(-4)}`, name: trimmed }]);
      } catch {}
    }
    setCategory(trimmed);
    setNewCatInput('');
    setIsAddingNewCat(false);
  };
  const [warehouseId, setWarehouseId] = useState(initialWarehouseId || warehouses[0]?.id || '');
  const [shelf, setShelf] = useState('A-02-04');
  const [costPrice, setCostPrice] = useState(() => (canViewCostPrice && canViewPrices ? 120 : 0));
  const [sellingPrice, setSellingPrice] = useState(() => (canViewPrices ? 175 : 0));
  const [minSellingPrice, setMinSellingPrice] = useState(() => (canViewPrices ? 150 : 0));
  const [unit, setUnit] = useState('قطعة');
  const [currentStock, setCurrentStock] = useState(0);
  const [minStockAlert, setMinStockAlert] = useState(10);
  const [requiresSerialNumber, setRequiresSerialNumber] = useState(false);
  const [warrantyMonths, setWarrantyMonths] = useState(0);
  const [hasExpiryDate, setHasExpiryDate] = useState(false);
  const [defaultShelfLifeDays, setDefaultShelfLifeDays] = useState('');
  const [expiryAlertDaysWarning, setExpiryAlertDaysWarning] = useState('');
  const [expiryAlertDaysCritical, setExpiryAlertDaysCritical] = useState('');
  const [initialBatchNumber, setInitialBatchNumber] = useState('');
  const [initialExpiryDate, setInitialExpiryDate] = useState('');
  const [newProdError, setNewProdError] = useState('');
  const [isTiersOpen, setIsTiersOpen] = useState(false);
  const [tierDrafts, setTierDrafts] = useState<Array<{ minQty: string; maxQty: string; unitPrice: string }>>([]);

  // ---------------- Restock Form State ----------------
  const [restockProductId, setRestockProductId] = useState<string>(products[0]?.id || '');
  const [restockSearch, setRestockSearch] = useState('');
  const [restockWarehouseId, setRestockWarehouseId] = useState(initialWarehouseId || warehouses[0]?.id || '');
  const [restockQty, setRestockQty] = useState<number>(10);
  const [restockSupplier, setRestockSupplier] = useState('');
  const [restockPo, setRestockPo] = useState('');
  const [restockCost, setRestockCost] = useState<number>(0);
  const [restockError, setRestockError] = useState('');

  useEffect(() => {
    if (warehouses && warehouses.length > 0) {
      if (!warehouseId || !warehouses.some(w => w.id === warehouseId)) {
        setWarehouseId(warehouses[0].id);
      }
      if (!restockWarehouseId || !warehouses.some(w => w.id === restockWarehouseId)) {
        setRestockWarehouseId(warehouses[0].id);
      }
    }
  }, [warehouses, warehouseId, restockWarehouseId]);

  // Fetch read-only server sequence preview for SKU badge when modal opens
  useEffect(() => {
    if (!isOpen) return;
    let cancelled = false;
    fetchNextSequencePreviews()
      .then((previews) => {
        if (!cancelled && previews.Product) {
          setAutoSkuPreview(previews.Product);
        }
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [isOpen]);

  // Calculated profit margin for new product
  const profitMargin = useMemo(() => {
    if (costPrice <= 0) return 0;
    return (((sellingPrice - costPrice) / costPrice) * 100).toFixed(1);
  }, [costPrice, sellingPrice]);

  // Filtered physical products for restock search (exclude virtual bundles)
  const filteredProductsForRestock = useMemo(() => {
    const physical = products.filter(p => !p.isBundle);
    if (!restockSearch.trim()) return physical;
    const term = restockSearch.toLowerCase();
    return physical.filter(p => 
      p.nameAr.toLowerCase().includes(term) ||
      p.nameEn.toLowerCase().includes(term) ||
      p.sku.toLowerCase().includes(term) ||
      p.barcode.includes(term)
    );
  }, [products, restockSearch]);

  const selectedRestockProduct = useMemo(() => {
    return products.find(p => p.id === restockProductId && !p.isBundle) || products.find(p => !p.isBundle);
  }, [products, restockProductId]);

  if (!isOpen) return null;

  // Quick suppliers presets
  const quickSuppliers = [
    'سامسونج إلكترونيكس الشرق الأوسط',
    'ديل تكنولوجيز العراق',
    'سيسكو سيستمز العالمية',
    'شنايدر إلكتريك للطاقة',
    'أنكر للحلول التقنية'
  ];

  // Submit New Product (Server-First)
  const handleSubmitNewProduct = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isSavingProduct) return;
    setNewProdError('');
    if (!nameAr.trim()) {
      setNewProdError(getTranslation(localeKey, 'errors.ERR.COMMON.ERR_INVALID_PRODUCT_DATA'));
      return;
    }

    // Strict 3-Tier Pricing Validation (skipped when user has no price visibility)
    if (canViewPrices) {
      const pricingVal = validateProductPricing({
        costPrice: canViewCostPrice ? (Number(costPrice) || 0) : 0,
        sellingPrice: Number(sellingPrice) || 0,
        minSellingPrice: Number(minSellingPrice) || Math.round(Number(sellingPrice) * 0.88)
      }, lang as any);

      if (!pricingVal.isValid) {
        setNewProdError(pricingVal.errorMessage || '');
        return;
      }
    }

    const parsedTiers = canViewPrices
      ? tierDrafts
          .filter(t => t.minQty.trim() !== '' || t.unitPrice.trim() !== '')
          .map(t => ({
            minQty: Number(t.minQty),
            maxQty: t.maxQty.trim() !== '' ? Number(t.maxQty) : null,
            unitPrice: Number(t.unitPrice),
          }))
      : [];

    if (canViewPrices && parsedTiers.length > 0) {
      const tierCheck = validateQuantityTierRanges(parsedTiers);
      if (!tierCheck.valid) {
        const errKey = tierCheck.errorCode ? `errors.${tierCheck.errorCode}` : 'errors.ERR_INVALID_QTY_RANGE';
        setNewProdError(getTranslation(localeKey, errKey));
        return;
      }
    }

    const effectiveCostPrice = canViewCostPrice && canViewPrices ? (Number(costPrice) || 0) : 0;
    const effectiveSellingPrice = canViewPrices ? (Number(sellingPrice) || 0) : 0;
    const effectiveMinSellingPrice = canViewPrices
      ? (Number(minSellingPrice) || Math.round(effectiveSellingPrice * 0.88))
      : 0;

    const selectedWh = warehouses.find(w => w.id === warehouseId);
    const resolvedWhName = selectedWh?.nameAr ? localizeWarehouse(selectedWh.nameAr, localeKey) : (isAr ? 'المستودع الرئيسي' : 'Main Warehouse');
    const resolvedWhNameEn = selectedWh?.nameEn ? localizeWarehouse(selectedWh.nameEn, 'en') : 'Main Warehouse';

    setIsSavingProduct(true);
    let serverProductId = '';
    let serverSku = autoSkuPreview;
    let serverBarcode = toLatinDigits(barcode).trim();
    try {
      const uuidRegex = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
      const validWarehouseId = uuidRegex.test(warehouseId || '') ? warehouseId : undefined;
      const token = getStoredJwtToken();
      const res = await fetch('/api/products', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          ...(token ? { Authorization: `Bearer ${token}` } : getTenantAuthHeaders())
        },
        body: JSON.stringify({
          barcode: serverBarcode || null,
          name: nameAr.trim(),
          description: nameEn.trim() || nameAr.trim(),
          categoryName: category.trim(),
          costPrice: effectiveCostPrice,
          sellingPrice: effectiveSellingPrice,
          minSellingPrice: effectiveMinSellingPrice,
          minStockLevel: Number(minStockAlert) || 5,
          unit: unit || 'Piece',
          requiresSerialNumber: isSerialModuleEnabled ? requiresSerialNumber : false,
          warrantyMonths: Math.max(0, Number(warrantyMonths) || 0),
          hasExpiryDate,
          defaultShelfLifeDays: defaultShelfLifeDays ? Math.max(1, Number(defaultShelfLifeDays)) : null,
          expiryAlertDaysWarning: expiryAlertDaysWarning !== '' ? Math.max(0, Number(expiryAlertDaysWarning)) : null,
          expiryAlertDaysCritical: expiryAlertDaysCritical !== '' ? Math.max(0, Number(expiryAlertDaysCritical)) : null,
          initialBatchNumber: hasExpiryDate && initialBatchNumber.trim() ? initialBatchNumber.trim() : null,
          initialExpiryDate: hasExpiryDate && initialExpiryDate ? initialExpiryDate : null,
          initialStock: canApproveStockAdjustments ? (Number(currentStock) || 0) : 0,
          warehouseId: validWarehouseId,
          shelfLocation: shelf.trim() || 'A-01-01',
        }),
      });
      const created = await res.json().catch(() => null);
      if (!res.ok || !created?.id) {
        const domain = created?.domain || 'COMMON';
        const code = created?.errorCode || 'ERR_UNKNOWN';
        const msg = getTranslation(
          localeKey,
          `errors.ERR.${domain}.${code}`,
          getTranslation(localeKey, `errors.${code}`, getTranslation(localeKey, 'errors.ERR.COMMON.ERR_UNKNOWN'))
        );
        setNewProdError(msg);
        toast.error(msg);
        return;
      }
      serverProductId = String(created.id);
      serverSku = toLatinDigits(String(created.sku || autoSkuPreview));
      serverBarcode = toLatinDigits(String(created.barcode || serverBarcode || ''));
    } catch {
      const netMsg = getTranslation(localeKey, 'errors.ERR.COMMON.ERR_NETWORK');
      setNewProdError(netMsg);
      toast.error(netMsg);
      return;
    } finally {
      setIsSavingProduct(false);
    }

    const newProd: Product = {
      id: serverProductId,
      sku: serverSku,
      barcode: serverBarcode,
      nameAr: nameAr.trim(),
      nameEn: nameEn.trim() || nameAr.trim(),
      category,
      categoryEn: localizeCategory(category, 'en'),
      costPrice: effectiveCostPrice,
      sellingPrice: effectiveSellingPrice,
      minSellingPrice: effectiveMinSellingPrice,
      unit,
      unitEn: localizeUnit(unit, 'en'),
      currentStock: canApproveStockAdjustments ? (Number(currentStock) || 0) : 0,
      minStockAlert: Number(minStockAlert) || 5,
      warehouseId,
      warehouseName: resolvedWhName,
      warehouseNameEn: resolvedWhNameEn,
      status: canApproveStockAdjustments && Number(currentStock) > 0
        ? (Number(currentStock) > Number(minStockAlert) ? 'available' : 'low')
        : 'out_of_stock',
      shelf: shelf.trim() || 'A-01-01',
      requiresSerialNumber: isSerialModuleEnabled ? requiresSerialNumber : false,
      warrantyMonths: Math.max(0, Number(warrantyMonths) || 0),
      hasExpiryDate,
      defaultShelfLifeDays: defaultShelfLifeDays ? Math.max(1, Number(defaultShelfLifeDays)) : null,
      expiryAlertDaysWarning: expiryAlertDaysWarning !== '' ? Math.max(0, Number(expiryAlertDaysWarning)) : null,
      expiryAlertDaysCritical: expiryAlertDaysCritical !== '' ? Math.max(0, Number(expiryAlertDaysCritical)) : null,
      updatedAt: new Date().toISOString().slice(0, 10),
      quantityTiers: parsedTiers.map((t, idx) => ({
        id: `TIER-${Date.now()}-${idx}`,
        minQty: t.minQty,
        maxQty: t.maxQty,
        unitPrice: t.unitPrice,
      })),
    };

    // Ensure selected category is persisted to stored categories
    try {
      const stored = getStoredCategories();
      const catTrimmed = category.trim();
      if (catTrimmed && !stored.some(c => c.name.toLowerCase() === catTrimmed.toLowerCase())) {
        saveStoredCategories([...stored, { id: `CAT-${Date.now().toString().slice(-4)}`, name: catTrimmed }]);
      }
    } catch {}

    onAddProduct(newProd);

    if (parsedTiers.length > 0) {
      saveProductQuantityTiers(newProd.id, parsedTiers, {
        sku: newProd.sku,
        name: newProd.nameAr,
        baseSellingPrice: newProd.sellingPrice,
      });
      apiClient.put('/api/quantity-tiers', {
        productId: newProd.id,
        tiers: parsedTiers,
      }).catch(() => {});
    }

    setTierDrafts([]);
    setIsTiersOpen(false);
    onClose();
  };

  // Submit Restock (Server-First)
  const handleSubmitRestock = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedRestockProduct) {
      setRestockError(isAr ? 'يرجى اختيار المنتج المراد توريده' : 'Please select a product');
      return;
    }
    if (restockQty <= 0) {
      setRestockError(isAr ? 'الكمية المستلمة يجب أن تكون 1 على الأقل' : 'Quantity must be at least 1');
      return;
    }

    try {
      const res = await fetch('/api/inventory/adjustments', {
        method: 'POST',
        headers: getTenantAuthHeaders(),
        body: JSON.stringify({
          productId: selectedRestockProduct.id,
          warehouseId: restockWarehouseId,
          adjustmentType: 'SURPLUS',
          quantity: Number(restockQty),
          reason: restockSupplier ? `Restock from ${restockSupplier}` : 'Stock Restock',
          notes: restockPo || undefined,
        }),
      });
      if (!res.ok) {
        const err = await res.json().catch(() => null);
        setRestockError(err?.message || (isAr ? 'فشل تحديث الرصيد على الخادم.' : 'Failed to update stock on server.'));
        return;
      }
    } catch {
      setRestockError(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
      return;
    }

    if (onRestockProduct) {
      onRestockProduct(
        selectedRestockProduct.id,
        Number(restockQty),
        restockWarehouseId,
        restockSupplier,
        restockPo
      );
    }
    onClose();
  };

  return (
    <ModalBackdropPortal onClose={onClose} dir={isAr ? 'rtl' : 'ltr'}>
      <div 
        className="modal-content glass-panel goods-master-modal" 
        onClick={(e) => e.stopPropagation()}
      >
        {/* Modal Top Header */}
        <div className="goods-modal-topbar">
          <div className="goods-modal-header-left">
            <div className="goods-modal-icon-badge">
              {activeTab === 'new_product' ? <Package size={22} /> : <ArrowDownToLine size={22} />}
            </div>
            <div>
              <div className="goods-header-meta">
                <span className="goods-tag-pill">
                  {isAr ? 'إدارة المستودعات والمخزون' : 'Warehouse & Stock Ops'}
                </span>
              </div>
              <h2 className="goods-modal-title">
                {isAr ? 'إضافة بضاعة أو أصناف جديدة للمستودع' : 'Add Goods or Register New SKU'}
              </h2>
            </div>
          </div>

          <button className="icon-circle-btn" onClick={onClose} title={isAr ? 'إغلاق النافذة' : 'Close'}>
            <X size={18} />
          </button>
        </div>

        {/* Single-Mode Catalog Registration Header Notice */}
        <div className="goods-mode-tabs-container">
          <div className="goods-mode-tab-btn active emerald-active" style={{ cursor: 'default' }}>
            <Package size={17} />
            <div className="tab-btn-text">
              <strong>{isAr ? 'تعريف صنف جديد بالدليل (SKU)' : 'Register New SKU / Catalog Item'}</strong>
              <small>
                {canApproveStockAdjustments
                  ? (isAr ? 'إنشاء كود SKU والباركود، مع إمكانية إدخال رصيد افتتاحي للمالك/المدير فقط' : 'Create SKU & barcode (Opening balance restricted to Owner/Admin)')
                  : (isAr ? 'تُضاف الكميات للمستودع حصراً عبر فواتير المشتريات واستلام البضائع الواردة' : 'Quantities enter stock exclusively through Purchase Receiving or approved stocktakes')}
              </small>
            </div>
          </div>
        </div>

        {/* Modal Scrollable Body */}
        <div className="goods-modal-scroll-body pb-6">
          {/* ============================================================== */}
          {/* TAB 1: NEW PRODUCT / CATALOG SKU                               */}
          {/* ============================================================== */}
          {activeTab === 'new_product' && (
            <form onSubmit={handleSubmitNewProduct} className="goods-tab-form fade-in pb-4">
              {newProdError && (
                <div className="goods-alert-banner">
                  <AlertTriangle size={16} />
                  <span>{newProdError}</span>
                </div>
              )}

              {/* Section 1: Basic Identity */}
              <div className="goods-form-section">
                <div className="section-title-row">
                  <Tag size={15} className="text-cyan" />
                  <h4>{isAr ? 'البيانات التعريفية للمنتج' : 'Product Identification'}</h4>
                </div>

                <div className="goods-input-group">
                  <label>{isAr ? 'اسم الصنف / المنتج *' : 'Product Name *'}</label>
                  <input 
                    type="text" 
                    required
                    placeholder={isAr ? 'مثال: شاحن أنكر 65 واط فائق السرعة' : 'e.g. Anker 65W GaN Fast Charger'}
                    value={nameAr}
                    onChange={(e) => {
                      setNameAr(e.target.value);
                      setNameEn(e.target.value);
                    }}
                    className="goods-text-input"
                  />
                </div>

                {/* Read-Only Auto-Generated SKU & Optional Barcode Row */}
                <div className="form-grid-2" style={{ marginTop: '12px' }}>
                  <div className="goods-input-group">
                    <div className="label-with-action">
                      <label>{getTranslation(localeKey, 'common.autoCode.skuLabel')}</label>
                      <span className="inline-flex items-center px-2 py-0.5 rounded-md text-[10px] font-bold bg-primary/10 text-primary border border-primary/20">
                        {getTranslation(localeKey, 'common.autoCode.systemGenerated')}
                      </span>
                    </div>
                    <input
                      type="text"
                      readOnly
                      dir="ltr"
                      value={getTranslation(localeKey, 'common.autoCode.badgeFormat').replace('{code}', autoSkuPreview)}
                      title={getTranslation(localeKey, 'common.autoCode.skuHint')}
                      className="goods-text-input font-semibold bg-muted/50 text-foreground cursor-default select-all tabular-nums"
                    />
                  </div>

                  <div className="goods-input-group">
                    <div className="label-with-action">
                      <label>{getTranslation(localeKey, 'common.autoCode.barcodeLabel')}</label>
                    </div>
                    <div className="barcode-input-container">
                      <input
                        type="text"
                        dir="ltr"
                        value={barcode}
                        placeholder={getTranslation(localeKey, 'common.autoCode.barcodePlaceholder')}
                        onChange={(e) => setBarcode(toLatinDigits(e.target.value))}
                        className="goods-text-input tabular-nums"
                      />
                      <div className="mini-barcode-box" title="Live Barcode Preview">
                        <BarcodeSvg value={barcode.trim() || autoSkuPreview} width={65} height={20} color="#000000" />
                      </div>
                    </div>
                  </div>
                </div>

                {/* Category Selection Chips with Dynamic User Categories & Quick Add */}
                <div className="goods-input-group" style={{ marginTop: '12px' }}>
                  <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: '6px' }}>
                    <label style={{ margin: 0, fontWeight: 700, fontSize: '12px' }}>{isAr ? 'تصنيف الصنف:' : 'Category:'}</label>
                    <button
                      type="button"
                      onClick={() => setIsAddingNewCat(!isAddingNewCat)}
                      style={{
                        background: 'transparent',
                        border: 'none',
                        color: 'var(--primary)',
                        fontSize: '11px',
                        fontWeight: 700,
                        cursor: 'pointer',
                        display: 'inline-flex',
                        alignItems: 'center',
                        gap: '4px'
                      }}
                    >
                      <Plus size={12} />
                      <span>{isAddingNewCat ? (isAr ? 'إلغاء' : 'Cancel') : (isAr ? 'إضافة تصنيف جديد' : 'New Category')}</span>
                    </button>
                  </div>

                  {isAddingNewCat && (
                    <div style={{ display: 'flex', gap: '8px', marginBottom: '10px' }}>
                      <input
                        type="text"
                        value={newCatInput}
                        onChange={(e) => setNewCatInput(e.target.value)}
                        placeholder={isAr ? 'اكتب اسم التصنيف الجديد واضغط إضافة...' : 'Enter new category name...'}
                        className="goods-text-input"
                        style={{ height: '34px', fontSize: '12px', flex: 1 }}
                        onKeyDown={(e) => {
                          if (e.key === 'Enter') {
                            e.preventDefault();
                            handleAddNewCategory();
                          }
                        }}
                        autoFocus
                      />
                      <button
                        type="button"
                        onClick={handleAddNewCategory}
                        className="btn-add-primary"
                        style={{ height: '34px', padding: '0 12px', fontSize: '11px', whiteSpace: 'nowrap' }}
                      >
                        <Check size={13} />
                        <span>{isAr ? 'حفظ وتحديد' : 'Save & Select'}</span>
                      </button>
                    </div>
                  )}

                  <div className="goods-category-pills">
                    {categoriesList.map(catName => (
                      <button
                        key={catName}
                        type="button"
                        className={`cat-pill-chip ${category === catName ? 'active' : ''}`}
                        onClick={() => setCategory(catName)}
                      >
                        {category === catName && <Check size={12} />}
                        <span>{catName}</span>
                      </button>
                    ))}
                  </div>
                </div>
              </div>

              {/* Section 2: Storage & Warehouse */}
              <div className="goods-form-section">
                <div className="section-title-row">
                  <Warehouse size={15} className="text-emerald" />
                  <h4>{isAr ? 'موقع التخزين والمستودع' : 'Warehouse Location & Shelf'}</h4>
                </div>

                <div className="form-grid-3 gap-3.5">
                  <div className="goods-input-group">
                    <label>{isAr ? 'المستودع المستهدف' : 'Target Warehouse'}</label>
                    <div className="relative">
                      <select
                        value={warehouseId}
                        onChange={(e) => setWarehouseId(e.target.value)}
                        className="goods-select-input appearance-none w-full pe-8"
                      >
                        {warehouses.map(w => (
                          <option key={w.id} value={w.id}>
                            {w.nameAr}
                          </option>
                        ))}
                      </select>
                      <ChevronDown size={14} className="absolute top-1/2 -translate-y-1/2 end-2.5 text-muted-foreground pointer-events-none" />
                    </div>
                  </div>

                  <div className="goods-input-group">
                    <label>{isAr ? 'موقع الرف والقاطع' : 'Shelf / Rack Code'}</label>
                    <input
                      type="text"
                      dir="ltr"
                      placeholder="e.g. A-02-04"
                      value={shelf}
                      onChange={(e) => setShelf(e.target.value)}
                      className="goods-text-input tabular-nums"
                    />
                  </div>

                  <div className="goods-input-group">
                    <label>{isAr ? 'وحدة القياس' : 'Unit of Measure'}</label>
                    <div className="relative">
                      <select
                        value={unit}
                        onChange={(e) => setUnit(e.target.value)}
                        className="goods-select-input appearance-none w-full pe-8"
                      >
                        <option value="قطعة">{isAr ? 'قطعة' : 'Piece'}</option>
                        <option value="صندوق">{isAr ? 'صندوق' : 'Box'}</option>
                        <option value="طرد">{isAr ? 'طرد' : 'Package'}</option>
                        <option value="جهاز">{isAr ? 'جهاز' : 'Unit / Device'}</option>
                        <option value="بكرة">{isAr ? 'بكرة' : 'Roll'}</option>
                        <option value="متر">{isAr ? 'متر' : 'Meter'}</option>
                        <option value="كجم">{isAr ? 'كيلوغرام' : 'Kg'}</option>
                      </select>
                      <ChevronDown size={14} className="absolute top-1/2 -translate-y-1/2 end-2.5 text-muted-foreground pointer-events-none" />
                    </div>
                  </div>
                </div>
              </div>

              {/* Section 3: Pricing Scheme (hidden when no price permission) & Stock Balances */}
              <div className="goods-form-section">
                <div className="section-title-row" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                  <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
                    <DollarSign size={15} className="text-amber" />
                    <h4>
                      {canViewPrices
                        ? (isAr ? 'نظام التسعير الثلاثي وحماية هامش الربح' : '3-Tier Pricing & Profit Shield')
                        : (isAr ? 'أرصدة المخزون والضمان' : 'Stock Balances & Warranty')}
                    </h4>
                  </div>
                  {canViewPrices && canViewCostPrice && (
                    <span style={{ fontSize: '11px', color: '#94a3b8' }}>
                      {isAr ? ' سعر التكلفة والحد الأدنى مشفّرين عن الكاشير' : ' Cost & floor price hidden from cashier'}
                    </span>
                  )}
                </div>

                {/* Clean Theme-Adaptive 3-Tier Pricing Card */}
                {canViewPrices && (
                <div 
                  className="p-4 rounded-xl border border-border bg-card space-y-4"
                  style={{
                    padding: '16px',
                    borderRadius: '12px',
                    border: '1px solid var(--border, #e2e8f0)',
                    background: 'var(--card, #ffffff)',
                    color: 'var(--foreground, #0f172a)',
                    marginBottom: '16px'
                  }}
                >
                  {/* 3-Column Equal Grid */}
                  <div 
                    className={`grid grid-cols-1 ${canViewCostPrice ? 'md:grid-cols-3' : 'md:grid-cols-2'} gap-4`}
                    style={{
                      display: 'grid',
                      gridTemplateColumns: 'repeat(auto-fit, minmax(180px, 1fr))',
                      gap: '14px'
                    }}
                  >
                    {/* 1. Cost Price */}
                    {canViewCostPrice && (
                    <div>
                      <label style={{ display: 'block', fontSize: '12px', fontWeight: 700, color: '#dc2626', marginBottom: '6px' }}>
                        {isAr ? 'سعر التكلفة (شراء)' : 'Cost Price (Purchasing)'}
                      </label>
                      <input 
                        type="number" 
                        inputMode="decimal"
                        step="0.01" 
                        min="0"
                        value={costPrice}
                        onChange={(e) => setCostPrice(Number(e.target.value))}
                        placeholder="0.00"
                        style={{
                          width: '100%',
                          height: '40px',
                          padding: '0 12px',
                          borderRadius: '8px',
                          border: '1px solid #fca5a5',
                          background: 'var(--card, #ffffff)',
                          color: 'var(--foreground, #0f172a)',
                          fontSize: '14px',
                          fontWeight: 700,
                          fontFamily: 'monospace'
                        }}
                      />
                      <span style={{ display: 'block', fontSize: '11px', color: '#64748b', marginTop: '4px' }}>
                        {isAr ? 'مخفي عن الكاشير والمبيعات' : 'Hidden from cashier & sales'}
                      </span>
                    </div>
                    )}

                    {/* 2. Official Selling Price */}
                    <div>
                      <label style={{ display: 'block', fontSize: '12px', fontWeight: 700, color: '#059669', marginBottom: '6px' }}>
                        {isAr ? 'سعر البيع الرسمي (للكاشير)' : 'Official Retail Price (Cashier)'}
                      </label>
                      <input 
                        type="number" 
                        inputMode="decimal"
                        step="0.01" 
                        min="0"
                        value={sellingPrice}
                        onChange={(e) => {
                          const val = Number(e.target.value);
                          setSellingPrice(val);
                          if (minSellingPrice === Math.round(sellingPrice * 0.85) || minSellingPrice === 0) {
                            setMinSellingPrice(Math.round(val * 0.85));
                          }
                        }}
                        placeholder="0.00"
                        style={{
                          width: '100%',
                          height: '40px',
                          padding: '0 12px',
                          borderRadius: '8px',
                          border: '1px solid #86efac',
                          background: 'var(--card, #ffffff)',
                          color: 'var(--foreground, #0f172a)',
                          fontSize: '14px',
                          fontWeight: 700,
                          fontFamily: 'monospace'
                        }}
                      />
                      <span style={{ display: 'block', fontSize: '11px', color: '#64748b', marginTop: '4px' }}>
                        {isAr ? 'السعر الافتراضي بنقاط البيع' : 'Default retail POS price'}
                      </span>
                    </div>

                    {/* 3. Min Allowed Selling Price */}
                    <div>
                      <label style={{ display: 'block', fontSize: '12px', fontWeight: 700, color: '#d97706', marginBottom: '6px' }}>
                        {isAr ? 'أقل سعر مسموح (حد الأمان)' : 'Minimum Floor Price (Safety)'}
                      </label>
                      <input 
                        type="number" 
                        inputMode="decimal"
                        step="0.01" 
                        min="0"
                        value={minSellingPrice}
                        onChange={(e) => setMinSellingPrice(Number(e.target.value))}
                        placeholder="0.00"
                        style={{
                          width: '100%',
                          height: '40px',
                          padding: '0 12px',
                          borderRadius: '8px',
                          border: '1px solid #fcd34d',
                          background: 'var(--card, #ffffff)',
                          color: 'var(--foreground, #0f172a)',
                          fontSize: '14px',
                          fontWeight: 700,
                          fontFamily: 'monospace'
                        }}
                      />
                      <span style={{ display: 'block', fontSize: '11px', color: '#64748b', marginTop: '4px' }}>
                        {isAr ? 'أدنى حد للتخفيض المسموح به' : 'Lowest allowed discounted price'}
                      </span>
                    </div>
                  </div>

                  {/* Independent Calm Green Expected Profit Margin Badge */}
                  {canViewCostPrice && (
                  <div 
                    style={{
                      display: 'flex',
                      alignItems: 'center',
                      justifyContent: 'space-between',
                      padding: '10px 14px',
                      borderRadius: '8px',
                      background: 'rgba(16, 185, 129, 0.08)',
                      border: '1px solid rgba(16, 185, 129, 0.25)',
                      marginTop: '8px'
                    }}
                  >
                    <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
                      <TrendingUp size={16} color="#059669" />
                      <span style={{ fontSize: '12px', fontWeight: 600, color: '#065f46' }}>
                        {isAr ? 'هامش الربح المتوقع:' : 'Expected Profit Margin:'}
                      </span>
                    </div>
                    <span
                      dir="ltr"
                      className="inline-block tabular-nums"
                      style={{
                        fontSize: '13px',
                        fontWeight: 800,
                        color: Number(profitMargin) >= 0 ? '#059669' : '#dc2626'
                      }}
                    >
                      {Number(profitMargin) >= 0 ? `+${profitMargin}%` : `${profitMargin}%`}
                    </span>
                  </div>
                  )}
                </div>
                )}

                {/* Opening Stock (Owner/Admin only) & Reorder Alert */}
                <div className="form-grid-2">
                  {canApproveStockAdjustments ? (
                    <div className="goods-input-group">
                      <label>{isAr ? 'الكمية الافتتاحية (رصيد افتتاحي)' : 'Opening Balance (Owner/Admin)'}</label>
                      <input
                        type="number"
                        inputMode="numeric"
                        min="0"
                        value={currentStock}
                        onChange={(e) => setCurrentStock(Math.max(0, Number(e.target.value) || 0))}
                        className="goods-text-input font-bold"
                      />
                    </div>
                  ) : (
                    <div className="goods-input-group">
                      <label>{isAr ? 'الكمية الافتتاحية' : 'Opening Balance'}</label>
                      <div className="h-10 px-3 rounded-lg border border-border bg-muted/40 text-xs text-muted-foreground flex items-center">
                        {isAr ? 'يبدأ برصيد 0 — يتم التوريد عبر استلام المشتريات' : 'Starts at 0 — stock increases via Purchase Receiving'}
                      </div>
                    </div>
                  )}

                  <div className="goods-input-group">
                    <label>{isAr ? 'حد التنبيه وإعادة الطلب' : 'Safety Reorder Alert'}</label>
                    <input 
                      type="number" 
                      inputMode="numeric"
                      min="1"
                      value={minStockAlert}
                      onChange={(e) => setMinStockAlert(Number(e.target.value))}
                      className="goods-text-input text-amber"
                    />
                  </div>
                </div>

                {/* Warranty & Optional Serial Fields */}
                <div className="rounded-xl border border-border bg-muted/30 p-3.5 mt-3 space-y-3">
                  {isSerialModuleEnabled && (
                    <div className="flex items-center justify-between gap-3 pb-2 border-b border-border/60">
                      <div>
                        <span className="block text-xs font-bold text-foreground">
                          {getTranslation(localeKey, 'serialTracking.requiresSerialTracking')}
                        </span>
                        <span className="block text-[11px] text-muted-foreground mt-0.5">
                          {getTranslation(localeKey, 'serialTracking.warrantyStartsOnSaleHint')}
                        </span>
                      </div>
                      <input
                        type="checkbox"
                        checked={requiresSerialNumber}
                        onChange={(e) => {
                          const checked = e.target.checked;
                          setRequiresSerialNumber(checked);
                          if (checked && warrantyMonths === 0) {
                            setWarrantyMonths(12);
                          }
                        }}
                        className="h-4 w-4 accent-primary cursor-pointer"
                      />
                    </div>
                  )}

                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 items-end">
                    <div className="goods-input-group">
                      <label>{getTranslation(localeKey, 'serialTracking.warrantyMonthsLabel')}</label>
                      <input
                        type="number"
                        min="0"
                        max="120"
                        value={warrantyMonths}
                        onChange={(e) => setWarrantyMonths(Math.max(0, Number(e.target.value) || 0))}
                        className="goods-text-input font-mono font-bold"
                      />
                    </div>
                    <div className="flex items-center gap-1.5 flex-wrap pb-1">
                      {[0, 6, 12, 24].map((m) => (
                        <button
                          key={m}
                          type="button"
                          onClick={() => setWarrantyMonths(m)}
                          className={`px-2.5 py-1 rounded-lg text-[11px] font-mono font-semibold border cursor-pointer transition-colors ${
                            warrantyMonths === m
                              ? 'bg-primary text-primary-foreground border-primary'
                              : 'bg-card text-muted-foreground border-border hover:bg-muted'
                          }`}
                        >
                          {m === 0
                            ? getTranslation(localeKey, 'serialTracking.noWarranty')
                            : `${m} ${getTranslation(localeKey, 'serialTracking.monthUnit')}`}
                        </button>
                      ))}
                    </div>
                  </div>
                </div>

                {/* Batch & Expiry Date Tracking Toggle */}
                <div className="rounded-xl border border-border bg-muted/30 p-3.5 mt-3 space-y-3">
                  <div className="flex items-center justify-between gap-3">
                    <div>
                      <span className="block text-xs font-bold text-foreground">
                        {getTranslation(localeKey, 'inventory.expiry.trackExpiryToggle')}
                      </span>
                      <span className="block text-[11px] text-muted-foreground mt-0.5">
                        {getTranslation(localeKey, 'inventory.expiry.trackExpiryHint')}
                      </span>
                    </div>
                    <input
                      type="checkbox"
                      checked={hasExpiryDate}
                      onChange={(e) => setHasExpiryDate(e.target.checked)}
                      className="h-4 w-4 accent-primary cursor-pointer"
                    />
                  </div>

                  {hasExpiryDate && (
                    <div className="grid grid-cols-1 sm:grid-cols-3 gap-2.5 pt-2 border-t border-border/60">
                      <div className="goods-input-group">
                        <label>{getTranslation(localeKey, 'inventory.expiry.defaultShelfLifeDays')}</label>
                        <input
                          type="number"
                          min="1"
                          placeholder="365"
                          value={defaultShelfLifeDays}
                          onChange={(e) => setDefaultShelfLifeDays(e.target.value)}
                          className="goods-text-input"
                        />
                      </div>
                      <div className="goods-input-group">
                        <label>{getTranslation(localeKey, 'inventory.expiry.alertWarningDays')}</label>
                        <input
                          type="number"
                          min="0"
                          placeholder="60"
                          value={expiryAlertDaysWarning}
                          onChange={(e) => setExpiryAlertDaysWarning(e.target.value)}
                          className="goods-text-input"
                        />
                      </div>
                      <div className="goods-input-group">
                        <label>{getTranslation(localeKey, 'inventory.expiry.alertCriticalDays')}</label>
                        <input
                          type="number"
                          min="0"
                          placeholder="30"
                          value={expiryAlertDaysCritical}
                          onChange={(e) => setExpiryAlertDaysCritical(e.target.value)}
                          className="goods-text-input"
                        />
                      </div>
                      {canApproveStockAdjustments && Number(currentStock) > 0 && (
                        <>
                          <div className="goods-input-group">
                            <label>{getTranslation(localeKey, 'inventory.expiry.batchNumberLabel')}</label>
                            <input
                              type="text"
                              value={initialBatchNumber}
                              onChange={(e) => setInitialBatchNumber(e.target.value)}
                              className="goods-text-input"
                              dir="ltr"
                            />
                          </div>
                          <div className="goods-input-group sm:col-span-2">
                            <label>{getTranslation(localeKey, 'inventory.expiry.expiryDateLabel')}</label>
                            <input
                              type="date"
                              required
                              value={initialExpiryDate}
                              onChange={(e) => setInitialExpiryDate(e.target.value)}
                              className="goods-text-input"
                              dir="ltr"
                            />
                          </div>
                        </>
                      )}
                    </div>
                  )}
                </div>

                {/* Collapsible Quantity Pricing Tiers */}
                {canViewPrices && (
                <div className="rounded-xl border border-border bg-muted/25 overflow-hidden">
                  <button
                    type="button"
                    onClick={() => {
                      const next = !isTiersOpen;
                      setIsTiersOpen(next);
                      if (next && tierDrafts.length === 0) {
                        setTierDrafts([{ minQty: '2', maxQty: '', unitPrice: sellingPrice > 0 ? String(Math.round(sellingPrice * 0.9 * 100) / 100) : '' }]);
                      }
                    }}
                    className="w-full flex items-center justify-between px-3.5 py-2.5 text-xs font-bold text-foreground bg-transparent border-0 cursor-pointer hover:bg-muted/40 transition-colors"
                  >
                    <span className="flex items-center gap-2">
                      <Layers size={14} className="text-primary" />
                      <span>{getTranslation(lang === 'en' ? 'en' : 'ar', 'quantityPricing.sectionTitle')}</span>
                      {tierDrafts.length > 0 && (
                        <span className="px-1.5 py-0.5 rounded-full text-[10px] font-mono bg-primary/15 text-primary">
                          {tierDrafts.length}
                        </span>
                      )}
                    </span>
                    <ChevronDown size={14} className={`text-muted-foreground transition-transform ${isTiersOpen ? 'rotate-180' : ''}`} />
                  </button>

                  {isTiersOpen && (
                    <div className="px-3.5 pb-3.5 pt-1 border-t border-border/60 flex flex-col gap-2.5">
                      <div className="flex items-center justify-between gap-2">
                        <span className="text-[11px] text-muted-foreground">
                          {getTranslation(lang === 'en' ? 'en' : 'ar', 'quantityPricing.sectionHint')}
                        </span>
                        <button
                          type="button"
                          onClick={() => {
                            const last = tierDrafts[tierDrafts.length - 1];
                            const lastMax = last?.maxQty ? Number(last.maxQty) : 0;
                            const lastMin = last?.minQty ? Number(last.minQty) : 2;
                            const nextMin = lastMax >= lastMin ? lastMax + 1 : lastMin + 5;
                            setTierDrafts([...tierDrafts, { minQty: String(nextMin), maxQty: '', unitPrice: '' }]);
                          }}
                          className="btn-clean-secondary py-1 px-2.5 text-[11px]"
                        >
                          <Plus size={12} />
                          <span>{getTranslation(lang === 'en' ? 'en' : 'ar', 'quantityPricing.addTierRange')}</span>
                        </button>
                      </div>

                      {tierDrafts.length > 0 && (
                        <div className="grid grid-cols-[1fr_1fr_1.1fr_28px] gap-2 text-[10.5px] font-semibold text-muted-foreground">
                          <span>{getTranslation(lang === 'en' ? 'en' : 'ar', 'quantityPricing.fromQty')}</span>
                          <span>{getTranslation(lang === 'en' ? 'en' : 'ar', 'quantityPricing.toQty')}</span>
                          <span>{getTranslation(lang === 'en' ? 'en' : 'ar', 'quantityPricing.unitPrice')}</span>
                          <span />
                        </div>
                      )}

                      {tierDrafts.map((row, idx) => (
                        <div key={idx} className="grid grid-cols-[1fr_1fr_1.1fr_28px] gap-2 items-center">
                          <input
                            type="number"
                            min="2"
                            step="1"
                            value={row.minQty}
                            onChange={e => {
                              const next = [...tierDrafts];
                              next[idx].minQty = e.target.value;
                              setTierDrafts(next);
                              setNewProdError('');
                            }}
                            className="input-clean w-full h-9 px-2.5 text-xs font-mono font-bold tabular-nums rounded-lg"
                          />
                          <input
                            type="number"
                            min={Number(row.minQty) || 2}
                            step="1"
                            placeholder={getTranslation(lang === 'en' ? 'en' : 'ar', 'quantityPricing.toQtyOptional')}
                            value={row.maxQty}
                            onChange={e => {
                              const next = [...tierDrafts];
                              next[idx].maxQty = e.target.value;
                              setTierDrafts(next);
                              setNewProdError('');
                            }}
                            className="input-clean w-full h-9 px-2.5 text-xs font-mono tabular-nums rounded-lg"
                          />
                          <input
                            type="number"
                            min="0"
                            step="any"
                            value={row.unitPrice}
                            onChange={e => {
                              const next = [...tierDrafts];
                              next[idx].unitPrice = e.target.value;
                              setTierDrafts(next);
                              setNewProdError('');
                            }}
                            className="input-clean w-full h-9 px-2.5 text-xs font-mono font-bold tabular-nums rounded-lg"
                          />
                          <button
                            type="button"
                            onClick={() => setTierDrafts(tierDrafts.filter((_, i) => i !== idx))}
                            className="w-7 h-8 flex items-center justify-center rounded-md bg-transparent border-0 text-destructive hover:bg-destructive/10 cursor-pointer"
                          >
                            <Trash2 size={13} />
                          </button>
                        </div>
                      ))}
                    </div>
                  )}
                </div>
                )}
              </div>

              {/* Form Action Buttons */}
              <div className="goods-modal-actions">
                <button type="submit" disabled={isSavingProduct} className="btn-modal-submit emerald-btn disabled:opacity-60">
                  <Plus size={16} />
                  <span>{isSavingProduct ? getTranslation(localeKey, 'common.saving') : (isAr ? 'حفظ وإضافة الصنف للمستودع' : 'Save & Register SKU')}</span>
                </button>
                <button type="button" className="btn-modal-cancel" onClick={onClose}>
                  {isAr ? 'إلغاء' : 'Cancel'}
                </button>
              </div>
            </form>
          )}

          {/* ============================================================== */}
          {/* TAB 2: INBOUND RESTOCK / RECEIVE GOODS                         */}
          {/* ============================================================== */}
          {activeTab === 'restock' && (
            <form onSubmit={handleSubmitRestock} className="goods-tab-form fade-in">
              {restockError && (
                <div className="goods-alert-banner">
                  <AlertTriangle size={16} />
                  <span>{restockError}</span>
                </div>
              )}

              {/* Section 1: Choose Product to Restock */}
              <div className="goods-form-section">
                <div className="section-title-row">
                  <Search size={15} className="text-cyan" />
                  <h4>{isAr ? 'اختيار الصنف المراد توريد كمية جديدة منه' : 'Select Product to Restock'}</h4>
                </div>

                <div className="goods-search-select-box">
                  <div className="form-grid-2">
                    <div className="search-input-wrap">
                      <Search size={15} className="search-icon-pos" />
                      <input 
                        type="text" 
                        placeholder={isAr ? 'ابحث بالاسم أو الباركود أو SKU...' : 'Search item or SKU...'}
                        value={restockSearch}
                        onChange={(e) => setRestockSearch(e.target.value)}
                        className="goods-text-input"
                      />
                    </div>

                    <select 
                      value={restockProductId}
                      onChange={(e) => setRestockProductId(e.target.value)}
                      className="goods-select-input"
                    >
                      {filteredProductsForRestock.map(prod => (
                        <option key={prod.id} value={prod.id}>
                          {prod.nameAr} — [SKU: {prod.sku}] — ({isAr ? 'الرصيد:' : 'Stock:'} {prod.currentStock})
                        </option>
                      ))}
                    </select>
                  </div>
                </div>

                {/* Selected Product Card Banner */}
                {selectedRestockProduct && (
                  <div className="selected-product-preview-card">
                    <div className="prev-icon-box">
                      <Package size={22} />
                    </div>
                    <div className="prev-info">
                      <div className="prev-title">
                        <strong dir="auto">{selectedRestockProduct.nameAr}</strong>
                        <span className="code-pill font-mono">{selectedRestockProduct.sku}</span>
                      </div>
                      <div className="prev-meta">
                        <span dir="auto">{isAr ? 'المستودع الحالي:' : 'Warehouse:'} {selectedRestockProduct.warehouseName}</span>
                        <span className="meta-bullet">•</span>
                        <span>{isAr ? 'التصنيف:' : 'Category:'} {selectedRestockProduct.category}</span>
                        {canViewCostPrice && (
                          <>
                            <span className="meta-bullet">•</span>
                            <span>{isAr ? 'سعر الشراء:' : 'Cost:'} {currencySymbol} {selectedRestockProduct.costPrice}</span>
                          </>
                        )}
                      </div>
                    </div>
                    <div className="prev-stock-badge">
                      <span className="stock-label">{isAr ? 'الرصيد الفعلي الحالي' : 'Current Stock'}</span>
                      <strong className="stock-number">{selectedRestockProduct.currentStock}</strong>
                      <span className="stock-unit">{selectedRestockProduct.unit}</span>
                    </div>
                  </div>
                )}
              </div>

              {/* Section 2: Inbound Supply Details */}
              <div className="goods-form-section">
                <div className="section-title-row">
                  <Truck size={15} className="text-emerald" />
                  <h4>{isAr ? 'تفاصيل شحنة التوريد والمورد' : 'Consignment & Supplier Info'}</h4>
                </div>

                <div className="form-grid-3">
                  <div className="goods-input-group">
                    <label>{isAr ? 'المستودع المستلم للشحنة' : 'Receiving Warehouse'}</label>
                    <select 
                      value={restockWarehouseId}
                      onChange={(e) => setRestockWarehouseId(e.target.value)}
                      className="goods-select-input"
                    >
                      {warehouses.map(w => (
                        <option key={w.id} value={w.id}>
                          {w.nameAr}
                        </option>
                      ))}
                    </select>
                  </div>

                  <div className="goods-input-group">
                    <label>{isAr ? 'اسم المورد أو الناقل' : 'Supplier Name'}</label>
                    <input 
                      type="text" 
                      value={restockSupplier}
                      onChange={(e) => setRestockSupplier(e.target.value)}
                      placeholder={isAr ? 'اسم شركة التوريد...' : 'Supplier company...'}
                      className="goods-text-input"
                    />
                  </div>

                  <div className="goods-input-group">
                    <label>{isAr ? 'رقم أمر الشراء أو الإذن' : 'PO / Voucher Ref'}</label>
                    <input 
                      type="text" 
                      value={restockPo}
                      onChange={(e) => setRestockPo(e.target.value)}
                      className="goods-text-input font-mono"
                    />
                  </div>
                </div>

                {/* Quick Supplier Chips */}
                <div className="goods-input-group" style={{ marginTop: '10px' }}>
                  <label className="sub-hint-label">{isAr ? 'موردون سريعون:' : 'Quick Supplier Presets:'}</label>
                  <div className="supplier-preset-chips">
                    {quickSuppliers.map(s => (
                      <button
                        key={s}
                        type="button"
                        className={`supplier-chip ${restockSupplier === s ? 'active' : ''}`}
                        onClick={() => setRestockSupplier(s)}
                      >
                        {s}
                      </button>
                    ))}
                  </div>
                </div>
              </div>

              {/* Section 3: Quantity Stepper & Impact Preview */}
              <div className="goods-form-section">
                <div className="section-title-row">
                  <Layers size={15} className="text-cyan" />
                  <h4>{isAr ? 'الكمية المستلمة وتحديث الرصيد' : 'Received Quantity & New Balance'}</h4>
                </div>

                <div className="restock-qty-row">
                  <div className="qty-stepper-container">
                    <label>{isAr ? 'الكمية الواردة المستلمة:' : 'Inbound Quantity:'}</label>
                    <div className="stepper-controls">
                      <input 
                        type="number" 
                        min="1"
                        value={restockQty}
                        onChange={(e) => setRestockQty(Math.max(1, Number(e.target.value)))}
                        className="goods-text-input qty-huge-input font-bold"
                      />
                      <div className="quick-qty-chips">
                        {[10, 25, 50, 100, 250].map(amt => (
                          <button
                            key={amt}
                            type="button"
                            className="qty-quick-chip"
                            onClick={() => setRestockQty(amt)}
                          >
                            +{amt}
                          </button>
                        ))}
                      </div>
                    </div>
                  </div>

                  {/* Projected Stock Balance Calculator */}
                  {selectedRestockProduct && (
                    <div className="stock-projection-card">
                      <div className="proj-item">
                        <span className="proj-label">{isAr ? 'الرصيد السابق' : 'Previous'}</span>
                        <strong className="proj-num">{selectedRestockProduct.currentStock}</strong>
                      </div>
                      <div className="proj-op">+</div>
                      <div className="proj-item">
                        <span className="proj-label">{isAr ? 'الكمية الواردة' : 'Incoming'}</span>
                        <strong className="proj-num text-cyan">+{restockQty}</strong>
                      </div>
                      <div className="proj-op">=</div>
                      <div className="proj-item highlight">
                        <span className="proj-label">{isAr ? 'الرصيد الجديد بالمستودع' : 'Projected Stock'}</span>
                        <strong className="proj-num text-emerald">
                          {selectedRestockProduct.currentStock + Number(restockQty)}
                        </strong>
                      </div>
                    </div>
                  )}
                </div>
              </div>

              {/* Form Action Buttons */}
              <div className="goods-modal-actions">
                <button type="submit" className="btn-modal-submit cyan-btn">
                  <ArrowDownToLine size={16} />
                  <span>{isAr ? 'تأكيد استلام الشحنة وزيادة الرصيد' : 'Confirm Inbound Receipt'}</span>
                </button>
                <button type="button" className="btn-modal-cancel" onClick={onClose}>
                  {isAr ? 'إلغاء' : 'Cancel'}
                </button>
              </div>
            </form>
          )}
        </div>
      </div>
    </ModalBackdropPortal>
  );
}
