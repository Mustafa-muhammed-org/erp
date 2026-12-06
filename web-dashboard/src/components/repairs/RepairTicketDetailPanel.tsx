import React, { useState } from 'react';
import {
  Plus,
  CheckCircle2,
  XCircle,
  Package,
  RotateCcw,
  User,
  Smartphone,
} from '@/components/shared/icons';
import { getTranslation } from '../../lib/i18n';
import { formatLatinNumber } from '../../lib/formatters';
import { buildCurrencyConfig, formatCurrencyAmount } from '../../lib/currencyUtils';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { StatusBadge, StatusTone } from '../ui/StatusBadge';
import {
  AddRepairPartPayload,
  RepairProductOption,
  RepairTicket,
  RepairTicketStatus,
  RepairWarehouseOption,
  UpdateRepairTicketPayload,
} from '../../types/repair';

const STATUS_TONE_MAP: Record<RepairTicketStatus, StatusTone> = {
  Received: 'slate',
  InProgress: 'indigo',
  AwaitingApproval: 'amber',
  ReadyForPickup: 'purple',
  Delivered: 'emerald',
  Cancelled: 'rose',
};

interface RepairTicketDetailPanelProps {
  lang: 'ar' | 'en';
  ticket: RepairTicket;
  warehouses: RepairWarehouseOption[];
  products: RepairProductOption[];
  saving: boolean;
  canManage: boolean;
  canDeliver: boolean;
  canCancel: boolean;
  onSaveDetails: (id: string, payload: UpdateRepairTicketPayload) => Promise<void>;
  onTransitionStatus: (id: string, status: RepairTicketStatus, diagnosisNotes: string | null, technicianName: string | null) => Promise<void>;
  onAddPart: (id: string, payload: AddRepairPartPayload) => Promise<void>;
  onRequestReversePart: (partId: string) => void;
  onOpenDeliver: () => void;
  onOpenCancel: () => void;
}

export const RepairTicketDetailPanel: React.FC<RepairTicketDetailPanelProps> = ({
  lang,
  ticket,
  warehouses,
  products,
  saving,
  canManage,
  canDeliver,
  canCancel,
  onSaveDetails,
  onTransitionStatus,
  onAddPart,
  onRequestReversePart,
  onOpenDeliver,
  onOpenCancel,
}) => {
  const tr = (k: string) => getTranslation(lang, `repairs.${k}`);

  const initialWhId = warehouses.find(w => w.branchId === ticket.branchId)?.id ?? warehouses[0]?.id ?? '';
  const [partWarehouseId, setPartWarehouseId] = useState(initialWhId);
  const [partProductId, setPartProductId] = useState('');
  const [partQuantity, setPartQuantity] = useState('1');
  const [partNotes, setPartNotes] = useState('');
  const [partQtyError, setPartQtyError] = useState<string | null>(null);

  const [editTechnician, setEditTechnician] = useState(ticket.technicianName ?? '');
  const [editDiagnosis, setEditDiagnosis] = useState(ticket.diagnosisNotes ?? '');
  const [editLaborFee, setEditLaborFee] = useState(String(ticket.laborFee ?? 0));
  const [editDiscount, setEditDiscount] = useState(String(ticket.discountAmount ?? 0));

  const isEditable = ticket.status !== 'Delivered' && ticket.status !== 'Cancelled';
  const currencyCfg = buildCurrencyConfig(ticket.currency || 'IQD', lang === 'ar');

  const handleAddPartSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (saving || !partWarehouseId || !partProductId) return;
    const qty = Number(partQuantity);
    if (!Number.isInteger(qty) || qty <= 0) {
      setPartQtyError(tr('invalidPartQty'));
      return;
    }
    setPartQtyError(null);
    await onAddPart(ticket.id, {
      warehouseId: partWarehouseId,
      productId: partProductId,
      quantity: qty,
      notes: partNotes.trim() || null,
    });
    setPartQuantity('1');
    setPartNotes('');
  };

  return (
    <div className="divide-y divide-border/70">
      {/* Ticket Header */}
      <div className="bg-muted/40 p-4 flex flex-wrap items-center justify-between gap-3">
        <div>
          <div className="flex flex-wrap items-center gap-2">
            <span className="text-sm font-bold text-primary" dir="ltr">{ticket.ticketNumber}</span>
            <StatusBadge tone={STATUS_TONE_MAP[ticket.status]} label={tr(`status.${ticket.status}`)} dot />
            <StatusBadge
              tone={ticket.paymentStatus === 'PAID' ? 'emerald' : ticket.paymentStatus === 'VOID' ? 'rose' : 'amber'}
              label={tr(`payment.${ticket.paymentStatus}`)}
            />
          </div>
          <div className="mt-1 flex flex-wrap items-center gap-3 text-xs text-muted-foreground">
            <span className="inline-flex items-center gap-1" dir="auto">
              <User size={13} /> {ticket.customerName}
            </span>
            {ticket.customerPhone && (
              <span dir="ltr">{ticket.customerPhone}</span>
            )}
            <span className="inline-flex items-center gap-1" dir="auto">
              <Smartphone size={13} /> {ticket.deviceName}
            </span>
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          {isEditable && canCancel && (
            <Button type="button" variant="outline" size="sm" onClick={onOpenCancel} disabled={saving}>
              <XCircle size={14} className="me-1 text-rose-500" />
              <span>{tr('cancelTicketBtn')}</span>
            </Button>
          )}
          {isEditable && canDeliver && (
            <Button type="button" size="sm" onClick={onOpenDeliver} disabled={saving}>
              <CheckCircle2 size={14} className="me-1" />
              <span>{tr('deliverAndPayBtn')}</span>
            </Button>
          )}
        </div>
      </div>

      {/* Status Pipeline Actions */}
      {isEditable && canManage && (
        <div className="p-4 flex flex-wrap items-center gap-2 bg-card">
          <span className="text-[11px] font-semibold text-muted-foreground me-1">{tr('workflowStageLabel')}</span>
          {(['InProgress', 'AwaitingApproval', 'ReadyForPickup'] as RepairTicketStatus[]).map(stage => (
            <Button
              key={stage}
              type="button"
              variant={ticket.status === stage ? 'default' : 'outline'}
              size="sm"
              disabled={saving || ticket.status === stage}
              onClick={() => void onTransitionStatus(ticket.id, stage, editDiagnosis.trim() || null, editTechnician.trim() || null)}
            >
              {tr(`status.${stage}`)}
            </Button>
          ))}
        </div>
      )}

      {/* Issue, Diagnosis, Technician, Fees */}
      <div className="p-4 space-y-3">
        <div className="rounded-xl border border-border bg-muted/20 p-3 text-xs">
          <div className="font-semibold text-muted-foreground mb-1">{tr('issueDescriptionLabel')}</div>
          <div className="text-foreground leading-relaxed" dir="auto">{ticket.issueDescription}</div>
          {ticket.serialNumber && (
            <div className="mt-1.5 text-[11px] text-muted-foreground">
              {tr('serialNumberLabel')}: <span dir="ltr" className="font-semibold text-foreground">{ticket.serialNumber}</span>
            </div>
          )}
        </div>

        <div className="grid grid-cols-1 md:grid-cols-3 gap-3">
          <div className="space-y-1">
            <label className="text-[11px] font-semibold text-muted-foreground">{tr('technicianLabel')}</label>
            <Input
              value={editTechnician}
              onChange={e => setEditTechnician(e.target.value)}
              disabled={!isEditable || !canManage || saving}
              dir="auto"
            />
          </div>
          <div className="space-y-1">
            <label className="text-[11px] font-semibold text-muted-foreground">{tr('laborFeeLabel')}</label>
            <Input
              type="number"
              min="0"
              step="any"
              value={editLaborFee}
              onChange={e => setEditLaborFee(e.target.value)}
              disabled={!isEditable || !canManage || saving}
              dir="ltr"
            />
          </div>
          <div className="space-y-1">
            <label className="text-[11px] font-semibold text-muted-foreground">{tr('discountLabel')}</label>
            <Input
              type="number"
              min="0"
              step="any"
              value={editDiscount}
              onChange={e => setEditDiscount(e.target.value)}
              disabled={!isEditable || !canManage || saving}
              dir="ltr"
            />
          </div>
        </div>

        <div className="flex flex-col sm:flex-row gap-2 items-stretch sm:items-end">
          <div className="flex-1 space-y-1">
            <label className="text-[11px] font-semibold text-muted-foreground">{tr('diagnosisNotesLabel')}</label>
            <Input
              value={editDiagnosis}
              onChange={e => setEditDiagnosis(e.target.value)}
              disabled={!isEditable || !canManage || saving}
              dir="auto"
            />
          </div>
          {isEditable && canManage && (
            <Button
              type="button"
              variant="outline"
              size="sm"
              onClick={() => void onSaveDetails(ticket.id, {
                technicianName: editTechnician.trim() || null,
                diagnosisNotes: editDiagnosis.trim() || null,
                laborFee: Number(editLaborFee) || 0,
                discountAmount: Number(editDiscount) || 0,
              })}
              disabled={saving}
            >
              {tr('saveChangesBtn')}
            </Button>
          )}
        </div>
      </div>

      {/* Financial Summary Strip */}
      <div className="p-4 grid grid-cols-2 sm:grid-cols-4 gap-3 bg-muted/20 text-xs">
        <div>
          <div className="text-[11px] text-muted-foreground">{tr('partsChargeLabel')}</div>
          <div className="font-bold text-foreground tabular-nums mt-0.5" dir="ltr">
            {formatCurrencyAmount(ticket.partsTotalCharge, currencyCfg)} {currencyCfg.symbol}
          </div>
        </div>
        <div>
          <div className="text-[11px] text-muted-foreground">{tr('partsCostLabel')}</div>
          <div className="font-bold text-rose-600 dark:text-rose-400 tabular-nums mt-0.5" dir="ltr">
            {formatCurrencyAmount(ticket.partsTotalCost, currencyCfg)} {currencyCfg.symbol}
          </div>
        </div>
        <div>
          <div className="text-[11px] text-muted-foreground">{tr('laborFeeLabel')}</div>
          <div className="font-bold text-foreground tabular-nums mt-0.5" dir="ltr">
            {formatCurrencyAmount(ticket.laborFee, currencyCfg)} {currencyCfg.symbol}
          </div>
        </div>
        <div>
          <div className="text-[11px] text-muted-foreground">{tr('totalDueLabel')}</div>
          <div className="font-bold text-primary text-sm tabular-nums mt-0.5" dir="ltr">
            {formatCurrencyAmount(ticket.totalAmount, currencyCfg)} {currencyCfg.symbol}
          </div>
        </div>
      </div>

      {/* Spare Parts Consumption & Ledger */}
      <div className="p-4 space-y-3">
        <div className="flex items-center gap-2 text-xs font-bold text-foreground">
          <Package size={15} className="text-primary" />
          <span>{tr('sparePartsTitle')}</span>
        </div>

        {isEditable && canManage && (
          <form onSubmit={handleAddPartSubmit} className="space-y-2">
            <div className="grid grid-cols-1 sm:grid-cols-12 gap-2 items-end">
              <div className="sm:col-span-3 space-y-1">
                <label className="text-[11px] text-muted-foreground">{tr('warehouseLabel')}</label>
                <select
                  value={partWarehouseId}
                  onChange={e => setPartWarehouseId(e.target.value)}
                  className="w-full h-9 rounded-xl border border-input bg-background px-2.5 text-xs text-foreground"
                  required
                >
                  <option value="">{tr('selectWarehouseOption')}</option>
                  {warehouses.map(wh => (
                    <option key={wh.id} value={wh.id}>{wh.name}</option>
                  ))}
                </select>
              </div>
              <div className="sm:col-span-5 space-y-1">
                <label className="text-[11px] text-muted-foreground">{tr('productLabel')}</label>
                <select
                  value={partProductId}
                  onChange={e => setPartProductId(e.target.value)}
                  className="w-full h-9 rounded-xl border border-input bg-background px-2.5 text-xs text-foreground"
                  required
                >
                  <option value="">{tr('selectProductOption')}</option>
                  {products.map(p => (
                    <option key={p.id} value={p.id}>
                      {p.name} ({p.sku})
                    </option>
                  ))}
                </select>
              </div>
              <div className="sm:col-span-2 space-y-1">
                <label className="text-[11px] text-muted-foreground">{tr('quantityLabel')}</label>
                <Input
                  type="number"
                  min="1"
                  step="1"
                  value={partQuantity}
                  onChange={e => setPartQuantity(e.target.value)}
                  dir="ltr"
                  required
                />
              </div>
              <div className="sm:col-span-2">
                <Button type="submit" size="sm" className="w-full" disabled={saving || !partWarehouseId || !partProductId}>
                  <Plus size={14} className="me-1" />
                  <span>{tr('addPartBtn')}</span>
                </Button>
              </div>
            </div>
            {partQtyError && (
              <p className="text-xs font-semibold text-rose-600 dark:text-rose-400">{partQtyError}</p>
            )}
          </form>
        )}

        {ticket.parts.length === 0 ? (
          <p className="text-xs text-muted-foreground py-2">{tr('noPartsYet')}</p>
        ) : (
          <div className="overflow-x-auto rounded-xl border border-border">
            <table className="w-full text-xs">
              <thead className="bg-muted/40 text-muted-foreground">
                <tr>
                  <th className="text-start px-3 py-2 font-semibold">{tr('productLabel')}</th>
                  <th className="text-start px-3 py-2 font-semibold">{tr('warehouseLabel')}</th>
                  <th className="text-end px-3 py-2 font-semibold">{tr('quantityLabel')}</th>
                  <th className="text-end px-3 py-2 font-semibold">{tr('lineTotalLabel')}</th>
                  <th className="text-start px-3 py-2 font-semibold">{tr('partStatusLabel')}</th>
                  <th className="text-end px-3 py-2 font-semibold">{tr('actionsLabel')}</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border/70">
                {ticket.parts.map(part => (
                  <tr key={part.id} className={part.status !== 'POSTED' ? 'opacity-65' : ''}>
                    <td className="px-3 py-2">
                      <div className="font-semibold text-foreground" dir="auto">{part.productName}</div>
                      <div className="text-[10px] text-muted-foreground" dir="ltr">{part.productSku}</div>
                    </td>
                    <td className="px-3 py-2 text-muted-foreground">{part.warehouseName}</td>
                    <td className="px-3 py-2 text-end tabular-nums" dir="ltr">
                      {formatLatinNumber(part.quantity)}
                    </td>
                    <td className="px-3 py-2 text-end font-semibold tabular-nums" dir="ltr">
                      {formatCurrencyAmount(part.linePriceTotal, currencyCfg)} {currencyCfg.symbol}
                    </td>
                    <td className="px-3 py-2">
                      <StatusBadge
                        tone={part.status === 'POSTED' ? 'emerald' : part.status === 'REVERSAL' ? 'indigo' : 'amber'}
                        label={tr(`partStatus.${part.status}`)}
                      />
                    </td>
                    <td className="px-3 py-2 text-end">
                      {isEditable && canManage && part.status === 'POSTED' && (
                        <Button
                          type="button"
                          variant="ghost"
                          size="sm"
                          onClick={() => onRequestReversePart(part.id)}
                          disabled={saving}
                        >
                          <RotateCcw size={13} className="me-1" />
                          <span>{tr('reversePartBtn')}</span>
                        </Button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
};
