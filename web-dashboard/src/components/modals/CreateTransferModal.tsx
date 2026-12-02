import React, { useEffect, useMemo, useState } from 'react';
import {
  AlertCircle,
  ArrowLeft,
  ArrowRight,
  Boxes,
  Building2,
  Loader2,
  Package,
  Plus,
  Send,
  Trash2,
  Warehouse as WarehouseIcon,
  X,
} from 'lucide-react';
import { DialogContent, DialogOverlay, DialogPortal } from '../ui/dialog';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { Product, Warehouse } from '../../types/warehouse';
import { getTenantAuthHeaders } from '../../lib/api-client';
import { getTranslation } from '../../lib/i18n';
import { formatLatinNumber } from '../../lib/formatters';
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

  const [fromBranchId, setFromBranchId] = useState('');
  const [fromWhId, setFromWhId] = useState('');
  const [toBranchId, setToBranchId] = useState('');
  const [toWhId, setToWhId] = useState('');
  const [notes, setNotes] = useState('');

  const [selectedProdId, setSelectedProdId] = useState('');
  const [itemQty, setItemQty] = useState(1);
  const [cargoItems, setCargoItems] = useState<CargoDraftItem[]>([]);
  const [sourceStockMap, setSourceStockMap] = useState<Record<string, number> | null>(null);
  const [errorMsg, setErrorMsg] = useState('');
  const [isSubmitting, setIsSubmitting] = useState(false);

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

        const defaultFromBranch =
          (!isAllBranchesMode &&
            activeBranchId &&
            activeBranches.find((b) => b.id === activeBranchId)?.id) ||
          activeBranches[0]?.id ||
          '';

        const defaultToObj = activeBranches.find((b) => b.id !== defaultFromBranch) || activeBranches.find((b) => b.id === defaultFromBranch);

        const isAccessibleToBranch = (w: SimpleWarehouseOption, bid?: string) => {
          if (!bid) return true;
          if (w.isStoreInternal) return w.ownerBranchId === bid || w.branchId === bid;
          return (w.linkedBranchIds && w.linkedBranchIds.includes(bid)) || w.branchId === bid;
        };

        const defaultFromObj = activeBranches.find((b) => b.id === defaultFromBranch);
        setFromBranchId(defaultFromBranch);
        setToBranchId(defaultToObj?.id || '');

        const fromDefaultWh =
          defaultFromObj?.internalWarehouseId ||
          defaultFromObj?.defaultWarehouseId ||
          whList.find((w) => isAccessibleToBranch(w, defaultFromBranch))?.id ||
          whList[0]?.id ||
          '';
        setFromWhId(fromDefaultWh);

        const toDefaultWh =
          (defaultToObj?.internalWarehouseId && defaultToObj.internalWarehouseId !== fromDefaultWh
            ? defaultToObj.internalWarehouseId
            : undefined) ||
          (defaultToObj?.defaultWarehouseId && defaultToObj.defaultWarehouseId !== fromDefaultWh
            ? defaultToObj.defaultWarehouseId
            : undefined) ||
          whList.find((w) => isAccessibleToBranch(w, defaultToObj?.id) && w.id !== fromDefaultWh)?.id ||
          whList.find((w) => w.id !== fromDefaultWh)?.id ||
          '';
        setToWhId(toDefaultWh);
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

  useEffect(() => {
    if (!isOpen || !fromWhId) {
      setSourceStockMap(null);
      return;
    }
    let cancelled = false;
    const headers = getTenantAuthHeaders();
    if (fromBranchId) headers['X-Branch-Id'] = fromBranchId;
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
  }, [isOpen, fromWhId, fromBranchId]);

  const physicalProducts = useMemo(
    () => products.filter((p) => !p.isBundle),
    [products]
  );

  const belongsToBranch = (w: SimpleWarehouseOption, branchId: string) => {
    if (!branchId) return true;
    if (w.isStoreInternal) return w.ownerBranchId === branchId || w.branchId === branchId;
    return (w.linkedBranchIds && w.linkedBranchIds.includes(branchId)) || w.branchId === branchId;
  };

  const fromWarehouses = useMemo(() => {
    return warehouses.filter((w) => belongsToBranch(w, fromBranchId));
  }, [warehouses, fromBranchId]);

  const toWarehouses = useMemo(() => {
    return warehouses.filter((w) => belongsToBranch(w, toBranchId));
  }, [warehouses, toBranchId]);

  if (!isOpen) return null;

  const handleFromBranchChange = (nextBranchId: string) => {
    setFromBranchId(nextBranchId);
    const branchObj = branches.find((b) => b.id === nextBranchId);
    const matchedList = warehouses.filter((w) => belongsToBranch(w, nextBranchId));
    const nextWh =
      branchObj?.internalWarehouseId ||
      branchObj?.defaultWarehouseId ||
      matchedList[0]?.id ||
      '';
    setFromWhId(nextWh);
  };

  const handleToBranchChange = (nextBranchId: string) => {
    setToBranchId(nextBranchId);
    const branchObj = branches.find((b) => b.id === nextBranchId);
    const matchedList = warehouses.filter((w) => belongsToBranch(w, nextBranchId));
    const nextWh =
      (branchObj?.internalWarehouseId && branchObj.internalWarehouseId !== fromWhId
        ? branchObj.internalWarehouseId
        : undefined) ||
      (branchObj?.defaultWarehouseId && branchObj.defaultWarehouseId !== fromWhId
        ? branchObj.defaultWarehouseId
        : undefined) ||
      matchedList.find((w) => w.id !== fromWhId)?.id ||
      matchedList[0]?.id ||
      '';
    setToWhId(nextWh);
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

    if (!fromBranchId || !toBranchId || !fromWhId || !toWhId) {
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
      <DialogContent className="max-w-2xl p-0 overflow-hidden bg-card border-border shadow-2xl rounded-2xl">
        <div className="px-5 py-4 border-b border-border flex items-center justify-between">
          <div className="flex items-center gap-2.5">
            <div className="w-8 h-8 rounded-lg bg-primary/10 text-primary flex items-center justify-center">
              <Send size={16} />
            </div>
            <div>
              <h3 className="text-sm font-bold text-foreground m-0">
                {getTranslation(lang, 'stockTransfers.createModalTitle')}
              </h3>
              <p className="text-[11px] text-muted-foreground m-0">
                {getTranslation(lang, 'stockTransfers.createModalSubtitle')}
              </p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="p-1.5 rounded-lg text-muted-foreground hover:bg-muted"
          >
            <X size={16} />
          </button>
        </div>

        <form onSubmit={handleSubmit} className="p-5 space-y-4 max-h-[80vh] overflow-y-auto">
          {errorMsg && (
            <div className="p-3 rounded-lg bg-destructive/10 border border-destructive/30 text-destructive text-xs font-semibold flex items-center gap-2">
              <AlertCircle size={15} className="shrink-0" />
              <span>{errorMsg}</span>
            </div>
          )}

          {isLoadingRefs ? (
            <div className="py-10 flex items-center justify-center gap-2 text-xs text-muted-foreground">
              <Loader2 size={18} className="animate-spin text-primary" />
              <span>{getTranslation(lang, 'branches.loadingLabel')}</span>
            </div>
          ) : (
            <>
              {/* Route: Source Branch/Warehouse -> Destination Branch/Warehouse */}
              <div className="grid grid-cols-1 md:grid-cols-11 gap-3 items-end">
                <div className="md:col-span-5 space-y-2 p-3 rounded-xl bg-muted/40 border border-border">
                  <div className="text-[11px] font-bold text-muted-foreground flex items-center gap-1.5">
                    <Building2 size={12} className="text-primary" />
                    <span>{getTranslation(lang, 'stockTransfers.sourceSection')}</span>
                  </div>
                  <select
                    value={fromBranchId}
                    onChange={(e) => handleFromBranchChange(e.target.value)}
                    className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs font-semibold text-foreground"
                  >
                    <option value="">{getTranslation(lang, 'stockTransfers.chooseBranch')}</option>
                    {branches.map((b) => (
                      <option key={b.id} value={b.id}>
                        {b.code} — {b.name}
                      </option>
                    ))}
                  </select>
                  <div className="flex items-center gap-1.5 text-[11px] font-semibold text-muted-foreground pt-1">
                    <WarehouseIcon size={12} />
                    <span>{getTranslation(lang, 'stockTransfers.sourceWarehouse')}</span>
                  </div>
                  <select
                    value={fromWhId}
                    onChange={(e) => setFromWhId(e.target.value)}
                    className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs font-semibold text-foreground"
                  >
                    <option value="">{getTranslation(lang, 'stockTransfers.chooseWarehouse')}</option>
                    {fromWarehouses.map((w) => (
                      <option key={w.id} value={w.id}>
                        {w.code} — {w.name} [{getTranslation(lang, w.isStoreInternal ? 'branches.storeInternalBadge' : 'branches.realWarehouseBadge')}]
                      </option>
                    ))}
                  </select>
                </div>

                <div className="md:col-span-1 flex items-center justify-center py-2 text-primary">
                  {isAr ? <ArrowLeft size={20} /> : <ArrowRight size={20} />}
                </div>

                <div className="md:col-span-5 space-y-2 p-3 rounded-xl bg-muted/40 border border-border">
                  <div className="text-[11px] font-bold text-muted-foreground flex items-center gap-1.5">
                    <Building2 size={12} className="text-emerald-600 dark:text-emerald-400" />
                    <span>{getTranslation(lang, 'stockTransfers.destinationSection')}</span>
                  </div>
                  <select
                    value={toBranchId}
                    onChange={(e) => handleToBranchChange(e.target.value)}
                    className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs font-semibold text-foreground"
                  >
                    <option value="">{getTranslation(lang, 'stockTransfers.chooseBranch')}</option>
                    {branches.map((b) => (
                      <option key={b.id} value={b.id}>
                        {b.code} — {b.name}
                      </option>
                    ))}
                  </select>
                  <div className="flex items-center gap-1.5 text-[11px] font-semibold text-muted-foreground pt-1">
                    <WarehouseIcon size={12} />
                    <span>{getTranslation(lang, 'stockTransfers.destinationWarehouse')}</span>
                  </div>
                  <select
                    value={toWhId}
                    onChange={(e) => setToWhId(e.target.value)}
                    className="w-full h-9 rounded-lg border border-border bg-background px-2.5 text-xs font-semibold text-foreground"
                  >
                    <option value="">{getTranslation(lang, 'stockTransfers.chooseWarehouse')}</option>
                    {toWarehouses.map((w) => (
                      <option key={w.id} value={w.id}>
                        {w.code} — {w.name} [{getTranslation(lang, w.isStoreInternal ? 'branches.storeInternalBadge' : 'branches.realWarehouseBadge')}]
                      </option>
                    ))}
                  </select>
                </div>
              </div>

              {/* Cargo Item Picker */}
              <div className="p-3.5 rounded-xl border border-border bg-muted/30 space-y-3">
                <div className="flex items-center justify-between text-xs font-bold text-foreground">
                  <span className="flex items-center gap-1.5">
                    <Package size={14} className="text-primary" />
                    <span>{getTranslation(lang, 'stockTransfers.itemsManifestLabel')}</span>
                  </span>
                  <span className="text-muted-foreground tabular-nums">
                    {formatLatinNumber(totalUnits)} {getTranslation(lang, 'stockTransfers.unitsLabel')}
                  </span>
                </div>

                <div className="flex flex-wrap sm:flex-nowrap items-center gap-2">
                  <select
                    value={selectedProdId}
                    onChange={(e) => setSelectedProdId(e.target.value)}
                    className="flex-1 min-w-[180px] h-9 rounded-lg border border-border bg-background px-3 text-xs font-semibold text-foreground"
                  >
                    <option value="">{getTranslation(lang, 'stockTransfers.selectProductOption')}</option>
                    {physicalProducts.map((p) => {
                      const avail = sourceStockMap ? (sourceStockMap[p.id] ?? 0) : p.currentStock;
                      return (
                        <option key={p.id} value={p.id}>
                          {p.sku} — {isAr ? p.nameAr : p.nameEn || p.nameAr} ({avail})
                        </option>
                      );
                    })}
                  </select>

                  <Input
                    type="number"
                    min={1}
                    value={itemQty}
                    onChange={(e) => setItemQty(Number(e.target.value) || 1)}
                    className="w-24 h-9 text-xs text-center font-bold tabular-nums"
                    dir="ltr"
                  />

                  <Button
                    type="button"
                    variant="outline"
                    onClick={handleAddCargoItem}
                    className="h-9 px-3 text-xs font-bold gap-1 shrink-0"
                  >
                    <Plus size={14} />
                    <span>{getTranslation(lang, 'stockTransfers.addItemBtn')}</span>
                  </Button>
                </div>

                {cargoItems.length > 0 && (
                  <div className="divide-y divide-border/60 border border-border rounded-lg bg-background overflow-hidden">
                    {cargoItems.map((item) => (
                      <div
                        key={item.productId}
                        className="px-3 py-2 flex items-center justify-between gap-2 text-xs"
                      >
                        <div className="flex items-center gap-2 min-w-0">
                          <Boxes size={13} className="text-primary shrink-0" />
                          <span className="font-mono text-[11px] text-muted-foreground shrink-0" dir="ltr">
                            {item.sku}
                          </span>
                          <span className="font-semibold text-foreground truncate" dir="auto">
                            {item.name}
                          </span>
                        </div>
                        <div className="flex items-center gap-3 shrink-0">
                          <span className="px-2 py-0.5 rounded bg-muted font-bold tabular-nums">
                            {formatLatinNumber(item.quantity)}
                          </span>
                          <button
                            type="button"
                            onClick={() => handleRemoveCargoItem(item.productId)}
                            className="p-1 text-destructive hover:bg-destructive/10 rounded"
                          >
                            <Trash2 size={13} />
                          </button>
                        </div>
                      </div>
                    ))}
                  </div>
                )}
              </div>

              <div className="space-y-1.5">
                <label className="text-xs font-semibold text-muted-foreground">
                  {getTranslation(lang, 'stockTransfers.notesLabel')}
                </label>
                <Input
                  value={notes}
                  onChange={(e) => setNotes(e.target.value)}
                  placeholder={getTranslation(lang, 'stockTransfers.notesPlaceholder')}
                  className="text-xs"
                />
              </div>
            </>
          )}

          <div className="flex items-center justify-end gap-2 pt-3 border-t border-border">
            <Button type="button" variant="outline" onClick={onClose}>
              {getTranslation(lang, 'branches.cancelBtn')}
            </Button>
            <Button type="submit" disabled={isSubmitting || isLoadingRefs} className="gap-1.5">
              {isSubmitting ? <Loader2 size={14} className="animate-spin" /> : <Send size={14} />}
              <span>{getTranslation(lang, 'stockTransfers.dispatchNowBtn')}</span>
            </Button>
          </div>
        </form>
      </DialogContent>
    </DialogPortal>
  );
}
