import React, { useEffect, useMemo, useState } from 'react';
import {
  AlertCircle,
  ArrowLeft,
  ArrowRight,
  Boxes,
  ChevronDown,
  Loader2,
  Package,
  Plus,
  Send,
  Trash2,
  Warehouse as WarehouseIcon,
  X,
} from '@/components/shared/icons';
import { DialogContent, DialogOverlay, DialogPortal } from '../ui/dialog';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { Product, Warehouse } from '../../types/warehouse';
import { getTenantAuthHeaders } from '../../lib/api-client';
import { getTranslation } from '../../lib/i18n';
import { formatLatinNumber, toLatinDigits } from '../../lib/formatters';
import {
  BranchRecord,
  StockTransferDto,
  dispatchStockTransfer,
  fetchAllBranches,
  formatBranchErrorMessage,
} from '../../services/branchService';
import { useBranch } from '../../context/BranchContext';

interface SimpleWarehouseOption {
  id: string;
  code: string;
  name: string;
  branchId?: string | null;
  isStoreInternal?: boolean;
  locationType?: 'StoreInternal' | 'RealWarehouse' | string;
  ownerBranchId?: string | null;
  linkedBranchIds?: string[];
}

interface CargoDraftItem {
  productId: string;
  sku: string;
  name: string;
  quantity: number;
  availableStock: number;
}

interface CreateTransferModalProps {
  isOpen: boolean;
  onClose: () => void;
  lang?: 'en' | 'ar';
  warehouses?: Warehouse[];
  products?: Product[];
  onCreated?: (transfer: StockTransferDto) => void;
}

function resolveBranchIdForWarehouse(
  whId: string,
  whList: SimpleWarehouseOption[],
  branchList: BranchRecord[],
  activeBranchId: string,
  isAllBranchesMode: boolean
): string {
  const wh = whList.find((w) => w.id === whId);
  const activeBranchIds = new Set(branchList.map((b) => b.id));

  if (wh) {
    if (wh.ownerBranchId && activeBranchIds.has(wh.ownerBranchId)) {
      return wh.ownerBranchId;
    }
    const owningBranch = branchList.find(
      (b) => b.internalWarehouseId === wh.id || b.defaultWarehouseId === wh.id
    );
    if (owningBranch) {
      return owningBranch.id;
    }
    if (wh.branchId && activeBranchIds.has(wh.branchId)) {
      return wh.branchId;
    }
    const linked = wh.linkedBranchIds?.find((bid) => activeBranchIds.has(bid));
    if (linked) {
      return linked;
    }
  }

  if (!isAllBranchesMode && activeBranchId && activeBranchIds.has(activeBranchId)) {
    return activeBranchId;
  }
  return branchList[0]?.id || '';
}

export default function CreateTransferModal({
  isOpen,
  onClose,
  lang = 'ar',
  products = [],
  onCreated,
}: CreateTransferModalProps) {
  const isAr = lang === 'ar';
  const { activeBranchId, isAllBranchesMode } = useBranch();

  const [branches, setBranches] = useState<BranchRecord[]>([]);
  const [warehouses, setWarehouses] = useState<SimpleWarehouseOption[]>([]);
  const [isLoadingRefs, setIsLoadingRefs] = useState(false);

  const [fromWhId, setFromWhId] = useState('');
  const [toWhId, setToWhId] = useState('');
  const [notes, setNotes] = useState('');

  const [selectedProdId, setSelectedProdId] = useState('');
  const [itemQty, setItemQty] = useState(1);
  const [cargoItems, setCargoItems] = useState<CargoDraftItem[]>([]);
  const [sourceStockMap, setSourceStockMap] = useState<Record<string, number> | null>(null);
  const [errorMsg, setErrorMsg] = useState('');
  const [isSubmitting, setIsSubmitting] = useState(false);

  const formatWarehouseDisplayName = (wh: SimpleWarehouseOption): string => {
    const rawName = wh.name.trim();
    const ownerId =
      wh.ownerBranchId ||
      wh.branchId ||
      (wh.linkedBranchIds && wh.linkedBranchIds.length === 1 ? wh.linkedBranchIds[0] : '');
    const branchObj = branches.find((b) => b.id === ownerId);
    const branchName = branchObj?.name?.trim();

    if (branchName && !rawName.toLowerCase().includes(branchName.toLowerCase())) {
      return `${rawName} — ${branchName}`;
    }
    return rawName;
  };

  useEffect(() => {
    if (!isOpen) return;
    let active = true;
    setIsLoadingRefs(true);
    setErrorMsg('');
    setCargoItems([]);
    setSelectedProdId('');
    setItemQty(1);
    setNotes('');

    const headers = getTenantAuthHeaders();
    Promise.all([
      fetchAllBranches(false),
      fetch('/api/v1/warehouses?allBranches=true', { headers }).then((r) => (r.ok ? r.json() : [])),
    ])
      .then(([branchRes, whRaw]) => {
        if (!active) return;
        const activeBranches = (branchRes.branches || []).filter((b) => b.isActive);
        const whList: SimpleWarehouseOption[] = Array.isArray(whRaw)
          ? whRaw
              .filter((w: any) => w?.id && w.id !== 'WH-01')
              .map((w: any) => ({
                id: String(w.id),
                code: String(w.code || ''),
                name: String(w.name || w.nameAr || w.code || ''),
                branchId: w.branchId ? String(w.branchId) : null,
                isStoreInternal: Boolean(w.isStoreInternal || w.locationType === 'StoreInternal'),
                locationType: (w.isStoreInternal || w.locationType === 'StoreInternal') ? 'StoreInternal' : 'RealWarehouse',
                ownerBranchId: w.ownerBranchId ? String(w.ownerBranchId) : null,
                linkedBranchIds: Array.isArray(w.linkedBranchIds) ? w.linkedBranchIds.map(String) : [],
              }))
          : [];

        setBranches(activeBranches);
        setWarehouses(whList);

        const activeBranchObj =
          !isAllBranchesMode && activeBranchId
            ? activeBranches.find((b) => b.id === activeBranchId)
            : activeBranches[0];

        const defaultFromWh =
          activeBranchObj?.internalWarehouseId ||
          activeBranchObj?.defaultWarehouseId ||
          whList.find((w) => w.ownerBranchId === activeBranchObj?.id || w.branchId === activeBranchObj?.id)?.id ||
          whList[0]?.id ||
          '';

        const defaultToWh = whList.find((w) => w.id !== defaultFromWh)?.id || '';

        setFromWhId(defaultFromWh);
        setToWhId(defaultToWh);
      })
      .catch((err) => {
        if (active) setErrorMsg(formatBranchErrorMessage(err, lang));
      })
      .finally(() => {
        if (active) setIsLoadingRefs(false);
      });

    return () => {
      active = false;
    };
  }, [isOpen, activeBranchId, isAllBranchesMode, lang]);

  const resolvedFromBranchId = useMemo(
    () => (fromWhId ? resolveBranchIdForWarehouse(fromWhId, warehouses, branches, activeBranchId, isAllBranchesMode) : ''),
    [fromWhId, warehouses, branches, activeBranchId, isAllBranchesMode]
  );

  useEffect(() => {
    if (!isOpen || !fromWhId) {
      setSourceStockMap(null);
      return;
    }
    let cancelled = false;
    const headers = getTenantAuthHeaders();
    if (resolvedFromBranchId) {
      headers['X-Branch-Id'] = resolvedFromBranchId;
    }
    fetch(`/api/inventory/warehouse-stock?warehouseId=${encodeURIComponent(fromWhId)}`, { headers })
      .then((res) => (res.ok ? res.json() : null))
      .then((rows) => {
        if (cancelled || !Array.isArray(rows)) return;
        const next: Record<string, number> = {};
        rows.forEach((r: any) => {
          if (r?.productId) {
            next[String(r.productId)] = Number(r.availableQuantity ?? r.quantity ?? 0);
          }
        });
        setSourceStockMap(next);
      })
      .catch(() => {
        if (!cancelled) setSourceStockMap(null);
      });
    return () => {
      cancelled = true;
    };
  }, [isOpen, fromWhId, resolvedFromBranchId]);

  const physicalProducts = useMemo(
    () => products.filter((p) => !p.isBundle),
    [products]
  );

  const destinationWarehouses = useMemo(
    () => warehouses.filter((w) => w.id !== fromWhId),
    [warehouses, fromWhId]
  );

  if (!isOpen) return null;

  const handleFromWarehouseChange = (nextFromWhId: string) => {
    setFromWhId(nextFromWhId);
    setCargoItems([]);
    setSelectedProdId('');
    setErrorMsg('');
    if (nextFromWhId && nextFromWhId === toWhId) {
      const nextDest = warehouses.find((w) => w.id !== nextFromWhId)?.id || '';
      setToWhId(nextDest);
    }
  };

  const handleAddCargoItem = () => {
    setErrorMsg('');
    if (!selectedProdId) {
      setErrorMsg(getTranslation(lang, 'stockTransfers.selectProductFirstError'));
      return;
    }

    const prod = physicalProducts.find((p) => p.id === selectedProdId);
    if (!prod) return;

    const qtyInt = Math.floor(Number(itemQty));
    if (!Number.isFinite(qtyInt) || qtyInt <= 0) {
      setErrorMsg(getTranslation(lang, 'errors.ERR.INVENTORY.ERR_INVALID_QUANTITY'));
      return;
    }

    if (cargoItems.some((c) => c.productId === prod.id)) {
      setErrorMsg(getTranslation(lang, 'errors.ERR.BRANCH.ERR_DUPLICATE_TRANSFER_ITEM'));
      return;
    }

    setCargoItems((prev) => [
      ...prev,
      {
        productId: prod.id,
        sku: prod.sku,
        name: isAr ? prod.nameAr : prod.nameEn || prod.nameAr,
        quantity: qtyInt,
        availableStock: sourceStockMap ? (sourceStockMap[prod.id] ?? 0) : prod.currentStock,
      },
    ]);
    setSelectedProdId('');
    setItemQty(1);
  };

  const handleRemoveCargoItem = (productId: string) => {
    setCargoItems((prev) => prev.filter((item) => item.productId !== productId));
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMsg('');

    const fromBranchId = resolveBranchIdForWarehouse(fromWhId, warehouses, branches, activeBranchId, isAllBranchesMode);
    const toBranchId = resolveBranchIdForWarehouse(toWhId, warehouses, branches, activeBranchId, isAllBranchesMode);

    if (!fromWhId || !toWhId || !fromBranchId || !toBranchId) {
      setErrorMsg(getTranslation(lang, 'stockTransfers.selectRouteError'));
      return;
    }

    if (fromWhId === toWhId) {
      setErrorMsg(getTranslation(lang, 'errors.ERR.BRANCH.ERR_SAME_TRANSFER_WAREHOUSE'));
      return;
    }

    if (cargoItems.length === 0) {
      setErrorMsg(getTranslation(lang, 'errors.ERR.BRANCH.ERR_TRANSFER_ITEMS_REQUIRED'));
      return;
    }

    setIsSubmitting(true);
    try {
      const created = await dispatchStockTransfer({
        fromBranchId,
        fromWarehouseId: fromWhId,
        toBranchId,
        toWarehouseId: toWhId,
        items: cargoItems.map((i) => ({ productId: i.productId, quantity: i.quantity })),
        notes: notes.trim() || null,
      });
      onCreated?.(created);
      onClose();
    } catch (err) {
      setErrorMsg(formatBranchErrorMessage(err, lang));
    } finally {
      setIsSubmitting(false);
    }
  };

  const totalUnits = cargoItems.reduce((sum, i) => sum + i.quantity, 0);

  return (
    <DialogPortal>
      <DialogOverlay onClick={onClose} />
      <DialogContent
        dir={isAr ? 'rtl' : 'ltr'}
        className="sm:max-w-2xl md:max-w-3xl w-full p-0 overflow-hidden bg-card border-border shadow-2xl rounded-2xl"
        style={{ maxWidth: '48rem', padding: 0 }}
      >
        {/* Header */}
        <div className="px-6 py-4 border-b border-border flex items-center justify-between gap-3 bg-muted/30">
          <div className="flex items-center gap-3 min-w-0">
            <div className="w-9 h-9 rounded-xl bg-primary/10 text-primary border border-primary/20 flex items-center justify-center shrink-0">
              <Send size={16} />
            </div>
            <div className="min-w-0">
              <h3 className="text-sm font-bold text-foreground m-0">
                {getTranslation(lang, 'stockTransfers.createModalTitle')}
              </h3>
              <p className="text-xs text-muted-foreground m-0 mt-0.5 truncate">
                {getTranslation(lang, 'stockTransfers.createModalSubtitle')}
              </p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            aria-label={getTranslation(lang, 'common.actions.cancel')}
            className="p-1.5 rounded-lg text-muted-foreground hover:bg-muted hover:text-foreground cursor-pointer shrink-0"
          >
            <X size={16} />
          </button>
        </div>

        <form onSubmit={handleSubmit} className="p-6 space-y-5 max-h-[82vh] overflow-y-auto">
          {errorMsg && (
            <div className="p-3 rounded-xl bg-destructive/10 border border-destructive/30 text-destructive text-xs font-semibold flex items-center gap-2">
              <AlertCircle size={15} className="shrink-0" />
              <span>{errorMsg}</span>
            </div>
          )}

          {isLoadingRefs ? (
            <div className="py-12 flex items-center justify-center gap-2 text-xs text-muted-foreground">
              <Loader2 size={18} className="animate-spin text-primary" />
              <span>{getTranslation(lang, 'branches.loadingLabel')}</span>
            </div>
          ) : (
            <>
              {/* Clean A -> B Warehouse Transfer Route */}
              <div className="grid grid-cols-1 md:grid-cols-[1fr_auto_1fr] items-center gap-4 p-4 rounded-xl bg-muted/30 border border-border">
                {/* Source Warehouse */}
                <div className="space-y-1.5 min-w-0">
                  <label className="text-xs font-bold text-foreground flex items-center gap-1.5">
                    <WarehouseIcon size={13} className="text-primary shrink-0" />
                    <span>{getTranslation(lang, 'stockTransfers.sourceWarehouse')}</span>
                  </label>
                  <div className="relative">
                    <select
                      value={fromWhId}
                      onChange={(e) => handleFromWarehouseChange(e.target.value)}
                      className="appearance-none w-full h-10 rounded-xl border border-border bg-background ps-3 pe-8 text-xs font-semibold text-foreground outline-none focus:border-primary cursor-pointer"
                    >
                      <option value="">{getTranslation(lang, 'stockTransfers.chooseWarehouse')}</option>
                      {warehouses.map((w) => (
                        <option key={w.id} value={w.id}>
                          {formatWarehouseDisplayName(w)}
                        </option>
                      ))}
                    </select>
                    <ChevronDown size={15} className="absolute top-1/2 -translate-y-1/2 end-2.5 text-muted-foreground pointer-events-none" />
                  </div>
                </div>

                {/* Centered Transfer Direction Badge */}
                <div className="flex items-center justify-center md:pt-5">
                  <div className="w-9 h-9 rounded-full bg-primary/10 border border-primary/20 text-primary flex items-center justify-center shrink-0">
                    {isAr ? <ArrowLeft size={16} /> : <ArrowRight size={16} />}
                  </div>
                </div>

                {/* Destination Warehouse */}
                <div className="space-y-1.5 min-w-0">
                  <label className="text-xs font-bold text-foreground flex items-center gap-1.5">
                    <WarehouseIcon size={13} className="text-emerald-600 dark:text-emerald-400 shrink-0" />
                    <span>{getTranslation(lang, 'stockTransfers.destinationWarehouse')}</span>
                  </label>
                  <div className="relative">
                    <select
                      value={toWhId}
                      onChange={(e) => {
                        setToWhId(e.target.value);
                        setErrorMsg('');
                      }}
                      className="appearance-none w-full h-10 rounded-xl border border-border bg-background ps-3 pe-8 text-xs font-semibold text-foreground outline-none focus:border-primary cursor-pointer"
                    >
                      <option value="">{getTranslation(lang, 'stockTransfers.chooseWarehouse')}</option>
                      {destinationWarehouses.map((w) => (
                        <option key={w.id} value={w.id}>
                          {formatWarehouseDisplayName(w)}
                        </option>
                      ))}
                    </select>
                    <ChevronDown size={15} className="absolute top-1/2 -translate-y-1/2 end-2.5 text-muted-foreground pointer-events-none" />
                  </div>
                </div>
              </div>

              {/* Spacious Product Picker */}
              <div className="p-4 rounded-xl border border-border bg-muted/25 space-y-3">
                <div className="flex items-center justify-between text-xs font-bold text-foreground">
                  <span className="flex items-center gap-1.5">
                    <Package size={14} className="text-primary" />
                    <span>{getTranslation(lang, 'stockTransfers.itemsManifestLabel')}</span>
                  </span>
                  <span className="text-muted-foreground tabular-nums">
                    {formatLatinNumber(totalUnits)} {getTranslation(lang, 'stockTransfers.unitsLabel')}
                  </span>
                </div>

                <div className="flex flex-wrap sm:flex-nowrap items-center gap-2.5">
                  <div className="relative flex-1 min-w-0">
                    <select
                      value={selectedProdId}
                      onChange={(e) => setSelectedProdId(e.target.value)}
                      className="appearance-none w-full h-10 rounded-xl border border-border bg-background ps-3 pe-8 text-xs font-semibold text-foreground outline-none focus:border-primary cursor-pointer"
                    >
                      <option value="">{getTranslation(lang, 'stockTransfers.selectProductOption')}</option>
                      {physicalProducts.map((p) => {
                        const avail = sourceStockMap ? (sourceStockMap[p.id] ?? 0) : p.currentStock;
                        const labelName = isAr ? p.nameAr : (p.nameEn || p.nameAr);
                        return (
                          <option key={p.id} value={p.id}>
                            {labelName} — {getTranslation(lang, 'stockTransfers.availableInSourceShort')}: {toLatinDigits(avail)}
                          </option>
                        );
                      })}
                    </select>
                    <ChevronDown size={15} className="absolute top-1/2 -translate-y-1/2 end-2.5 text-muted-foreground pointer-events-none" />
                  </div>

                  <Input
                    type="number"
                    min={1}
                    value={itemQty}
                    onChange={(e) => setItemQty(Number(e.target.value) || 1)}
                    className="w-24 h-10 text-xs text-center font-bold tabular-nums shrink-0"
                    dir="ltr"
                  />

                  <Button
                    type="button"
                    variant="outline"
                    onClick={handleAddCargoItem}
                    className="h-10 px-4 text-xs font-bold gap-1.5 shrink-0"
                  >
                    <Plus size={14} />
                    <span>{getTranslation(lang, 'stockTransfers.addItemBtn')}</span>
                  </Button>
                </div>

                {cargoItems.length > 0 && (
                  <div className="divide-y divide-border/60 border border-border rounded-xl bg-background overflow-hidden">
                    {cargoItems.map((item) => (
                      <div
                        key={item.productId}
                        className="px-3.5 py-2.5 flex items-center justify-between gap-3 text-xs"
                      >
                        <div className="flex items-center gap-2 min-w-0">
                          <Boxes size={14} className="text-primary shrink-0" />
                          <span className="font-semibold text-foreground truncate" dir="auto">
                            {item.name}
                          </span>
                          <span className="text-[11px] text-muted-foreground tabular-nums shrink-0" dir="ltr">
                            ({toLatinDigits(item.sku)})
                          </span>
                        </div>
                        <div className="flex items-center gap-3 shrink-0">
                          <span className="px-2.5 py-0.5 rounded-md bg-muted font-bold tabular-nums" dir="ltr">
                            {formatLatinNumber(item.quantity)}
                          </span>
                          <button
                            type="button"
                            onClick={() => handleRemoveCargoItem(item.productId)}
                            className="p-1.5 text-destructive hover:bg-destructive/10 rounded-lg cursor-pointer"
                            aria-label={getTranslation(lang, 'common.actions.delete')}
                          >
                            <Trash2 size={13} />
                          </button>
                        </div>
                      </div>
                    ))}
                  </div>
                )}
              </div>

              {/* Optional Transfer Notes */}
              <div className="space-y-1.5">
                <label className="text-xs font-semibold text-foreground block">
                  {getTranslation(lang, 'stockTransfers.notesLabel')}
                </label>
                <Input
                  value={notes}
                  onChange={(e) => setNotes(e.target.value)}
                  placeholder={getTranslation(lang, 'stockTransfers.notesPlaceholder')}
                  className="text-xs h-10"
                />
              </div>
            </>
          )}

          {/* Clean RTL Footer: Primary Send first (right), Secondary Cancel second (left) */}
          <div className="flex items-center justify-end gap-2.5 pt-4 border-t border-border">
            <Button type="submit" disabled={isSubmitting || isLoadingRefs} className="gap-1.5 px-5">
              {isSubmitting ? <Loader2 size={14} className="animate-spin" /> : <Send size={14} />}
              <span>{getTranslation(lang, 'stockTransfers.dispatchNowBtn')}</span>
            </Button>
            <Button type="button" variant="outline" onClick={onClose} className="px-4">
              {getTranslation(lang, 'common.actions.cancel')}
            </Button>
          </div>
        </form>
      </DialogContent>
    </DialogPortal>
  );
}
