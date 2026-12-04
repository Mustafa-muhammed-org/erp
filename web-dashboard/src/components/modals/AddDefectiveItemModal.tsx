import React, { useState, useMemo } from 'react';
import { Wrench, AlertTriangle, Package, Warehouse as WarehouseIcon, Barcode, X } from '@/components/shared/icons';
import { DialogPortal, DialogOverlay, DialogContent } from '../ui/dialog';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { Label } from '../ui/label';
import { getTranslation } from '../../lib/i18n';
import { Product, Warehouse } from '../../types/warehouse';

export interface DefectiveItemRecord {
  id: string;
  productId: string;
  sku: string;
  productName: string;
  warehouseId?: string | null;
  warehouseName?: string | null;
  rmaReturnId?: string | null;
  rmaNumber?: string | null;
  serialNumber?: string | null;
  sourceType: 'RETURN_WARRANTY' | 'WAREHOUSE_DAMAGE' | 'DIRECT_ENTRY';
  quantity: number;
  reason: string;
  status: 'DEFECTIVE' | 'IN_MAINTENANCE' | 'SCRAPPED' | 'REPAIRED_RESTOCKED';
  notes?: string | null;
  createdBy: string;
  createdAt: string;
  updatedAt: string;
}

interface AddDefectiveItemModalProps {
  isOpen: boolean;
  onClose: () => void;
  lang: 'en' | 'ar';
  products: Product[];
  warehouses: Warehouse[];
  onCreated: (item: DefectiveItemRecord, sourceType: 'DIRECT_ENTRY' | 'WAREHOUSE_DAMAGE') => void;
}

export default function AddDefectiveItemModal({
  isOpen,
  onClose,
  lang,
  products,
  warehouses,
  onCreated
}: AddDefectiveItemModalProps) {
  const tr = (key: string) => getTranslation(lang, `ui.rma.${key}`);
  const activeWarehouses = useMemo(
    () => warehouses.filter((w) => (w as any).isActive !== false && w.status !== 'maintenance'),
    [warehouses]
  );

  const [sourceType, setSourceType] = useState<'DIRECT_ENTRY' | 'WAREHOUSE_DAMAGE'>('DIRECT_ENTRY');
  const [productId, setProductId] = useState('');
  const [warehouseId, setWarehouseId] = useState('');
  const [quantity, setQuantity] = useState(1);
  const [serialNumber, setSerialNumber] = useState('');
  const [reason, setReason] = useState('');
  const [notes, setNotes] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [errorMsg, setErrorMsg] = useState('');

  if (!isOpen) return null;

  const effectiveWarehouseId = warehouseId || activeWarehouses[0]?.id || '';

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (submitting) return;
    setErrorMsg('');

    if (!productId) {
      setErrorMsg(getTranslation(lang, 'errors.ERR.INVENTORY.ERR_PRODUCT_NOT_FOUND'));
      return;
    }
    if (!reason.trim()) {
      setErrorMsg(getTranslation(lang, 'errors.ERR.INVENTORY.ERR_DEFECTIVE_REASON_REQUIRED'));
      return;
    }
    if (quantity <= 0) {
      setErrorMsg(getTranslation(lang, 'errors.ERR.INVENTORY.ERR_INVALID_QUANTITY'));
      return;
    }

    const token = typeof window !== 'undefined'
      ? (localStorage.getItem('zilox_auth_token') || localStorage.getItem('logistock_erp_jwt_token'))
      : null;
    if (!token) {
      setErrorMsg(getTranslation(lang, 'errors.ERR_NETWORK_ERROR'));
      return;
    }

    setSubmitting(true);
    try {
      const res = await fetch('/api/defective-items', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          Authorization: `Bearer ${token}`
        },
        body: JSON.stringify({
          productId,
          warehouseId: sourceType === 'WAREHOUSE_DAMAGE' ? (effectiveWarehouseId || null) : null,
          sourceType,
          quantity: Math.floor(Number(quantity) || 1),
          serialNumber: serialNumber.trim() || null,
          reason: reason.trim(),
          notes: notes.trim() || null
        })
      });

      const body = await res.json().catch(() => null);
      if (!res.ok || !body?.success || !body?.data) {
        const code = body?.errorCode || 'ERR_DEFECTIVE_CREATE_FAILED';
        const domain = body?.domain || 'INVENTORY';
        let translated = getTranslation(lang, `errors.ERR.${domain}.${code}`, getTranslation(lang, `errors.${code}`, code));
        if (code === 'ERR_INSUFFICIENT_STOCK' && body?.metadata?.available !== undefined) {
          translated = `${translated} (${body.metadata.available})`;
        }
        setErrorMsg(translated);
        return;
      }

      onCreated(body.data as DefectiveItemRecord, sourceType);
      setProductId('');
      setQuantity(1);
      setSerialNumber('');
      setReason('');
      setNotes('');
      onClose();
    } catch {
      setErrorMsg(getTranslation(lang, 'errors.ERR_NETWORK_ERROR'));
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <DialogPortal>
      <DialogOverlay />
      <DialogContent
        dir={lang === 'ar' ? 'rtl' : 'ltr'}
        className="max-w-lg bg-card border border-border rounded-2xl p-0 overflow-hidden shadow-xl"
      >
        <div className="px-5 py-4 border-b border-border flex items-center justify-between gap-3">
          <div className="flex items-center gap-2.5">
            <div className="w-9 h-9 rounded-xl bg-amber-500/15 text-amber-600 dark:text-amber-400 flex items-center justify-center">
              <Wrench className="w-4 h-4" />
            </div>
            <div>
              <h2 className="text-sm font-bold text-foreground m-0">{tr('defectiveModalTitle')}</h2>
              <p className="text-[11px] text-muted-foreground m-0 mt-0.5">{tr('defectiveModalSubtitle')}</p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="p-1.5 rounded-lg text-muted-foreground hover:bg-muted cursor-pointer"
            aria-label={tr('closeBtn')}
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <form onSubmit={handleSubmit} className="p-5 space-y-4">
          {errorMsg && (
            <div className="rounded-xl border border-red-500/30 bg-red-500/10 text-red-700 dark:text-red-300 px-3.5 py-2.5 text-xs font-semibold flex items-center gap-2">
              <AlertTriangle className="w-4 h-4 shrink-0" />
              <span>{errorMsg}</span>
            </div>
          )}

          {/* Source Type Selection */}
          <div className="space-y-1.5">
            <Label className="text-xs font-semibold text-foreground">{tr('defectiveSourceLabel')}</Label>
            <div className="grid grid-cols-1 sm:grid-cols-2 gap-2">
              <button
                type="button"
                onClick={() => setSourceType('DIRECT_ENTRY')}
                className={`p-3 rounded-xl border text-start transition-colors cursor-pointer ${
                  sourceType === 'DIRECT_ENTRY'
                    ? 'border-primary bg-primary/10 text-foreground'
                    : 'border-border bg-background text-muted-foreground hover:bg-muted/40'
                }`}
              >
                <div className="text-xs font-bold">{tr('defectiveSourceDirect')}</div>
                <div className="text-[11px] text-muted-foreground mt-0.5">{tr('defectiveSourceDirectHint')}</div>
              </button>
              <button
                type="button"
                onClick={() => setSourceType('WAREHOUSE_DAMAGE')}
                className={`p-3 rounded-xl border text-start transition-colors cursor-pointer ${
                  sourceType === 'WAREHOUSE_DAMAGE'
                    ? 'border-amber-500 bg-amber-500/10 text-foreground'
                    : 'border-border bg-background text-muted-foreground hover:bg-muted/40'
                }`}
              >
                <div className="text-xs font-bold">{tr('defectiveSourceWarehouse')}</div>
                <div className="text-[11px] text-muted-foreground mt-0.5">{tr('defectiveSourceWarehouseHint')}</div>
              </button>
            </div>
          </div>

          {/* Product */}
          <div className="space-y-1.5">
            <Label htmlFor="def-product" className="text-xs font-semibold text-foreground flex items-center gap-1.5">
              <Package className="w-3.5 h-3.5 text-primary" />
              <span>{tr('defectiveProductLabel')} *</span>
            </Label>
            <select
              id="def-product"
              required
              value={productId}
              onChange={(e) => setProductId(e.target.value)}
              className="flex h-10 w-full rounded-lg border border-border bg-background px-3 text-xs sm:text-sm font-medium text-foreground focus:outline-none focus:border-primary"
            >
              <option value="">—</option>
              {products.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.nameAr || p.nameEn} ({p.sku})
                </option>
              ))}
            </select>
          </div>

          {/* Warehouse (Only when deducting from warehouse stock) */}
          {sourceType === 'WAREHOUSE_DAMAGE' && (
            <div className="space-y-1.5">
              <Label htmlFor="def-wh" className="text-xs font-semibold text-foreground flex items-center gap-1.5">
                <WarehouseIcon className="w-3.5 h-3.5 text-amber-500" />
                <span>{tr('defectiveWarehouseLabel')} *</span>
              </Label>
              <select
                id="def-wh"
                required
                value={effectiveWarehouseId}
                onChange={(e) => setWarehouseId(e.target.value)}
                className="flex h-10 w-full rounded-lg border border-border bg-background px-3 text-xs sm:text-sm font-medium text-foreground focus:outline-none focus:border-primary"
              >
                {activeWarehouses.map((w) => (
                  <option key={w.id} value={w.id}>
                    {lang === 'ar' ? w.nameAr : (w.nameEn || w.nameAr)}
                  </option>
                ))}
              </select>
            </div>
          )}

          {/* Quantity & Serial */}
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <div className="space-y-1.5">
              <Label htmlFor="def-qty" className="text-xs font-semibold text-foreground">{tr('defectiveQtyLabel')} *</Label>
              <Input
                id="def-qty"
                type="number"
                min={1}
                step={1}
                required
                dir="ltr"
                value={quantity}
                onChange={(e) => setQuantity(Math.max(1, Number(e.target.value) || 1))}
                className="font-mono tabular-nums"
              />
            </div>
            <div className="space-y-1.5">
              <Label htmlFor="def-sn" className="text-xs font-semibold text-foreground flex items-center gap-1.5">
                <Barcode className="w-3.5 h-3.5 text-muted-foreground" />
                <span>{tr('defectiveSerialLabel')}</span>
              </Label>
              <Input
                id="def-sn"
                type="text"
                dir="ltr"
                value={serialNumber}
                onChange={(e) => setSerialNumber(e.target.value)}
                className="font-mono"
              />
            </div>
          </div>

          {/* Reason */}
          <div className="space-y-1.5">
            <Label htmlFor="def-reason" className="text-xs font-semibold text-foreground">{tr('defectiveReasonLabel')} *</Label>
            <Input
              id="def-reason"
              type="text"
              required
              value={reason}
              onChange={(e) => setReason(e.target.value)}
            />
          </div>

          {/* Notes */}
          <div className="space-y-1.5">
            <Label htmlFor="def-notes" className="text-xs font-semibold text-foreground">{tr('defectiveNotesLabel')}</Label>
            <Input
              id="def-notes"
              type="text"
              value={notes}
              onChange={(e) => setNotes(e.target.value)}
            />
          </div>

          <div className="pt-2 flex items-center justify-end gap-2 border-t border-border">
            <Button type="button" variant="outline" onClick={onClose}>
              {tr('closeBtn')}
            </Button>
            <Button type="submit" disabled={submitting}>
              {tr('defectiveSaveBtn')}
            </Button>
          </div>
        </form>
      </DialogContent>
    </DialogPortal>
  );
}
