import { useState, useEffect, useCallback } from 'react';
import { getTenantAuthHeaders } from '../lib/api-client';
import { getTranslation } from '../lib/i18n';

export interface Category {
  id: string;
  name: string;
  code?: string;
  description?: string;
  isDefault?: boolean;
  productCount?: number;
  nameAr?: string;
  nameEn?: string;
}

export interface UseCategoriesResult {
  data: Category[];
  isLoading: boolean;
  error: Error | null;
  refetch: () => Promise<void>;
}

/**
 * Fetches tenant-scoped product categories from the backend API (/api/categories).
 */
export function useCategories(): UseCategoriesResult {
  const [data, setData] = useState<Category[]>([]);
  const [isLoading, setIsLoading] = useState<boolean>(true);
  const [error, setError] = useState<Error | null>(null);

  const fetchCategories = useCallback(async () => {
    setIsLoading(true);
    setError(null);

    try {
      const response = await fetch('/api/categories', {
        headers: getTenantAuthHeaders(),
      });

      const json = await response.json().catch(() => null);
      if (!response.ok) {
        const lang = typeof document !== 'undefined' && document.documentElement.lang === 'en' ? 'en' : 'ar';
        const errCode = typeof json?.errorCode === 'string' ? json.errorCode : 'ERR_UNKNOWN';
        const domain = typeof json?.domain === 'string' ? json.domain : 'COMMON';
        const translated = getTranslation(
          lang,
          `errors.ERR.${domain}.${errCode}`,
          getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN')
        );
        setError(new Error(translated));
        setData([]);
        return;
      }

      const rows = Array.isArray(json?.data) ? json.data : Array.isArray(json) ? json : [];
      const mapped: Category[] = rows.map((item: Record<string, unknown>) => ({
        id: String(item.id || item.Id || item.code || item.name || ''),
        name: String(item.name || item.Name || item.categoryName || ''),
        code: item.code ? String(item.code) : item.Code ? String(item.Code) : '',
        description: item.description ? String(item.description) : item.Description ? String(item.Description) : '',
        isDefault: Boolean(item.isDefault ?? item.IsDefault ?? false),
        productCount: Number(item.productCount ?? item.ProductCount ?? 0),
      }));
      setData(mapped);
    } catch {
      const lang = typeof document !== 'undefined' && document.documentElement.lang === 'en' ? 'en' : 'ar';
      setError(new Error(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK')));
      setData([]);
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    void fetchCategories();

    const handleUpdate = () => {
      void fetchCategories();
    };

    window.addEventListener('erp_categories_updated', handleUpdate);
    window.addEventListener('zilox_branch_changed', handleUpdate);
    window.addEventListener('storage', handleUpdate);

    return () => {
      window.removeEventListener('erp_categories_updated', handleUpdate);
      window.removeEventListener('zilox_branch_changed', handleUpdate);
      window.removeEventListener('storage', handleUpdate);
    };
  }, [fetchCategories]);

  return {
    data,
    isLoading,
    error,
    refetch: fetchCategories,
  };
}
