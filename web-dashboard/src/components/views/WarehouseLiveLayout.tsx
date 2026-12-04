import React, { useState, useEffect, useMemo, useCallback, useRef } from 'react';
import {
  AlertTriangle,
  ArrowLeft,
  ArrowRight,
  Edit3,
  Layers,
  MapPin,
  MoreVertical,
  PackageOpen,
  Plus,
  Printer,
  RefreshCw,
  Search,
  Trash2,
  X
} from '@/components/shared/icons';
import { toast } from 'sonner';
import { Product, Warehouse as WarehouseType } from '../../types/warehouse';
import { getTenantAuthHeaders } from '../../lib/api-client';
import { syncWarehouseToServer, warehouseApiRef } from '../../services/warehouseSync';
import { projectProductForWarehouse } from '../../services/storageService';
import { getTranslation } from '../../lib/i18n';
import { formatLatinNumber } from '../../lib/formatters';
import PrintBarcodeLabelsModal from '../modals/PrintBarcodeLabelsModal';
import { ShelfFormModal } from '../warehouses/ShelfFormModal';
import { QuickAssignModal } from '../warehouses/QuickAssignModal';
import { ShelfDetailsDrawer } from '../warehouses/ShelfDetailsDrawer';
import {
  getDisplayProductName,
  RackBayItem,
  resolveShelfErrorMessage,
  ShelfFormError,
  ShelfFormValues
} from '../warehouses/shelfTypes';

export type { RackBayItem };

export interface WarehouseLiveLayoutProps {
  warehouse: WarehouseType;
  products?: Product[];
  lang?: 'ar' | 'en';
  onConfigureRacks?: () => void;
  onOpenRestock?: (bayCode?: string) => void;
  onNavigateToInventory?: (warehouseId: string) => void;
  onRacksLoaded?: (warehouseId: string, racks: RackBayItem[]) => void;
}

interface ServerShelfItemDto {
  productId?: string;
  id?: string;
  sku?: string;
  name?: string;
  barcode?: string;
  quantity?: number;
  sellingPrice?: number;
}

interface ServerShelfDto {
  id: string;
  name?: string;
  code?: string | null;
  zone?: string | null;
  status?: string | null;
  notes?: string | null;
  totalQuantity?: number;
  items?: ServerShelfItemDto[];
}

type ShelfFilterMode = 'ALL' | 'OCCUPIED' | 'EMPTY';

const EMPTY_FORM_VALUES: ShelfFormValues = {
  name: '',
  code: '',
  zone: '',
  status: 'Available',
  notes: ''
};

export const WarehouseLiveLayout: React.FC<WarehouseLiveLayoutProps> = ({
  warehouse,
  products = [],
  lang = 'ar',
  onRacksLoaded
}) => {
  const isAr = lang === 'ar';
  const tr = useCallback((k: string) => getTranslation(lang, `ui.warehouseRacks.${k}`), [lang]);
  const resolveShelfError = useCallback(
    (code: string) => resolveShelfErrorMessage(lang, code),
    [lang]
  );

  const [shelves, setShelves] = useState<RackBayItem[]>([]);
  const [loadedFromServer, setLoadedFromServer] = useState<boolean>(false);
  const [isLoading, setIsLoading] = useState<boolean>(false);
  const [isRefreshing, setIsRefreshing] = useState<boolean>(false);

  const [searchTerm, setSearchTerm] = useState<string>('');
  const [filterMode, setFilterMode] = useState<ShelfFilterMode>('ALL');
  const [zoneFilter, setZoneFilter] = useState<string>('ALL');

  const [openMenuShelfId, setOpenMenuShelfId] = useState<string | null>(null);
  const [selectedShelf, setSelectedShelf] = useState<RackBayItem | null>(null);
  const [focusAssignInDrawer, setFocusAssignInDrawer] = useState<boolean>(false);
  const [printTargetShelf, setPrintTargetShelf] = useState<RackBayItem | null>(null);
  const [isQuickAssignOpen, setIsQuickAssignOpen] = useState<boolean>(false);

  const [isShelfModalOpen, setIsShelfModalOpen] = useState<boolean>(false);
  const [editingShelf, setEditingShelf] = useState<RackBayItem | null>(null);
  const [formValues, setFormValues] = useState<ShelfFormValues>(EMPTY_FORM_VALUES);
  const [shelfFormError, setShelfFormError] = useState<ShelfFormError | null>(null);
  const [isSavingShelf, setIsSavingShelf] = useState<boolean>(false);

  const [isMutatingItems, setIsMutatingItems] = useState<boolean>(false);
  const [mutatingShelfError, setMutatingShelfError] = useState<string>('');

  const productsRef = useRef<Product[]>(products);
  productsRef.current = products;

  const onRacksLoadedRef = useRef(onRacksLoaded);
  onRacksLoadedRef.current = onRacksLoaded;

  const productsSignature = useMemo(
    () =>
      products
        .map(p => `${p.id}:${p.shelf ?? ''}:${p.currentStock ?? 0}`)
        .join('|'),
    [products]
  );

  useEffect(() => {
    if (!openMenuShelfId) return;
    const closeMenu = () => setOpenMenuShelfId(null);
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setOpenMenuShelfId(null);
    };
    window.addEventListener('click', closeMenu);
    window.addEventListener('keydown', handleKeyDown);
    return () => {
      window.removeEventListener('click', closeMenu);
      window.removeEventListener('keydown', handleKeyDown);
    };
  }, [openMenuShelfId]);

  const fetchShelves = useCallback(async (isManualRefresh = false) => {
    if (!warehouse?.id) {
      setShelves([]);
      setLoadedFromServer(false);
      setIsLoading(false);
      setIsRefreshing(false);
      return;
    }

    if (isManualRefresh) {
      setIsRefreshing(true);
    } else {
      setIsLoading(true);
    }

    try {
      const headers = getTenantAuthHeaders();
      const res = await fetch(`/api/warehouses/${encodeURIComponent(warehouseApiRef(warehouse))}/shelves`, {
        method: 'GET',
        headers
      });

      if (res.ok) {
        const data: unknown = await res.json();
        if (Array.isArray(data)) {
          const mapped: RackBayItem[] = (data as ServerShelfDto[]).map(s => {
            const itemsList: Product[] = Array.isArray(s.items)
              ? s.items.map(it => {
                  const qty = Number(it.quantity) || 0;
                  return {
                    id: String(it.productId || it.id || ''),
                    sku: String(it.sku || ''),
                    nameAr: String(it.name || ''),
                    nameEn: String(it.name || ''),
                    barcode: String(it.barcode || ''),
                    currentStock: qty,
                    sellingPrice: Number(it.sellingPrice) || 0,
                    costPrice: 0,
                    minStockAlert: 0,
                    unit: tr('defaultUnit'),
                    category: tr('defaultCategory'),
                    warehouseId: warehouse.id,
                    warehouseName: warehouse.nameAr || warehouse.nameEn || warehouse.code,
                    status: qty <= 0 ? 'out_of_stock' : 'available',
                    shelf: s.code || s.name || '',
                    updatedAt: ''
                  };
                })
              : [];

            const totalQty =
              typeof s.totalQuantity === 'number'
                ? Number(s.totalQuantity)
                : itemsList.reduce((sum, it) => sum + Math.max(0, Number(it.currentStock) || 0), 0);

            return {
              id: String(s.id),
              bayCode: String(s.code || s.name || s.id),
              shelfCode: String(s.code || ''),
              label: String(s.name || ''),
              name: String(s.name || ''),
              code: s.code ?? null,
              zone: s.zone ?? null,
              status: s.status === 'Full' ? 'Full' : 'Available',
              notes: s.notes ?? null,
              totalCapacity: 0,
              usedCapacity: Math.max(0, totalQty),
              occupancy: 0,
              isOverCapacity: false,
              items: itemsList
            };
          });

          setShelves(mapped);
          setLoadedFromServer(true);
          onRacksLoadedRef.current?.(warehouse.id, mapped);
          setSelectedShelf(prev => (prev ? mapped.find(m => m.id === prev.id) || null : null));
          return;
        }
      }
    } catch {
      // Fallback to local product shelf grouping if offline
    } finally {
      setIsLoading(false);
      setIsRefreshing(false);
    }

    const whProducts = (productsRef.current || [])
      .filter(p => !p.isBundle)
      .map(p => projectProductForWarehouse(p, warehouse.id, warehouse))
      .filter((p): p is Product => p !== null);
    const shelfGroups: Record<string, Product[]> = {};
    whProducts.forEach(prod => {
      if (prod.shelf && prod.shelf.trim().length > 0) {
        const key = prod.shelf.trim();
        if (!shelfGroups[key]) shelfGroups[key] = [];
        shelfGroups[key].push(prod);
      }
    });

    const derived: RackBayItem[] = Object.keys(shelfGroups)
      .sort()
      .map(key => {
        const items = shelfGroups[key];
        const totalQty = items.reduce((acc, it) => acc + Math.max(0, Number(it.currentStock) || 0), 0);
        return {
          id: `shelf-${key.toLowerCase()}`,
          bayCode: key,
          shelfCode: key,
          label: key,
          name: key,
          code: key,
          zone: null,
          status: 'Available',
          notes: null,
          totalCapacity: 0,
          usedCapacity: totalQty,
          occupancy: 0,
          isOverCapacity: false,
          items
        };
      });
    setShelves(derived);
    setLoadedFromServer(false);
    onRacksLoadedRef.current?.(warehouse.id, derived);
  }, [warehouse?.id, warehouse?.code, productsSignature, tr]);

  useEffect(() => {
    void fetchShelves(false);
    const onShelvesChanged = () => {
      void fetchShelves(true);
    };
    window.addEventListener('zilox_shelves_updated', onShelvesChanged);
    window.addEventListener('zilox_realtime_inventory', onShelvesChanged);
    return () => {
      window.removeEventListener('zilox_shelves_updated', onShelvesChanged);
      window.removeEventListener('zilox_realtime_inventory', onShelvesChanged);
    };
  }, [fetchShelves]);

  const availableZones = useMemo(() => {
    const set = new Set<string>();
    shelves.forEach(s => {
      if (s.zone && s.zone.trim()) set.add(s.zone.trim());
    });
    return Array.from(set).sort((a, b) => a.localeCompare(b));
  }, [shelves]);

  const unassignedWarehouseItems = useMemo(() => {
    const assignedIds = new Set<string>();
    shelves.forEach(s => s.items.forEach(it => assignedIds.add(it.id)));

    return products
      .filter(p => !p.isBundle)
      .map(p => projectProductForWarehouse(p, warehouse.id, warehouse))
      .filter((p): p is Product => {
        if (!p) return false;
        if (assignedIds.has(p.id)) return false;
        if (!loadedFromServer && p.shelf && p.shelf.trim().length > 0) return false;
        return true;
      });
  }, [shelves, products, warehouse, loadedFromServer]);

  const drawerAvailableItems = useMemo(() => {
    if (!selectedShelf) return [];
    const onShelfIds = new Set(selectedShelf.items.map(it => it.id));
    return products
      .filter(p => !p.isBundle)
      .map(p => projectProductForWarehouse(p, warehouse.id, warehouse))
      .filter((p): p is Product => Boolean(p) && !onShelfIds.has(p!.id));
  }, [selectedShelf, products, warehouse]);

  const summaryStats = useMemo(() => {
    const total = shelves.length;
    const occupied = shelves.filter(s => s.items.length > 0).length;
    const empty = total - occupied;
    return {
      total,
      occupied,
      empty,
      unassigned: unassignedWarehouseItems.length
    };
  }, [shelves, unassignedWarehouseItems.length]);

  const displayedShelves = useMemo(() => {
    const term = searchTerm.trim().toLowerCase();

    return shelves
      .filter(shelf => {
        if (filterMode === 'OCCUPIED' && shelf.items.length === 0) return false;
        if (filterMode === 'EMPTY' && shelf.items.length > 0) return false;
        if (zoneFilter !== 'ALL' && (shelf.zone || '').trim() !== zoneFilter) return false;
        return true;
      })
      .map(shelf => {
        const isMatch =
          !term ||
          shelf.name.toLowerCase().includes(term) ||
          (shelf.code && shelf.code.toLowerCase().includes(term)) ||
          (shelf.zone && shelf.zone.toLowerCase().includes(term)) ||
          shelf.items.some(
            it =>
              (it.nameAr && it.nameAr.toLowerCase().includes(term)) ||
              (it.nameEn && it.nameEn.toLowerCase().includes(term)) ||
              (it.sku && it.sku.toLowerCase().includes(term)) ||
              (it.barcode && it.barcode.toLowerCase().includes(term))
          );
        return {
          ...shelf,
          isHighlighted: isMatch
        };
      });
  }, [shelves, searchTerm, filterMode, zoneFilter]);

  const openAddShelfModal = () => {
    setEditingShelf(null);
    setFormValues(EMPTY_FORM_VALUES);
    setShelfFormError(null);
    setIsShelfModalOpen(true);
  };

  const openEditShelfModal = (shelf: RackBayItem) => {
    setEditingShelf(shelf);
    setFormValues({
      name: shelf.name,
      code: shelf.code || '',
      zone: shelf.zone || '',
      status: shelf.status === 'Full' ? 'Full' : 'Available',
      notes: shelf.notes || ''
    });
    setShelfFormError(null);
    setIsShelfModalOpen(true);
  };

  const openShelfDrawer = (shelf: RackBayItem, focusAssign = false) => {
    setMutatingShelfError('');
    setFocusAssignInDrawer(focusAssign);
    setSelectedShelf(shelf);
  };

  const handleSaveShelf = async (e: React.FormEvent) => {
    e.preventDefault();
    const trimmedName = formValues.name.trim();
    if (!trimmedName) {
      setShelfFormError({
        message: resolveShelfError('ERR_SHELF_NAME_REQUIRED'),
        meta: 'ERR_SHELF_NAME_REQUIRED'
      });
      return;
    }

    setIsSavingShelf(true);
    setShelfFormError(null);
    try {
      const headers = {
        ...getTenantAuthHeaders(),
        'Content-Type': 'application/json'
      };
      const isEdit = Boolean(editingShelf && !editingShelf.id.startsWith('shelf-'));
      const warehouseRef = warehouseApiRef(warehouse);
      const url = isEdit
        ? `/api/warehouses/${encodeURIComponent(warehouseRef)}/shelves/${encodeURIComponent(editingShelf!.id)}`
        : `/api/warehouses/${encodeURIComponent(warehouseRef)}/shelves`;
      const method = isEdit ? 'PUT' : 'POST';

      const sendShelf = () =>
        fetch(url, {
          method,
          headers,
          body: JSON.stringify({
            name: trimmedName,
            code: formValues.code.trim() || null,
            zone: formValues.zone.trim() || null,
            status: formValues.status,
            notes: formValues.notes.trim() || null
          })
        });

      let res = await sendShelf();
      let err = res.ok ? null : await res.json().catch(() => null);

      if (res.status === 404 && err?.errorCode === 'ERR_WAREHOUSE_NOT_FOUND') {
        const sync = await syncWarehouseToServer(warehouse);
        if (sync.ok) {
          res = await sendShelf();
          err = res.ok ? null : await res.json().catch(() => null);
        } else {
          const syncCode = sync.errorCode || 'ERR_SHELF_SAVE_FAILED';
          const statusLabel = sync.status ? `HTTP ${sync.status}` : 'SYNC_FAILED';
          setShelfFormError({
            message: resolveShelfError(syncCode),
            meta: `${syncCode} • ${statusLabel}`
          });
          return;
        }
      }

      if (!res.ok) {
        const code =
          err?.errorCode ||
          (res.status === 404 ? 'ERR_WAREHOUSE_NOT_FOUND' : 'ERR_SHELF_SAVE_FAILED');
        const sqlState = err?.details?.sqlState || err?.details?.pgCode;
        const columnName = err?.details?.columnName;
        const constraintName = err?.details?.constraintName || err?.details?.constraint;
        const metaParts = [code, `HTTP ${res.status}`];
        if (sqlState) metaParts.push(String(sqlState));
        if (columnName) metaParts.push(String(columnName));
        else if (constraintName) metaParts.push(String(constraintName));
        setShelfFormError({
          message: resolveShelfError(code),
          meta: metaParts.join(' • ')
        });
        return;
      }

      setIsShelfModalOpen(false);
      toast.success(tr('shelfSavedSuccess'));
      window.dispatchEvent(new CustomEvent('zilox_shelves_updated'));
      await fetchShelves(true);
    } catch {
      setShelfFormError({
        message: resolveShelfError('ERR_NETWORK'),
        meta: 'ERR_NETWORK'
      });
    } finally {
      setIsSavingShelf(false);
    }
  };

  const handleDeleteShelf = async (shelf: RackBayItem) => {
    if (shelf.items.length > 0 || shelf.id.startsWith('shelf-')) return;
    setOpenMenuShelfId(null);

    try {
      const res = await fetch(
        `/api/warehouses/${encodeURIComponent(warehouseApiRef(warehouse))}/shelves/${encodeURIComponent(shelf.id)}`,
        {
          method: 'DELETE',
          headers: getTenantAuthHeaders()
        }
      );

      if (!res.ok) {
        const err = await res.json().catch(() => null);
        toast.error(resolveShelfError(err?.errorCode || 'ERR_SHELF_DELETE_FAILED'));
        return;
      }

      if (selectedShelf?.id === shelf.id) {
        setSelectedShelf(null);
      }
      toast.success(tr('shelfDeletedSuccess'));
      window.dispatchEvent(new CustomEvent('zilox_shelves_updated'));
      await fetchShelves(true);
    } catch {
      toast.error(resolveShelfError('ERR_NETWORK'));
    }
  };

  const mutateShelfItems = async (
    targetShelfId: string,
    action: 'assign-items' | 'unassign-items',
    productIds: string[],
    successKey: string
  ): Promise<boolean> => {
    if (productIds.length === 0) return false;
    setIsMutatingItems(true);
    setMutatingShelfError('');
    try {
      const res = await fetch(
        `/api/warehouses/${encodeURIComponent(warehouseApiRef(warehouse))}/shelves/${encodeURIComponent(targetShelfId)}/${action}`,
        {
          method: 'POST',
          headers: {
            ...getTenantAuthHeaders(),
            'Content-Type': 'application/json'
          },
          body: JSON.stringify({ productIds })
        }
      );

      if (!res.ok) {
        const err = await res.json().catch(() => null);
        const fallbackCode = action === 'unassign-items' ? 'ERR_SHELF_UNASSIGN_FAILED' : 'ERR_SHELF_ASSIGN_FAILED';
        const message = resolveShelfError(err?.errorCode || fallbackCode);
        setMutatingShelfError(message);
        toast.error(message);
        return false;
      }

      toast.success(tr(successKey));
      await fetchShelves(true);
      return true;
    } catch {
      const message = resolveShelfError('ERR_NETWORK');
      setMutatingShelfError(message);
      toast.error(message);
      return false;
    } finally {
      setIsMutatingItems(false);
    }
  };

  const warehouseDisplayName = getDisplayProductName(lang, {
    nameAr: warehouse.nameAr,
    nameEn: warehouse.nameEn || warehouse.nameAr
  });

  const filterPills: { id: ShelfFilterMode; label: string }[] = [
    { id: 'ALL', label: tr('filterAll') },
    { id: 'OCCUPIED', label: tr('filterOccupied') },
    { id: 'EMPTY', label: tr('filterEmpty') }
  ];

  const ViewAllArrow = isAr ? ArrowLeft : ArrowRight;

  return (
    <div className="bg-card border border-border rounded-2xl p-6 mt-6 shadow-xs">
      {/* Header */}
      <div className="flex flex-wrap items-start justify-between gap-4 mb-5">
        <div>
          <h4 className="text-lg font-extrabold text-foreground m-0">
            {tr('title')} <bdi dir="auto">{warehouseDisplayName}</bdi>
          </h4>
          <p className="text-xs text-muted-foreground mt-1 m-0">{tr('subtitle')}</p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <button
            type="button"
            onClick={() => void fetchShelves(true)}
            disabled={isRefreshing}
            title={tr('refreshTitle')}
            className="h-9 px-3 rounded-xl border border-border bg-card text-foreground text-xs font-semibold inline-flex items-center gap-1.5 hover:bg-muted transition-colors disabled:opacity-60"
          >
            <RefreshCw size={13} className={isRefreshing ? 'animate-spin' : ''} />
            <span>{tr('refreshBtn')}</span>
          </button>

          <button
            type="button"
            onClick={openAddShelfModal}
            className="btn-add-primary h-9 px-3.5 rounded-xl text-xs font-bold inline-flex items-center gap-1.5"
          >
            <Plus size={15} />
            <span>{tr('addShelfBtn').replace(/^\+\s*/, '')}</span>
          </button>
        </div>
      </div>

      {/* KPI Summary Strip */}
      <div className="grid grid-cols-2 lg:grid-cols-4 gap-3 mb-5">
        <div className="rounded-xl bg-muted/70 border border-border px-3.5 py-3">
          <div className="text-[11px] font-semibold text-muted-foreground">{tr('totalShelvesKpi')}</div>
          <div dir="ltr" className="text-lg font-extrabold text-foreground tabular-nums mt-1 text-start">
            {formatLatinNumber(summaryStats.total)}
          </div>
        </div>

        <div className="rounded-xl bg-muted/70 border border-border px-3.5 py-3">
          <div className="text-[11px] font-semibold text-muted-foreground">{tr('occupiedShelvesKpi')}</div>
          <div dir="ltr" className="text-lg font-extrabold text-emerald-600 dark:text-emerald-400 tabular-nums mt-1 text-start">
            {formatLatinNumber(summaryStats.occupied)}
          </div>
        </div>

        <div className="rounded-xl bg-muted/70 border border-border px-3.5 py-3">
          <div className="text-[11px] font-semibold text-muted-foreground">{tr('emptyShelvesKpi')}</div>
          <div dir="ltr" className="text-lg font-extrabold text-foreground tabular-nums mt-1 text-start">
            {formatLatinNumber(summaryStats.empty)}
          </div>
        </div>

        <button
          type="button"
          onClick={() => {
            setMutatingShelfError('');
            setIsQuickAssignOpen(true);
          }}
          className={`rounded-xl px-3.5 py-3 text-start border transition-colors flex flex-col justify-between gap-2 overflow-hidden min-w-0 ${
            summaryStats.unassigned > 0
              ? 'bg-amber-500/10 border-amber-500/30 hover:bg-amber-500/15'
              : 'bg-muted/70 border-border hover:bg-muted'
          }`}
        >
          <div className="flex items-start justify-between gap-2 min-w-0">
            <span
              className={`text-[11px] font-semibold leading-snug min-w-0 ${
                summaryStats.unassigned > 0 ? 'text-amber-700 dark:text-amber-400' : 'text-muted-foreground'
              }`}
            >
              {tr('unassignedItemsKpi')}
            </span>
            {summaryStats.unassigned > 0 && (
              <AlertTriangle size={13} className="text-amber-600 dark:text-amber-400 shrink-0 mt-0.5" />
            )}
          </div>
          <div className="flex flex-wrap items-center justify-between gap-2 min-w-0">
            <span
              dir="ltr"
              className={`text-lg font-extrabold tabular-nums shrink-0 ${
                summaryStats.unassigned > 0 ? 'text-amber-700 dark:text-amber-400' : 'text-foreground'
              }`}
            >
              {formatLatinNumber(summaryStats.unassigned)}
            </span>
            {summaryStats.unassigned > 0 && (
              <span className="inline-flex items-center px-2 py-0.5 rounded-full text-[10px] font-bold bg-amber-500/15 border border-amber-500/30 text-amber-700 dark:text-amber-300 leading-tight max-w-full">
                {tr('unassignedClickHint')}
              </span>
            )}
          </div>
        </button>
      </div>

      {/* Search & Smart Filters Bar */}
      <div className="flex flex-wrap items-center justify-between gap-3 mb-5">
        <div className="flex flex-wrap items-center gap-2 flex-1 min-w-[240px]">
          <div className="relative flex-1 min-w-[200px] max-w-xs">
            <Search
              size={14}
              className="absolute top-1/2 -translate-y-1/2 start-3 text-muted-foreground pointer-events-none"
            />
            <input
              type="text"
              value={searchTerm}
              onChange={e => setSearchTerm(e.target.value)}
              placeholder={tr('searchPlaceholder')}
              className="w-full h-9 ps-8 pe-7 rounded-xl border border-input bg-muted/60 text-foreground text-xs focus:outline-none focus:ring-2 focus:ring-ring"
            />
            {searchTerm && (
              <button
                type="button"
                onClick={() => setSearchTerm('')}
                className="absolute top-1/2 -translate-y-1/2 end-2 text-muted-foreground hover:text-foreground"
              >
                <X size={13} />
              </button>
            )}
          </div>

          <div className="inline-flex items-center p-0.5 rounded-xl bg-muted border border-border">
            {filterPills.map(pill => {
              const active = filterMode === pill.id;
              return (
                <button
                  key={pill.id}
                  type="button"
                  onClick={() => setFilterMode(pill.id)}
                  className={`h-8 px-3 rounded-lg text-xs font-bold transition-colors ${
                    active
                      ? 'bg-card text-primary shadow-xs'
                      : 'text-muted-foreground hover:text-foreground'
                  }`}
                >
                  {pill.label}
                </button>
              );
            })}
          </div>
        </div>

        <select
          value={zoneFilter}
          onChange={e => setZoneFilter(e.target.value)}
          className="h-9 px-3 rounded-xl border border-input bg-muted/60 text-foreground text-xs font-semibold focus:outline-none focus:ring-2 focus:ring-ring"
        >
          <option value="ALL">{tr('zoneFilterAll')}</option>
          {availableZones.map(z => (
            <option key={z} value={z}>
              {z}
            </option>
          ))}
        </select>
      </div>

      {/* Shelves Grid or Empty State */}
      {isLoading ? (
        <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-4">
          {[1, 2, 3].map(idx => (
            <div key={idx} className="h-44 rounded-2xl bg-muted border border-border animate-pulse" />
          ))}
        </div>
      ) : displayedShelves.length === 0 ? (
        <div className="text-center py-12 px-6 rounded-2xl bg-muted/50 border border-dashed border-border">
          <div className="w-12 h-12 mx-auto mb-3 rounded-2xl bg-card border border-border flex items-center justify-center text-primary">
            <Layers size={24} />
          </div>
          <h5 className="text-sm font-extrabold text-foreground mb-1">{tr('emptyTitle')}</h5>
          <p className="text-xs text-muted-foreground max-w-md mx-auto mb-4">{tr('emptySubtitle')}</p>
          <button
            type="button"
            onClick={openAddShelfModal}
            className="btn-add-primary inline-flex items-center gap-1.5 text-xs font-bold px-4 py-2 rounded-xl"
          >
            <Plus size={15} />
            <span>{tr('addShelfBtn').replace(/^\+\s*/, '')}</span>
          </button>
        </div>
      ) : (
        <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-4">
          {displayedShelves.map(shelf => {
            const isDimmed = Boolean(searchTerm.trim() && !shelf.isHighlighted);
            const isMatched = Boolean(searchTerm.trim() && shelf.isHighlighted);
            const previewItems = shelf.items.slice(0, 3);
            const extraCount = Math.max(0, shelf.items.length - 3);
            const isEmpty = shelf.items.length === 0;
            const isVirtual = shelf.id.startsWith('shelf-');
            const isMenuOpen = openMenuShelfId === shelf.id;
            const isFull = shelf.status === 'Full';

            return (
              <div
                key={shelf.id}
                onClick={() => openShelfDrawer(shelf, false)}
                role="button"
                tabIndex={0}
                onKeyDown={e => {
                  if (e.key === 'Enter' || e.key === ' ') {
                    e.preventDefault();
                    openShelfDrawer(shelf, false);
                  }
                }}
                className={`relative rounded-2xl border p-4 bg-card transition-all cursor-pointer hover:shadow-md flex flex-col justify-between ${
                  isMatched
                    ? 'border-primary ring-2 ring-primary/20'
                    : 'border-border hover:border-primary/40'
                } ${isDimmed ? 'opacity-40' : 'opacity-100'}`}
              >
                <div>
                  {/* Card Header */}
                  <div className="flex items-start justify-between gap-2 mb-3">
                    <div className="flex items-start gap-2.5 min-w-0">
                      <div className="w-8 h-8 rounded-xl bg-muted border border-border flex items-center justify-center text-primary shrink-0 mt-0.5">
                        <Layers size={15} />
                      </div>
                      <div className="min-w-0">
                        <h5 className="text-sm font-extrabold text-foreground truncate m-0">
                          <bdi dir="auto">{shelf.name}</bdi>
                        </h5>
                        <div className="flex flex-wrap items-center gap-1.5 mt-1">
                          {shelf.code && (
                            <span
                              dir="ltr"
                              className="px-2 py-0.5 rounded-full bg-primary/10 border border-primary/20 text-[10px] font-bold text-primary"
                            >
                              {shelf.code}
                            </span>
                          )}
                          {shelf.zone && (
                            <span className="px-2 py-0.5 rounded-full bg-muted border border-border text-[10px] font-semibold text-muted-foreground inline-flex items-center gap-1">
                              <MapPin size={9} />
                              <bdi dir="auto">{shelf.zone}</bdi>
                            </span>
                          )}
                          <span
                            className={`px-2 py-0.5 rounded-full text-[10px] font-semibold border ${
                              isFull
                                ? 'bg-amber-500/10 border-amber-500/20 text-amber-600 dark:text-amber-400'
                                : 'bg-emerald-500/10 border-emerald-500/20 text-emerald-600 dark:text-emerald-400'
                            }`}
                          >
                            {isFull ? tr('statusFull') : tr('statusAvailable')}
                          </span>
                        </div>
                      </div>
                    </div>

                    {/* Card Action Menu (⋮) */}
                    <div className="relative shrink-0" onClick={e => e.stopPropagation()}>
                      <button
                        type="button"
                        aria-label={tr('cardActionsAria')}
                        onClick={() => setOpenMenuShelfId(isMenuOpen ? null : shelf.id)}
                        className="w-7 h-7 rounded-lg bg-muted/70 border border-border flex items-center justify-center text-muted-foreground hover:text-foreground hover:bg-muted transition-colors"
                      >
                        <MoreVertical size={14} />
                      </button>

                      {isMenuOpen && (
                        <div className="absolute top-8 end-0 z-30 w-48 rounded-xl bg-popover border border-border shadow-xl p-1.5 space-y-0.5">
                          {!isVirtual && (
                            <button
                              type="button"
                              onClick={() => {
                                setOpenMenuShelfId(null);
                                openShelfDrawer(shelf, true);
                              }}
                              className="w-full px-2.5 py-2 rounded-lg text-start text-xs font-semibold text-foreground hover:bg-muted flex items-center gap-2"
                            >
                              <PackageOpen size={13} className="text-primary shrink-0" />
                              <span>{tr('assignItemsAction')}</span>
                            </button>
                          )}
                          {!isVirtual && (
                            <button
                              type="button"
                              onClick={() => {
                                setOpenMenuShelfId(null);
                                openEditShelfModal(shelf);
                              }}
                              className="w-full px-2.5 py-2 rounded-lg text-start text-xs font-semibold text-foreground hover:bg-muted flex items-center gap-2"
                            >
                              <Edit3 size={13} className="text-muted-foreground shrink-0" />
                              <span>{tr('editShelfAction')}</span>
                            </button>
                          )}
                          <button
                            type="button"
                            onClick={() => {
                              setOpenMenuShelfId(null);
                              setPrintTargetShelf(shelf);
                            }}
                            className="w-full px-2.5 py-2 rounded-lg text-start text-xs font-semibold text-foreground hover:bg-muted flex items-center gap-2"
                          >
                            <Printer size={13} className="text-muted-foreground shrink-0" />
                            <span>{tr('printLabelAction')}</span>
                          </button>
                          {!isVirtual && (
                            <button
                              type="button"
                              disabled={!isEmpty}
                              title={!isEmpty ? tr('deleteDisabledTooltip') : undefined}
                              onClick={() => void handleDeleteShelf(shelf)}
                              className={`w-full px-2.5 py-2 rounded-lg text-start text-xs font-semibold flex items-center gap-2 ${
                                !isEmpty
                                  ? 'text-muted-foreground/50 cursor-not-allowed'
                                  : 'text-rose-600 dark:text-rose-400 hover:bg-rose-500/10'
                              }`}
                            >
                              <Trash2 size={13} className="shrink-0" />
                              <span>{tr('deleteShelfAction')}</span>
                            </button>
                          )}
                        </div>
                      )}
                    </div>
                  </div>

                  {/* Two-box Metrics Row */}
                  <div className="grid grid-cols-2 gap-2 mb-3">
                    <div className="rounded-xl bg-muted border border-border/70 px-3 py-2">
                      <div className="text-[11px] font-semibold text-muted-foreground">{tr('itemsCountLabel')}</div>
                      <div className="text-sm font-extrabold text-foreground tabular-nums mt-0.5">
                        <span dir="ltr">{formatLatinNumber(shelf.items.length)}</span>{' '}
                        <span className="text-[11px] font-medium text-muted-foreground">{tr('itemsUnit')}</span>
                      </div>
                    </div>
                    <div className="rounded-xl bg-muted border border-border/70 px-3 py-2">
                      <div className="text-[11px] font-semibold text-muted-foreground">{tr('piecesCountLabel')}</div>
                      <div className="text-sm font-extrabold text-primary tabular-nums mt-0.5">
                        <span dir="ltr">{formatLatinNumber(shelf.usedCapacity)}</span>{' '}
                        <span className="text-[11px] font-medium text-muted-foreground">{tr('piecesUnit')}</span>
                      </div>
                    </div>
                  </div>
                </div>

                {/* Dynamic Card Body / Footer */}
                {isEmpty ? (
                  <div className="border-t border-border pt-3" onClick={e => e.stopPropagation()}>
                    {!isVirtual ? (
                      <button
                        type="button"
                        onClick={() => openShelfDrawer(shelf, true)}
                        className="w-full h-9 rounded-xl border border-dashed border-primary/40 bg-primary/5 text-primary text-xs font-bold hover:bg-primary/10 transition-colors"
                      >
                        {tr('emptyCardCta')}
                      </button>
                    ) : (
                      <div className="text-xs text-muted-foreground">{tr('noItemsOnShelf')}</div>
                    )}
                  </div>
                ) : (
                  <div className="border-t border-border pt-2.5 space-y-1.5">
                    {previewItems.map(item => (
                      <div key={item.id} className="flex items-center justify-between gap-2 text-xs">
                        <span className="text-foreground truncate">
                          <bdi dir="auto">{getDisplayProductName(lang, item)}</bdi>
                        </span>
                        <span
                          dir="ltr"
                          className="px-1.5 py-0.5 rounded bg-muted border border-border text-[11px] font-bold text-foreground tabular-nums shrink-0"
                        >
                          ×{formatLatinNumber(item.currentStock)}
                        </span>
                      </div>
                    ))}
                    {extraCount > 0 && (
                      <div className="text-[11px] font-semibold text-muted-foreground">
                        {tr('previewMore').replace('{count}', formatLatinNumber(extraCount))}
                      </div>
                    )}
                    <div className="pt-1 flex items-center justify-end">
                      <span className="text-xs font-bold text-primary inline-flex items-center gap-1">
                        <span>{tr('viewAllManageLink')}</span>
                        <ViewAllArrow size={13} />
                      </span>
                    </div>
                  </div>
                )}
              </div>
            );
          })}
        </div>
      )}

      {/* Add / Edit Shelf Modal */}
      <ShelfFormModal
        isOpen={isShelfModalOpen}
        lang={lang}
        editingShelf={editingShelf}
        values={formValues}
        error={shelfFormError}
        isSaving={isSavingShelf}
        onChange={patch => {
          setFormValues(prev => ({ ...prev, ...patch }));
          if (shelfFormError) setShelfFormError(null);
        }}
        onClose={() => {
          setShelfFormError(null);
          setIsShelfModalOpen(false);
        }}
        onSubmit={handleSaveShelf}
      />

      {/* Quick Assign Modal for Unassigned Items */}
      <QuickAssignModal
        isOpen={isQuickAssignOpen}
        lang={lang}
        shelves={shelves}
        unassignedItems={unassignedWarehouseItems}
        isSubmitting={isMutatingItems}
        errorMessage={mutatingShelfError}
        onClose={() => setIsQuickAssignOpen(false)}
        onAssign={(targetId, ids) => mutateShelfItems(targetId, 'assign-items', ids, 'itemsAssignedSuccess')}
      />

      {/* Slide-Over Shelf Details Drawer */}
      <ShelfDetailsDrawer
        shelf={selectedShelf}
        allShelves={shelves}
        availableItems={drawerAvailableItems}
        warehouseName={warehouseDisplayName}
        lang={lang}
        isMutating={isMutatingItems}
        errorMessage={mutatingShelfError}
        focusAssignSection={focusAssignInDrawer}
        onClose={() => setSelectedShelf(null)}
        onEditShelf={openEditShelfModal}
        onPrintLabel={shelf => setPrintTargetShelf(shelf)}
        onAssignItems={(targetId, ids) => mutateShelfItems(targetId, 'assign-items', ids, 'itemsAssignedSuccess')}
        onMoveItem={(targetId, productId) => mutateShelfItems(targetId, 'assign-items', [productId], 'itemMovedSuccess')}
        onUnassignItem={(shelfId, productId) =>
          mutateShelfItems(shelfId, 'unassign-items', [productId], 'itemUnassignedSuccess')
        }
      />

      {/* Print Label Modal */}
      {printTargetShelf && (
        <PrintBarcodeLabelsModal
          isOpen={Boolean(printTargetShelf)}
          onClose={() => setPrintTargetShelf(null)}
          lang={lang}
          billNumber={printTargetShelf.code || printTargetShelf.name}
          warehouseName={warehouseDisplayName}
          items={
            printTargetShelf.items.length > 0
              ? printTargetShelf.items.map(it => ({
                  id: it.id,
                  sku: it.sku || it.id,
                  nameAr: it.nameAr,
                  nameEn: it.nameEn || it.nameAr,
                  quantity: Math.max(1, it.currentStock || 1),
                  barcode: it.barcode || it.sku || it.id,
                  unitCost: it.costPrice || 0,
                  currentSellingPrice: it.sellingPrice || 0,
                  sellingPrice: it.sellingPrice || 0,
                  lineTotal: 0,
                  uom: tr('defaultUnit'),
                  category: it.category || tr('defaultCategory')
                }))
              : [
                  {
                    id: printTargetShelf.id,
                    sku: printTargetShelf.code || printTargetShelf.name,
                    nameAr: printTargetShelf.name,
                    nameEn: printTargetShelf.name,
                    quantity: 1,
                    barcode: printTargetShelf.code || printTargetShelf.name,
                    unitCost: 0,
                    currentSellingPrice: 0,
                    sellingPrice: 0,
                    lineTotal: 0,
                    uom: tr('defaultUnit'),
                    category: tr('racksCategory')
                  }
                ]
          }
        />
      )}
    </div>
  );
};

export default WarehouseLiveLayout;
