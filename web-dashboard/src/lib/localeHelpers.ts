import { getTranslation } from './i18n';

// Pure Language Localization Helpers - Strict Separation of English and Arabic

export interface ProductLike {
  id?: string;
  sku: string;
  barcode?: string;
  nameAr: string;
  nameEn: string;
  category?: string;
  unit?: string;
  warehouseName?: string;
}

// Category Dictionary (Bidirectional)
const CATEGORY_MAP: Record<string, { ar: string; en: string }> = {
  'إلكترونيات وشاشات': { ar: 'إلكترونيات وشاشات', en: 'Electronics & Displays' },
  'Electronics & Displays': { ar: 'إلكترونيات وشاشات', en: 'Electronics & Displays' },
  'أجهزة حاسوب ومحمول': { ar: 'أجهزة حاسوب ومحمول', en: 'Computers & Laptops' },
  'Computers & Laptops': { ar: 'أجهزة حاسوب ومحمول', en: 'Computers & Laptops' },
  'طابعات وتجهيزات مكتبية': { ar: 'طابعات وتجهيزات مكتبية', en: 'Printers & Office Supplies' },
  'Printers & Office Supplies': { ar: 'طابعات وتجهيزات مكتبية', en: 'Printers & Office Supplies' },
  'شبكات وتمديدات': { ar: 'شبكات وتمديدات', en: 'Networking & Cables' },
  'Networking & Cables': { ar: 'شبكات وتمديدات', en: 'Networking & Cables' },
  'ملحقات وإكسسوارات': { ar: 'ملحقات وإكسسوارات', en: 'Accessories & Peripherals' },
  'Accessories & Peripherals': { ar: 'ملحقات وإكسسوارات', en: 'Accessories & Peripherals' },
  'طاقة وحماية كهربائية': { ar: 'طاقة وحماية كهربائية', en: 'Power & UPS' },
  'Power & UPS': { ar: 'طاقة وحماية كهربائية', en: 'Power & UPS' },
  'خوادم وسيرفرات': { ar: 'خوادم وسيرفرات', en: 'Servers & Storage' },
  'Servers & Storage': { ar: 'خوادم وسيرفرات', en: 'Servers & Storage' },
  'أنظمة مراقبة وأمان': { ar: 'أنظمة مراقبة وأمان', en: 'Security & Surveillance' },
  'Security & Surveillance': { ar: 'أنظمة مراقبة وأمان', en: 'Security & Surveillance' }
};

// Warehouse Names Dictionary (Bidirectional)
const WAREHOUSE_MAP: Record<string, { ar: string; en: string }> = {
  'WH-01': { ar: 'المستودع الرئيسي', en: 'Main Warehouse' },
  'المستودع الرئيسي': { ar: 'المستودع الرئيسي', en: 'Main Warehouse' },
  'Main Warehouse': { ar: 'المستودع الرئيسي', en: 'Main Warehouse' },
  'nadx': { ar: 'مستودع نادكس المركزي', en: 'Nadx Central Warehouse' },
  'NADX': { ar: 'مستودع نادكس المركزي', en: 'Nadx Central Warehouse' },
  
  'WH-02': { ar: 'مستودع التوزيع الإقليمي', en: 'Regional Distribution Hub' },
  'مستودع التوزيع الإقليمي': { ar: 'مستودع التوزيع الإقليمي', en: 'Regional Distribution Hub' },
  'Regional Distribution Hub': { ar: 'مستودع التوزيع الإقليمي', en: 'Regional Distribution Hub' },
  'مستودع الكرادة - التوزيع السريع': { ar: 'مستودع التوزيع الإقليمي', en: 'Regional Distribution Hub' },
  'مستودع الكرادة': { ar: 'مستودع التوزيع الإقليمي', en: 'Regional Distribution Hub' },
  'Karrada Fast Distribution Hub': { ar: 'مستودع التوزيع الإقليمي', en: 'Regional Distribution Hub' },
  'Karrada Distribution Hub': { ar: 'مستودع التوزيع الإقليمي', en: 'Regional Distribution Hub' },
  'Cold Storage Hub (Mansour)': { ar: 'مستودع التبريد المركزي', en: 'Cold Storage Central Hub' },
  
  'WH-03': { ar: 'مستودع البصرة', en: 'Basra Port Regional Hub' },
  'مستودع البصرة - الميناء والجنوب': { ar: 'مستودع البصرة', en: 'Basra Port Regional Hub' },
  'مستودع البصرة': { ar: 'مستودع البصرة', en: 'Basra Port Regional Hub' },
  'Basra Port Regional Warehouse': { ar: 'مستودع البصرة', en: 'Basra Port Regional Hub' },
  'Basra Port Regional Hub': { ar: 'مستودع البصرة', en: 'Basra Port Regional Hub' },
  'Transit Zone & Port (Basra)': { ar: 'منطقة الترانزيت - البصرة', en: 'Transit Zone & Port - Basra' },
  
  'WH-04': { ar: 'مستودع أربيل', en: 'Erbil Northern Gateway' },
  'مستودع أربيل - الإقليم والشمال': { ar: 'مستودع أربيل', en: 'Erbil Northern Gateway' },
  'مستودع أربيل': { ar: 'مستودع أربيل', en: 'Erbil Northern Gateway' },
  'Erbil Northern Gateway Depot': { ar: 'مستودع أربيل', en: 'Erbil Northern Gateway' },
  'Erbil Northern Gateway': { ar: 'مستودع أربيل', en: 'Erbil Northern Gateway' }
};

// Unit Dictionary (Clean, No Mixed Slashes)
const UNIT_MAP: Record<string, { ar: string; en: string }> = {
  'قطعة': { ar: 'قطعة', en: 'Piece' },
  'قطعة (Piece)': { ar: 'قطعة', en: 'Piece' },
  'Piece': { ar: 'قطعة', en: 'Piece' },
  'Pieces': { ar: 'قطعة', en: 'Pieces' },
  'Pcs': { ar: 'قطعة', en: 'Pcs' },
  'جهاز': { ar: 'جهاز', en: 'Unit' },
  'جهاز (Device)': { ar: 'جهاز', en: 'Device' },
  'جهاز (Unit)': { ar: 'جهاز', en: 'Unit' },
  'Unit': { ar: 'جهاز', en: 'Unit' },
  'Units': { ar: 'جهاز', en: 'Units' },
  'Device': { ar: 'جهاز', en: 'Device' },
  'طابعة': { ar: 'طابعة', en: 'Unit' },
  'طابعة (Unit)': { ar: 'طابعة', en: 'Unit' },
  'بكرة': { ar: 'بكرة', en: 'Roll' },
  'بكرة (Roll)': { ar: 'بكرة', en: 'Roll' },
  'Roll': { ar: 'بكرة', en: 'Roll' },
  'صندوق': { ar: 'صندوق', en: 'Box' },
  'صندوق (Box)': { ar: 'صندوق', en: 'Box' },
  'Box': { ar: 'صندوق', en: 'Box' },
  'طرد': { ar: 'طرد', en: 'Package' },
  'طرد (Package)': { ar: 'طرد', en: 'Package' },
  'طرد مبيعات': { ar: 'طرد', en: 'Package' },
  'Order Pkg': { ar: 'طرد', en: 'Package' },
  'Package': { ar: 'طرد', en: 'Package' },
  'متر': { ar: 'متر', en: 'Meter' },
  'Meter': { ar: 'متر', en: 'Meter' },
  'كيلوغرام': { ar: 'كجم', en: 'Kg' },
  'Kg': { ar: 'كجم', en: 'Kg' }
};

// Localize Category
export function localizeCategory(cat: string | undefined, lang: 'ar' | 'en'): string {
  if (!cat) return lang === 'ar' ? 'عام' : 'General';
  const entry = CATEGORY_MAP[cat];
  if (entry) return entry[lang];
  return cat;
}

// Warehouse Name: Strict bilingual localization based on WAREHOUSE_MAP
export function localizeWarehouse(wh: string | undefined, lang: 'ar' | 'en' = 'en'): string {
  if (!wh || !wh.trim()) return lang === 'ar' ? 'المستودع الرئيسي' : 'Main Warehouse';
  const trimmed = wh.trim();
  const entry = WAREHOUSE_MAP[trimmed];
  if (entry) return entry[lang];
  for (const [key, val] of Object.entries(WAREHOUSE_MAP)) {
    if (trimmed.includes(key)) {
      return val[lang];
    }
  }
  return trimmed;
}

// Localize Unit
export function localizeUnit(u: string | undefined, lang: 'ar' | 'en'): string {
  if (!u) return lang === 'ar' ? 'وحدة' : 'Unit';
  const entry = UNIT_MAP[u];
  if (entry) return entry[lang];
  // Strip parenthetical text like " (Piece)" or " (قطعة)"
  if (lang === 'en') {
    const enMatch = u.match(/\b([A-Za-z]+)\b/);
    if (enMatch) return enMatch[1];
    return 'Unit';
  } else {
    const arMatch = u.match(/([\u0600-\u06FF]+)/);
    if (arMatch) return arMatch[1];
    return 'وحدة';
  }
}

// Localize City
export function localizeCity(city: string | undefined, lang: 'ar' | 'en'): string {
  if (!city) return '';
  if (city.includes('بغداد') || city.toLowerCase().includes('baghdad')) {
    return lang === 'ar' ? 'بغداد' : 'Baghdad';
  }
  if (city.includes('بصرة') || city.toLowerCase().includes('basra')) {
    return lang === 'ar' ? 'البصرة' : 'Basra';
  }
  if (city.includes('أربيل') || city.toLowerCase().includes('erbil')) {
    return lang === 'ar' ? 'أربيل' : 'Erbil';
  }
  return city;
}

// Localize Transaction Type (Strict Single Language + rawType i18n mapping)
export function localizeTxType(type: string | undefined, lang: 'ar' | 'en', rawType?: string): string {
  const candidates = [rawType, type]
    .map(v => (v || '').trim().toLowerCase())
    .filter(Boolean);

  for (const t of candidates) {
    if (t === 'inbound_purchase_receipt' || t === 'inbound_purchase') {
      return getTranslation(lang, 'inventoryMovements.types.inboundPurchaseReceipt');
    }
    if (t === 'warehouse dispatch release') {
      return getTranslation(lang, 'inventoryMovements.types.warehouseDispatchRelease');
    }
    if (t === 'sales invoice') {
      return getTranslation(lang, 'inventoryMovements.types.salesInvoice');
    }
    if (t === 'pos sale') {
      return getTranslation(lang, 'inventoryMovements.types.posSale');
    }
    if (t === 'openingbalance' || t === 'opening_balance' || t === 'opening_stock') {
      return getTranslation(lang, 'inventoryMovements.types.openingBalance');
    }
    if (t === 'salesreturn' || t === 'sales_return') {
      return getTranslation(lang, 'inventoryMovements.types.salesReturn');
    }
    if (t === 'purchase_cancellation') {
      return getTranslation(lang, 'inventoryMovements.types.purchaseCancellation');
    }
    if (t === 'transferout' || t === 'transfer_out') {
      return getTranslation(lang, 'inventoryMovements.types.transferOut');
    }
    if (t === 'transferin' || t === 'transfer_in') {
      return getTranslation(lang, 'inventoryMovements.types.transferIn');
    }
    if (t === 'stock adjustment (surplus)' || t === 'adjustment_in') {
      return getTranslation(lang, 'inventoryMovements.types.adjustmentSurplus');
    }
    if (t === 'stock adjustment (deficit)' || t === 'adjustment_out') {
      return getTranslation(lang, 'inventoryMovements.types.adjustmentDeficit');
    }
  }

  const t = (type || '').trim().toLowerCase();
  if (t === 'inbound' || t === 'in' || t === 'receipt') return getTranslation(lang, 'inventoryMovements.types.inbound');
  if (t === 'outbound' || t === 'out' || t === 'dispatch') return getTranslation(lang, 'inventoryMovements.types.outbound');
  if (t === 'transfer') return getTranslation(lang, 'inventoryMovements.types.transfer');
  if (t === 'adjustment') return getTranslation(lang, 'inventoryMovements.types.adjustment');
  if (t === 'pending') return getTranslation(lang, 'inventoryMovements.types.pending');
  return rawType || type || '';
}

// Localize Transaction Status (Strict Single Language)
export function localizeTxStatus(status: string | undefined, lang: 'ar' | 'en'): string {
  const s = (status || '').trim().toLowerCase();
  if (s === 'received' || s === 'completed') return getTranslation(lang, 'inventoryMovements.statuses.received');
  if (s === 'dispatched' || s === 'shipped') return getTranslation(lang, 'inventoryMovements.statuses.dispatched');
  if (s === 'openingbalance' || s === 'opening_balance') return getTranslation(lang, 'inventoryMovements.statuses.openingBalance');
  if (s === 'pending') return getTranslation(lang, 'inventoryMovements.statuses.pending');
  if (s === 'cancelled') return getTranslation(lang, 'inventoryMovements.statuses.cancelled');
  if (s === 'in transit') return getTranslation(lang, 'inventoryMovements.statuses.inTransit');
  return status || '';
}

const UUID_REGEX = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function formatMovementOperatorDisplay(operator: string | undefined, lang: 'ar' | 'en'): string {
  const trimmed = (operator || '').trim();
  if (!trimmed || trimmed.toLowerCase() === 'system' || UUID_REGEX.test(trimmed) || trimmed.includes('@')) {
    return getTranslation(lang, 'inventoryMovements.systemOperator');
  }
  return trimmed;
}

export function isOutboundMovement(type: string | undefined, rawType?: string, qty?: number): boolean {
  if (typeof qty === 'number' && qty < 0) return true;
  const combined = `${rawType || ''} ${type || ''}`.toLowerCase();
  return (
    combined.includes('outbound') ||
    combined.includes('dispatch') ||
    combined.includes('sales invoice') ||
    combined.includes('pos sale') ||
    combined.includes('purchase_cancellation') ||
    combined.includes('deficit') ||
    combined.includes('adjustment_out') ||
    combined.includes('transferout') ||
    type === 'صرف'
  );
}

export function resolveMovementDisplayRoute(
  tx: { type?: string; rawType?: string; qty?: number; fromLocation?: string; toLocation?: string; location?: string },
  lang: 'ar' | 'en'
): { fromLabel: string; toLabel: string } {
  const raw = (tx.rawType || tx.type || '').trim().toLowerCase();
  const outbound = isOutboundMovement(tx.type, tx.rawType, tx.qty);
  const rawFrom = (tx.fromLocation || '').trim();
  const rawTo = (tx.toLocation || '').trim();
  const rawLoc = (tx.location || '').trim();

  if (outbound) {
    const fromSource = rawFrom || rawLoc;
    const isSelfSame = !rawTo || (fromSource && rawTo.toLowerCase() === fromSource.toLowerCase());
    let toDest = rawTo;
    if (isSelfSame) {
      if (raw.includes('dispatch')) {
        toDest = getTranslation(lang, 'inventoryMovements.routes.warehouseDispatch');
      } else if (raw.includes('purchase_cancellation')) {
        toDest = getTranslation(lang, 'inventoryMovements.routes.purchaseCancelSupplier');
      } else {
        toDest = getTranslation(lang, 'inventoryMovements.routes.salesCustomer');
      }
    }
    return {
      fromLabel: localizeWarehouse(fromSource, lang),
      toLabel: toDest === rawTo && !isSelfSame ? localizeWarehouse(toDest, lang) : toDest
    };
  }

  let fromInbound = rawFrom;
  if (!fromInbound) {
    if (raw.includes('opening')) {
      fromInbound = getTranslation(lang, 'inventoryMovements.routes.openingBalance');
    } else if (raw.includes('return')) {
      fromInbound = getTranslation(lang, 'inventoryMovements.routes.salesReturnCustomer');
    } else {
      fromInbound = getTranslation(lang, 'inventoryMovements.routes.supplier');
    }
  }
  const toInbound = rawTo || rawLoc;
  return {
    fromLabel: rawFrom ? localizeWarehouse(fromInbound, lang) : fromInbound,
    toLabel: localizeWarehouse(toInbound, lang)
  };
}

// Localize Product Inventory Status
export function localizeStockStatus(status: string, currentStock: number, minStockAlert: number, lang: 'ar' | 'en'): {
  label: string;
  className: string;
} {
  const isAr = lang === 'ar';
  if (currentStock <= 0) {
    return { label: isAr ? 'نافد' : 'Out of Stock', className: 'status-danger' };
  }
  if (currentStock <= minStockAlert) {
    return { label: isAr ? 'قرب النفاد' : 'Low Stock', className: 'status-pending' };
  }
  return { label: isAr ? 'متوفر' : 'Available', className: 'status-active' };
}
