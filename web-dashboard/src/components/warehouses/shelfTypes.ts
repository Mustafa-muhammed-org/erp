import { Product } from '../../types/warehouse';
import { getTranslation } from '../../lib/i18n';

export type ShelfStatus = 'Available' | 'Full';

export interface RackBayItem {
  id: string;
  bayCode: string;
  shelfCode: string;
  label: string;
  name: string;
  code?: string | null;
  zone?: string | null;
  status?: ShelfStatus;
  notes?: string | null;
  totalCapacity: number;
  usedCapacity: number;
  occupancy: number;
  isOverCapacity: boolean;
  items: Product[];
  isHighlighted?: boolean;
}

export interface ShelfFormError {
  message: string;
  meta?: string;
}

export interface ShelfFormValues {
  name: string;
  code: string;
  zone: string;
  status: ShelfStatus;
  notes: string;
}

export function resolveShelfErrorMessage(lang: 'ar' | 'en', code: string): string {
  const lookupKeys = [
    `errors.ERR.INVENTORY.${code}`,
    `errors.ERR.TREASURY.${code}`,
    `errors.ERR.AUTH.${code}`,
    `errors.ERR.COMMON.${code}`,
    `errors.${code}`
  ];
  for (const key of lookupKeys) {
    const msg = getTranslation(lang, key);
    if (msg && msg !== key) return msg;
  }
  return getTranslation(lang, 'errors.ERR.TREASURY.ERR_SHELF_SAVE_FAILED');
}

export function getDisplayProductName(lang: 'ar' | 'en', item: Pick<Product, 'nameAr' | 'nameEn'>): string {
  if (lang === 'ar') return item.nameAr || item.nameEn || '';
  return item.nameEn || item.nameAr || '';
}
