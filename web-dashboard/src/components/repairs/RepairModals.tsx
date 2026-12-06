import React, { useEffect, useState } from 'react';
import { X, Wrench, Wallet, AlertTriangle } from '@/components/shared/icons';
import { ModalBackdropPortal } from '../ui/dialog';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { Label } from '../ui/label';
import { Textarea } from '../ui/textarea';
import { getTranslation } from '../../lib/i18n';
import { buildCurrencyConfig, formatCurrencyAmount } from '../../lib/currencyUtils';
import { TreasuryAccountRecord } from '../../services/treasuryService';
import {
  CreateRepairTicketPayload,
  DeliverRepairTicketPayload,
  RepairCustomerOption,
  RepairTicket,
} from '../../types/repair';

interface NewTicketModalProps {
  lang: 'ar' | 'en';
  branchId: string;
  customers: RepairCustomerOption[];
  saving: boolean;
  onClose: () => void;
  onSubmit: (payload: CreateRepairTicketPayload) => Promise<void>;
}

export const NewRepairTicketModal: React.FC<NewTicketModalProps> = ({
  lang,
  branchId,
  customers,
  saving,
  onClose,
  onSubmit,
}) => {
  const tr = (k: string) => getTranslation(lang, `repairs.${k}`);
  const [customerId, setCustomerId] = useState<string>('');
  const [customerName, setCustomerName] = useState('');
  const [customerPhone, setCustomerPhone] = useState('');
  const [deviceName, setDeviceName] = useState('');
  const [deviceModel, setDeviceModel] = useState('');
  const [serialNumber, setSerialNumber] = useState('');
  const [issueDescription, setIssueDescription] = useState('');
  const [diagnosisNotes, setDiagnosisNotes] = useState('');
  const [technicianName, setTechnicianName] = useState('');
  const [estimatedCost, setEstimatedCost] = useState('');
  const [laborFee, setLaborFee] = useState('');
  const [notes, setNotes] = useState('');

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !saving) onClose();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [onClose, saving]);

  const handleCustomerSelect = (selectedId: string) => {
    setCustomerId(selectedId);
    const found = customers.find(c => c.id === selectedId);
    if (found) {
      setCustomerName(found.name);
      if (found.phone) setCustomerPhone(found.phone);
    }
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (saving) return;
    await onSubmit({
      branchId,
      customerId: customerId || null,
      customerName: customerName.trim(),
      customerPhone: customerPhone.trim() || null,
      deviceName: deviceName.trim(),
      deviceModel: deviceModel.trim() || null,
      serialNumber: serialNumber.trim() || null,
      issueDescription: issueDescription.trim(),
      diagnosisNotes: diagnosisNotes.trim() || null,
      technicianName: technicianName.trim() || null,
      estimatedCost: Number(estimatedCost) || 0,
      laborFee: Number(laborFee) || 0,
      notes: notes.trim() || null,
    });
  };

  return (
    <ModalBackdropPortal
      onClose={saving ? undefined : onClose}
      dir={lang === 'ar' ? 'rtl' : 'ltr'}
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 backdrop-blur-xs p-4"
    >
      <div
        role="dialog"
        aria-modal="true"
        onClick={e => e.stopPropagation()}
        className="w-full max-w-2xl rounded-2xl border border-border bg-card text-card-foreground shadow-2xl overflow-hidden"
      >
        <div className="flex items-center justify-between border-b border-border bg-muted/40 px-5 py-3.5">
          <div className="flex items-center gap-2.5">
            <Wrench size={18} className="text-primary" />
            <h2 className="text-sm font-bold">{tr('newTicketTitle')}</h2>
          </div>
          <Button type="button" variant="ghost" size="icon" onClick={onClose} disabled={saving} aria-label={tr('cancelBtn')}>
            <X size={16} />
          </Button>
        </div>

        <form onSubmit={handleSubmit} className="p-5 space-y-4 max-h-[80vh] overflow-y-auto">
          <div className="grid grid-cols-1 md:grid-cols-2 gap-3.5">
            <div className="space-y-1.5">
              <Label className="text-xs font-semibold">{tr('customerSelectLabel')}</Label>
              <select
                value={customerId}
                onChange={e => handleCustomerSelect(e.target.value)}
                className="w-full h-9 rounded-xl border border-input bg-background px-3 text-xs text-foreground"
              >
                <option value="">{tr('walkInOrManualCustomer')}</option>
                {customers.map(c => (
                  <option key={c.id} value={c.id}>{c.name}</option>
                ))}
              </select>
            </div>

            <div className="space-y-1.5">
              <Label className="text-xs font-semibold">{tr('customerNameLabel')}</Label>
              <Input
                value={customerName}
                onChange={e => setCustomerName(e.target.value)}
                placeholder={tr('customerNamePlaceholder')}
                required
                dir="auto"
              />
            </div>

            <div className="space-y-1.5">
              <Label className="text-xs font-semibold">{tr('customerPhoneLabel')}</Label>
              <Input
                value={customerPhone}
                onChange={e => setCustomerPhone(e.target.value)}
                placeholder={tr('customerPhonePlaceholder')}
                dir="ltr"
              />
            </div>

            <div className="space-y-1.5">
              <Label className="text-xs font-semibold">{tr('technicianLabel')}</Label>
              <Input
                value={technicianName}
                onChange={e => setTechnicianName(e.target.value)}
                placeholder={tr('technicianPlaceholder')}
                dir="auto"
              />
            </div>

            <div className="space-y-1.5">
              <Label className="text-xs font-semibold">{tr('deviceNameLabel')}</Label>
              <Input
                value={deviceName}
                onChange={e => setDeviceName(e.target.value)}
                placeholder={tr('deviceNamePlaceholder')}
                required
                dir="auto"
              />
            </div>

            <div className="space-y-1.5">
              <Label className="text-xs font-semibold">{tr('deviceModelLabel')}</Label>
              <Input
                value={deviceModel}
                onChange={e => setDeviceModel(e.target.value)}
                placeholder={tr('deviceModelPlaceholder')}
                dir="auto"
              />
            </div>

            <div className="space-y-1.5">
              <Label className="text-xs font-semibold">{tr('serialNumberLabel')}</Label>
              <Input
                value={serialNumber}
                onChange={e => setSerialNumber(e.target.value)}
                placeholder={tr('serialPlaceholder')}
                dir="ltr"
              />
            </div>

            <div className="grid grid-cols-2 gap-2.5">
              <div className="space-y-1.5">
                <Label className="text-xs font-semibold">{tr('estimatedCostLabel')}</Label>
                <Input
                  type="number"
                  min="0"
                  step="any"
                  value={estimatedCost}
                  onChange={e => setEstimatedCost(e.target.value)}
                  placeholder="0"
                  dir="ltr"
                />
              </div>
              <div className="space-y-1.5">
                <Label className="text-xs font-semibold">{tr('laborFeeLabel')}</Label>
                <Input
                  type="number"
                  min="0"
                  step="any"
                  value={laborFee}
                  onChange={e => setLaborFee(e.target.value)}
                  placeholder="0"
                  dir="ltr"
                />
              </div>
            </div>
          </div>

          <div className="space-y-1.5">
            <Label className="text-xs font-semibold">{tr('issueDescriptionLabel')}</Label>
            <Textarea
              rows={2}
              value={issueDescription}
              onChange={e => setIssueDescription(e.target.value)}
              placeholder={tr('issueDescriptionPlaceholder')}
              required
              dir="auto"
            />
          </div>

          <div className="grid grid-cols-1 md:grid-cols-2 gap-3.5">
            <div className="space-y-1.5">
              <Label className="text-xs font-semibold">{tr('diagnosisNotesLabel')}</Label>
              <Textarea
                rows={2}
                value={diagnosisNotes}
                onChange={e => setDiagnosisNotes(e.target.value)}
                placeholder={tr('diagnosisPlaceholder')}
                dir="auto"
              />
            </div>
            <div className="space-y-1.5">
              <Label className="text-xs font-semibold">{tr('notesLabel')}</Label>
              <Textarea
                rows={2}
                value={notes}
                onChange={e => setNotes(e.target.value)}
                placeholder={tr('notesPlaceholder')}
                dir="auto"
              />
            </div>
          </div>

          <div className="flex items-center justify-end gap-2.5 border-t border-border pt-3.5">
            <Button type="button" variant="outline" onClick={onClose} disabled={saving}>
              {tr('cancelBtn')}
            </Button>
            <Button type="submit" disabled={saving || !deviceName.trim() || !issueDescription.trim() || !customerName.trim()}>
              {saving ? tr('savingBtn') : tr('createTicketBtn')}
            </Button>
          </div>
        </form>
      </div>
    </ModalBackdropPortal>
  );
};

interface DeliverTicketModalProps {
  lang: 'ar' | 'en';
  ticket: RepairTicket;
  accounts: TreasuryAccountRecord[];
  activeShiftId: string | null;
  saving: boolean;
  onClose: () => void;
  onSubmit: (payload: DeliverRepairTicketPayload) => Promise<void>;
}

export const DeliverRepairTicketModal: React.FC<DeliverTicketModalProps> = ({
  lang,
  ticket,
  accounts,
  activeShiftId,
  saving,
  onClose,
  onSubmit,
}) => {
  const tr = (k: string) => getTranslation(lang, `repairs.${k}`);
  const [paymentMethod, setPaymentMethod] = useState<string>('CASH');
  const [cashBoxId, setCashBoxId] = useState<string>('');
  const [shiftId, setShiftId] = useState<string>(activeShiftId ?? '');
  const [laborFee, setLaborFee] = useState<string>(String(ticket.laborFee ?? 0));
  const [discountAmount, setDiscountAmount] = useState<string>(String(ticket.discountAmount ?? 0));
  const [notes, setNotes] = useState<string>('');

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !saving) onClose();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [onClose, saving]);

  const currencyCfg = buildCurrencyConfig(ticket.currency || 'IQD', lang === 'ar');
  const parsedLabor = Math.max(0, Number(laborFee) || 0);
  const parsedDiscount = Math.max(0, Number(discountAmount) || 0);
  const previewSubtotal = ticket.partsTotalCharge + parsedLabor;
  const previewTotal = previewSubtotal - parsedDiscount;
  const isTreasuryMethod = paymentMethod !== 'CREDIT';

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (saving || previewTotal < 0) return;
    await onSubmit({
      paymentMethod,
      cashBoxId: isTreasuryMethod && cashBoxId ? cashBoxId : null,
      shiftId: isTreasuryMethod && shiftId.trim() ? shiftId.trim() : null,
      laborFee: parsedLabor,
      discountAmount: parsedDiscount,
      notes: notes.trim() || null,
    });
  };

  return (
    <ModalBackdropPortal
      onClose={saving ? undefined : onClose}
      dir={lang === 'ar' ? 'rtl' : 'ltr'}
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 backdrop-blur-xs p-4"
    >
      <div
        role="dialog"
        aria-modal="true"
        onClick={e => e.stopPropagation()}
        className="w-full max-w-lg rounded-2xl border border-border bg-card text-card-foreground shadow-2xl overflow-hidden"
      >
        <div className="flex items-center justify-between border-b border-border bg-muted/40 px-5 py-3.5">
          <div className="flex items-center gap-2.5">
            <Wallet size={18} className="text-primary" />
            <h2 className="text-sm font-bold">{tr('deliverModalTitle')}</h2>
          </div>
          <Button type="button" variant="ghost" size="icon" onClick={onClose} disabled={saving} aria-label={tr('cancelBtn')}>
            <X size={16} />
          </Button>
        </div>

        <form onSubmit={handleSubmit} className="p-5 space-y-4">
          <div className="rounded-xl border border-border bg-muted/30 p-3.5 space-y-1.5 text-xs">
            <div className="flex justify-between">
              <span className="text-muted-foreground">{tr('partsChargeLabel')}</span>
              <span className="font-semibold tabular-nums" dir="ltr">
                {formatCurrencyAmount(ticket.partsTotalCharge, currencyCfg)} {currencyCfg.symbol}
              </span>
            </div>
            <div className="flex justify-between">
              <span className="text-muted-foreground">{tr('netDuePreviewLabel')}</span>
              <span className="text-sm font-bold text-primary tabular-nums" dir="ltr">
                {formatCurrencyAmount(previewTotal, currencyCfg)} {currencyCfg.symbol}
              </span>
            </div>
          </div>

          <div className="grid grid-cols-2 gap-3">
            <div className="space-y-1.5">
              <Label className="text-xs font-semibold">{tr('laborFeeLabel')}</Label>
              <Input
                type="number"
                min="0"
                step="any"
                value={laborFee}
                onChange={e => setLaborFee(e.target.value)}
                dir="ltr"
              />
            </div>
            <div className="space-y-1.5">
              <Label className="text-xs font-semibold">{tr('discountLabel')}</Label>
              <Input
                type="number"
                min="0"
                step="any"
                value={discountAmount}
                onChange={e => setDiscountAmount(e.target.value)}
                dir="ltr"
              />
            </div>
          </div>

          <div className="space-y-1.5">
            <Label className="text-xs font-semibold">{tr('paymentMethodLabel')}</Label>
            <select
              value={paymentMethod}
              onChange={e => setPaymentMethod(e.target.value)}
              className="w-full h-9 rounded-xl border border-input bg-background px-3 text-xs text-foreground"
            >
              <option value="CASH">{tr('methodCash')}</option>
              <option value="CARD">{tr('methodCard')}</option>
              <option value="BANK_TRANSFER">{tr('methodBankTransfer')}</option>
              <option value="ZAIN_CASH">{tr('methodZainCash')}</option>
              <option value="QI_CARD">{tr('methodQiCard')}</option>
              <option value="CREDIT" disabled={!ticket.customerId}>{tr('methodCredit')}</option>
            </select>
          </div>

          {isTreasuryMethod && (
            <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
              <div className="space-y-1.5">
                <Label className="text-xs font-semibold">{tr('treasuryAccountLabel')}</Label>
                <select
                  value={cashBoxId}
                  onChange={e => setCashBoxId(e.target.value)}
                  className="w-full h-9 rounded-xl border border-input bg-background px-3 text-xs text-foreground"
                >
                  <option value="">{tr('branchDefaultAccountOption')}</option>
                  {accounts.map(acc => (
                    <option key={acc.id} value={acc.id}>
                      {acc.name} ({acc.currency})
                    </option>
                  ))}
                </select>
              </div>
              <div className="space-y-1.5">
                <Label className="text-xs font-semibold">{tr('shiftCodeLabel')}</Label>
                <Input
                  value={shiftId}
                  onChange={e => setShiftId(e.target.value)}
                  placeholder={tr('shiftCodePlaceholder')}
                  dir="ltr"
                />
              </div>
            </div>
          )}

          <div className="space-y-1.5">
            <Label className="text-xs font-semibold">{tr('notesLabel')}</Label>
            <Input value={notes} onChange={e => setNotes(e.target.value)} placeholder={tr('notesPlaceholder')} dir="auto" />
          </div>

          {previewTotal < 0 && (
            <p className="text-xs font-semibold text-rose-600 dark:text-rose-400">
              {tr('discountExceedsTotalHint')}
            </p>
          )}

          <div className="flex items-center justify-end gap-2.5 border-t border-border pt-3.5">
            <Button type="button" variant="outline" onClick={onClose} disabled={saving}>
              {tr('cancelBtn')}
            </Button>
            <Button type="submit" disabled={saving || previewTotal < 0}>
              {saving ? tr('savingBtn') : tr('confirmDeliverBtn')}
            </Button>
          </div>
        </form>
      </div>
    </ModalBackdropPortal>
  );
};

interface ReasonConfirmModalProps {
  lang: 'ar' | 'en';
  title: string;
  description: string;
  confirmLabel: string;
  saving: boolean;
  onClose: () => void;
  onConfirm: (reason: string) => Promise<void>;
}

export const RepairReasonModal: React.FC<ReasonConfirmModalProps> = ({
  lang,
  title,
  description,
  confirmLabel,
  saving,
  onClose,
  onConfirm,
}) => {
  const tr = (k: string) => getTranslation(lang, `repairs.${k}`);
  const [reason, setReason] = useState('');

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !saving) onClose();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [onClose, saving]);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (saving || reason.trim().length < 3) return;
    await onConfirm(reason.trim());
  };

  return (
    <ModalBackdropPortal
      onClose={saving ? undefined : onClose}
      dir={lang === 'ar' ? 'rtl' : 'ltr'}
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 backdrop-blur-xs p-4"
    >
      <div
        role="dialog"
        aria-modal="true"
        onClick={e => e.stopPropagation()}
        className="w-full max-w-md rounded-2xl border border-border bg-card text-card-foreground shadow-2xl overflow-hidden"
      >
        <div className="flex items-center justify-between border-b border-border bg-muted/40 px-5 py-3.5">
          <div className="flex items-center gap-2">
            <AlertTriangle size={18} className="text-rose-500" />
            <h2 className="text-sm font-bold">{title}</h2>
          </div>
          <Button type="button" variant="ghost" size="icon" onClick={onClose} disabled={saving} aria-label={tr('cancelBtn')}>
            <X size={16} />
          </Button>
        </div>

        <form onSubmit={handleSubmit} className="p-5 space-y-4">
          <p className="text-xs text-muted-foreground leading-relaxed">{description}</p>
          <div className="space-y-1.5">
            <Label className="text-xs font-semibold">{tr('reasonLabel')}</Label>
            <Textarea
              rows={3}
              value={reason}
              onChange={e => setReason(e.target.value)}
              placeholder={tr('reasonPlaceholder')}
              required
              minLength={3}
              dir="auto"
            />
          </div>
          <div className="flex items-center justify-end gap-2.5 border-t border-border pt-3.5">
            <Button type="button" variant="outline" onClick={onClose} disabled={saving}>
              {tr('cancelBtn')}
            </Button>
            <Button type="submit" variant="destructive" disabled={saving || reason.trim().length < 3}>
              {saving ? tr('savingBtn') : confirmLabel}
            </Button>
          </div>
        </form>
      </div>
    </ModalBackdropPortal>
  );
};
