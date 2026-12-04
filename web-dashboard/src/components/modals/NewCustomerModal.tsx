"use client";

import React, { useState, useEffect } from 'react';
import { toast } from 'sonner';
import { getTranslation } from '../../lib/i18n';
import { getStoredJwtToken, getTenantAuthHeaders } from '../../lib/api-client';
import { fetchNextSequencePreviews } from '../../services/sequenceService';
import { toLatinDigits } from '../../lib/formatters';
import { 
  X, 
  UserPlus, 
  CheckCircle2, 
  AlertTriangle, 
  User, 
  Phone, 
  MapPin, 
  CreditCard, 
  Award, 
  Hash, 
  FileText 
} from '@/components/shared/icons';
import { DialogPortal, DialogOverlay, DialogContent } from '../ui/dialog';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { Label } from '../ui/label';
import { useSettings } from '../../context/settings-context';
import { normalizeLoyaltyPhone } from '../../services/storageService';

export interface CustomerData {
  id: string;
  code: string;
  name: string;
  phone: string;
  city: string;
  creditLimit: number;
  currentBalance: number;
  loyaltyTier: 'BRONZE' | 'SILVER' | 'GOLD' | 'PLATINUM';
  loyaltyPoints: number;
  loyaltyMemberCode?: string;
  loyaltyCardToken?: string;
  normalizedPhone?: string;
}

interface NewCustomerModalProps {
  isOpen: boolean;
  onClose: () => void;
  lang?: 'en' | 'ar';
  onSubmit: (customer: CustomerData) => void;
  onOpenExistingCustomer?: (customer: CustomerData) => void;
}

export default function NewCustomerModal({
  isOpen,
  onClose,
  lang = 'ar',
  onSubmit,
  onOpenExistingCustomer
}: NewCustomerModalProps) {
  const localeKey: 'ar' | 'en' = lang === 'en' ? 'en' : 'ar';
  const isAr = localeKey === 'ar';
  const { financialSettings } = useSettings();
  const effectiveCurrencySymbol = financialSettings.baseCurrency.symbol;

  const [autoCustomerCode, setAutoCustomerCode] = useState('CUS-1001');
  const [autoLoyaltyCode, setAutoLoyaltyCode] = useState('LOY-1001');
  const [name, setName] = useState('');
  const [phone, setPhone] = useState('');
  const [city, setCity] = useState('');
  const [creditLimit, setCreditLimit] = useState<number>(0);
  const [currentBalance, setCurrentBalance] = useState<number>(0);
  const [loyaltyTier, setLoyaltyTier] = useState<'BRONZE' | 'SILVER' | 'GOLD' | 'PLATINUM'>('BRONZE');
  const [notes, setNotes] = useState('');
  const [formError, setFormError] = useState('');
  const [duplicateCustomer, setDuplicateCustomer] = useState<CustomerData | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);

  useEffect(() => {
    if (!isOpen) return;
    let cancelled = false;
    setFormError('');
    setDuplicateCustomer(null);
    fetchNextSequencePreviews()
      .then((previews) => {
        if (cancelled) return;
        if (previews.Customer) setAutoCustomerCode(previews.Customer);
        if (previews.LoyaltyCard) setAutoLoyaltyCode(previews.LoyaltyCard);
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [isOpen]);

  if (!isOpen) return null;

  const mapServerCustomer = (raw: any): CustomerData => {
    const pts = Number(raw?.loyaltyPointsBalance ?? 0) || 0;
    return {
      id: String(raw?.id || ''),
      code: toLatinDigits(String(raw?.code || '')),
      name: String(raw?.name || ''),
      phone: String(raw?.phone || ''),
      normalizedPhone: String(raw?.normalizedPhone || ''),
      city: city.trim(),
      creditLimit: Number(raw?.creditLimit ?? 0) || 0,
      currentBalance: Number(raw?.currentBalance ?? 0) || 0,
      loyaltyTier: pts >= 5000 ? 'PLATINUM' : pts >= 2000 ? 'GOLD' : pts >= 500 ? 'SILVER' : 'BRONZE',
      loyaltyPoints: pts,
      loyaltyMemberCode: toLatinDigits(String(raw?.loyaltyMemberCode || '')),
      loyaltyCardToken: String(raw?.loyaltyCardToken || '')
    };
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isSubmitting) return;
    setFormError('');
    setDuplicateCustomer(null);

    if (!name.trim()) {
      setFormError(getTranslation(localeKey, 'errors.ERR.COMMON.ERR_CUSTOMER_NAME_REQUIRED'));
      return;
    }

    const trimmedPhone = toLatinDigits(phone).trim();
    setIsSubmitting(true);

    try {
      const token = getStoredJwtToken();
      const res = await fetch('/api/customers', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          ...(token ? { Authorization: `Bearer ${token}` } : getTenantAuthHeaders())
        },
        body: JSON.stringify({
          name: name.trim(),
          phone: trimmedPhone || null,
          creditLimit: Math.max(0, Number(creditLimit) || 0),
          loyaltyPointsBalance: 0
        })
      });

      const body = await res.json().catch(() => null);
      if (!res.ok || !body?.id) {
        const domain = body?.domain || 'COMMON';
        const code = body?.errorCode || 'ERR_UNKNOWN';
        const msg = getTranslation(
          localeKey,
          `errors.ERR.${domain}.${code}`,
          getTranslation(localeKey, `errors.${code}`, getTranslation(localeKey, 'errors.ERR.COMMON.ERR_UNKNOWN'))
        );
        if (body?.existingCustomer?.id) {
          setDuplicateCustomer(mapServerCustomer(body.existingCustomer));
        }
        setFormError(msg);
        toast.error(msg);
        return;
      }

      const newCustomer: CustomerData = {
        id: String(body.id),
        code: toLatinDigits(String(body.code || autoCustomerCode)),
        name: String(body.name || name.trim()),
        phone: String(body.phone || trimmedPhone),
        normalizedPhone: String(body.normalizedPhone || (trimmedPhone ? normalizeLoyaltyPhone(trimmedPhone) : '')),
        city: city.trim(),
        creditLimit: Number(body.creditLimit ?? creditLimit) || 0,
        currentBalance: Number(body.currentBalance ?? currentBalance) || 0,
        loyaltyTier,
        loyaltyPoints: Number(body.loyaltyPointsBalance ?? 0) || 0,
        loyaltyMemberCode: toLatinDigits(String(body.loyaltyMemberCode || autoLoyaltyCode)),
        loyaltyCardToken: String(body.loyaltyCardToken || '')
      };

      onSubmit(newCustomer);
    } catch {
      const netMsg = getTranslation(localeKey, 'errors.ERR.COMMON.ERR_NETWORK');
      setFormError(netMsg);
      toast.error(netMsg);
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <DialogPortal>
      <DialogOverlay onClick={onClose} />
      <DialogContent
        className="w-full max-w-4xl bg-card border border-border/80 shadow-2xl rounded-2xl p-0 text-foreground overflow-hidden flex flex-col my-auto"
        style={{
          maxWidth: '860px',
          width: '95%',
          maxHeight: '92vh',
          padding: 0,
          borderRadius: '1rem',
          backgroundColor: 'var(--card)',
          color: 'var(--foreground)',
          boxShadow: '0 25px 50px -12px rgba(0, 0, 0, 0.45)'
        }}
        dir={isAr ? 'rtl' : 'ltr'}
      >
        {/* Modal Header */}
        <div className="flex items-center justify-between px-6 py-3.5 border-b border-border bg-muted/40 shrink-0">
          <div className="flex items-center gap-3">
            <div className="w-10 h-10 rounded-xl bg-primary/10 text-primary flex items-center justify-center border border-primary/20 shadow-xs shrink-0">
              <UserPlus className="w-5 h-5" />
            </div>
            <div>
              <div className="flex items-center gap-2">
                <h3 className="text-base font-bold text-foreground m-0 leading-tight">
                  {isAr ? 'فتح حساب عميل جديد' : 'Register New Customer Account'}
                </h3>
                <span dir="ltr" className="inline-flex items-center px-2 py-0.5 rounded text-[10px] font-bold bg-primary/10 text-primary border border-primary/20 tabular-nums">
                  {getTranslation(localeKey, 'common.autoCode.badgeFormat').replace('{code}', autoCustomerCode)}
                </span>
              </div>
              <p className="text-xs text-muted-foreground m-0 mt-0.5 leading-normal">
                {isAr
                  ? 'تسجيل بيانات العميل، سقف الائتمان، وفئة برنامج الولاء التجاري'
                  : 'Enroll customer profile, assign credit ceiling, and set loyalty tier'}
              </p>
            </div>
          </div>

          <Button
            type="button"
            variant="ghost"
            size="icon"
            onClick={onClose}
            className="w-8 h-8 rounded-lg text-muted-foreground hover:text-foreground hover:bg-muted"
            title={isAr ? 'إغلاق' : 'Close'}
          >
            <X className="w-4 h-4" />
          </Button>
        </div>

        {/* Wide Two-Column Form Body (Zero Vertical Scroll on Desktop) */}
        <form onSubmit={handleSubmit} autoComplete="off" className="flex flex-col flex-1 overflow-hidden" data-form-type="other">
          {/* Hidden decoy to absorb browser autofill */}
          <input type="text" style={{ position: 'absolute', opacity: 0, height: 0, width: 0, pointerEvents: 'none' }} tabIndex={-1} aria-hidden="true" autoComplete="new-password" />
          <div className="p-5 overflow-y-auto max-h-[calc(92vh-125px)] space-y-3.5">
            {/* Error Banner with Duplicate Customer Quick Action */}
            {formError && (
              <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-2.5 p-3 rounded-xl bg-destructive/10 border border-destructive/20 text-destructive text-xs font-medium">
                <div className="flex items-start gap-2">
                  <AlertTriangle className="w-4 h-4 shrink-0 mt-0.5" />
                  <div className="space-y-0.5">
                    <div className="font-bold">{formError}</div>
                    {duplicateCustomer && (
                      <div className="text-[11px] text-foreground/80 flex items-center gap-1.5 flex-wrap">
                        <span className="font-semibold">{duplicateCustomer.name}</span>
                        {duplicateCustomer.code && (
                          <span dir="ltr" className="px-1.5 py-0.5 rounded bg-muted text-foreground font-mono text-[10px]">
                            {duplicateCustomer.code}
                          </span>
                        )}
                        {duplicateCustomer.phone && (
                          <span dir="ltr" className="text-muted-foreground font-mono">
                            {duplicateCustomer.phone}
                          </span>
                        )}
                      </div>
                    )}
                  </div>
                </div>
                {duplicateCustomer && onOpenExistingCustomer && (
                  <Button
                    type="button"
                    size="sm"
                    variant="outline"
                    onClick={() => onOpenExistingCustomer(duplicateCustomer)}
                    className="h-8 px-3 text-xs font-bold border-primary/40 text-primary bg-background hover:bg-primary/10 shrink-0"
                  >
                    {getTranslation(localeKey, 'customers.openExistingProfileBtn')}
                  </Button>
                )}
              </div>
            )}

            <div className="grid grid-cols-1 lg:grid-cols-2 gap-4 items-start">
              {/* Column 1: Personal & Contact Information */}
              <div className="space-y-3.5">
                <div className="rounded-xl border border-border/80 bg-card p-3.5 space-y-3 shadow-2xs">
                  <div className="flex items-center gap-2 text-xs font-bold text-foreground/90 pb-1 border-b border-border/50">
                    <User className="w-3.5 h-3.5 text-primary" />
                    <span>{isAr ? 'البيانات الشخصية وجهات الاتصال' : 'Customer Identity & Contact'}</span>
                  </div>

                  <div className="space-y-2.5">
                    {/* Customer Name */}
                    <div className="space-y-1">
                      <span className="text-[11px] font-semibold text-foreground/80 block">
                        {isAr ? 'اسم العميل أو المنشأة' : 'Customer / Company Name'} *
                      </span>
                      <div className="relative">
                        <Input
                          name="crm_entity_title_key"
                          value={name}
                          onChange={(e) => setName(e.target.value)}
                          required
                          readOnly
                          onFocus={(e) => e.target.removeAttribute('readonly')}
                          autoComplete="one-time-code"
                          data-lpignore="true"
                          data-1p-ignore="true"
                          data-form-type="other"
                          placeholder={isAr ? 'مثال: شركة النور للتجارة أو اسم العميل' : 'e.g. Acme Corp or John Doe'}
                          className="h-9 bg-background border-border/80 px-2.5 text-xs"
                        />
                        <User className="w-3.5 h-3.5 absolute end-2.5 top-2.5 text-muted-foreground pointer-events-none" />
                      </div>
                    </div>

                    {/* Phone Number */}
                    <div className="space-y-1">
                      <span className="text-[11px] font-semibold text-foreground/80 flex items-center justify-between">
                        <span>{isAr ? 'رقم الهاتف' : 'Phone Number'}</span>
                        <span className="text-[10px] font-normal text-muted-foreground">
                          {getTranslation(localeKey, 'customers.phoneOptionalHint')}
                        </span>
                      </span>
                      <div className="relative">
                        <Input
                          name="crm_dispatch_contact_seq"
                          value={phone}
                          onChange={(e) => setPhone(e.target.value)}
                          readOnly
                          onFocus={(e) => e.target.removeAttribute('readonly')}
                          autoComplete="one-time-code"
                          data-lpignore="true"
                          data-1p-ignore="true"
                          data-form-type="other"
                          placeholder={isAr ? 'رقم الهاتف مع رمز الدولة...' : '+1 (555) 000-0000'}
                          className="font-mono h-9 bg-background border-border/80 px-2.5 text-xs"
                          dir="ltr"
                        />
                        <Phone className="w-3.5 h-3.5 absolute end-2.5 top-2.5 text-muted-foreground pointer-events-none" />
                      </div>
                    </div>

                    {/* City / Location */}
                    <div className="space-y-1">
                      <span className="text-[11px] font-semibold text-foreground/80 block">
                        {isAr ? 'المدينة / العنوان التجاري' : 'City / Street Address'}
                      </span>
                      <div className="relative">
                        <Input
                          name="crm_geozone_locality"
                          value={city}
                          onChange={(e) => setCity(e.target.value)}
                          readOnly
                          onFocus={(e) => e.target.removeAttribute('readonly')}
                          autoComplete="one-time-code"
                          data-lpignore="true"
                          data-1p-ignore="true"
                          data-form-type="other"
                          placeholder={isAr ? 'المدينة، اسم الشارع، المبنى...' : 'e.g. London, Oxford St or City, Area...'}
                          className="h-9 bg-background border-border/80 px-2.5 text-xs"
                        />
                        <MapPin className="w-3.5 h-3.5 absolute end-2.5 top-2.5 text-muted-foreground pointer-events-none" />
                      </div>
                    </div>
                  </div>
                </div>

                {/* Additional Notes */}
                <div className="rounded-xl border border-border/80 bg-card p-3.5 space-y-1.5 shadow-2xs">
                  <span className="text-[11px] font-semibold text-foreground/80 flex items-center gap-1.5 pb-1 border-b border-border/50">
                    <FileText className="w-3.5 h-3.5 text-primary" />
                    <span>{isAr ? 'ملاحظات وسجل العميل' : 'Commercial Notes & Preferences'}</span>
                  </span>
                  <textarea
                    rows={2}
                    value={notes}
                    onChange={(e) => setNotes(e.target.value)}
                    autoComplete="new-password"
                    spellCheck={false}
                    data-lpignore="true"
                    data-1p-ignore="true"
                    placeholder={isAr ? 'شروط خاصة، أوقات التسليم، أو أي ملاحظات ائتمانية...' : 'Special instructions, billing terms, delivery preferences...'}
                    className="w-full rounded-lg border border-border/80 bg-background px-3 py-2 text-xs font-medium text-foreground placeholder:text-muted-foreground focus:outline-none focus:border-primary focus:ring-1 focus:ring-primary transition-colors resize-none shadow-xs h-[54px]"
                  />
                </div>
              </div>

              {/* Column 2: Financial Terms & Loyalty */}
              <div className="space-y-3.5">
                <div className="rounded-xl border border-border/80 bg-card p-3.5 space-y-3 shadow-2xs">
                  <div className="flex items-center gap-2 text-xs font-bold text-foreground/90 pb-1 border-b border-border/50">
                    <CreditCard className="w-3.5 h-3.5 text-primary" />
                    <span>{isAr ? 'السقف المالي والائتمان' : 'Financial Limits & Balance'}</span>
                  </div>

                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                    {/* Auto-Generated Customer & Loyalty Code (Read-Only) */}
                    <div className="space-y-1 sm:col-span-2">
                      <span className="text-[11px] font-semibold text-foreground/80 flex items-center justify-between">
                        <span>{getTranslation(localeKey, 'common.autoCode.customerCodeLabel')}</span>
                        <span className="text-[10px] text-primary font-semibold">
                          {getTranslation(localeKey, 'common.autoCode.systemGenerated')}
                        </span>
                      </span>
                      <div className="relative">
                        <Input
                          value={getTranslation(localeKey, 'common.autoCode.badgeFormat').replace('{code}', autoCustomerCode)}
                          readOnly
                          dir="ltr"
                          className="font-semibold tracking-wider h-9 bg-muted/40 border-border/80 text-foreground px-2.5 text-xs cursor-default tabular-nums"
                        />
                        <Hash className="w-3.5 h-3.5 absolute end-2.5 top-2.5 text-muted-foreground pointer-events-none" />
                      </div>
                      <div className="text-[10px] text-muted-foreground flex items-center justify-between pt-0.5">
                        <span>{getTranslation(localeKey, 'common.autoCode.loyaltyCodeLabel')}</span>
                        <span dir="ltr" className="font-semibold text-foreground tabular-nums">{autoLoyaltyCode}</span>
                      </div>
                    </div>

                    {/* Credit Limit */}
                    <div className="space-y-1">
                      <span className="text-[11px] font-semibold text-foreground/80 flex items-center justify-between">
                        <span>{isAr ? 'سقف الائتمان' : 'Credit Limit'}</span>
                        <span className="text-[10px] text-primary font-bold">
                          {effectiveCurrencySymbol}
                        </span>
                      </span>
                      <div className="relative">
                        <Input
                          type="number"
                          min="0"
                          step="any"
                          autoComplete="new-password"
                          value={creditLimit || ''}
                          onChange={(e) => setCreditLimit(parseFloat(e.target.value) || 0)}
                          placeholder="0"
                          className="font-mono font-bold text-xs h-9 bg-background border-border/80 text-foreground px-2.5"
                        />
                        <span className="absolute end-2.5 top-2 text-[11px] font-bold text-muted-foreground pointer-events-none">
                          {effectiveCurrencySymbol}
                        </span>
                      </div>
                    </div>

                    {/* Opening Balance / Debt */}
                    <div className="space-y-1">
                      <span className="text-[11px] font-semibold text-foreground/80 flex items-center justify-between">
                        <span>{isAr ? 'الرصيد الافتتاحي (الدين)' : 'Opening Debt'}</span>
                        <span className="text-[10px] text-primary font-bold">
                          {effectiveCurrencySymbol}
                        </span>
                      </span>
                      <div className="relative">
                        <Input
                          type="number"
                          min="0"
                          step="any"
                          autoComplete="new-password"
                          value={currentBalance || ''}
                          onChange={(e) => setCurrentBalance(parseFloat(e.target.value) || 0)}
                          placeholder="0"
                          className="font-mono font-bold text-xs h-9 bg-background border-border/80 text-foreground px-2.5"
                        />
                        <span className="absolute end-2.5 top-2 text-[11px] font-bold text-muted-foreground pointer-events-none">
                          {effectiveCurrencySymbol}
                        </span>
                      </div>
                    </div>
                  </div>
                </div>

                {/* Loyalty Tier Selection */}
                <div className="rounded-xl border border-border/80 bg-card p-3.5 space-y-2 shadow-2xs">
                  <div className="flex items-center justify-between text-xs font-bold text-foreground/90 pb-1 border-b border-border/50">
                    <div className="flex items-center gap-1.5">
                      <Award className="w-3.5 h-3.5 text-primary" />
                      <span>{isAr ? 'فئة برنامج الولاء' : 'Loyalty Program Tier'}</span>
                    </div>
                  </div>

                  <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 pt-1">
                    {[
                      { id: 'BRONZE', labelAr: 'برونزي', labelEn: 'Bronze' },
                      { id: 'SILVER', labelAr: 'فضي', labelEn: 'Silver' },
                      { id: 'GOLD', labelAr: 'ذهبي', labelEn: 'Gold' },
                      { id: 'PLATINUM', labelAr: 'بلاتيني', labelEn: 'Platinum' }
                    ].map(tier => (
                      <button
                        key={tier.id}
                        type="button"
                        onClick={() => setLoyaltyTier(tier.id as any)}
                        className={`h-9 rounded-lg border-2 text-xs font-bold transition-all cursor-pointer flex items-center justify-center ${
                          loyaltyTier === tier.id
                            ? 'border-primary bg-primary/10 text-primary shadow-2xs'
                            : 'border-border/80 hover:border-border hover:bg-muted/30 text-muted-foreground'
                        }`}
                      >
                        {isAr ? tier.labelAr : tier.labelEn}
                      </button>
                    ))}
                  </div>
                </div>
              </div>
            </div>
          </div>

          {/* Modal Action Footer */}
          <div className="flex items-center justify-end gap-3 px-6 py-3.5 border-t border-border bg-muted/30 shrink-0">
            <Button
              type="button"
              variant="outline"
              onClick={onClose}
              className="h-9 px-4 text-xs font-semibold"
            >
              {isAr ? 'إلغاء' : 'Cancel'}
            </Button>

            <Button
              type="submit"
              disabled={isSubmitting}
              className="h-9 px-5 text-xs font-bold bg-primary hover:bg-primary/90 text-primary-foreground shadow-sm flex items-center gap-2 disabled:opacity-60"
            >
              <CheckCircle2 className="w-4 h-4" />
              <span>{isSubmitting ? getTranslation(localeKey, 'common.saving') : (isAr ? 'حفظ وتثبيت العميل' : 'Save Customer')}</span>
            </Button>
          </div>
        </form>
      </DialogContent>
    </DialogPortal>
  );
}

