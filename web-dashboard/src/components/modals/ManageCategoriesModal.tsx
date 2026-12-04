import React, { useState, useEffect, useMemo, useCallback } from 'react';
import { createPortal } from 'react-dom';
import {
  Tag,
  X,
  Edit3,
  Plus,
  Trash2,
  Check,
  Package,
  AlertTriangle,
  FolderTree,
  ShieldCheck,
  Loader2,
} from '@/components/shared/icons';
import { Product } from '../../types/warehouse';
import { saveStoredProducts } from '../../services/storageService';
import { getTenantAuthHeaders } from '../../lib/api-client';
import { usePermissions } from '../../hooks/usePermissions';
import { getTranslation } from '../../lib/i18n';
import { toast } from 'sonner';

export interface ManageCategoriesModalProps {
  isOpen: boolean;
  onClose: () => void;
  products: Product[];
  onUpdateProducts?: (products: Product[]) => void;
  lang: string;
}

interface ServerCategoryItem {
  id: string;
  name: string;
  code: string;
  description?: string | null;
  isDefault: boolean;
  productCount: number;
}

function formatSkuCount(count: number, uiLang: 'ar' | 'en'): string {
  if (uiLang === 'ar') {
    if (count === 0) return '0 صنف';
    if (count === 1) return 'صنف واحد';
    if (count === 2) return 'صنفان';
    if (count >= 3 && count <= 10) return `${count} أصناف`;
    return `${count} صنف`;
  }
  return count === 1 ? '1 SKU' : `${count} SKUs`;
}

function resolveCategoryApiError(payload: unknown, uiLang: 'ar' | 'en'): string {
  const body = payload as { errorCode?: string; domain?: string; message?: string } | null;
  const errCode = typeof body?.errorCode === 'string' ? body.errorCode : 'ERR_UNKNOWN';
  const domain = typeof body?.domain === 'string' ? body.domain : 'INVENTORY';
  return getTranslation(
    uiLang,
    `errors.ERR.${domain}.${errCode}`,
    getTranslation(uiLang, `errors.ERR.COMMON.${errCode}`, getTranslation(uiLang, 'errors.ERR.COMMON.ERR_UNKNOWN'))
  );
}

export default function ManageCategoriesModal({
  isOpen,
  onClose,
  products,
  onUpdateProducts,
  lang,
}: ManageCategoriesModalProps) {
  const uiLang: 'ar' | 'en' = lang === 'ar' ? 'ar' : 'en';
  const isAr = uiLang === 'ar';
  const { hasPermission } = usePermissions();
  const canManageCategories = hasPermission('inventory.categories.manage');

  const [categories, setCategories] = useState<ServerCategoryItem[]>([]);
  const [isLoading, setIsLoading] = useState(false);
  const [isMutating, setIsMutating] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const [editingCategoryId, setEditingCategoryId] = useState<string | null>(null);
  const [renamedValue, setRenamedValue] = useState<string>('');
  const [newCategoryName, setNewCategoryName] = useState<string>('');
  const [categoryToDelete, setCategoryToDelete] = useState<ServerCategoryItem | null>(null);
  const [noticeMsg, setNoticeMsg] = useState<string>('');

  const loadCategories = useCallback(async () => {
    setIsLoading(true);
    setErrorMsg(null);
    try {
      const res = await fetch('/api/categories', {
        headers: getTenantAuthHeaders(),
      });
      const json = await res.json().catch(() => null);
      if (!res.ok) {
        setErrorMsg(resolveCategoryApiError(json, uiLang));
        return;
      }
      const rows: unknown[] = Array.isArray(json?.data) ? json.data : Array.isArray(json) ? json : [];
      const mapped: ServerCategoryItem[] = rows.map((row) => {
        const r = row as Record<string, unknown>;
        return {
          id: String(r.id ?? r.Id ?? ''),
          name: String(r.name ?? r.Name ?? ''),
          code: String(r.code ?? r.Code ?? ''),
          description: r.description ? String(r.description) : null,
          isDefault: Boolean(r.isDefault ?? r.IsDefault ?? false),
          productCount: Number(r.productCount ?? r.ProductCount ?? 0),
        };
      });
      setCategories(mapped);
    } catch {
      setErrorMsg(getTranslation(uiLang, 'errors.ERR.COMMON.ERR_NETWORK'));
    } finally {
      setIsLoading(false);
    }
  }, [uiLang]);

  useEffect(() => {
    if (isOpen && canManageCategories) {
      setEditingCategoryId(null);
      setCategoryToDelete(null);
      setErrorMsg(null);
      setNoticeMsg('');
      void loadCategories();
    }
  }, [isOpen, canManageCategories, loadCategories]);

  const defaultCategory = useMemo(() => {
    return (
      categories.find((c) => c.isDefault) ||
      categories.find((c) => c.name.trim() === 'عام' || c.name.trim().toLowerCase() === 'general') ||
      null
    );
  }, [categories]);

  const totalCategorizedSkus = useMemo(() => {
    return categories.reduce((sum, c) => sum + Number(c.productCount || 0), 0);
  }, [categories]);

  if (!isOpen || !canManageCategories) return null;

  const notifyUpdate = (msg: string) => {
    setNoticeMsg(msg);
    toast.success(msg);
    window.dispatchEvent(new CustomEvent('erp_categories_updated'));
    window.dispatchEvent(new CustomEvent('zilox_query_invalidate', { detail: { queryKey: ['categories', 'products'] } }));
  };

  const handleStartEdit = (cat: ServerCategoryItem) => {
    setCategoryToDelete(null);
    setErrorMsg(null);
    setEditingCategoryId(cat.id);
    setRenamedValue(cat.name);
  };

  const handleSaveRename = async (cat: ServerCategoryItem) => {
    if (isMutating) return;
    const trimmed = renamedValue.trim();
    if (!trimmed || trimmed === cat.name) {
      setEditingCategoryId(null);
      return;
    }

    setIsMutating(true);
    setErrorMsg(null);
    try {
      const res = await fetch(`/api/categories/${cat.id}`, {
        method: 'PUT',
        headers: {
          ...getTenantAuthHeaders(),
          'Content-Type': 'application/json',
        },
        body: JSON.stringify({ name: trimmed, description: cat.description }),
      });
      const json = await res.json().catch(() => null);
      if (!res.ok) {
        const msg = resolveCategoryApiError(json, uiLang);
        setErrorMsg(msg);
        toast.error(msg);
        return;
      }

      const updatedProducts = products.map((p) => {
        if (p.categoryId === cat.id || p.category === cat.name) {
          return { ...p, category: trimmed };
        }
        return p;
      });
      onUpdateProducts?.(updatedProducts);
      saveStoredProducts(updatedProducts);

      setEditingCategoryId(null);
      await loadCategories();
      notifyUpdate(getTranslation(uiLang, 'categories.renamedToast').replace('{name}', trimmed));
    } catch {
      const msg = getTranslation(uiLang, 'errors.ERR.COMMON.ERR_NETWORK');
      setErrorMsg(msg);
      toast.error(msg);
    } finally {
      setIsMutating(false);
    }
  };

  const handleAddNewCategory = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isMutating) return;
    const trimmed = newCategoryName.trim();
    if (!trimmed) return;

    setIsMutating(true);
    setErrorMsg(null);
    try {
      const res = await fetch('/api/categories', {
        method: 'POST',
        headers: {
          ...getTenantAuthHeaders(),
          'Content-Type': 'application/json',
        },
        body: JSON.stringify({ name: trimmed }),
      });
      const json = await res.json().catch(() => null);
      if (!res.ok) {
        const msg = resolveCategoryApiError(json, uiLang);
        setErrorMsg(msg);
        toast.error(msg);
        return;
      }

      setNewCategoryName('');
      await loadCategories();
      notifyUpdate(getTranslation(uiLang, 'categories.createdToast').replace('{name}', trimmed));
    } catch {
      const msg = getTranslation(uiLang, 'errors.ERR.COMMON.ERR_NETWORK');
      setErrorMsg(msg);
      toast.error(msg);
    } finally {
      setIsMutating(false);
    }
  };

  const executeDelete = async (cat: ServerCategoryItem) => {
    if (isMutating) return;
    if (cat.isDefault) {
      const err = getTranslation(uiLang, 'errors.ERR.INVENTORY.ERR_CANNOT_DELETE_DEFAULT_CATEGORY');
      setErrorMsg(err);
      toast.error(err);
      return;
    }

    setIsMutating(true);
    setErrorMsg(null);
    try {
      const res = await fetch(`/api/categories/${cat.id}`, {
        method: 'DELETE',
        headers: getTenantAuthHeaders(),
      });
      const json = await res.json().catch(() => null);
      if (!res.ok) {
        const msg = resolveCategoryApiError(json, uiLang);
        setErrorMsg(msg);
        toast.error(msg);
        return;
      }

      const payload = json?.data ?? json;
      const fallbackId = String(payload?.fallbackCategoryId ?? defaultCategory?.id ?? '');
      const fallbackName = String(payload?.fallbackCategoryName ?? defaultCategory?.name ?? 'عام');
      const reassignedCount = Number(payload?.reassignedProductsCount ?? cat.productCount ?? 0);

      if (reassignedCount > 0) {
        const updatedProducts = products.map((p) => {
          if (p.categoryId === cat.id || p.category === cat.name) {
            return {
              ...p,
              category: fallbackName,
              ...(fallbackId ? { categoryId: fallbackId } : {}),
            };
          }
          return p;
        });
        onUpdateProducts?.(updatedProducts);
        saveStoredProducts(updatedProducts);
      }

      setCategoryToDelete(null);
      await loadCategories();
      const msg =
        reassignedCount > 0
          ? getTranslation(uiLang, 'categories.deletedWithMoveToast')
              .replace('{name}', cat.name)
              .replace('{count}', String(reassignedCount))
              .replace('{fallback}', fallbackName)
          : getTranslation(uiLang, 'categories.deletedToast').replace('{name}', cat.name);
      notifyUpdate(msg);
    } catch {
      const msg = getTranslation(uiLang, 'errors.ERR.COMMON.ERR_NETWORK');
      setErrorMsg(msg);
      toast.error(msg);
    } finally {
      setIsMutating(false);
    }
  };

  const handleDeleteClick = (cat: ServerCategoryItem) => {
    if (cat.isDefault) return;
    setEditingCategoryId(null);
    if (cat.productCount === 0) {
      void executeDelete(cat);
    } else {
      setCategoryToDelete(cat);
    }
  };

  const fallbackLabel = defaultCategory?.name || 'عام';

  return createPortal(
    <div
      className="fixed inset-0 z-[99999] bg-black/60 backdrop-blur-sm flex items-center justify-center p-3 sm:p-5 overflow-y-auto"
      onClick={onClose}
      dir={isAr ? 'rtl' : 'ltr'}
    >
      <div
        className="w-full max-w-xl bg-card text-foreground border border-border/80 shadow-2xl rounded-2xl flex flex-col p-0 overflow-hidden my-auto animate-in fade-in zoom-in-95 duration-200"
        style={{ maxWidth: '620px', width: '95%', maxHeight: '90vh' }}
        onClick={(e) => e.stopPropagation()}
      >
        {/* Modal Header */}
        <div className="flex items-center justify-between px-5 py-4 border-b border-border bg-muted/40 shrink-0">
          <div className="flex items-center gap-3">
            <div className="w-10 h-10 rounded-xl bg-primary/10 text-primary flex items-center justify-center border border-primary/20 shadow-2xs shrink-0">
              <FolderTree className="w-5 h-5" />
            </div>
            <div>
              <h3 className="text-base font-extrabold text-foreground leading-tight m-0">
                {getTranslation(uiLang, 'categories.modalTitle')}
              </h3>
              <p className="text-xs text-muted-foreground mt-0.5 leading-normal m-0">
                {getTranslation(uiLang, 'categories.modalSubtitle')}
              </p>
            </div>
          </div>
          <button
            type="button"
            className="p-1.5 rounded-lg border border-border/80 hover:bg-muted text-muted-foreground hover:text-foreground transition-colors cursor-pointer"
            onClick={onClose}
            title={getTranslation(uiLang, 'categories.closeBtn')}
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        {/* Success Notice */}
        {noticeMsg && (
          <div className="flex items-center gap-2 px-5 py-2.5 bg-primary/10 border-b border-primary/20 text-primary text-xs font-semibold animate-in fade-in shrink-0">
            <Check className="w-4 h-4 shrink-0" />
            <span>{noticeMsg}</span>
          </div>
        )}

        {/* Error Alert */}
        {errorMsg && (
          <div className="flex items-center gap-2 px-5 py-2.5 bg-destructive/10 border-b border-destructive/20 text-destructive text-xs font-semibold animate-in fade-in shrink-0">
            <AlertTriangle className="w-4 h-4 shrink-0" />
            <span>{errorMsg}</span>
          </div>
        )}

        {/* Scrollable Body */}
        <div className="p-5 overflow-y-auto max-h-[calc(90vh-140px)] space-y-4">
          {/* Add New Category */}
          <div className="p-3.5 rounded-xl border border-border/80 bg-muted/30 space-y-2.5">
            <div className="flex items-center gap-1.5 text-xs font-bold text-foreground">
              <Plus className="w-3.5 h-3.5 text-primary" />
              <span>{getTranslation(uiLang, 'categories.addSectionTitle')}</span>
            </div>
            <form onSubmit={handleAddNewCategory} className="flex gap-2">
              <div className="relative flex-1">
                <input
                  type="text"
                  required
                  disabled={isMutating}
                  placeholder={getTranslation(uiLang, 'categories.addPlaceholder')}
                  value={newCategoryName}
                  onChange={(e) => setNewCategoryName(e.target.value)}
                  className="h-9 w-full px-3 ps-8 rounded-lg border border-border/80 bg-background text-foreground text-xs font-medium placeholder:text-muted-foreground focus:outline-none focus:border-primary focus:ring-1 focus:ring-primary/20 transition-all"
                />
                <Tag className="w-3.5 h-3.5 absolute start-2.5 top-1/2 -translate-y-1/2 text-muted-foreground pointer-events-none" />
              </div>
              <button
                type="submit"
                disabled={isMutating}
                className="h-9 px-4 rounded-lg bg-primary hover:bg-primary/90 disabled:opacity-60 text-primary-foreground text-xs font-semibold flex items-center gap-1.5 shrink-0 transition-colors shadow-2xs cursor-pointer"
              >
                {isMutating ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Plus className="w-3.5 h-3.5" />}
                <span>{getTranslation(uiLang, 'categories.addBtn')}</span>
              </button>
            </form>
          </div>

          {/* Delete Confirmation Alert */}
          {categoryToDelete && !categoryToDelete.isDefault && (
            <div className="p-3.5 rounded-xl border border-destructive/30 bg-destructive/10 space-y-2.5 animate-in fade-in">
              <div className="flex items-start gap-2.5 text-destructive">
                <AlertTriangle className="w-4 h-4 shrink-0 mt-0.5" />
                <div className="space-y-1">
                  <h4 className="text-xs font-bold m-0 leading-tight">
                    {getTranslation(uiLang, 'categories.deleteConfirmTitle').replace('{name}', categoryToDelete.name)}
                  </h4>
                  <p className="text-[11px] leading-relaxed text-destructive/90 m-0">
                    {getTranslation(uiLang, 'categories.deleteConfirmBody')
                      .replace('{count}', String(categoryToDelete.productCount))
                      .replace('{fallback}', fallbackLabel)}
                  </p>
                </div>
              </div>
              <div className="flex justify-end gap-2 pt-1">
                <button
                  type="button"
                  disabled={isMutating}
                  onClick={() => setCategoryToDelete(null)}
                  className="px-3 py-1.5 rounded-lg border border-border/80 bg-background hover:bg-muted text-foreground text-xs font-semibold transition-colors cursor-pointer"
                >
                  {getTranslation(uiLang, 'categories.cancelBtn')}
                </button>
                <button
                  type="button"
                  disabled={isMutating}
                  onClick={() => void executeDelete(categoryToDelete)}
                  className="px-3.5 py-1.5 rounded-lg bg-destructive hover:bg-destructive/90 disabled:opacity-60 text-destructive-foreground text-xs font-bold transition-colors shadow-2xs flex items-center gap-1 cursor-pointer"
                >
                  <Trash2 className="w-3.5 h-3.5" />
                  <span>{getTranslation(uiLang, 'categories.confirmDeleteBtn')}</span>
                </button>
              </div>
            </div>
          )}

          {/* Active Categories List */}
          <div className="space-y-2">
            <div className="flex items-center justify-between px-0.5">
              <div className="flex items-center gap-1.5 text-xs font-bold text-foreground">
                <Tag className="w-3.5 h-3.5 text-primary" />
                <span>{getTranslation(uiLang, 'categories.listTitle')}</span>
              </div>
              <span className="text-[11px] font-semibold text-muted-foreground bg-muted px-2 py-0.5 rounded-md border border-border/60 tabular-nums">
                {categories.length} {getTranslation(uiLang, 'categories.categoryUnit')}
              </span>
            </div>

            {isLoading ? (
              <div className="p-8 text-center rounded-xl border border-border bg-muted/20 text-muted-foreground flex items-center justify-center gap-2 text-xs">
                <Loader2 className="w-4 h-4 animate-spin text-primary" />
                <span>{getTranslation(uiLang, 'categories.loading')}</span>
              </div>
            ) : categories.length === 0 ? (
              <div className="p-8 text-center rounded-xl border border-dashed border-border bg-muted/20 text-muted-foreground space-y-1">
                <Tag className="w-6 h-6 mx-auto opacity-40 mb-2" />
                <p className="text-xs font-semibold m-0">{getTranslation(uiLang, 'categories.empty')}</p>
              </div>
            ) : (
              <div className="space-y-2">
                {categories.map((cat) => {
                  const isEditing = editingCategoryId === cat.id;

                  return (
                    <div
                      key={cat.id}
                      className={`flex items-center justify-between p-2.5 sm:p-3 rounded-xl border transition-all gap-3 ${
                        isEditing
                          ? 'border-primary bg-primary/5 shadow-2xs'
                          : 'border-border/80 bg-card hover:bg-muted/30'
                      }`}
                    >
                      {isEditing ? (
                        <div className="flex items-center gap-2 flex-1 min-w-0">
                          <input
                            type="text"
                            value={renamedValue}
                            disabled={isMutating}
                            onChange={(e) => setRenamedValue(e.target.value)}
                            className="h-8 flex-1 px-2.5 text-xs font-medium rounded-lg border border-border/80 bg-background text-foreground outline-none focus:border-primary focus:ring-1 focus:ring-primary/20"
                            autoFocus
                            onKeyDown={(e) => {
                              if (e.key === 'Enter') void handleSaveRename(cat);
                              if (e.key === 'Escape') setEditingCategoryId(null);
                            }}
                          />
                          <button
                            type="button"
                            disabled={isMutating}
                            onClick={() => void handleSaveRename(cat)}
                            className="h-8 px-3 rounded-lg bg-primary hover:bg-primary/90 disabled:opacity-60 text-primary-foreground text-xs font-semibold inline-flex items-center gap-1 transition-colors cursor-pointer"
                            title={getTranslation(uiLang, 'categories.saveBtn')}
                          >
                            <Check className="w-3.5 h-3.5" />
                            <span>{getTranslation(uiLang, 'categories.saveBtn')}</span>
                          </button>
                          <button
                            type="button"
                            disabled={isMutating}
                            onClick={() => setEditingCategoryId(null)}
                            className="h-8 px-2.5 rounded-lg border border-border/80 bg-background hover:bg-muted text-foreground text-xs font-medium transition-colors cursor-pointer"
                          >
                            {getTranslation(uiLang, 'categories.cancelBtn')}
                          </button>
                        </div>
                      ) : (
                        <>
                          <div className="flex items-center gap-2.5 min-w-0">
                            <div className="w-7 h-7 rounded-lg bg-primary/10 text-primary flex items-center justify-center shrink-0 border border-primary/20">
                              <Tag className="w-3.5 h-3.5" />
                            </div>
                            <div className="flex items-center gap-2 min-w-0">
                              <span className="text-xs sm:text-sm font-bold text-foreground truncate leading-tight" dir="auto">
                                {cat.name}
                              </span>
                              {cat.isDefault && (
                                <span className="inline-flex items-center gap-1 text-[10px] font-bold px-2 py-0.5 rounded-full bg-primary/10 text-primary border border-primary/20 shrink-0">
                                  <ShieldCheck className="w-3 h-3" />
                                  <span>{getTranslation(uiLang, 'categories.systemDefaultBadge')}</span>
                                </span>
                              )}
                            </div>
                          </div>

                          <div className="flex items-center gap-2 shrink-0">
                            <span
                              className={`inline-flex items-center gap-1 text-[11px] font-semibold px-2 py-0.5 rounded-full border shrink-0 tabular-nums ${
                                cat.productCount > 0
                                  ? 'bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border-emerald-500/20'
                                  : 'bg-muted text-muted-foreground border-border/80'
                              }`}
                            >
                              <Package className="w-3 h-3" />
                              <span>{formatSkuCount(cat.productCount, uiLang)}</span>
                            </span>

                            <button
                              type="button"
                              disabled={isMutating}
                              onClick={() => handleStartEdit(cat)}
                              className="h-7 px-2 rounded-lg border border-border/80 bg-background hover:bg-muted text-foreground text-xs font-medium inline-flex items-center gap-1 transition-colors cursor-pointer"
                              title={getTranslation(uiLang, 'categories.renameBtn')}
                            >
                              <Edit3 className="w-3 h-3 text-muted-foreground" />
                              <span className="hidden sm:inline">{getTranslation(uiLang, 'categories.renameBtn')}</span>
                            </button>

                            {!cat.isDefault && (
                              <button
                                type="button"
                                disabled={isMutating}
                                onClick={() => handleDeleteClick(cat)}
                                className="h-7 px-2 rounded-lg border border-border/80 bg-background hover:bg-destructive/10 hover:border-destructive/30 text-muted-foreground hover:text-destructive text-xs font-medium inline-flex items-center gap-1 transition-colors cursor-pointer"
                                title={getTranslation(uiLang, 'categories.deleteBtn')}
                              >
                                <Trash2 className="w-3 h-3" />
                                <span className="hidden sm:inline">{getTranslation(uiLang, 'categories.deleteBtn')}</span>
                              </button>
                            )}
                          </div>
                        </>
                      )}
                    </div>
                  );
                })}
              </div>
            )}
          </div>
        </div>

        {/* Modal Footer */}
        <div className="px-5 py-3.5 border-t border-border bg-muted/40 flex items-center justify-between shrink-0">
          <span className="text-xs text-muted-foreground font-medium tabular-nums">
            {getTranslation(uiLang, 'categories.footerSummary')
              .replace('{catCount}', String(categories.length))
              .replace('{skuCount}', String(totalCategorizedSkus))}
          </span>
          <button
            type="button"
            className="px-4 py-2 rounded-xl border border-border/80 bg-card hover:bg-muted text-foreground text-xs font-bold transition-colors cursor-pointer"
            onClick={onClose}
          >
            {getTranslation(uiLang, 'categories.closeBtn')}
          </button>
        </div>
      </div>
    </div>,
    document.body
  );
}
