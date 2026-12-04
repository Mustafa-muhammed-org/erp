import React, { useEffect, useState } from 'react';
import { toast } from 'sonner';
import {
  Banknote,
  CreditCard,
  Landmark,
  Loader2,
  ShieldAlert,
  Smartphone,
  Wallet,
  X,
} from '@/components/shared/icons';
import { getTranslation } from '../../lib/i18n';
import {
  BranchApiError,
  BranchPaymentAccountsPayload,
  BranchPaymentAccountsResult,
  BranchRecord,
  formatBranchErrorMessage,
  setBranchPaymentAccounts,
} from '../../services/branchService';
import { ModalBackdropPortal } from '../ui/dialog';
import { Button } from '../ui/button';
import { Label } from '../ui/label';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '../ui/select';

/** A treasury account as returned by GET /api/treasury/accounts. */
export interface PaymentAccountOption {
  id: string;
  code: string;
  name: string;
  currency: string;
  branchId: string | null;
  accountType: string;
  isActive: boolean;
}

type AccountKind = 'cash' | 'bank' | 'wallet' | 'unknown';

// Mirrors SalePaymentMethods.AccountAcceptsMethod on the server, which has the final say.
function kindOf(account: PaymentAccountOption): AccountKind {
  switch (account.accountType.trim().toUpperCase()) {
    case 'CASHBOX':
    case 'CASH':
      return 'cash';
    case 'BANKACCOUNT':
    case 'BANK':
      return 'bank';
    case 'DIGITALWALLET':
    case 'WALLET':
      return 'wallet';
    default:
      return 'unknown';
  }
}

type PaymentField = keyof BranchPaymentAccountsPayload;

interface FieldConfig {
  field: PaymentField;
  method: string;
  labelKey: string;
  icon: React.ComponentType<{ size?: number; className?: string }>;
  acceptedKinds: AccountKind[];
}

const FIELDS: FieldConfig[] = [
  { field: 'cardAccountId', method: 'CARD', labelKey: 'branches.paymentAccountsCardLabel', icon: CreditCard, acceptedKinds: ['bank'] },
  { field: 'bankTransferAccountId', method: 'BANK_TRANSFER', labelKey: 'branches.paymentAccountsBankTransferLabel', icon: Landmark, acceptedKinds: ['bank'] },
  { field: 'zainCashAccountId', method: 'ZAIN_CASH', labelKey: 'branches.paymentAccountsZainCashLabel', icon: Smartphone, acceptedKinds: ['wallet'] },
  { field: 'qiCardAccountId', method: 'QI_CARD', labelKey: 'branches.paymentAccountsQiCardLabel', icon: Wallet, acceptedKinds: ['bank', 'wallet'] },
];

const NONE = '__none__';

export interface BranchPaymentAccountsDialogProps {
  lang: 'ar' | 'en';
  branch: BranchRecord;
  accounts: PaymentAccountOption[];
  onClose: () => void;
  onSaved: (result: BranchPaymentAccountsResult) => void;
}

export default function BranchPaymentAccountsDialog({
  lang,
  branch,
  accounts,
  onClose,
  onSaved,
}: BranchPaymentAccountsDialogProps) {
  const [draft, setDraft] = useState<BranchPaymentAccountsPayload>({
    cardAccountId: branch.cardAccountId ?? null,
    bankTransferAccountId: branch.bankTransferAccountId ?? null,
    zainCashAccountId: branch.zainCashAccountId ?? null,
    qiCardAccountId: branch.qiCardAccountId ?? null,
  });
  const [isSaving, setIsSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [errorField, setErrorField] = useState<PaymentField | null>(null);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !isSaving) onClose();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [isSaving, onClose]);

  const cashAccount = branch.defaultCashBoxId
    ? accounts.find((a) => a.id === branch.defaultCashBoxId) ?? null
    : null;

  // Accounts that fit the method for this branch: active, this branch or tenant-wide, and a
  // type that fits the method. The server also checks the currency against the company's
  // base currency and rejects a mismatch. The saved account stays listed even if it no
  // longer fits, so the user sees what is stored.
  const eligibleFor = (config: FieldConfig): PaymentAccountOption[] =>
    accounts.filter((a) => {
      if (a.id === draft[config.field]) return true;
      return (
        a.isActive &&
        (a.branchId === null || a.branchId === branch.id) &&
        config.acceptedKinds.includes(kindOf(a))
      );
    });

  async function handleSave() {
    if (isSaving) return;
    setIsSaving(true);
    setError(null);
    setErrorField(null);
    try {
      const saved = await setBranchPaymentAccounts(branch.id, draft);
      toast.success(getTranslation(lang, 'branches.paymentAccountsSavedToast'));
      onSaved(saved);
    } catch (err) {
      setError(formatBranchErrorMessage(err, lang));
      const failedMethod = err instanceof BranchApiError ? err.metadata?.paymentMethod : undefined;
      const failedField = FIELDS.find((f) => f.method === failedMethod)?.field ?? null;
      setErrorField(failedField);
    } finally {
      setIsSaving(false);
    }
  }

  return (
    <ModalBackdropPortal onClose={isSaving ? undefined : onClose}>
      <div
        role="dialog"
        aria-modal="true"
        aria-labelledby="branch-payment-accounts-title"
        className="bg-card border border-border rounded-[22px] shadow-2xl w-full max-w-lg animate-in fade-in zoom-in-95 duration-150"
      >
        <div className="px-5 py-4 border-b border-border flex items-start justify-between gap-3">
          <div className="flex items-start gap-2.5 min-w-0">
            <div className="w-8 h-8 rounded-xl bg-primary/10 text-primary flex items-center justify-center shrink-0">
              <Wallet size={16} />
            </div>
            <div className="min-w-0">
              <h4 id="branch-payment-accounts-title" className="text-sm font-bold text-foreground m-0">
                {getTranslation(lang, 'branches.paymentAccountsTitle')}
              </h4>
              <p className="text-[11px] text-muted-foreground m-0 mt-0.5 truncate" dir="auto">
                {branch.name}
              </p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            disabled={isSaving}
            aria-label={getTranslation(lang, 'branches.paymentAccountsCancelBtn')}
            className="p-1 rounded-lg text-muted-foreground hover:bg-muted disabled:opacity-50"
          >
            <X size={16} />
          </button>
        </div>

        <div className="p-5 space-y-4">
          <p className="text-xs text-muted-foreground m-0 leading-relaxed">
            {getTranslation(lang, 'branches.paymentAccountsSubtitle')}
          </p>

          {error && (
            <div role="alert" className="p-3 rounded-2xl bg-destructive/10 border border-destructive/30 text-destructive text-xs font-semibold flex items-start gap-2">
              <ShieldAlert size={15} className="shrink-0 mt-0.5" />
              <span>{error}</span>
            </div>
          )}

          <div className="rounded-2xl border border-border divide-y divide-border">
            <div className="flex items-center justify-between gap-3 px-3.5 py-3 bg-muted/30 rounded-t-2xl">
              <div className="flex items-center gap-2 min-w-0">
                <Banknote size={15} className="text-muted-foreground shrink-0" />
                <div className="min-w-0">
                  <div className="text-xs font-semibold text-foreground">
                    {getTranslation(lang, 'branches.paymentAccountsCashLabel')}
                  </div>
                  <div className="text-[10.5px] text-muted-foreground">
                    {getTranslation(lang, 'branches.paymentAccountsCashHint')}
                  </div>
                </div>
              </div>
              {cashAccount || branch.defaultCashBoxName ? (
                <span className="text-xs font-semibold text-foreground truncate max-w-[45%]" dir="auto">
                  {cashAccount?.name ?? branch.defaultCashBoxName}
                </span>
              ) : (
                <span className="inline-flex items-center px-2 py-0.5 rounded-full text-[10px] font-bold bg-amber-500/10 text-amber-600 dark:text-amber-400 border border-amber-500/20 shrink-0">
                  {getTranslation(lang, 'branches.paymentAccountsNotConfiguredBadge')}
                </span>
              )}
            </div>

            {FIELDS.map((config) => {
              const Icon = config.icon;
              const options = eligibleFor(config);
              const value = draft[config.field] ?? NONE;
              const inputId = `branch-payment-${config.field}`;
              const hasError = errorField === config.field;
              return (
                <div key={config.field} className="px-3.5 py-3 space-y-1.5">
                  <Label htmlFor={inputId} className="text-xs font-semibold text-foreground flex items-center gap-2 m-0">
                    <Icon size={15} className="text-muted-foreground" />
                    <span>{getTranslation(lang, config.labelKey)}</span>
                  </Label>
                  <Select
                    value={value}
                    disabled={isSaving}
                    onValueChange={(next) => {
                      setDraft((prev) => ({ ...prev, [config.field]: next === NONE ? null : next }));
                      if (hasError) {
                        setError(null);
                        setErrorField(null);
                      }
                    }}
                  >
                    <SelectTrigger
                      id={inputId}
                      className={`h-9 rounded-xl border bg-background text-xs font-medium ${hasError ? 'border-destructive' : 'border-input'}`}
                    >
                      <SelectValue placeholder={getTranslation(lang, 'branches.paymentAccountsNoneOption')} />
                    </SelectTrigger>
                    <SelectContent className="bg-popover text-popover-foreground border-border shadow-xl">
                      <SelectItem value={NONE}>{getTranslation(lang, 'branches.paymentAccountsNoneOption')}</SelectItem>
                      {options.map((acc) => (
                        <SelectItem key={acc.id} value={acc.id}>
                          {`${acc.code} — ${acc.name} (${acc.currency})`}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                  {options.length === 0 && (
                    <p className="text-[10.5px] text-muted-foreground m-0">
                      {getTranslation(lang, 'branches.paymentAccountsNoEligible')}
                    </p>
                  )}
                </div>
              );
            })}
          </div>
        </div>

        <div className="px-5 py-4 border-t border-border flex items-center justify-end gap-2">
          <Button type="button" variant="outline" size="sm" onClick={onClose} disabled={isSaving}>
            {getTranslation(lang, 'branches.paymentAccountsCancelBtn')}
          </Button>
          <Button type="button" size="sm" onClick={() => void handleSave()} disabled={isSaving}>
            {isSaving && <Loader2 size={14} className="animate-spin" />}
            <span>{getTranslation(lang, 'branches.paymentAccountsSaveBtn')}</span>
          </Button>
        </div>
      </div>
    </ModalBackdropPortal>
  );
}
