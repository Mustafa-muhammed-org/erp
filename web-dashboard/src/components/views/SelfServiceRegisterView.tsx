import React, { useState, useEffect } from 'react';
import { 
  Building2, 
  User, 
  Lock, 
  Eye, 
  EyeOff, 
  KeyRound, 
  Sparkles, 
  CheckCircle2, 
  AlertCircle, 
  ArrowLeft, 
  ArrowRight,
  ShieldCheck, 
  Boxes, 
  Globe2, 
  Phone, 
  Mail, 
  Layers, 
  Receipt, 
  ChevronRight,
  RefreshCw,
  Loader2
} from '@/components/shared/icons';
import { checkSlugAvailabilityApi, registerSelfServiceTenant, SelfServiceRegisterInput } from '../../services/tenantService';
import { UserProfile, UserAccount, PermissionKey } from '../../types/rbac';
import { PRICING_TIERS, PlanTierId } from '../../lib/pricing-tiers';
import { saveStoredJwtToken } from '../../lib/api-client';
import { getRoleDefaultNav } from '../../auth/login-handler';
import { getTranslation } from '../../lib/i18n';
import OtpVerificationPanel from '../auth/OtpVerificationPanel';
import { toLatinDigits } from '../../lib/formatters';
import {
  isValidPracticalUsername,
  normalizePracticalPassword,
  normalizePracticalUsername,
  PRACTICAL_MIN_PASSWORD_LENGTH,
  resolveAuthErrorMessage
} from '../../lib/authValidation';
import { toast } from 'sonner';

interface SelfServiceRegisterViewProps {
  initialConfig?: {
    plan?: PlanTierId;
    warehouses?: number;
    users?: number;
    wms?: boolean;
    pos?: boolean;
    cycle?: 'monthly' | 'yearly';
    currency?: string;
  };
  onNavigateToPricing: () => void;
  onNavigateToLogin: () => void;
  onNavigateToHome?: () => void;
  onRegisterSuccess: (profile: UserProfile, account: UserAccount) => void;
}

const COUNTRIES = [
  { code: 'IQ', nameAr: 'العراق (IQ)', defaultCurrency: 'IQD', flag: '🇮🇶' },
  { code: 'SA', nameAr: 'المملكة العربية السعودية (SA)', defaultCurrency: 'SAR', flag: '🇸🇦' },
  { code: 'AE', nameAr: 'الإمارات العربية المتحدة (AE)', defaultCurrency: 'AED', flag: '🇦🇪' },
  { code: 'Global', nameAr: 'عالمي / دول أخرى (Global)', defaultCurrency: 'USD', flag: '' }
];

const CURRENCIES = [
  { code: 'IQD', nameAr: 'دينار عراقي (IQD)', symbol: 'د.ع' },
  { code: 'USD', nameAr: 'دولار أمريكي (USD)', symbol: '$' },
  { code: 'SAR', nameAr: 'ريال سعودي (SAR)', symbol: 'ر.س' },
  { code: 'AED', nameAr: 'درهم إماراتي (AED)', symbol: 'د.إ' }
];

// Helper to transliterate/clean Arabic names into an English slug
function suggestSlugFromCompanyName(name: string): string {
  if (!name.trim()) return '';
  
  // Clean prefixes like شركة، مؤسسة، متجر
  let cleaned = name
    .replace(/^(شركة|مؤسسة|متجر|مجموعة|معرض|محلات|مكتب)\s+/gi, '')
    .trim();

  // Arabic to Latin transliteration dictionary for common words/characters
  const arabicToLatinMap: Record<string, string> = {
    'ا': 'a', 'أ': 'a', 'إ': 'e', 'آ': 'a',
    'ب': 'b', 'ت': 't', 'ث': 'th', 'ج': 'j',
    'ح': 'h', 'خ': 'kh', 'د': 'd', 'ذ': 'th',
    'ر': 'r', 'ز': 'z', 'س': 's', 'ش': 'sh',
    'ص': 's', 'ض': 'd', 'ط': 't', 'ظ': 'z',
    'ع': 'a', 'غ': 'gh', 'ف': 'f', 'ق': 'q',
    'ك': 'k', 'ل': 'l', 'م': 'm', 'ن': 'n',
    'ه': 'h', 'و': 'w', 'ي': 'y', 'ى': 'a',
    'ة': 'a', 'ء': '', 'ئ': 'e', 'ؤ': 'o'
  };

  let transliterated = '';
  for (const char of cleaned) {
    if (arabicToLatinMap[char]) {
      transliterated += arabicToLatinMap[char];
    } else if (/[a-zA-Z0-9]/.test(char)) {
      transliterated += char.toLowerCase();
    } else if (char === ' ' || char === '-') {
      transliterated += '-';
    }
  }

  // Sanitize
  return transliterated
    .toLowerCase()
    .replace(/[^a-z0-9-]/g, '')
    .replace(/-+/g, '-')
    .replace(/^-|-$/g, '')
    .slice(0, 20);
}

export default function SelfServiceRegisterView({
  initialConfig,
  onNavigateToPricing,
  onNavigateToLogin,
  onNavigateToHome,
  onRegisterSuccess
}: SelfServiceRegisterViewProps) {
  // Quotas & Plan Configuration from Query or Props
  const [selectedPlan, setSelectedPlan] = useState<PlanTierId>(initialConfig?.plan || 'Pro');
  const planTier = PRICING_TIERS[selectedPlan] || PRICING_TIERS.Pro;
  const [warehouses, setWarehouses] = useState<number>(initialConfig?.warehouses || planTier.quotas.warehouses);
  const [users, setUsers] = useState<number>(initialConfig?.users || planTier.quotas.users);
  const [wmsEnabled, setWmsEnabled] = useState<boolean>(initialConfig?.wms ?? (selectedPlan === 'Enterprise'));
  const [posEnabled, setPosEnabled] = useState<boolean>(initialConfig?.pos ?? true);
  const [cycle, setCycle] = useState<'monthly' | 'yearly'>(initialConfig?.cycle || 'yearly');
  
  // Section 1: Business Details
  const [companyName, setCompanyName] = useState('');
  const [slug, setSlug] = useState('');
  const [isSlugManuallyEdited, setIsSlugManuallyEdited] = useState(false);
  const [slugStatus, setSlugStatus] = useState<{ isChecking: boolean; isAvailable: boolean | null; message: string }>({
    isChecking: false,
    isAvailable: null,
    message: ''
  });
  const [countryCode, setCountryCode] = useState('IQ');
  const [currency, setCurrency] = useState(initialConfig?.currency || 'IQD');

  // Section 2: Owner & First Admin
  const [adminFullName, setAdminFullName] = useState('');
  const [adminUsername, setAdminUsername] = useState('admin');
  const [adminPassword, setAdminPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [contactInfo, setContactInfo] = useState('');

  // UI Flow State
  const lang: 'ar' | 'en' = 'ar';
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [formError, setFormError] = useState('');
  const [pendingVerification, setPendingVerification] = useState<{
    email: string;
    initialCooldownSeconds: number;
    initialErrorCode?: string;
    fallbackAccount: UserAccount;
  } | null>(null);
  const [fieldErrors, setFieldErrors] = useState<{
    companyName?: string;
    slug?: string;
    adminFullName?: string;
    adminUsername?: string;
    adminPassword?: string;
    contactInfo?: string;
  }>({});

  // Auto-suggest slug when company name changes unless manually edited
  useEffect(() => {
    if (!isSlugManuallyEdited && companyName.trim()) {
      const suggested = suggestSlugFromCompanyName(companyName);
      if (suggested) {
        setSlug(suggested);
      }
    }
  }, [companyName, isSlugManuallyEdited]);

  // Real-time Slug Availability Verification Debounce
  useEffect(() => {
    const cleanSlug = slug.trim().toLowerCase();
    if (!cleanSlug || cleanSlug.length < 2) {
      setSlugStatus({ isChecking: false, isAvailable: null, message: '' });
      return;
    }

    setSlugStatus(prev => ({ ...prev, isChecking: true }));
    const timer = setTimeout(async () => {
      try {
        const res = await checkSlugAvailabilityApi(cleanSlug);
        setSlugStatus({
          isChecking: false,
          isAvailable: res.isAvailable,
          message: res.message
        });
      } catch {
        setSlugStatus({ isChecking: false, isAvailable: true, message: 'متاح' });
      }
    }, 400);

    return () => clearTimeout(timer);
  }, [slug]);

  // Sync Currency with Country when Country changes
  const handleCountryChange = (newCountryCode: string) => {
    setCountryCode(newCountryCode);
    const countryObj = COUNTRIES.find(c => c.code === newCountryCode);
    if (countryObj) {
      setCurrency(countryObj.defaultCurrency);
    }
  };

  // Auto-generate secure password
  const generateRandomPassword = () => {
    const chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789!@#$';
    let res = '';
    for (let i = 0; i < 10; i++) {
      res += chars.charAt(Math.floor(Math.random() * chars.length));
    }
    setAdminPassword(res);
    setShowPassword(true);
  };

  // Form Submit Handler
  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setFormError('');
    setFieldErrors({});

    const failField = (
      field: 'companyName' | 'slug' | 'adminFullName' | 'adminUsername' | 'adminPassword' | 'contactInfo' | null,
      errOrPayload: unknown
    ) => {
      const msg = resolveAuthErrorMessage(errOrPayload, lang, 'ERR_TENANT_REGISTER_FAILED');
      setFormError(msg);
      if (field) {
        setFieldErrors(prev => ({ ...prev, [field]: msg }));
      }
      toast.error(msg);
    };

    if (!companyName.trim()) {
      failField('companyName', 'ERR_COMPANY_NAME_REQUIRED');
      return;
    }

    const cleanSlug = toLatinDigits(slug).trim().toLowerCase();
    if (!cleanSlug || !/^[a-z0-9_-]{2,30}$/.test(cleanSlug)) {
      failField('slug', 'ERR_INVALID_TENANT_SLUG');
      return;
    }

    if (!adminFullName.trim()) {
      failField('adminFullName', 'ERR_ADMIN_NAME_REQUIRED');
      return;
    }

    let cleanAdmin = normalizePracticalUsername(adminUsername).toLowerCase();
    const slugSuffix = `@${cleanSlug}`;
    if (cleanAdmin.endsWith(slugSuffix) && cleanAdmin.length > slugSuffix.length) {
      cleanAdmin = cleanAdmin.slice(0, -slugSuffix.length).trim();
    }

    if (!cleanAdmin) {
      failField('adminUsername', 'ERR_USERNAME_REQUIRED');
      return;
    }

    if (!isValidPracticalUsername(cleanAdmin)) {
      failField('adminUsername', 'ERR_INVALID_USERNAME');
      return;
    }

    const cleanPassword = normalizePracticalPassword(adminPassword);
    if (!cleanPassword || cleanPassword.length < PRACTICAL_MIN_PASSWORD_LENGTH) {
      failField('adminPassword', {
        errorCode: 'ERR_PASSWORD_TOO_SHORT',
        details: { minLength: PRACTICAL_MIN_PASSWORD_LENGTH }
      });
      return;
    }

    const cleanContact = toLatinDigits(contactInfo).trim();

    setIsSubmitting(true);

    try {
      const input: SelfServiceRegisterInput = {
        companyName: companyName.trim(),
        slug: cleanSlug,
        countryCode,
        currency,
        plan: selectedPlan,
        maxWarehouses: warehouses,
        maxUsers: users,
        wmsEnabled,
        posEnabled,
        billingCycle: cycle,
        adminFullName: adminFullName.trim(),
        adminUsername: cleanAdmin,
        adminPassword: cleanPassword,
        contactInfo: cleanContact
      };

      const result = await registerSelfServiceTenant(input);

      if (result.success && result.requiresEmailVerification && result.email && result.userAccount) {
        setIsSubmitting(false);
        setPendingVerification({
          email: result.email,
          initialCooldownSeconds: result.verificationEmailSent ? 60 : 0,
          initialErrorCode: result.verificationErrorCode,
          fallbackAccount: result.userAccount
        });
        return;
      }

      if (result.success && result.userProfile && result.userAccount) {
        // Successfully registered! Save JWT & directly hand off to active dashboard session
        if (result.token) {
          saveStoredJwtToken(result.token);
        }
        const profileWithToken = result.token
          ? ({ ...result.userProfile, token: result.token } as UserProfile)
          : result.userProfile;
        if (result.savedOnServer === false) {
          toast.warning(getTranslation(lang, 'errors.ERR.AUTH.ERR_TENANT_SYNC_FAILED').replace('{reason}', getTranslation(lang, 'auth.errors.ERR_NETWORK')), { duration: 12000 });
        }
        onRegisterSuccess(profileWithToken, result.userAccount);
      } else {
        setIsSubmitting(false);
        const code = String(result.errorCode || '');
        const mappedField =
          code.includes('SLUG') ? 'slug' :
          code.includes('COMPANY') ? 'companyName' :
          code.includes('ADMIN_NAME') ? 'adminFullName' :
          code.includes('USERNAME') ? 'adminUsername' :
          code.includes('PASSWORD') ? 'adminPassword' :
          code.includes('PHONE') || code.includes('EMAIL') ? 'contactInfo' :
          null;
        failField(mappedField, result);
      }
    } catch (err: any) {
      setIsSubmitting(false);
      failField(null, err?.message || 'ERR_NETWORK');
    }
  };

  if (pendingVerification) {
    return (
      <div
        className="min-h-screen bg-zinc-950 text-zinc-100 flex items-center justify-center p-4"
        dir="rtl"
      >
        <div className="w-full max-w-[440px] rounded-2xl border border-zinc-800/80 bg-zinc-900/90 backdrop-blur-md p-8 shadow-2xl">
          <OtpVerificationPanel
            email={pendingVerification.email}
            lang={lang}
            initialCooldownSeconds={pendingVerification.initialCooldownSeconds}
            initialErrorCode={pendingVerification.initialErrorCode}
            onVerified={({ token, user }) => {
              if (token) {
                saveStoredJwtToken(token);
              }
              const resolvedPermissions = (Array.isArray(user.permissions)
                ? user.permissions
                : (Array.isArray((user as { permissionsList?: string[] }).permissionsList)
                  ? (user as { permissionsList: string[] }).permissionsList
                  : [])) as PermissionKey[];
              const verifiedProfile: UserProfile = {
                ...user,
                permissions: resolvedPermissions,
                ...(token ? { token } : {}),
                defaultRoute: getRoleDefaultNav(user.role)
              };
              onRegisterSuccess(verifiedProfile, {
                ...pendingVerification.fallbackAccount,
                id: user.id || pendingVerification.fallbackAccount.id,
                email: user.email || pendingVerification.email
              });
            }}
            onBack={() => {
              setPendingVerification(null);
              onNavigateToLogin();
            }}
          />
        </div>
      </div>
    );
  }

  return (
    <div 
      className="min-h-screen bg-zinc-950 text-zinc-100 selection:bg-emerald-500/30"
      style={{
        direction: 'rtl',
        fontFamily: "'Thmanyah Sans', system-ui, sans-serif",
        minHeight: '100vh',
        backgroundColor: '#09090b',
        color: '#f4f4f5',
        padding: '2rem 1.5rem 4rem'
      }}
    >
      <div style={{ maxWidth: '780px', margin: '0 auto' }}>
        {/* Top Navigation / Brand */}
        <div 
          style={{
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
            marginBottom: '2rem'
          }}
        >
          <div 
            onClick={onNavigateToHome}
            style={{ 
              display: 'flex', 
              alignItems: 'center', 
              gap: '0.75rem',
              cursor: onNavigateToHome ? 'pointer' : 'default'
            }}
          >
            <div 
              style={{
                width: '38px',
                height: '38px',
                borderRadius: '10px',
                backgroundColor: 'rgba(16, 185, 129, 0.15)',
                border: '1px solid rgba(16, 185, 129, 0.4)',
                display: 'flex',
                alignItems: 'center',
                justifyContent: 'center',
                color: '#10b981'
              }}
            >
              <Boxes size={22} />
            </div>
            <div>
              <div style={{ fontWeight: 800, fontSize: '1.1rem', color: '#f4f4f5' }}>
                ZiloX Business Suite
              </div>
              <div style={{ fontSize: '0.72rem', color: '#a1a1aa' }}>
                بوابة تهيئة وتسجيل المنشأة الذاتية
              </div>
            </div>
          </div>

          <button
            type="button"
            onClick={onNavigateToLogin}
            style={{
              padding: '0.45rem 0.9rem',
              fontSize: '0.82rem',
              borderRadius: '0.75rem',
              border: '1px solid rgba(63, 63, 70, 0.6)',
              backgroundColor: 'rgba(39, 39, 42, 0.5)',
              color: '#d4d4d8',
              cursor: 'pointer',
              display: 'flex',
              alignItems: 'center',
              gap: '0.4rem'
            }}
          >
            <span>لديك حساب بالفعل؟</span>
            <ArrowLeft size={14} />
          </button>
        </div>

        {/* Selected Package Summary Pill Banner */}
        <div 
          style={{
            backgroundColor: 'rgba(24, 24, 27, 0.8)',
            border: '1px solid rgba(16, 185, 129, 0.3)',
            borderRadius: '1rem',
            padding: '1rem 1.25rem',
            marginBottom: '2rem',
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
            gap: '1rem',
            flexWrap: 'wrap'
          }}
        >
          <div style={{ display: 'flex', alignItems: 'center', gap: '0.75rem' }}>
            <div 
              style={{
                padding: '6px 12px',
                borderRadius: '8px',
                backgroundColor: 'rgba(16, 185, 129, 0.15)',
                color: '#34d399',
                fontSize: '0.82rem',
                fontWeight: 800
              }}
            >
              تجربة مجانية 14 يوماً
            </div>
            <div style={{ fontSize: '0.88rem', color: '#e4e4e7' }}>
              <strong>الباقة المختارة:</strong> {planTier.nameAr} ({selectedPlan}) — {planTier.pricing.monthlyUsd}$ / شهر (~{planTier.pricing.monthlyIqd.toLocaleString()} د.ع) • {warehouses} {warehouses === 1 ? 'مستودع' : 'مستودعات'} • {users} مستخدمين • ({cycle === 'yearly' ? 'فوترة سنوية - شهرين مجاناً' : 'فوترة شهرية'})
            </div>
          </div>

          <button
            type="button"
            onClick={onNavigateToPricing}
            style={{
              background: 'none',
              border: 'none',
              color: '#34d399',
              fontSize: '0.82rem',
              fontWeight: 700,
              cursor: 'pointer',
              display: 'flex',
              alignItems: 'center',
              gap: '0.3rem',
              textDecoration: 'underline'
            }}
          >
            <span>تعديل الباقة بالحاسبة</span>
            <ChevronRight size={14} />
          </button>
        </div>

        {/* Error Banner */}
        {formError && (
          <div 
            style={{
              backgroundColor: 'rgba(69, 10, 10, 0.4)',
              border: '1px solid rgba(153, 27, 27, 0.6)',
              borderRadius: '0.75rem',
              padding: '0.85rem 1rem',
              marginBottom: '1.5rem',
              display: 'flex',
              alignItems: 'center',
              gap: '0.75rem',
              color: '#fca5a5',
              fontSize: '0.88rem'
            }}
          >
            <AlertCircle size={18} style={{ flexShrink: 0, color: '#f87171' }} />
            <span>{formError}</span>
          </div>
        )}

        {/* The Two-Section Registration Form */}
        <form onSubmit={handleSubmit} style={{ display: 'flex', flexDirection: 'column', gap: '2rem' }}>
          {/* SECTION 1: Business & Organization Details */}
          <div 
            style={{
              backgroundColor: 'rgba(24, 24, 27, 0.85)',
              border: '1px solid rgba(63, 63, 70, 0.5)',
              borderRadius: '1.25rem',
              padding: '2rem',
              display: 'flex',
              flexDirection: 'column',
              gap: '1.5rem',
              boxShadow: '0 10px 30px rgba(0,0,0,0.5)'
            }}
          >
            <div style={{ display: 'flex', alignItems: 'center', gap: '0.5rem', borderBottom: '1px solid rgba(63, 63, 70, 0.4)', paddingBottom: '0.75rem' }}>
              <Building2 size={20} color="#10b981" />
              <h2 style={{ fontSize: '1.15rem', fontWeight: 800, color: '#f4f4f5', margin: 0 }}>
                القسم الأول: بيانات المنشأة والتجارة
              </h2>
            </div>

            {/* Field 1: Company Name */}
            <div>
              <label style={{ display: 'block', fontSize: '0.85rem', fontWeight: 700, color: '#d4d4d8', marginBottom: '0.4rem' }}>
                اسم الشركة أو المتجر <span style={{ color: '#ef4444' }}>*</span>
              </label>
              <input
                type="text"
                required
                value={companyName}
                onChange={e => setCompanyName(e.target.value)}
                placeholder="مثال: شركة المدار للإلكترونيات والتجارة العامة"
                style={{
                  width: '100%',
                  boxSizing: 'border-box',
                  padding: '0.8rem 1rem',
                  backgroundColor: 'rgba(9, 9, 11, 0.65)',
                  border: '1px solid rgba(63, 63, 70, 0.6)',
                  borderRadius: '0.75rem',
                  color: '#f4f4f5',
                  fontSize: '0.92rem',
                  outline: 'none'
                }}
              />
            </div>

            {/* Field 2: Organization Slug (Identifier) with LTR and Left @ Badge */}
            <div>
              <label style={{ display: 'block', fontSize: '0.85rem', fontWeight: 700, color: '#d4d4d8', marginBottom: '0.4rem' }}>
                رمز المنشأة المختصر (المعرّف) <span style={{ color: '#ef4444' }}>*</span>
              </label>
              <div style={{ position: 'relative' }}>
                {/* Fixed @ Badge on the Left */}
                <span 
                  style={{
                    position: 'absolute',
                    left: '12px',
                    top: '50%',
                    transform: 'translateY(-50%)',
                    color: '#10b981',
                    fontWeight: 800,
                    fontSize: '1rem',
                    pointerEvents: 'none',
                    zIndex: 2
                  }}
                >
                  @
                </span>

                <input
                  type="text"
                  required
                  dir="ltr"
                  value={slug}
                  onChange={e => {
                    setIsSlugManuallyEdited(true);
                    setSlug(e.target.value.toLowerCase().replace(/[^a-z0-9_-]/g, ''));
                  }}
                  placeholder="almadar"
                  style={{
                    width: '100%',
                    boxSizing: 'border-box',
                    padding: '0.8rem 2.5rem 0.8rem 2.4rem',
                    textAlign: 'left',
                    fontFamily: 'monospace',
                    fontWeight: 700,
                    letterSpacing: '0.05em',
                    backgroundColor: 'rgba(9, 9, 11, 0.65)',
                    border: slugStatus.isAvailable === false 
                      ? '1px solid #ef4444' 
                      : slugStatus.isAvailable === true 
                        ? '1px solid #10b981' 
                        : '1px solid rgba(63, 63, 70, 0.6)',
                    borderRadius: '0.75rem',
                    color: '#f4f4f5',
                    fontSize: '0.95rem',
                    outline: 'none'
                  }}
                />

                {/* Right Indicator (Checking or Status) */}
                <div 
                  style={{
                    position: 'absolute',
                    right: '12px',
                    top: '50%',
                    transform: 'translateY(-50%)',
                    display: 'flex',
                    alignItems: 'center'
                  }}
                >
                  {slugStatus.isChecking ? (
                    <Loader2 size={16} className="animate-spin text-zinc-400" />
                  ) : slugStatus.isAvailable === true ? (
                    <CheckCircle2 size={18} color="#10b981" />
                  ) : slugStatus.isAvailable === false ? (
                    <AlertCircle size={18} color="#ef4444" />
                  ) : null}
                </div>
              </div>

              {/* Sub-label feedback */}
              <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginTop: '0.4rem', fontSize: '0.75rem' }}>
                <span style={{ color: slugStatus.isAvailable === false ? '#f87171' : slugStatus.isAvailable === true ? '#34d399' : '#a1a1aa' }}>
                  {slugStatus.message || 'يُستخدم هذا المعرف في روابط الفروع ودخول موظفيك (أحرف إنجليزية وأرقام فقط)'}
                </span>
                {companyName && (
                  <button
                    type="button"
                    onClick={() => {
                      setIsSlugManuallyEdited(false);
                      setSlug(suggestSlugFromCompanyName(companyName));
                    }}
                    style={{
                      background: 'none',
                      border: 'none',
                      color: '#a1a1aa',
                      textDecoration: 'underline',
                      cursor: 'pointer',
                      fontSize: '0.75rem',
                      display: 'flex',
                      alignItems: 'center',
                      gap: '2px'
                    }}
                  >
                    <RefreshCw size={11} />
                    <span>إعادة اقتراح تلقائي</span>
                  </button>
                )}
              </div>
            </div>

            {/* Field 3 & 4: Country and Currency Grid */}
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(200px, 1fr))', gap: '1rem' }}>
              {/* Country Dropdown */}
              <div>
                <label style={{ display: 'block', fontSize: '0.85rem', fontWeight: 700, color: '#d4d4d8', marginBottom: '0.4rem' }}>
                  دولة العمليات الأساسية <span style={{ color: '#ef4444' }}>*</span>
                </label>
                <select
                  value={countryCode}
                  onChange={e => handleCountryChange(e.target.value)}
                  style={{
                    width: '100%',
                    boxSizing: 'border-box',
                    padding: '0.8rem 1rem',
                    backgroundColor: '#18181b',
                    border: '1px solid rgba(63, 63, 70, 0.6)',
                    borderRadius: '0.75rem',
                    color: '#f4f4f5',
                    fontSize: '0.9rem',
                    outline: 'none',
                    cursor: 'pointer'
                  }}
                >
                  {COUNTRIES.map(c => (
                    <option key={c.code} value={c.code} style={{ backgroundColor: '#18181b' }}>
                      {c.flag} {c.nameAr}
                    </option>
                  ))}
                </select>
              </div>

              {/* Currency Dropdown */}
              <div>
                <label style={{ display: 'block', fontSize: '0.85rem', fontWeight: 700, color: '#d4d4d8', marginBottom: '0.4rem' }}>
                  العملة الأساسية للحسابات <span style={{ color: '#ef4444' }}>*</span>
                </label>
                <select
                  value={currency}
                  onChange={e => setCurrency(e.target.value)}
                  style={{
                    width: '100%',
                    boxSizing: 'border-box',
                    padding: '0.8rem 1rem',
                    backgroundColor: '#18181b',
                    border: '1px solid rgba(63, 63, 70, 0.6)',
                    borderRadius: '0.75rem',
                    color: '#f4f4f5',
                    fontSize: '0.9rem',
                    outline: 'none',
                    cursor: 'pointer'
                  }}
                >
                  {CURRENCIES.map(c => (
                    <option key={c.code} value={c.code} style={{ backgroundColor: '#18181b' }}>
                      {c.nameAr} ({c.symbol})
                    </option>
                  ))}
                </select>
              </div>
            </div>
          </div>

          {/* SECTION 2: Owner & First Administrator Account */}
          <div 
            style={{
              backgroundColor: 'rgba(24, 24, 27, 0.85)',
              border: '1px solid rgba(63, 63, 70, 0.5)',
              borderRadius: '1.25rem',
              padding: '2rem',
              display: 'flex',
              flexDirection: 'column',
              gap: '1.5rem',
              boxShadow: '0 10px 30px rgba(0,0,0,0.5)'
            }}
          >
            <div style={{ display: 'flex', alignItems: 'center', gap: '0.5rem', borderBottom: '1px solid rgba(63, 63, 70, 0.4)', paddingBottom: '0.75rem' }}>
              <User size={20} color="#10b981" />
              <h2 style={{ fontSize: '1.15rem', fontWeight: 800, color: '#f4f4f5', margin: 0 }}>
                القسم الثاني: بيانات حساب المالك والمدير الأول
              </h2>
            </div>

            {/* Field 1: Admin Full Name */}
            <div>
              <label style={{ display: 'block', fontSize: '0.85rem', fontWeight: 700, color: '#d4d4d8', marginBottom: '0.4rem' }}>
                الاسم الكامل للمدير / صاحب الحساب <span style={{ color: '#ef4444' }}>*</span>
              </label>
              <input
                type="text"
                required
                value={adminFullName}
                onChange={e => setAdminFullName(e.target.value)}
                placeholder="مثال: المهندس أحمد سالم"
                style={{
                  width: '100%',
                  boxSizing: 'border-box',
                  padding: '0.8rem 1rem',
                  backgroundColor: 'rgba(9, 9, 11, 0.65)',
                  border: '1px solid rgba(63, 63, 70, 0.6)',
                  borderRadius: '0.75rem',
                  color: '#f4f4f5',
                  fontSize: '0.92rem',
                  outline: 'none'
                }}
              />
            </div>

            {/* Field 2: Preferred Username + Live Preview */}
            <div>
              <label style={{ display: 'block', fontSize: '0.85rem', fontWeight: 700, color: '#d4d4d8', marginBottom: '0.4rem' }}>
                {getTranslation(lang, 'auth.fields.username')} <span style={{ color: '#ef4444' }}>*</span>
              </label>
              <input
                type="text"
                required
                dir="auto"
                value={adminUsername}
                onChange={e => {
                  setAdminUsername(toLatinDigits(e.target.value));
                  if (fieldErrors.adminUsername) setFieldErrors(prev => ({ ...prev, adminUsername: undefined }));
                }}
                placeholder="admin / 07701234567 / أحمد.سالم"
                style={{
                  width: '100%',
                  boxSizing: 'border-box',
                  padding: '0.8rem 1rem',
                  backgroundColor: 'rgba(9, 9, 11, 0.65)',
                  border: fieldErrors.adminUsername ? '1px solid #ef4444' : '1px solid rgba(63, 63, 70, 0.6)',
                  borderRadius: '0.75rem',
                  color: '#f4f4f5',
                  fontSize: '0.92rem',
                  outline: 'none'
                }}
              />
              {fieldErrors.adminUsername ? (
                <p style={{ color: '#f87171', fontSize: '0.78rem', marginTop: '0.35rem', marginBottom: 0 }}>
                  {fieldErrors.adminUsername}
                </p>
              ) : (
                <p style={{ color: '#a1a1aa', fontSize: '0.75rem', marginTop: '0.35rem', marginBottom: 0 }}>
                  {getTranslation(lang, 'auth.hints.username')}
                </p>
              )}

              {/* Instant Live Identity Preview */}
              <div 
                style={{
                  marginTop: '0.5rem',
                  padding: '0.5rem 0.75rem',
                  borderRadius: '0.5rem',
                  backgroundColor: 'rgba(56, 189, 248, 0.08)',
                  border: '1px solid rgba(56, 189, 248, 0.25)',
                  fontSize: '0.82rem',
                  color: '#6ee7b7',
                  display: 'flex',
                  alignItems: 'center',
                  gap: '0.4rem'
                }}
              >
                <span>معاينة الدخول:</span>
                <strong dir="ltr" style={{ fontFamily: 'monospace', color: '#34d399' }}>
                  {(adminUsername || 'admin').includes('@') ? adminUsername : `${adminUsername || 'admin'}@${slug || 'your_slug'}`}
                </strong>
              </div>
            </div>

            {/* Field 3: Password with Eye Toggle + Auto Generator Button */}
            <div>
              <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: '0.4rem' }}>
                <label style={{ fontSize: '0.85rem', fontWeight: 700, color: '#d4d4d8', margin: 0 }}>
                  {getTranslation(lang, 'auth.fields.password')} <span style={{ color: '#ef4444' }}>*</span>
                </label>
                <button
                  type="button"
                  onClick={generateRandomPassword}
                  style={{
                    background: 'none',
                    border: 'none',
                    color: '#34d399',
                    fontSize: '0.78rem',
                    fontWeight: 700,
                    cursor: 'pointer',
                    display: 'flex',
                    alignItems: 'center',
                    gap: '0.3rem'
                  }}
                >
                  <KeyRound size={13} />
                  <span>{getTranslation(lang, 'auth.actions.generatePassword')}</span>
                </button>
              </div>

              <div style={{ position: 'relative' }}>
                <input
                  type={showPassword ? 'text' : 'password'}
                  required
                  autoComplete="new-password"
                  value={adminPassword}
                  onChange={e => {
                    setAdminPassword(toLatinDigits(e.target.value));
                    if (fieldErrors.adminPassword) setFieldErrors(prev => ({ ...prev, adminPassword: undefined }));
                  }}
                  placeholder="••••••••"
                  dir="ltr"
                  style={{
                    width: '100%',
                    boxSizing: 'border-box',
                    padding: '0.8rem 2.8rem 0.8rem 1rem',
                    textAlign: 'left',
                    fontFamily: showPassword ? 'monospace' : 'inherit',
                    backgroundColor: 'rgba(9, 9, 11, 0.65)',
                    border: fieldErrors.adminPassword ? '1px solid #ef4444' : '1px solid rgba(63, 63, 70, 0.6)',
                    borderRadius: '0.75rem',
                    color: '#f4f4f5',
                    fontSize: '0.92rem',
                    outline: 'none'
                  }}
                />

                <button
                  type="button"
                  onClick={() => setShowPassword(!showPassword)}
                  style={{
                    position: 'absolute',
                    right: '12px',
                    top: '50%',
                    transform: 'translateY(-50%)',
                    background: 'none',
                    border: 'none',
                    color: '#71717a',
                    cursor: 'pointer',
                    padding: '2px',
                    display: 'flex',
                    alignItems: 'center',
                    justifyContent: 'center'
                  }}
                  title={showPassword ? 'إخفاء كلمة المرور' : 'إظهار كلمة المرور'}
                >
                  {showPassword ? <EyeOff size={16} /> : <Eye size={16} />}
                </button>
              </div>
              {fieldErrors.adminPassword ? (
                <p style={{ color: '#f87171', fontSize: '0.78rem', marginTop: '0.35rem', marginBottom: 0 }}>
                  {fieldErrors.adminPassword}
                </p>
              ) : (
                <p style={{ color: '#a1a1aa', fontSize: '0.75rem', marginTop: '0.35rem', marginBottom: 0 }}>
                  {getTranslation(lang, 'auth.hints.passwordMin6')}
                </p>
              )}
            </div>

            {/* Field 4: Contact Email or Phone */}
            <div>
              <label style={{ display: 'block', fontSize: '0.85rem', fontWeight: 700, color: '#d4d4d8', marginBottom: '0.4rem' }}>
                {getTranslation(lang, 'auth.fields.contactInfo')}
              </label>
              <input
                type="text"
                value={contactInfo}
                onChange={e => {
                  setContactInfo(toLatinDigits(e.target.value));
                  if (fieldErrors.contactInfo) setFieldErrors(prev => ({ ...prev, contactInfo: undefined }));
                }}
                placeholder="e.g. info@company.com or 07701234567"
                dir="ltr"
                style={{
                  width: '100%',
                  boxSizing: 'border-box',
                  padding: '0.8rem 1rem',
                  textAlign: 'left',
                  backgroundColor: 'rgba(9, 9, 11, 0.65)',
                  border: fieldErrors.contactInfo ? '1px solid #ef4444' : '1px solid rgba(63, 63, 70, 0.6)',
                  borderRadius: '0.75rem',
                  color: '#f4f4f5',
                  fontSize: '0.92rem',
                  outline: 'none'
                }}
              />
              {fieldErrors.contactInfo && (
                <p style={{ color: '#f87171', fontSize: '0.78rem', marginTop: '0.35rem', marginBottom: 0 }}>
                  {fieldErrors.contactInfo}
                </p>
              )}
            </div>
          </div>

          {/* Submit Action Card */}
          <div 
            style={{
              backgroundColor: 'rgba(16, 185, 129, 0.08)',
              border: '1px solid rgba(16, 185, 129, 0.3)',
              borderRadius: '1.25rem',
              padding: '1.75rem',
              display: 'flex',
              flexDirection: 'column',
              gap: '1rem',
              alignItems: 'center',
              textAlign: 'center'
            }}
          >
            <div style={{ display: 'flex', alignItems: 'center', gap: '0.5rem', color: '#34d399', fontWeight: 800 }}>
              <ShieldCheck size={20} />
              <span>جاهز للانطلاق — سيتم إنشاء الفرع الرئيسي ومخزون المحل الداخلي وصندوق الكاش وحسابك آلياً</span>
            </div>

            <button
              type="submit"
              disabled={isSubmitting || slugStatus.isAvailable === false}
              style={{
                width: '100%',
                maxWidth: '440px',
                padding: '1rem',
                borderRadius: '0.75rem',
                border: 'none',
                backgroundColor: isSubmitting || slugStatus.isAvailable === false ? '#064e3b' : '#10b981',
                color: '#022c22',
                fontSize: '1.05rem',
                fontWeight: 800,
                cursor: isSubmitting || slugStatus.isAvailable === false ? 'not-allowed' : 'pointer',
                display: 'flex',
                alignItems: 'center',
                justifyContent: 'center',
                gap: '0.5rem',
                boxShadow: '0 4px 14px rgba(16, 185, 129, 0.4)',
                transition: 'all 0.15s'
              }}
            >
              {isSubmitting ? (
                <>
                  <Loader2 size={20} className="animate-spin text-zinc-950" />
                  <span>جاري تهيئة قاعدة البيانات وإنشاء المنشأة...</span>
                </>
              ) : (
                <>
                  <span>إطلاق المنشأة وبدء التجربة المجانية 14 يوماً</span>
                  <ArrowLeft size={20} />
                </>
              )}
            </button>

            <div style={{ fontSize: '0.78rem', color: '#a1a1aa' }}>
              بالنقر على زر الإطلاق، يتم قبول شروط الخدمة وسياسة الخصوصية لمنظومة ZiloX Enterprise.
            </div>
          </div>
        </form>
      </div>
    </div>
  );
}
