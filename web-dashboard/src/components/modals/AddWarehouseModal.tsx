import React, { useState, useEffect } from 'react';
import { createPortal } from 'react-dom';
import { 
  Building2, 
  X, 
  Check, 
  MapPin, 
  Layers,
  Phone,
  User,
  ShieldCheck,
  Plus,
  Package,
  Snowflake
} from '@/components/shared/icons';
import { Warehouse, WarehouseStorageType } from '../../types/warehouse';
import { 
  GLOBAL_COUNTRIES, 
  getCountryByCode, 
  getStatesForCountry
} from '../../data/globalLocations';
import { useSettings } from '../../context/settings-context';
import { useBranch } from '../../context/BranchContext';
import { getTranslation } from '../../lib/i18n';
import { fetchNextSequencePreviews } from '../../services/sequenceService';
import { toLatinDigits } from '../../lib/formatters';

export interface AddWarehouseModalProps {
  lang: 'en' | 'ar';
  isOpen: boolean;
  onClose: () => void;
  onAddWarehouse: (data: any) => Promise<boolean | void> | boolean | void;
  initialCountryCode?: string;
  totalWarehousesCount?: number;
}

export default function AddWarehouseModal({
  lang,
  isOpen,
  onClose,
  onAddWarehouse,
  initialCountryCode
}: AddWarehouseModalProps) {
  const localeKey: 'ar' | 'en' = lang === 'en' ? 'en' : 'ar';
  const isAr = localeKey === 'ar';
  const { settings } = useSettings();
  const { branches, activeBranchId, isAllBranchesMode } = useBranch();

  const resolvedCountryCode = initialCountryCode || settings.tenantCountryCode || 'IQ';
  const initialCountry = getCountryByCode(resolvedCountryCode) || GLOBAL_COUNTRIES[0];
  const [countryCode, setCountryCode] = useState<string>(initialCountry.code || 'IQ');
  const defaultStates = getStatesForCountry(countryCode);
  const [state, setState] = useState<string>(defaultStates[0] ? (isAr ? defaultStates[0].nameAr : defaultStates[0].nameEn) : '');
  const [warehousePreviewCode, setWarehousePreviewCode] = useState('WH-AUTO');
  const [linkedBranchIds, setLinkedBranchIds] = useState<string[]>([]);
  const [isSubmitting, setIsSubmitting] = useState(false);

  const [form, setForm] = useState({
    type: 'WAREHOUSE' as const,
    nameAr: '',
    nameEn: '',
    city: defaultStates[0] ? (isAr ? defaultStates[0].nameAr : defaultStates[0].nameEn) : '',
    address: '',
    postalCode: '',
    currency: settings.baseCurrency || initialCountry.currencySymbol || 'IQD',
    timezone: initialCountry.defaultTimezone || 'Asia/Baghdad (UTC+3)',
    storageType: 'Standard' as WarehouseStorageType,
    manager: '',
    phone: '',
    capacity: 15000,
    status: 'active' as 'active' | 'maintenance'
  });

  useEffect(() => {
    if (!isOpen) return;
    setLinkedBranchIds(!isAllBranchesMode && activeBranchId ? [activeBranchId] : []);
    let cancelled = false;
    fetchNextSequencePreviews()
      .then((previews) => {
        if (cancelled) return;
        if (previews.Warehouse) setWarehousePreviewCode(previews.Warehouse);
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [isOpen, activeBranchId, isAllBranchesMode]);

  if (!isOpen) return null;

  const activeAutoCode = warehousePreviewCode;

  const availableStates = getStatesForCountry(countryCode);

  const matchedState = availableStates.find(s => s.nameAr === state || s.nameEn === state || s.code === state);
  const selectedStateValue = matchedState ? (isAr ? matchedState.nameAr : matchedState.nameEn) : state;

  const handleCountryChange = (cCode: string) => {
    setCountryCode(cCode);
    const country = getCountryByCode(cCode);
    const firstState = isAr ? (country.states[0]?.nameAr || '') : (country.states[0]?.nameEn || country.states[0]?.nameAr || '');
    setState(firstState);
    setForm(prev => ({
      ...prev,
      city: firstState,
      currency: country.currency,
      timezone: country.defaultTimezone,
      phone: country.phoneCode + ' '
    }));
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isSubmitting) return;
    if (!form.nameAr.trim()) {
      return;
    }

    const countryObj = getCountryByCode(countryCode);
    const isCold = form.storageType === 'ColdStorage';

    setIsSubmitting(true);
    try {
      const result = await onAddWarehouse({
        type: form.type,
        nameAr: form.nameAr.trim(),
        nameEn: form.nameEn.trim() || form.nameAr.trim(),
        country: countryObj.nameAr,
        countryCode: countryObj.code,
        state: state,
        city: form.city.trim() || state,
        address: form.address.trim(),
        postalCode: form.postalCode.trim(),
        timezone: form.timezone,
        currency: form.currency,
        storageType: form.storageType,
        storageTypeLabelAr: getTranslation('ar', `ui.warehouses.${isCold ? 'storageTypeCold' : 'storageTypeStandard'}`),
        storageTypeLabelEn: getTranslation('en', `ui.warehouses.${isCold ? 'storageTypeCold' : 'storageTypeStandard'}`),
        manager: form.manager.trim() || (isAr ? 'مدير العمليات' : 'Operations Manager'),
        phone: toLatinDigits(form.phone).trim(),
        capacity: Number(form.capacity) || 10000,
        status: form.status,
        linkedBranchIds
      });

      if (result !== false) {
        onClose();
      }
    } finally {
      setIsSubmitting(false);
    }
  };

  return createPortal(
    <div className="modal-backdrop fade-in" onClick={onClose} dir={isAr ? 'rtl' : 'ltr'}>
      <div 
        className="modal-content glass-panel" 
        style={{ maxWidth: '820px', width: '95%', maxHeight: '92vh', display: 'flex', flexDirection: 'column', padding: 0, overflow: 'hidden' }}
        onClick={(e) => e.stopPropagation()}
      >
        {/* Header */}
        <div className="modal-header">
          <div className="modal-header-left" style={{ display: 'flex', alignItems: 'center', gap: '12px' }}>
            <div style={{
              width: '40px',
              height: '40px',
              borderRadius: '10px',
              background: 'var(--primary-light)',
              border: '1px solid var(--primary-border)',
              display: 'flex',
              alignItems: 'center',
              justifyContent: 'center',
              color: 'var(--primary)'
            }}>
              <Plus size={22} />
            </div>
            <div>
              <h3 style={{ margin: 0, fontSize: '1.2rem', fontWeight: 800 }}>
                {isAr ? 'تسجيل مستودع جديد' : 'Register New Warehouse'}
              </h3>
              <small style={{ color: 'var(--muted-foreground)', fontSize: '0.82rem' }}>
                {isAr ? 'إضافة فرع أو مركز لوجستي جديد إلى الشبكة السحابية' : 'Add a new logistics hub to the cloud network'}
              </small>
            </div>
          </div>
          <button 
            type="button" 
            className="icon-circle-btn"
            onClick={onClose}
            title={isAr ? 'إغلاق' : 'Close'}
          >
            <X size={18} />
          </button>
        </div>

        {/* Form Body */}
        <form onSubmit={handleSubmit} style={{ display: 'flex', flexDirection: 'column', flex: 1, overflow: 'hidden' }}>
          <div className="goods-modal-scroll-body" style={{ padding: '18px 24px', display: 'flex', flexDirection: 'column', gap: '16px' }}>
            
            {/* SECTION 1: IDENTITY & MANAGEMENT */}
            <div className="goods-form-section">
              <div className="goods-section-header">
                <Building2 size={16} />
                <span>{isAr ? '1. هوية المستودع والمسؤول' : '1. Hub Identity & Management'}</span>
              </div>
              <div className="form-grid-2">
                <div className="goods-input-group">
                  <label>{isAr ? 'اسم المستودع *' : 'Warehouse Name *'}</label>
                  <input
                    type="text"
                    required
                    className="goods-text-input"
                    value={form.nameAr}
                    onChange={(e) => setForm({ ...form, nameAr: e.target.value })}
                    placeholder={isAr ? 'مثال: المستودع اللوجستي الرئيسي' : 'e.g. Central Logistics Hub'}
                    dir="auto"
                  />
                </div>
                <div className="goods-input-group">
                  <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: '4px' }}>
                    <label style={{ margin: 0 }}>{getTranslation(localeKey, 'common.autoCode.warehouseCodeLabel')}</label>
                    <span className="text-[11px] font-bold bg-sky-500/10 text-sky-700 dark:text-sky-300 border border-sky-500/25 rounded px-2 py-0.5">
                      {getTranslation(localeKey, 'branches.realWarehouseBadge')}
                    </span>
                  </div>
                  <input
                    type="text"
                    readOnly
                    dir="ltr"
                    value={getTranslation(localeKey, 'common.autoCode.badgeFormat').replace('{code}', activeAutoCode)}
                    className="goods-text-input font-semibold bg-muted/50 cursor-default tabular-nums"
                  />
                </div>
              </div>

              <div className="form-grid-3" style={{ marginTop: '10px' }}>
                <div className="goods-input-group">
                  <label style={{ display: 'flex', alignItems: 'center', gap: '4px' }}>
                    <User size={13} />
                    <span>{isAr ? 'مدير / مسؤول المستودع' : 'Warehouse Manager'}</span>
                  </label>
                  <input
                    type="text"
                    className="goods-text-input"
                    value={form.manager}
                    onChange={(e) => setForm({ ...form, manager: e.target.value })}
                    placeholder={isAr ? 'اسم المشرف المسؤول' : 'Supervisor name'}
                    dir="auto"
                  />
                </div>
                <div className="goods-input-group">
                  <label style={{ display: 'flex', alignItems: 'center', gap: '4px' }}>
                    <Phone size={13} />
                    <span>{isAr ? 'رقم هاتف المستودع' : 'Contact Phone'}</span>
                  </label>
                  <input
                    type="text"
                    className="goods-text-input"
                    value={form.phone}
                    onChange={(e) => setForm({ ...form, phone: e.target.value })}
                    placeholder={isAr ? 'رقم هاتف المستودع...' : '+1 (555) 000-0000'}
                    dir="ltr"
                  />
                </div>
                <div className="goods-input-group">
                  <label style={{ display: 'flex', alignItems: 'center', gap: '4px' }}>
                    <ShieldCheck size={13} />
                    <span>{isAr ? 'حالة التشغيل' : 'Operational Status'}</span>
                  </label>
                  <select
                    className="goods-select-input"
                    value={form.status}
                    onChange={(e) => setForm({ ...form, status: e.target.value as 'active' | 'maintenance' })}
                  >
                    <option value="active">{isAr ? 'نشط ويعمل' : 'Active'}</option>
                    <option value="maintenance">{isAr ? 'تحت الصيانة والتجهيز' : 'Maintenance'}</option>
                  </select>
                </div>
              </div>
            </div>

            {/* SECTION 2: GEOGRAPHY & LOCATION */}
            <div className="goods-form-section">
              <div className="goods-section-header">
                <MapPin size={16} />
                <span>{isAr ? '2. الموقع الجغرافي والعنوان' : '2. Geographic Location'}</span>
              </div>
              <div className="form-grid-3">
                <div className="goods-input-group">
                  <label>{isAr ? 'الدولة (Country) *' : 'Country *'}</label>
                  <select
                    className="goods-select-input"
                    value={countryCode}
                    onChange={(e) => handleCountryChange(e.target.value)}
                  >
                    {GLOBAL_COUNTRIES.map(c => (
                      <option key={c.code} value={c.code}>
                        {isAr ? c.nameAr : c.nameEn} ({c.code})
                      </option>
                    ))}
                  </select>
                </div>

                <div className="goods-input-group">
                  <label>{isAr ? 'المحافظة / الولاية *' : 'State / Province *'}</label>
                  <select
                    className="goods-select-input"
                    value={selectedStateValue}
                    onChange={(e) => {
                      const selected = e.target.value;
                      setState(selected);
                      const matched = availableStates.find(s => s.nameAr === selected || s.nameEn === selected);
                      const cityName = matched ? (isAr ? matched.nameAr : matched.nameEn) : selected;
                      setForm(prev => ({ ...prev, city: cityName }));
                    }}
                  >
                    {availableStates.map(s => (
                      <option key={s.code} value={isAr ? s.nameAr : s.nameEn}>
                        {isAr ? s.nameAr : s.nameEn}
                      </option>
                    ))}
                  </select>
                </div>

                <div className="goods-input-group">
                  <label>{isAr ? 'المدينة / المنطقة' : 'City / District'}</label>
                  <input
                    type="text"
                    className="goods-text-input"
                    value={form.city}
                    onChange={(e) => setForm({ ...form, city: e.target.value })}
                    placeholder={isAr ? 'اكتب اسم المنطقة أو الحي...' : 'Enter district or area name...'}
                    dir="auto"
                  />
                </div>
              </div>

              <div className="form-grid-2" style={{ marginTop: '10px' }}>
                <div className="goods-input-group">
                  <label>{isAr ? 'العنوان التفصيلي / الشارع والمجمع' : 'Street Address'}</label>
                  <input
                    type="text"
                    className="goods-text-input"
                    value={form.address}
                    onChange={(e) => setForm({ ...form, address: e.target.value })}
                    placeholder={isAr ? 'المنطقة الصناعية، قرب الخط الدولي...' : 'Industrial area...'}
                    dir="auto"
                  />
                </div>
                <div className="goods-input-group">
                  <label>{isAr ? 'الرمز البريدي (Postal / ZIP)' : 'Postal Code'}</label>
                  <input
                    type="text"
                    className="goods-text-input"
                    value={form.postalCode}
                    onChange={(e) => setForm({ ...form, postalCode: e.target.value })}
                    placeholder="10001"
                    dir="ltr"
                  />
                </div>
              </div>
            </div>

            {/* SECTION 3: STORAGE CAPACITY & TYPE */}
            <div className="goods-form-section">
              <div className="goods-section-header">
                <Layers size={16} />
                <span>{getTranslation(lang, 'ui.warehouses.storageTypeSectionTitle')}</span>
              </div>
              <div className="form-grid-2">
                <div className="goods-input-group">
                  <label>{getTranslation(lang, 'ui.warehouses.storageTypeFieldLabel')}</label>
                  <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                    <button
                      type="button"
                      onClick={() => setForm({ ...form, storageType: 'Standard' })}
                      style={{
                        height: '40px',
                        padding: '0 12px',
                        borderRadius: '8px',
                        border: form.storageType === 'Standard' ? '2px solid var(--primary)' : '1px solid var(--border)',
                        background: form.storageType === 'Standard' ? 'var(--primary-light)' : 'var(--card)',
                        color: form.storageType === 'Standard' ? 'var(--primary)' : 'var(--foreground)',
                        fontSize: '0.82rem',
                        fontWeight: 700,
                        display: 'flex',
                        alignItems: 'center',
                        justifyContent: 'center',
                        gap: '6px',
                        cursor: 'pointer'
                      }}
                    >
                      <Package size={15} />
                      <span>{getTranslation(lang, 'ui.warehouses.storageTypeStandard')}</span>
                    </button>
                    <button
                      type="button"
                      onClick={() => setForm({ ...form, storageType: 'ColdStorage' })}
                      style={{
                        height: '40px',
                        padding: '0 12px',
                        borderRadius: '8px',
                        border: form.storageType === 'ColdStorage' ? '2px solid #06b6d4' : '1px solid var(--border)',
                        background: form.storageType === 'ColdStorage' ? 'rgba(6, 182, 212, 0.12)' : 'var(--card)',
                        color: form.storageType === 'ColdStorage' ? '#0891b2' : 'var(--foreground)',
                        fontSize: '0.82rem',
                        fontWeight: 700,
                        display: 'flex',
                        alignItems: 'center',
                        justifyContent: 'center',
                        gap: '6px',
                        cursor: 'pointer'
                      }}
                    >
                      <Snowflake size={15} />
                      <span>{getTranslation(lang, 'ui.warehouses.storageTypeCold')}</span>
                    </button>
                  </div>
                </div>
                <div className="goods-input-group">
                  <label>{isAr ? 'السعة الكلية التقديرية (م³)' : 'Total Capacity (m³)'}</label>
                  <input
                    type="number"
                    min="100"
                    step="100"
                    className="goods-text-input"
                    value={form.capacity}
                    onChange={(e) => setForm({ ...form, capacity: Number(e.target.value) })}
                    placeholder="15000"
                    dir="ltr"
                  />
                </div>
              </div>
            </div>

            {branches.length > 0 && (
              <div className="goods-form-section">
                <div className="goods-section-header">
                  <Building2 size={16} />
                  <span>{getTranslation(localeKey, 'branches.linkedBranchesCheckLabel')}</span>
                </div>
                <div className="flex flex-wrap gap-2 pt-1">
                  {branches.map((b) => {
                    const checked = linkedBranchIds.includes(b.id);
                    return (
                      <label
                        key={b.id}
                        className={`inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg border text-xs font-semibold cursor-pointer transition-colors ${
                          checked
                            ? 'bg-primary/10 border-primary/40 text-primary'
                            : 'bg-background border-border text-foreground hover:bg-muted/40'
                        }`}
                      >
                        <input
                          type="checkbox"
                          checked={checked}
                          onChange={() =>
                            setLinkedBranchIds((prev) =>
                              prev.includes(b.id) ? prev.filter((id) => id !== b.id) : [...prev, b.id]
                            )
                          }
                          className="rounded border-border"
                        />
                        <span dir="ltr" className="font-mono text-[10px] opacity-80">{b.code}</span>
                        <span>{b.name}</span>
                      </label>
                    );
                  })}
                </div>
              </div>
            )}

          </div>

          {/* Footer Actions */}
          <div className="modal-actions" style={{
            padding: '14px 24px',
            borderTop: '1px solid var(--border)',
            background: 'var(--muted)',
            display: 'flex',
            justifyContent: 'flex-end',
            gap: '10px'
          }}>
            <button
              type="button"
              className="btn-modal-cancel"
              onClick={onClose}
            >
              {isAr ? 'إلغاء' : 'Cancel'}
            </button>
            <button
              type="submit"
              disabled={isSubmitting}
              className="btn-modal-submit disabled:opacity-60"
            >
              <Check size={16} />
              <span>{isSubmitting ? getTranslation(localeKey, 'common.saving') : (isAr ? 'تسجيل المستودع الآن' : 'Save Warehouse')}</span>
            </button>
          </div>
        </form>
      </div>
    </div>,
    document.body
  );
}
