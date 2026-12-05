import React, { useState, useRef } from 'react';
import LoyaltyWhiteLabelBrandingPanel from '../LoyaltyWhiteLabelBrandingPanel';
import { Switch } from '../ui/switch';
import {
  Settings,
  Percent,
  Building2,
  DollarSign,
  Printer,
  Puzzle,
  Receipt,
  Coins,
  Calculator,
  ArrowLeftRight,
  Bell,
  Warehouse,
  Banknote,
  Scale,
  ShoppingCart,
  CalendarDays,
  Hash,
  Layers,
  CreditCard,
  CalendarClock,
  AlertCircle,
  AlertTriangle,
  Lock,
  Crown,
  Sun,
  Moon,
  Monitor,
  Upload,
  Plus,
  Trash2,
  Download,
  X,
  Zap,
  Save,
  RotateCcw,
  Loader2,
  Languages,
  CheckCircle2,
  Award,
  Sparkles,
  DatabaseBackup,
  ShieldCheck
} from '@/components/shared/icons';
import {
  useSettings,
  SupportedLanguage,
  SupportedTheme,
  SupportedCurrency,
  CURRENCY_REGISTRY,
  SUPPORTED_LANGUAGES,
  SecondaryCurrencyConfig,
  ScaleSettings,
  LoyaltySettings,
} from '../../context/settings-context';
import { getTranslation } from '../../lib/i18n';
import { PlanFeatureKey } from '../../types/subscription';
import { formatLatinDateTime } from '../../lib/formatters';
import { getStoredJwtToken, getTenantAuthHeaders } from '../../lib/api-client';
import {
  getInstalledPrintersNative,
  isDesktopApp,
  testPrinterNative,
} from '../../services/desktopBridgeService';
import { getAuthToken } from '../../services/purchasesService';
import ShiftAutomationSettingsCard from '../settings/ShiftAutomationSettingsCard';
import {
  DEFAULT_LOYALTY_SETTINGS,
  getStoredLoyaltySettings,
  saveStoredLoyaltySettings,
  getStoredWarehouses,
  resetToCleanSlate,
  SelectiveResetOptions,
  getStoredProducts,
  saveStoredProducts,
  getStoredInvoices,
  saveStoredInvoices,
  getStoredTransactions,
  saveStoredTransactions,
  saveStoredWarehouses,
  getStoredCustomers,
  saveStoredCustomers,
  recordLocalAuditLog,
  getStoredAuthSession,
  saveStoredAuthSession,
  safeSet,
  KEYS,
} from '../../services/storageService';
import { Warehouse as WarehouseType } from '../../types/warehouse';
import { updateTenantFeatures } from '../../services/tenantService';
import { useTenantFeatures } from '../../hooks/useAuth';
import { useTenantPlan } from '../../hooks/useTenantPlan';
import { toast } from 'sonner';
import TenantPrivacyCard from './TenantPrivacyCard';
import BranchesManagementView from './BranchesManagementView';
import PersonalAccountSettingsPanel from '../settings/PersonalAccountSettingsPanel';
import { UserProfile } from '../../types/rbac';
import { checkUserHasPermission, resolveUserPermissions } from '../../config/navigationSchema';

// ─── Constants ────────────────────────────────────────────────────────────────

const WORLD_COUNTRIES = [
  { code: 'IQ', nameAr: 'العراق (IQ)', nameEn: 'Iraq (IQ)' },
  { code: 'SA', nameAr: 'المملكة العربية السعودية (SA)', nameEn: 'Saudi Arabia (SA)' },
  { code: 'AE', nameAr: 'الإمارات العربية المتحدة (AE)', nameEn: 'United Arab Emirates (AE)' },
  { code: 'KW', nameAr: 'الكويت (KW)', nameEn: 'Kuwait (KW)' },
  { code: 'QA', nameAr: 'قطر (QA)', nameEn: 'Qatar (QA)' },
  { code: 'BH', nameAr: 'البحرين (BH)', nameEn: 'Bahrain (BH)' },
  { code: 'OM', nameAr: 'سلطنة عُمان (OM)', nameEn: 'Oman (OM)' },
  { code: 'JO', nameAr: 'الأردن (JO)', nameEn: 'Jordan (JO)' },
  { code: 'EG', nameAr: 'مصر (EG)', nameEn: 'Egypt (EG)' },
  { code: 'TR', nameAr: 'تركيا (TR)', nameEn: 'Turkey (TR)' },
  { code: 'US', nameAr: 'الولايات المتحدة (US)', nameEn: 'United States (US)' },
  { code: 'GB', nameAr: 'المملكة المتحدة (GB)', nameEn: 'United Kingdom (GB)' },
  { code: 'EU', nameAr: 'الاتحاد الأوروبي (EU)', nameEn: 'European Union (EU)' },
  { code: 'IN', nameAr: 'الهند (IN)', nameEn: 'India (IN)' },
  { code: 'CN', nameAr: 'الصين (CN)', nameEn: 'China (CN)' },
  { code: 'GLOBAL', nameAr: 'دولي / أخرى (GLOBAL)', nameEn: 'Global / Other (GLOBAL)' },
];

const INPUT_CLS =
  'w-full h-10 rounded-lg border border-border bg-background ps-3 pe-3 text-sm text-foreground font-medium focus:outline-none focus:ring-2 focus:ring-ring/30 focus:border-primary transition-colors';

// ─── Reusable Sub-Components ──────────────────────────────────────────────────

function PillSwitch({
  checked,
  onChange,
  disabled,
}: {
  checked: boolean;
  onChange: () => void;
  disabled?: boolean;
}) {
  return (
    <button
      type="button"
      role="switch"
      dir="ltr"
      aria-checked={checked}
      disabled={disabled}
      onClick={onChange}
      className={`relative inline-flex h-6 w-11 shrink-0 cursor-pointer items-center rounded-full p-0.5 transition-colors duration-200 ease-in-out focus:outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 ${
        checked ? 'bg-primary' : 'bg-muted border border-border'
      } ${disabled ? 'opacity-50 cursor-not-allowed' : ''}`}
    >
      <span
        className={`inline-block h-5 w-5 rounded-full bg-white shadow-md pointer-events-none transition-transform duration-200 ease-in-out ${
          checked ? 'translate-x-5' : 'translate-x-0'
        }`}
      />
    </button>
  );
}

function SectionCard({
  icon,
  title,
  children,
}: {
  icon: React.ReactNode;
  title: string;
  children: React.ReactNode;
}) {
  return (
    <div className="bg-card rounded-xl border border-border p-5 shadow-sm space-y-4">
      <div className="flex items-center gap-2.5 pb-3.5 border-b border-border/60">
        <div className="w-7 h-7 rounded-lg bg-primary/10 text-primary flex items-center justify-center shrink-0">
          {icon}
        </div>
        <h4 className="text-sm font-bold text-foreground m-0">{title}</h4>
      </div>
      {children}
    </div>
  );
}

function FieldRow({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="space-y-1.5">
      <label className="block text-xs font-semibold text-muted-foreground">
        {label}
      </label>
      {children}
    </div>
  );
}

function SwitchRow({
  title,
  description,
  checked,
  onToggle,
  isAr,
}: {
  title: string;
  description?: string;
  checked: boolean;
  onToggle: () => void;
  isAr: boolean;
}) {
  return (
    <div className="flex items-center justify-between p-3.5 rounded-lg border border-border bg-muted/40">
      <div>
        <p className="text-sm font-semibold text-foreground">{title}</p>
        {description && (
          <p className="text-xs text-muted-foreground mt-0.5">{description}</p>
        )}
      </div>
      <div className="flex items-center gap-2.5 shrink-0 ms-4">
        <span
          className={`text-xs font-semibold px-2 py-0.5 rounded-full border ${
            checked
              ? 'bg-emerald-50 text-emerald-700 border-emerald-200 dark:bg-emerald-950/50 dark:text-emerald-300 dark:border-emerald-800/60'
              : 'bg-muted text-muted-foreground border-border'
          }`}
        >
          {checked ? (isAr ? 'مفعلة' : 'Enabled') : (isAr ? 'معطلة' : 'Disabled')}
        </span>
        <PillSwitch checked={checked} onChange={onToggle} />
      </div>
    </div>
  );
}

function StatusBadge({
  enabled,
  locked,
  isAr,
}: {
  enabled: boolean;
  locked: boolean;
  isAr: boolean;
}) {
  if (locked) {
    return (
      <span className="inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full text-xs font-semibold bg-muted text-muted-foreground border border-border">
        <Lock className="w-3 h-3" />
        {isAr ? 'غير مشمولة' : 'Locked'}
      </span>
    );
  }
  if (enabled) {
    return (
      <span className="inline-flex items-center px-2.5 py-0.5 rounded-full text-xs font-semibold bg-emerald-50 text-emerald-700 border border-emerald-200 dark:bg-emerald-950/50 dark:text-emerald-300 dark:border-emerald-800/60">
        {isAr ? 'مفعلة' : 'Enabled'}
      </span>
    );
  }
  return (
    <span className="inline-flex items-center px-2.5 py-0.5 rounded-full text-xs font-semibold bg-muted text-muted-foreground border border-border">
      {isAr ? 'معطلة' : 'Disabled'}
    </span>
  );
}

// ─── Tab IDs ──────────────────────────────────────────────────────────────────

type TabId = 'company_identity' | 'branches' | 'financial_currency' | 'pos_hardware' | 'loyalty_program' | 'active_modules' | 'backup_restore';

// ─── Props ────────────────────────────────────────────────────────────────────

interface SettingsViewProps {
  lang?: 'en' | 'ar';
  warehouses?: WarehouseType[];
  currentUser?: UserProfile | null;
  mode?: 'personal' | 'system';
}

// ─── Main Component ───────────────────────────────────────────────────────────

export default function SettingsView({
  lang: propLang,
  warehouses: propWarehouses,
  currentUser: propCurrentUser,
  mode = 'system',
}: SettingsViewProps) {
  const { settings, effectiveLanguage, isAr, updateSetting, isSaving } = useSettings();
  const effectiveUser = propCurrentUser ?? getStoredAuthSession();
  const isSuperUser =
    effectiveUser?.role === 'SuperAdmin' || effectiveUser?.role === 'PlatformSuperAdmin';
  const canManageSystemSettings =
    isSuperUser ||
    checkUserHasPermission(resolveUserPermissions(effectiveUser), 'system.settings.manage');
  const isPersonalMode = mode === 'personal' || !canManageSystemSettings;

  const warehouses =
    propWarehouses && propWarehouses.length > 0 ? propWarehouses : getStoredWarehouses();

  // ── Local (isDirty) state ──────────────────────────────────────────────────
  const [localSettings, setLocalSettings] = useState({ ...settings });
  const isDirty = JSON.stringify(localSettings) !== JSON.stringify(settings);

  const setLocal = (key: string, value: unknown) =>
    setLocalSettings((prev) => ({ ...prev, [key]: value }));

  // ── Tab state ──────────────────────────────────────────────────────────────
  const [activeTab, setActiveTab] = useState<TabId>('company_identity');

  // ── Secondary currency UI state ────────────────────────────────────────────
  const [newCurrencyCode, setNewCurrencyCode] = useState<string>('USD');
  const [newCurrencyRate, setNewCurrencyRate] = useState<number>(1);

  // ── Danger zone state ─────────────────────────────────────────────────────
  const [isDangerModalOpen, setIsDangerModalOpen] = useState(false);
  const [confirmKeyword, setConfirmKeyword] = useState('');
  const [resetOwnerPassword, setResetOwnerPassword] = useState('');
  const [isResettingData, setIsResettingData] = useState(false);
  const [resetErrorMsg, setResetErrorMsg] = useState('');
  const [resetSelection, setResetSelection] = useState<SelectiveResetOptions>({
    salesAndReturns: false,
    purchases: false,
    suppliers: false,
    treasuryAndExpenses: false,
    productsAndStock: false,
    customersAndLoyalty: false,
    partners: false,
  });

  // ── Scale test state ──────────────────────────────────────────────────────
  const [testScaleBarcode, setTestScaleBarcode] = useState('2100105012503');
  const storedProducts = getStoredProducts();

  // ── Logo file ref ─────────────────────────────────────────────────────────
  const logoInputRef = useRef<HTMLInputElement>(null);

  // ── Feature flags & Subscription Plan ─────────────────────────────────────
  const [installedPrinters, setInstalledPrinters] = useState<string[]>([]);
  const [isLoadingPrinters, setIsLoadingPrinters] = useState(false);
  const { isFeatureEnabled } = useTenantFeatures();
  const {
    plan: activePlan,
    canAccess,
    isEntitled,
    isFeatureVisible,
    toggleFeatureVisibility,
    getRequiredPlan,
    openUpgradeModal,
  } = useTenantPlan();
  const [togglingModuleKey, setTogglingModuleKey] = useState<string | null>(null);
  const [expiryWarningDays, setExpiryWarningDays] = useState<number>(
    Number(effectiveUser?.features?.expiryAlertDaysWarning ?? 60)
  );
  const [expiryCriticalDays, setExpiryCriticalDays] = useState<number>(
    Number(effectiveUser?.features?.expiryAlertDaysCritical ?? 30)
  );
  const [posCriticalWarnDays, setPosCriticalWarnDays] = useState<number>(
    Number(effectiveUser?.features?.posCriticalExpiryWarningDays ?? 15)
  );
  const [allowExpiredSaleOverride, setAllowExpiredSaleOverride] = useState<boolean>(
    Boolean(effectiveUser?.features?.allowExpiredSaleOverride)
  );
  const [autoQuarantineExpired, setAutoQuarantineExpired] = useState<boolean>(
    effectiveUser?.features?.autoQuarantineExpiredBatches !== false
  );
  const [isSavingExpirySettings, setIsSavingExpirySettings] = useState<boolean>(false);

  React.useEffect(() => {
    const token = getStoredJwtToken();
    if (!token || !canManageSystemSettings || isPersonalMode) return;
    let cancelled = false;
    fetch('/api/company/settings', { headers: getTenantAuthHeaders() })
      .then(async (res) => {
        if (!res.ok) return null;
        return res.json();
      })
      .then((data) => {
        if (cancelled || !data) return;
        const f = data.features || data;
        if (typeof f.expiryAlertDaysWarning === 'number') setExpiryWarningDays(f.expiryAlertDaysWarning);
        if (typeof f.expiryAlertDaysCritical === 'number') setExpiryCriticalDays(f.expiryAlertDaysCritical);
        if (typeof f.posCriticalExpiryWarningDays === 'number') setPosCriticalWarnDays(f.posCriticalExpiryWarningDays);
        if (typeof f.allowExpiredSaleOverride === 'boolean') setAllowExpiredSaleOverride(f.allowExpiredSaleOverride);
        if (typeof f.autoQuarantineExpiredBatches === 'boolean') setAutoQuarantineExpired(f.autoQuarantineExpiredBatches);
      })
      .catch((err) => {
        console.warn('Failed to load expiry threshold settings:', err);
      });
    return () => {
      cancelled = true;
    };
  }, [canManageSystemSettings, isPersonalMode]);

  const handleSaveExpirySettings = async () => {
    const token = getStoredJwtToken();
    if (!token) {
      toast.error(getTranslation(settingsLang, 'errors.ERR_UNAUTHORIZED'));
      return;
    }
    setIsSavingExpirySettings(true);
    try {
      const res = await fetch('/api/company/settings', {
        method: 'PUT',
        headers: {
          ...getTenantAuthHeaders(),
          'Content-Type': 'application/json',
        },
        body: JSON.stringify({
          expiryAlertDaysWarning: expiryWarningDays,
          expiryAlertDaysCritical: expiryCriticalDays,
          posCriticalExpiryWarningDays: posCriticalWarnDays,
          allowExpiredSaleOverride,
          autoQuarantineExpiredBatches: autoQuarantineExpired,
        }),
      });
      if (!res.ok) {
        const body = await res.json().catch(() => null);
        const code = body?.errorCode || 'ERR_UNKNOWN';
        toast.error(getTranslation(settingsLang, `errors.${code}`, code));
        return;
      }

      const currentSession = getStoredAuthSession();
      if (currentSession?.features) {
        currentSession.features.expiryAlertDaysWarning = expiryWarningDays;
        currentSession.features.expiryAlertDaysCritical = expiryCriticalDays;
        currentSession.features.posCriticalExpiryWarningDays = posCriticalWarnDays;
        currentSession.features.allowExpiredSaleOverride = allowExpiredSaleOverride;
        currentSession.features.autoQuarantineExpiredBatches = autoQuarantineExpired;
        saveStoredAuthSession(currentSession);
        safeSet(KEYS.AUTH_SESSION, currentSession);
      }

      window.dispatchEvent(new CustomEvent('zilox_features_updated', {
        detail: {
          expiryAlertDaysWarning: expiryWarningDays,
          expiryAlertDaysCritical: expiryCriticalDays,
          posCriticalExpiryWarningDays: posCriticalWarnDays,
          allowExpiredSaleOverride,
          autoQuarantineExpiredBatches: autoQuarantineExpired,
        },
      }));
      window.dispatchEvent(new CustomEvent('zilox_query_invalidate', {
        detail: { queryKey: ['currentUser', 'auth', 'companySettings', 'tenantFeatures'] },
      }));
      toast.success(getTranslation(settingsLang, 'inventory.expiry.quarantineUpdated'));
    } catch {
      toast.error(getTranslation(settingsLang, 'errors.ERR.COMMON.ERR_NETWORK'));
    } finally {
      setIsSavingExpirySettings(false);
    }
  };
  const settingsLang: 'ar' | 'en' = propLang || (isAr ? 'ar' : 'en');
  const proPillLabel = getTranslation(settingsLang, 'plans.tiers.Business.shortName');
  const enterprisePillLabel = getTranslation(settingsLang, 'plans.tiers.Enterprise.shortName');
  const activePlanLabel =
    activePlan === 'Starter'
      ? getTranslation(settingsLang, 'plans.tiers.Starter.shortName')
      : activePlan === 'Enterprise'
      ? enterprisePillLabel
      : proPillLabel;
  // Barcode scales are enabled/available across all subscription plans and presets
  const isScaleAllowedBySuperAdmin = true;

  // Auto-heal / ensure barcode scales are unlocked in active session (System Admins only)
  React.useEffect(() => {
    if (!canManageSystemSettings || isPersonalMode) return;
    try {
      const currentSession = getStoredAuthSession();
      if (currentSession) {
        if (!currentSession.features) {
          currentSession.features = {
            enablePOS: true,
            multiWarehouse: true,
            maxWarehouses: 5,
            enableInstallments: true,
            enableSerialNumbers: false,
            enableVariants: false,
            enableMultiCurrency: true,
            enableCreditLimits: true,
            enableBarcodeScales: true,
            enableExpiryDates: false,
          };
        } else {
          currentSession.features.enableBarcodeScales = true;
        }
        saveStoredAuthSession(currentSession);
        safeSet(KEYS.AUTH_SESSION, currentSession);
        window.dispatchEvent(
          new CustomEvent('zilox_features_updated', {
            detail: { enableBarcodeScales: true },
          })
        );
      }
    } catch {}
  }, []);

  const currentScaleSettings: ScaleSettings = settings.scaleSettings || {
    enabled: true,
    prefix: '20,21,22,99',
    barcodeType: 'WEIGHT',
    itemCodeLength: 5,
    weightUnit: 'KG',
    directScaleBaudRate: 9600,
  };

  const [loyaltyForm, setLoyaltyForm] = useState<LoyaltySettings>(() =>
    settings.loyaltySettings || getStoredLoyaltySettings() || DEFAULT_LOYALTY_SETTINGS
  );
  const [isSavingLoyalty, setIsSavingLoyalty] = useState(false);

  // ── Self-Service Backup & Restore State ────────────────────────────────────
  const [lastBackupAt, setLastBackupAt] = useState<string | null>(() => {
    try {
      return localStorage.getItem('zilox_last_backup_at');
    } catch {
      return null;
    }
  });
  const [isExportingBackup, setIsExportingBackup] = useState(false);
  const [restoreFile, setRestoreFile] = useState<File | null>(null);
  const [restorePreviewMeta, setRestorePreviewMeta] = useState<{
    tenantName?: string;
    exportedAtUtc?: string;
    checksumSha256?: string;
  } | null>(null);
  const [restoreConfirmedCheck, setRestoreConfirmedCheck] = useState(false);
  const [restoreConfirmWord, setRestoreConfirmWord] = useState('');
  const [isRestoringBackup, setIsRestoringBackup] = useState(false);
  const [restoreErrorMsg, setRestoreErrorMsg] = useState('');
  const backupFileInputRef = useRef<HTMLInputElement>(null);

  React.useEffect(() => {
    if (!canManageSystemSettings || isPersonalMode) return;
    if (!canAccess('SelfServiceBackup')) return;
    const token = getAuthToken();
    if (!token) return;

    const headers = getTenantAuthHeaders();
    fetch('/api/tenant/backup/status', { headers })
      .then(res => (res.ok ? res.json() : null))
      .then(json => {
        const ts = json?.data?.lastBackupAt;
        if (ts) {
          setLastBackupAt(ts);
          try {
            localStorage.setItem('zilox_last_backup_at', ts);
          } catch {}
        }
      })
      .catch(() => {});
  }, [canAccess]);

  React.useEffect(() => {
    if (!canManageSystemSettings || isPersonalMode) return;
    const token = typeof window !== 'undefined'
      ? (localStorage.getItem('zilox_auth_token') || localStorage.getItem('logistock_erp_jwt_token'))
      : null;
    if (!token) return;
    let active = true;

    const syncLoyaltySettingsFromServer = () => {
      fetch('/api/loyalty/settings', {
        headers: { Authorization: `Bearer ${token}` }
      })
        .then(res => (res.ok ? res.json() : null))
        .then((remote) => {
          if (!active) return;
          if (remote && typeof remote.profitUnitAmount === 'number') {
            const synced: LoyaltySettings = {
              isLoyaltyEnabled: Boolean(remote.isLoyaltyEnabled),
              isRewardsCatalogEnabled: remote.isRewardsCatalogEnabled !== undefined ? Boolean(remote.isRewardsCatalogEnabled) : true,
              profitUnitAmount: Number(remote.profitUnitAmount) || 1000,
              pointsEarnedPerUnit: Number(remote.pointsEarnedPerUnit) || 10,
              pointsRedemptionUnit: Number(remote.pointsRedemptionUnit) || 100,
              currencyValuePerUnit: Number(remote.currencyValuePerUnit) || 1000,
              minRedeemablePoints: Number(remote.minRedeemablePoints) || 500,
              publicSlug: remote.publicSlug ?? undefined,
              appDisplayName: remote.appDisplayName ?? undefined,
              logoUrl: remote.logoUrl ?? undefined,
              brandColorHex: remote.brandColorHex || '#2563EB',
              welcomeBonusPoints: typeof remote.welcomeBonusPoints === 'number' ? remote.welcomeBonusPoints : 10,
              requirePinOnPosRedemption: remote.requirePinOnPosRedemption !== undefined ? Boolean(remote.requirePinOnPosRedemption) : true,
              installmentPointsPolicy: (remote.installmentPointsPolicy === 'NoPoints' || remote.installmentPointsPolicy === 'Immediate')
                ? remote.installmentPointsPolicy
                : 'FreezeUntilPaid'
            };
            setLoyaltyForm(synced);
            saveStoredLoyaltySettings(synced);
          }
        })
        .catch(() => {});
    };

    syncLoyaltySettingsFromServer();

    fetch('/api/tenant/tax-settings', {
      headers: { Authorization: `Bearer ${token}` }
    })
      .then(async (res) => {
        if (!res.ok) return null;
        return res.json();
      })
      .then((json) => {
        if (!active) return;
        const remote = json?.data ?? json;
        if (remote && typeof remote.isTaxEnabled === 'boolean') {
          setLocalSettings(prev => ({
            ...prev,
            isTaxEnabled: Boolean(remote.isTaxEnabled),
            taxRate: Number(remote.taxRate ?? 0)
          }));
          updateSetting('isTaxEnabled', Boolean(remote.isTaxEnabled), { silent: true });
          updateSetting('taxRate', Number(remote.taxRate ?? 0), { silent: true });
        }
      })
      .catch(() => {});

    window.addEventListener('zilox_realtime_loyalty', syncLoyaltySettingsFromServer);
    return () => {
      active = false;
      window.removeEventListener('zilox_realtime_loyalty', syncLoyaltySettingsFromServer);
    };
  }, []);

  const [isTogglingLoyalty, setIsTogglingLoyalty] = useState(false);

  const handleToggleLoyaltySwitch = async (patch: { isEnabled?: boolean; isRewardsCatalogEnabled?: boolean }) => {
    if (isTogglingLoyalty) return;
    const token = typeof window !== 'undefined'
      ? (localStorage.getItem('zilox_auth_token') || localStorage.getItem('logistock_erp_jwt_token'))
      : null;
    if (!token) return;
    const previousForm = loyaltyForm;
    const optimisticForm: LoyaltySettings = {
      ...loyaltyForm,
      isLoyaltyEnabled: patch.isEnabled !== undefined ? patch.isEnabled : loyaltyForm.isLoyaltyEnabled,
      isRewardsCatalogEnabled: patch.isRewardsCatalogEnabled !== undefined
        ? patch.isRewardsCatalogEnabled
        : (loyaltyForm.isRewardsCatalogEnabled ?? true),
    };
    setLoyaltyForm(optimisticForm);
    saveStoredLoyaltySettings(optimisticForm);
    setIsTogglingLoyalty(true);
    const uiLang = effectiveLanguage === 'en' ? 'en' : 'ar';
    try {
      const res = await fetch('/api/loyalty/settings/toggle', {
        method: 'PUT',
        headers: {
          'Content-Type': 'application/json',
          Authorization: `Bearer ${token}`
        },
        body: JSON.stringify(patch)
      });
      const json = await res.json().catch(() => null);
      if (!res.ok) {
        setLoyaltyForm(previousForm);
        saveStoredLoyaltySettings(previousForm);
        const code = json?.errorCode || 'ERR_LOYALTY_SETTINGS_UPDATE_FAILED';
        toast.error(getTranslation(uiLang, `errors.ERR.LOYALTY.${code}`, getTranslation(uiLang, `errors.${code}`, code)));
        return;
      }
      const remote = json?.data ?? json;
      const updated: LoyaltySettings = {
        ...loyaltyForm,
        isLoyaltyEnabled: remote?.isLoyaltyEnabled !== undefined ? Boolean(remote.isLoyaltyEnabled) : optimisticForm.isLoyaltyEnabled,
        isRewardsCatalogEnabled: remote?.isRewardsCatalogEnabled !== undefined
          ? Boolean(remote.isRewardsCatalogEnabled)
          : optimisticForm.isRewardsCatalogEnabled,
      };
      setLoyaltyForm(updated);
      saveStoredLoyaltySettings(updated);
      await updateSetting('loyaltySettings', updated, { silent: true });
      toast.success(getTranslation(uiLang, 'loyalty.toggle.toggleSaved'));
    } catch {
      setLoyaltyForm(previousForm);
      saveStoredLoyaltySettings(previousForm);
      toast.error(getTranslation(uiLang, 'errors.ERR_NETWORK_ERROR'));
    } finally {
      setIsTogglingLoyalty(false);
    }
  };

  const handleSaveLoyaltySettings = async () => {
    if (
      loyaltyForm.profitUnitAmount <= 0 ||
      loyaltyForm.pointsEarnedPerUnit < 0 ||
      loyaltyForm.pointsRedemptionUnit <= 0 ||
      loyaltyForm.currencyValuePerUnit < 0 ||
      loyaltyForm.minRedeemablePoints < 0
    ) {
      toast.error(getTranslation(effectiveLanguage === 'en' ? 'en' : 'ar', 'ui.loyalty.invalidConfigError'));
      return;
    }

    setIsSavingLoyalty(true);
    const uiLang = effectiveLanguage === 'en' ? 'en' : 'ar';
    try {
      const token = typeof window !== 'undefined'
        ? (localStorage.getItem('zilox_auth_token') || localStorage.getItem('logistock_erp_jwt_token'))
        : null;

      let savedSettings = loyaltyForm;
      if (token) {
        const res = await fetch('/api/loyalty/settings', {
          method: 'PUT',
          headers: {
            'Content-Type': 'application/json',
            Authorization: `Bearer ${token}`
          },
          body: JSON.stringify(loyaltyForm)
        });
        const json = await res.json().catch(() => null);
        if (!res.ok) {
          const code = json?.errorCode || 'ERR_LOYALTY_SETTINGS_UPDATE_FAILED';
          toast.error(getTranslation(uiLang, `errors.${code}`) || getTranslation(uiLang, 'ui.loyalty.invalidConfigError'));
          return;
        }
        if (json && typeof json.profitUnitAmount === 'number') {
          savedSettings = {
            ...loyaltyForm,
            isLoyaltyEnabled: json.isLoyaltyEnabled !== undefined ? Boolean(json.isLoyaltyEnabled) : loyaltyForm.isLoyaltyEnabled,
            isRewardsCatalogEnabled: json.isRewardsCatalogEnabled !== undefined ? Boolean(json.isRewardsCatalogEnabled) : (loyaltyForm.isRewardsCatalogEnabled ?? true),
            publicSlug: json.publicSlug ?? loyaltyForm.publicSlug,
            appDisplayName: json.appDisplayName ?? loyaltyForm.appDisplayName,
            logoUrl: json.logoUrl ?? loyaltyForm.logoUrl,
            brandColorHex: json.brandColorHex || loyaltyForm.brandColorHex || '#2563EB',
            welcomeBonusPoints: typeof json.welcomeBonusPoints === 'number' ? json.welcomeBonusPoints : loyaltyForm.welcomeBonusPoints
          };
          setLoyaltyForm(savedSettings);
        }
      }

      saveStoredLoyaltySettings(savedSettings);
      await updateSetting('loyaltySettings', savedSettings, { silent: true });
      toast.success(getTranslation(uiLang, 'ui.loyalty.saveSuccessToast'));
    } catch {
      toast.error(getTranslation(uiLang, 'errors.ERR_NETWORK_ERROR'));
    } finally {
      setIsSavingLoyalty(false);
    }
  };

  // ── Handlers ──────────────────────────────────────────────────────────────

  const loadInstalledPrinters = React.useCallback(async () => {
    if (!isDesktopApp()) {
      setInstalledPrinters([]);
      return;
    }
    setIsLoadingPrinters(true);
    try {
      const list = await getInstalledPrintersNative();
      setInstalledPrinters(Array.isArray(list) ? list : []);
    } catch {
      setInstalledPrinters([]);
    } finally {
      setIsLoadingPrinters(false);
    }
  }, []);

  React.useEffect(() => {
    if (activeTab === 'pos_hardware') {
      loadInstalledPrinters();
    }
  }, [activeTab, loadInstalledPrinters]);

  const handleSaveAll = async () => {
    const prepFieldsChanged =
      Boolean(localSettings.enablePrepSlipPrint) !== Boolean(settings.enablePrepSlipPrint) ||
      (localSettings.prepPrinterName || '') !== (settings.prepPrinterName || '') ||
      (localSettings.prepSlipPaperWidth || '80mm') !== (settings.prepSlipPaperWidth || '80mm');
    const returnPolicyDays = Number(localSettings.returnPolicyDays ?? 0);
    const returnDaysChanged = returnPolicyDays !== Number(settings.returnPolicyDays ?? 0);

    if (returnDaysChanged && (!Number.isInteger(returnPolicyDays) || returnPolicyDays < 0 || returnPolicyDays > 365)) {
      toast.error(getTranslation(settingsLang, 'invoiceSheet.settings.returnDaysInvalid'));
      return;
    }

    if ((prepFieldsChanged || returnDaysChanged) && canManageSystemSettings && !isPersonalMode && getStoredJwtToken()) {
      const prepRes = await fetch('/api/company/settings', {
        method: 'PUT',
        headers: getTenantAuthHeaders(),
        body: JSON.stringify({
          enablePrepSlipPrint: Boolean(localSettings.enablePrepSlipPrint),
          prepPrinterName: (localSettings.prepPrinterName || '').trim(),
          prepSlipPaperWidth: localSettings.prepSlipPaperWidth === '58mm' ? '58mm' : '80mm',
          returnPolicyDays,
        }),
      }).catch(() => null);

      if (!prepRes || !prepRes.ok) {
        toast.error(getTranslation(settingsLang, returnDaysChanged && !prepFieldsChanged ? 'invoiceSheet.settings.saveFailed' : 'prepSlip.saveFailed'));
        return;
      }

      const currentSession = getStoredAuthSession();
      if (currentSession) {
        currentSession.features = {
          ...(currentSession.features || {}),
          enablePrepSlipPrint: Boolean(localSettings.enablePrepSlipPrint),
          prepPrinterName: (localSettings.prepPrinterName || '').trim() || null,
          prepSlipPaperWidth: localSettings.prepSlipPaperWidth === '58mm' ? '58mm' : '80mm',
          returnPolicyDays,
        } as any;
        saveStoredAuthSession(currentSession);
        safeSet(KEYS.AUTH_SESSION, currentSession);
      }
      window.dispatchEvent(
        new CustomEvent('zilox_features_updated', {
          detail: {
            enablePrepSlipPrint: Boolean(localSettings.enablePrepSlipPrint),
            prepPrinterName: (localSettings.prepPrinterName || '').trim() || null,
            prepSlipPaperWidth: localSettings.prepSlipPaperWidth === '58mm' ? '58mm' : '80mm',
          },
        })
      );
    }

    // Persist all localSettings fields that differ from saved settings
    for (const key of Object.keys(localSettings) as (keyof typeof localSettings)[]) {
      if (JSON.stringify(localSettings[key]) !== JSON.stringify(settings[key])) {
        await updateSetting(key as any, localSettings[key], { silent: true });
      }
    }
    window.dispatchEvent(
      new CustomEvent('zilox_query_invalidate', {
        detail: { queryKey: ['currentUser', 'companySettings'] },
      })
    );
    toast.success(
      isAr
        ? 'تم حفظ الإعدادات وتحديث المنظومة بنجاح'
        : 'Settings saved and synchronized successfully'
    );
  };

  const handleDiscard = () => setLocalSettings({ ...settings });

  const handleUpdateScaleSetting = (key: keyof ScaleSettings, val: unknown) => {
    const updated = { ...currentScaleSettings, [key]: val };
    updateSetting('scaleSettings', updated);

    if (key === 'enabled') {
      const boolVal = Boolean(val);
      const currentSession = getStoredAuthSession();
      if (currentSession) {
        if (!currentSession.features) {
          currentSession.features = {
            enablePOS: true,
            multiWarehouse: true,
            maxWarehouses: 5,
            enableInstallments: true,
            enableSerialNumbers: false,
            enableVariants: false,
            enableMultiCurrency: true,
            enableCreditLimits: true,
            enableBarcodeScales: boolVal,
            enableExpiryDates: false,
          };
        } else {
          currentSession.features.enableBarcodeScales = boolVal;
        }
        saveStoredAuthSession(currentSession);
        safeSet(KEYS.AUTH_SESSION, currentSession);

        if (currentSession.tenantId) {
          updateTenantFeatures(currentSession.tenantId, {
            enableBarcodeScales: boolVal,
          }).catch(() => {});
        }
      }

      const token =
        typeof window !== 'undefined'
          ? localStorage.getItem('token') || localStorage.getItem('zilox_token')
          : null;
      if (token) {
        fetch('/api/company/settings', {
          method: 'PUT',
          headers: {
            'Content-Type': 'application/json',
            Authorization: `Bearer ${token}`,
          },
          body: JSON.stringify({ enableBarcodeScales: boolVal }),
        }).catch(() => {});
      }

      window.dispatchEvent(
        new CustomEvent('zilox_features_updated', { detail: { enableBarcodeScales: boolVal } })
      );
      window.dispatchEvent(
        new CustomEvent('zilox_query_invalidate', {
          detail: { queryKey: ['currentUser', 'auth', 'companySettings', 'tenantFeatures'] },
        })
      );
      window.dispatchEvent(new StorageEvent('storage', { key: KEYS.AUTH_SESSION }));
    }

    toast.success(
      getTranslation(settingsLang, 'common.saving', isAr ? 'تم اختبار الباركود بنجاح' : 'Done')
    );
  };

  const handleToggleSerialModule = async (nextVal: boolean) => {
    try {
      const currentSession = getStoredAuthSession();
      if (currentSession) {
        if (!currentSession.features) {
          currentSession.features = {
            enablePOS: true,
            multiWarehouse: true,
            maxWarehouses: 5,
            enableInstallments: true,
            enableSerialNumbers: nextVal,
            enableSerialTrackingModule: nextVal,
            enableVariants: false,
            enableMultiCurrency: true,
            enableCreditLimits: true,
            enableBarcodeScales: true,
            enableExpiryDates: false,
          };
        } else {
          currentSession.features.enableSerialNumbers = nextVal;
          currentSession.features.enableSerialTrackingModule = nextVal;
        }
        saveStoredAuthSession(currentSession);
        safeSet(KEYS.AUTH_SESSION, currentSession);

        if (currentSession.tenantId) {
          updateTenantFeatures(currentSession.tenantId, {
            enableSerialNumbers: nextVal,
          }).catch(() => {});
        }
      }

      const token =
        typeof window !== 'undefined'
          ? localStorage.getItem('zilox_auth_token') ||
            localStorage.getItem('logistock_erp_jwt_token') ||
            localStorage.getItem('token') ||
            localStorage.getItem('zilox_token')
          : null;
      if (token) {
        await fetch('/api/company/settings', {
          method: 'PUT',
          headers: {
            'Content-Type': 'application/json',
            Authorization: `Bearer ${token}`,
          },
          body: JSON.stringify({
            enableSerialNumbers: nextVal,
            enableSerialTrackingModule: nextVal,
          }),
        }).catch(() => {});
      }

      window.dispatchEvent(
        new CustomEvent('zilox_features_updated', {
          detail: { enableSerialNumbers: nextVal, enableSerialTrackingModule: nextVal },
        })
      );
      window.dispatchEvent(
        new CustomEvent('zilox_query_invalidate', {
          detail: { queryKey: ['currentUser', 'auth', 'companySettings', 'tenantFeatures'] },
        })
      );
      window.dispatchEvent(new StorageEvent('storage', { key: KEYS.AUTH_SESSION }));

      toast.success(
        getTranslation(
          isAr ? 'ar' : 'en',
          nextVal ? 'serialTracking.moduleEnabledToast' : 'serialTracking.moduleDisabledToast'
        )
      );
    } catch {
      // handled gracefully
    }
  };

  const handleLanguageChange = (newLang: string) => updateSetting('language', newLang);
  const handleThemeChange = (newTheme: SupportedTheme) => updateSetting('theme', newTheme);

  const handleToggleMultiCurrency = async () => {
    const nextVal = !settings.multiCurrencyEnabled;
    await updateSetting('multiCurrencyEnabled', nextVal);
    setLocal('multiCurrencyEnabled', nextVal);

    try {
      const keys = ['logistock_erp_v3_auth_session', 'zilox_auth_session'];
      keys.forEach((k) => {
        const raw = localStorage.getItem(k);
        if (raw) {
          const parsed = JSON.parse(raw);
          if (parsed) {
            if (parsed.features) parsed.features.enableMultiCurrency = nextVal;
            localStorage.setItem(k, JSON.stringify(parsed));
          }
        }
      });
      const tenantsRaw = localStorage.getItem('zilox_saas_tenants_registry_v1');
      if (tenantsRaw) {
        const tenants = JSON.parse(tenantsRaw);
        if (Array.isArray(tenants)) {
          const updated = tenants.map((t: any) =>
            t.features ? { ...t, features: { ...t.features, enableMultiCurrency: nextVal } } : t
          );
          localStorage.setItem('zilox_saas_tenants_registry_v1', JSON.stringify(updated));
        }
      }
    } catch {}

    toast.success(
      nextVal
        ? isAr
          ? 'تم تفعيل نظام تعدد العملات وأسعار الصرف'
          : 'Multi-currency enabled'
        : isAr
        ? 'تم إيقاف تعدد العملات واعتماد العملة الأساسية فقط'
        : 'Multi-currency disabled (Single Currency)'
    );
  };

  const handleAddSecondaryCurrency = () => {
    const registryMeta = CURRENCY_REGISTRY[newCurrencyCode];
    if (!registryMeta) return;
    const currentList = settings.secondaryCurrencies || [];
    if (currentList.some((c) => c.code === newCurrencyCode)) {
      toast.error(isAr ? 'العملة مضافة بالفعل' : 'Currency already added');
      return;
    }
    const updatedList: SecondaryCurrencyConfig[] = [
      ...currentList,
      {
        code: registryMeta.code,
        nameAr: registryMeta.nameAr,
        nameEn: registryMeta.nameEn,
        symbol: isAr ? registryMeta.symbolAr : registryMeta.symbolEn,
        exchangeRateVsBase: Number(newCurrencyRate) || 1,
      },
    ];
    updateSetting('secondaryCurrencies', updatedList);
    toast.success(isAr ? 'تم حفظ التغييرات' : 'Changes saved');
  };

  const handleRemoveSecondaryCurrency = (code: string) => {
    const updatedList = (settings.secondaryCurrencies || []).filter((c) => c.code !== code);
    updateSetting('secondaryCurrencies', updatedList);
    toast.success(isAr ? 'تم حفظ التغييرات' : 'Changes saved');
  };

  const handleUpdateSecondaryRate = (code: string, newRate: number) => {
    const updatedList = (settings.secondaryCurrencies || []).map((c) =>
      c.code === code ? { ...c, exchangeRateVsBase: newRate } : c
    );
    updateSetting('secondaryCurrencies', updatedList);
  };

  const resetUiLang: 'ar' | 'en' = isAr ? 'ar' : 'en';

  const effectiveResetSelection: SelectiveResetOptions = {
    salesAndReturns: Boolean(
      resetSelection.salesAndReturns ||
      resetSelection.productsAndStock ||
      resetSelection.customersAndLoyalty
    ),
    purchases: Boolean(
      resetSelection.purchases ||
      resetSelection.productsAndStock ||
      resetSelection.suppliers
    ),
    suppliers: Boolean(resetSelection.suppliers),
    treasuryAndExpenses: Boolean(resetSelection.treasuryAndExpenses),
    productsAndStock: Boolean(resetSelection.productsAndStock),
    customersAndLoyalty: Boolean(resetSelection.customersAndLoyalty),
    partners: Boolean(resetSelection.partners),
  };

  const anyResetModuleSelected = Boolean(
    effectiveResetSelection.salesAndReturns ||
    effectiveResetSelection.purchases ||
    effectiveResetSelection.suppliers ||
    effectiveResetSelection.treasuryAndExpenses ||
    effectiveResetSelection.productsAndStock ||
    effectiveResetSelection.customersAndLoyalty ||
    effectiveResetSelection.partners
  );

  const allResetModulesSelected = Boolean(
    effectiveResetSelection.salesAndReturns &&
    effectiveResetSelection.purchases &&
    effectiveResetSelection.suppliers &&
    effectiveResetSelection.treasuryAndExpenses &&
    effectiveResetSelection.productsAndStock &&
    effectiveResetSelection.customersAndLoyalty &&
    effectiveResetSelection.partners
  );

  const handleOpenDangerModal = () => {
    setConfirmKeyword('');
    setResetOwnerPassword('');
    setResetErrorMsg('');
    setResetSelection({
      salesAndReturns: false,
      purchases: false,
      suppliers: false,
      treasuryAndExpenses: false,
      productsAndStock: false,
      customersAndLoyalty: false,
      partners: false,
    });
    setIsDangerModalOpen(true);
  };

  const handleToggleAllResetModules = () => {
    const nextValue = !allResetModulesSelected;
    setResetSelection({
      salesAndReturns: nextValue,
      purchases: nextValue,
      suppliers: nextValue,
      treasuryAndExpenses: nextValue,
      productsAndStock: nextValue,
      customersAndLoyalty: nextValue,
      partners: nextValue,
    });
    setResetErrorMsg('');
  };

  const resolveResetErrorMessage = (code?: string | null): string => {
    if (!code) {
      return getTranslation(resetUiLang, 'errors.ERR.SYSTEM.ERR_TENANT_RESET_FAILED');
    }
    return getTranslation(
      resetUiLang,
      `errors.ERR.SYSTEM.${code}`,
      getTranslation(
        resetUiLang,
        `errors.ERR.AUTH.${code}`,
        getTranslation(
          resetUiLang,
          `errors.ERR.PRIVACY.${code}`,
          getTranslation(
            resetUiLang,
            `errors.ERR.SECURITY.${code}`,
            getTranslation(resetUiLang, `errors.${code}`, code)
          )
        )
      )
    );
  };

  const handleExecuteCleanSlate = async () => {
    if (isResettingData) return;
    if (!anyResetModuleSelected) {
      setResetErrorMsg(resolveResetErrorMessage('ERR_RESET_SELECTION_EMPTY'));
      return;
    }
    if (!resetOwnerPassword.trim()) {
      setResetErrorMsg(resolveResetErrorMessage('ERR_AUTH_PASSWORD_REQUIRED'));
      return;
    }
    if (!getStoredJwtToken()) {
      setResetErrorMsg(resolveResetErrorMessage('ERR_UNAUTHORIZED'));
      return;
    }

    setIsResettingData(true);
    setResetErrorMsg('');

    try {
      const headers = {
        ...getTenantAuthHeaders(),
        'Content-Type': 'application/json',
      };
      const res = await fetch('/api/company/reset-data', {
        method: 'POST',
        headers,
        body: JSON.stringify({
          salesAndReturns: Boolean(effectiveResetSelection.salesAndReturns),
          purchases: Boolean(effectiveResetSelection.purchases),
          suppliers: Boolean(effectiveResetSelection.suppliers),
          treasuryAndExpenses: Boolean(effectiveResetSelection.treasuryAndExpenses),
          productsAndStock: Boolean(effectiveResetSelection.productsAndStock),
          customersAndLoyalty: Boolean(effectiveResetSelection.customersAndLoyalty),
          partners: Boolean(effectiveResetSelection.partners),
          ownerPassword: resetOwnerPassword,
        }),
      });

      const json = await res.json().catch(() => null);
      if (!res.ok || json?.success === false) {
        const inferredCode =
          json?.errorCode ||
          (res.status === 401
            ? 'ERR_UNAUTHORIZED'
            : res.status === 403
              ? 'ERR_FORBIDDEN_ACTION'
              : null);
        const baseMsg = resolveResetErrorMessage(inferredCode);
        const step = json?.metadata?.step ? String(json.metadata.step) : `HTTP_${res.status}`;
        const sqlState = json?.metadata?.sqlState ? String(json.metadata.sqlState) : '';
        const table = json?.metadata?.table ? String(json.metadata.table) : '';
        const constraint = json?.metadata?.constraint ? String(json.metadata.constraint) : '';
        const diagParts = [step, sqlState, table, constraint].filter(Boolean);
        setResetErrorMsg(diagParts.length > 0 ? `${baseMsg} [${diagParts.join(' | ')}]` : baseMsg);
        return;
      }

      resetToCleanSlate(effectiveResetSelection);
      toast.success(getTranslation(resetUiLang, 'dangerZone.resetSuccessToast'));
      setIsDangerModalOpen(false);
      window.location.reload();
    } catch {
      setResetErrorMsg(getTranslation(resetUiLang, 'errors.ERR_NETWORK_ERROR'));
    } finally {
      setIsResettingData(false);
    }
  };

  const handleLogoUpload = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    const reader = new FileReader();
    reader.onload = (ev) => {
      const dataUrl = ev.target?.result as string;
      setLocal('logoUrl', dataUrl);
    };
    reader.readAsDataURL(file);
  };

  const handleDownloadTenantBackup = async () => {
    if (!canAccess('SelfServiceBackup')) {
      openUpgradeModal('Pro', 'SelfServiceBackup');
      return;
    }

    setIsExportingBackup(true);
    try {
      const token = getAuthToken();
      let downloadedFromServer = false;
      if (token) {
        const headers = getTenantAuthHeaders();
        delete headers['Content-Type'];
        const res = await fetch('/api/tenant/backup/export', { headers }).catch(() => null);
        if (res && res.ok) {
          const blob = await res.blob();
          const disposition = res.headers.get('Content-Disposition') || '';
          const match = disposition.match(/filename="?([^"]+)"?/i);
          const filename = match?.[1] || `zilox_backup_${new Date().toISOString().slice(0, 10)}.json`;

          const url = URL.createObjectURL(blob);
          const a = document.createElement('a');
          a.href = url;
          a.download = filename;
          document.body.appendChild(a);
          a.click();
          document.body.removeChild(a);
          URL.revokeObjectURL(url);
          downloadedFromServer = true;
        } else if (res && res.status < 500) {
          const errJson = await res.json().catch(() => null);
          const errCode = errJson?.errorCode || 'ERR_INVALID_BACKUP_FILE';
          toast.error(getTranslation(settingsLang, `errors.ERR.BACKUP.${errCode}`, getTranslation(settingsLang, 'backup.downloadErrorToast')));
          return;
        }
      }

      if (!downloadedFromServer) {
        const session = getStoredAuthSession();
        const backupPayload = {
          settings,
          warehouses: getStoredWarehouses(),
          products: getStoredProducts(),
          customers: getStoredCustomers(),
          sales: getStoredInvoices(),
          invoices: getStoredInvoices(),
          transactions: getStoredTransactions(),
        };
        const rawPayload = JSON.stringify(backupPayload);
        let checksumHex = `local-${rawPayload.length.toString(16)}`;
        if (typeof window !== 'undefined' && window.crypto?.subtle) {
          const digest = await window.crypto.subtle.digest('SHA-256', new TextEncoder().encode(rawPayload));
          checksumHex = Array.from(new Uint8Array(digest)).map(b => b.toString(16).padStart(2, '0')).join('');
        }
        const archive = {
          schemaVersion: '1.0',
          tenantId: session?.tenantId || 'local',
          tenantSlug: session?.tenantSlug || 'local',
          tenantName: session?.tenantName || settings.organizationName || 'ZiloX Store',
          exportedAtUtc: new Date().toISOString(),
          checksumSha256: checksumHex,
          data: backupPayload,
        };
        const blob = new Blob([JSON.stringify(archive, null, 2)], { type: 'application/json' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `zilox_backup_${new Date().toISOString().slice(0, 10)}.json`;
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        URL.revokeObjectURL(url);
        recordLocalAuditLog({
          actionType: 'BACKUP_EXPORT',
          entityName: 'tenants',
          entityId: archive.tenantSlug,
          newValues: { checksumSha256: checksumHex, productsCount: backupPayload.products.length }
        });
      }

      const nowIso = new Date().toISOString();
      setLastBackupAt(nowIso);
      try {
        localStorage.setItem('zilox_last_backup_at', nowIso);
      } catch {}
      toast.success(getTranslation(settingsLang, 'backup.downloadSuccessToast'));
    } catch {
      toast.error(getTranslation(settingsLang, 'backup.downloadErrorToast'));
    } finally {
      setIsExportingBackup(false);
    }
  };

  const handleSelectRestoreBackupFile = async (file: File | null) => {
    setRestoreErrorMsg('');
    setRestorePreviewMeta(null);
    setRestoreFile(file);
    if (!file) return;

    try {
      const text = await file.text();
      const parsed = JSON.parse(text);
      if (!parsed || !parsed.schemaVersion || !parsed.data || !parsed.checksumSha256) {
        setRestoreErrorMsg(getTranslation(settingsLang, 'errors.ERR.BACKUP.ERR_INVALID_BACKUP_FILE'));
        return;
      }
      setRestorePreviewMeta({
        tenantName: parsed.tenantName || parsed.tenantSlug || '—',
        exportedAtUtc: parsed.exportedAtUtc,
        checksumSha256: parsed.checksumSha256,
      });
    } catch {
      setRestoreErrorMsg(getTranslation(settingsLang, 'errors.ERR.BACKUP.ERR_INVALID_BACKUP_FILE'));
    }
  };

  const handleExecuteTenantRestore = async () => {
    if (!canAccess('SelfServiceBackup')) {
      openUpgradeModal('Pro', 'SelfServiceBackup');
      return;
    }
    if (!restoreFile || !restoreConfirmedCheck) return;

    const expectedKeyword = getTranslation(settingsLang, 'backup.confirmKeywordValue');
    if (
      restoreConfirmWord.trim() !== expectedKeyword &&
      restoreConfirmWord.trim().toUpperCase() !== 'RESTORE' &&
      restoreConfirmWord.trim() !== 'استعادة'
    ) {
      return;
    }

    setIsRestoringBackup(true);
    setRestoreErrorMsg('');
    try {
      const token = getAuthToken();
      let restoredOnServer = false;
      if (token) {
        const headers = getTenantAuthHeaders();
        delete headers['Content-Type'];
        const formData = new FormData();
        formData.append('file', restoreFile);

        const res = await fetch('/api/tenant/backup/restore', {
          method: 'POST',
          headers,
          body: formData,
        }).catch(() => null);
        if (res && res.ok) {
          const json = await res.json().catch(() => null);
          if (!json?.success) {
            const code = json?.errorCode || 'ERR_BACKUP_RESTORE_FAILED';
            setRestoreErrorMsg(getTranslation(settingsLang, `errors.ERR.BACKUP.${code}`, code));
            return;
          }
          restoredOnServer = true;
        } else if (res && res.status < 500) {
          const json = await res.json().catch(() => null);
          const code = json?.errorCode || 'ERR_BACKUP_RESTORE_FAILED';
          setRestoreErrorMsg(getTranslation(settingsLang, `errors.ERR.BACKUP.${code}`, code));
          return;
        }
      }

      if (!restoredOnServer) {
        const parsed = JSON.parse(await restoreFile.text());
        const d = parsed?.data || {};
        if (Array.isArray(d.products)) saveStoredProducts(d.products);
        if (Array.isArray(d.invoices) || Array.isArray(d.sales)) saveStoredInvoices(d.invoices || d.sales);
        if (Array.isArray(d.transactions)) saveStoredTransactions(d.transactions);
        if (Array.isArray(d.warehouses)) saveStoredWarehouses(d.warehouses);
        if (Array.isArray(d.customers)) saveStoredCustomers(d.customers);
        recordLocalAuditLog({
          actionType: 'BACKUP_RESTORE',
          entityName: 'tenants',
          entityId: parsed?.tenantSlug || 'local',
          newValues: { productsCount: Array.isArray(d.products) ? d.products.length : 0 }
        });
      }

      toast.success(getTranslation(settingsLang, 'backup.restoreSuccessToast'));
      setRestoreFile(null);
      setRestorePreviewMeta(null);
      setRestoreConfirmedCheck(false);
      setRestoreConfirmWord('');
      window.dispatchEvent(new CustomEvent('zilox_query_invalidate'));
    } catch {
      setRestoreErrorMsg(getTranslation(settingsLang, 'errors.ERR.BACKUP.ERR_BACKUP_RESTORE_FAILED'));
    } finally {
      setIsRestoringBackup(false);
    }
  };

  // ── Tab definitions ────────────────────────────────────────────────────────

  const tabs: {
    id: TabId;
    icon: React.ReactNode;
    labelAr: string;
    labelEn: string;
    locked?: boolean;
    pillLabel?: string;
    onLockedClick?: () => void;
  }[] = [
    {
      id: 'company_identity',
      icon: <Building2 className="w-4 h-4" />,
      labelAr: 'هوية المنشأة والفواتير',
      labelEn: 'Identity & Invoices',
    },
    {
      id: 'branches',
      icon: <Building2 className="w-4 h-4" />,
      labelAr: getTranslation('ar', 'branches.tabTitle'),
      labelEn: getTranslation('en', 'branches.tabTitle'),
    },
    {
      id: 'financial_currency',
      icon: <DollarSign className="w-4 h-4" />,
      labelAr: 'المالية والعملات',
      labelEn: 'Finance & Currencies',
      locked: !canAccess('MultiCurrency'),
      pillLabel: proPillLabel,
    },
    {
      id: 'pos_hardware',
      icon: <Printer className="w-4 h-4" />,
      labelAr: 'نقاط البيع والأجهزة',
      labelEn: 'POS & Hardware',
    },
    {
      id: 'loyalty_program',
      icon: <Award className="w-4 h-4" />,
      labelAr: getTranslation('ar', 'ui.loyalty.tabTitle'),
      labelEn: getTranslation('en', 'ui.loyalty.tabTitle'),
      locked: !canAccess('LoyaltyPoints'),
      pillLabel: proPillLabel,
      onLockedClick: () => openUpgradeModal('Pro', 'ERR_PLAN_FEATURE_LOCKED', undefined, 'LoyaltyPoints'),
    },
    {
      id: 'active_modules',
      icon: <Puzzle className="w-4 h-4" />,
      labelAr: getTranslation('ar', 'serialTracking.additionalFeaturesTab'),
      labelEn: getTranslation('en', 'serialTracking.additionalFeaturesTab'),
    },
    {
      id: 'backup_restore',
      icon: <DatabaseBackup className="w-4 h-4" />,
      labelAr: getTranslation('ar', 'backup.tabLabel'),
      labelEn: getTranslation('en', 'backup.tabLabel'),
      locked: !canAccess('SelfServiceBackup'),
      pillLabel: enterprisePillLabel,
      onLockedClick: () => openUpgradeModal('Enterprise', 'ERR_PLAN_FEATURE_LOCKED', undefined, 'SelfServiceBackup'),
    },
  ];

  // ── Render ─────────────────────────────────────────────────────────────────

  if (isPersonalMode && effectiveUser) {
    return (
      <PersonalAccountSettingsPanel
        user={effectiveUser}
        lang={settingsLang}
        unauthorizedSystemNotice={mode === 'system' && !canManageSystemSettings}
      />
    );
  }

  return (
    <div className="max-w-5xl mx-auto w-full pb-24">
      {/* Page Header */}
      <div className="flex items-center justify-between flex-wrap gap-3 pb-4 border-b border-border mb-5">
        <div className="flex items-center gap-2.5">
          <div className="w-8 h-8 rounded-lg bg-primary/10 text-primary flex items-center justify-center">
            <Settings className="w-4 h-4" />
          </div>
          <div>
            <h2 className="text-lg font-bold text-foreground m-0 leading-tight">
              {isAr ? 'إعدادات المنظومة' : 'System Settings'}
            </h2>
            <p className="text-xs text-muted-foreground mt-0.5">
              {isAr
                ? 'إدارة تفضيلات الواجهة، العمليات التشغيلية، والبيانات العامة'
                : 'Manage system preferences, operations, and general configurations'}
            </p>
          </div>
        </div>

        <div className="flex items-center gap-2.5 flex-wrap">
          <button
            type="button"
            onClick={() => openUpgradeModal()}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-full text-xs font-bold border border-primary/30 bg-primary/10 text-primary hover:bg-primary/15 transition-colors cursor-pointer"
          >
            <Sparkles className="w-3.5 h-3.5" />
            <span>{activePlanLabel}</span>
          </button>
          <div
            className={`inline-flex items-center gap-2 px-3 py-1.5 rounded-full text-xs font-semibold border transition-all ${
              isSaving
                ? 'bg-primary/10 text-primary border-primary/25'
                : 'bg-emerald-50 text-emerald-700 border-emerald-200 dark:bg-emerald-950/50 dark:text-emerald-300 dark:border-emerald-800/60'
            }`}
          >
            {isSaving ? (
              <>
                <Loader2 className="w-3.5 h-3.5 animate-spin" />
                <span>{isAr ? 'جاري الحفظ...' : 'Saving...'}</span>
              </>
            ) : (
              <>
                <CheckCircle2 className="w-3.5 h-3.5" />
                <span>{isAr ? 'تم حفظ التغييرات' : 'All changes saved'}</span>
              </>
            )}
          </div>
        </div>
      </div>

      {/* Tab Bar */}
      <div className="flex gap-1 border-b border-border mb-6 overflow-x-auto">
        {tabs.map((tab) => {
          const isLockedAction = Boolean(tab.locked && tab.onLockedClick);
          return (
            <button
              key={tab.id}
              type="button"
              onClick={() => {
                if (isLockedAction && tab.onLockedClick) {
                  tab.onLockedClick();
                  return;
                }
                setActiveTab(tab.id);
              }}
              className={`flex items-center gap-2 px-4 py-2.5 text-sm font-medium whitespace-nowrap transition-colors border-b-2 -mb-px focus:outline-none cursor-pointer ${
                isLockedAction
                  ? 'border-transparent text-muted-foreground/80 hover:text-foreground'
                  : activeTab === tab.id
                  ? 'border-primary text-primary font-semibold'
                  : 'border-transparent text-muted-foreground hover:text-foreground'
              }`}
            >
              {tab.icon}
              <span>{isAr ? tab.labelAr : tab.labelEn}</span>
              {tab.locked && (
                <span className="inline-flex items-center gap-1 px-1.5 py-0.5 rounded-md text-[10px] font-bold bg-muted text-muted-foreground border border-border">
                  <Lock className="w-2.5 h-2.5" />
                  <span>{tab.pillLabel || proPillLabel}</span>
                </span>
              )}
            </button>
          );
        })}
      </div>

      {/* ── TAB 1: Company Identity ───────────────────────────────────────── */}
      {activeTab === 'company_identity' && (
        <div className="space-y-5">
          {/* Card A — Basic Info */}
          <SectionCard
            icon={<Building2 className="w-4 h-4" />}
            title={isAr ? 'المعلومات الأساسية' : 'Basic Information'}
          >
            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              <FieldRow label={isAr ? 'اسم الشركة' : 'Organization Name'}>
                <input
                  type="text"
                  className={INPUT_CLS}
                  value={localSettings.organizationName || ''}
                  onChange={(e) => setLocal('organizationName', e.target.value)}
                  placeholder={isAr ? 'اسم المنشأة...' : 'Organization name...'}
                />
              </FieldRow>
              <FieldRow label={isAr ? 'رقم الهاتف' : 'Phone Number'}>
                <input
                  type="text"
                  className={INPUT_CLS}
                  value={localSettings.phone || ''}
                  onChange={(e) => setLocal('phone', e.target.value)}
                  placeholder={isAr ? 'رقم الهاتف...' : 'Phone number...'}
                />
              </FieldRow>
              <FieldRow label={isAr ? 'العنوان' : 'Address'}>
                <input
                  type="text"
                  className={INPUT_CLS}
                  value={localSettings.address || ''}
                  onChange={(e) => setLocal('address', e.target.value)}
                  placeholder={isAr ? 'عنوان المنشأة...' : 'Business address...'}
                />
              </FieldRow>
              <FieldRow label={isAr ? 'الرقم الضريبي / السجل التجاري' : 'Tax / Registration Number'}>
                <input
                  type="text"
                  className={INPUT_CLS}
                  value={localSettings.taxNumber || ''}
                  onChange={(e) => setLocal('taxNumber', e.target.value)}
                  placeholder={isAr ? 'الرقم الضريبي (اختياري)' : 'Tax number (optional)'}
                />
              </FieldRow>
              <FieldRow label={isAr ? 'دولة العمليات' : 'Operating Country'}>
                <select
                  className={INPUT_CLS}
                  value={localSettings.tenantCountryCode || 'IQ'}
                  onChange={(e) => setLocal('tenantCountryCode', e.target.value)}
                >
                  {WORLD_COUNTRIES.map((c) => (
                    <option key={c.code} value={c.code}>
                      {isAr ? c.nameAr : c.nameEn}
                    </option>
                  ))}
                </select>
              </FieldRow>
            </div>
          </SectionCard>

          {/* Card B — Logo & Receipt Design */}
          <SectionCard
            icon={<Receipt className="w-4 h-4" />}
            title={isAr ? 'الشعار وتصميم الوصل' : 'Logo & Receipt Design'}
          >
            {/* Logo Upload */}
            <div className="space-y-2">
              <label className="block text-xs font-semibold text-muted-foreground">
                {isAr ? 'شعار المنشأة' : 'Organization Logo'}
              </label>
              <div
                className="flex flex-col items-center justify-center gap-2 p-6 rounded-lg border-2 border-dashed border-border bg-muted/40 cursor-pointer hover:border-primary/50 transition-colors"
                onClick={() => logoInputRef.current?.click()}
              >
                {localSettings.logoUrl ? (
                  <img
                    src={localSettings.logoUrl}
                    alt="logo"
                    className="max-h-20 object-contain rounded"
                  />
                ) : (
                  <>
                    <Upload className="w-6 h-6 text-muted-foreground" />
                    <p className="text-xs text-muted-foreground">
                      {isAr ? 'انقر لرفع الشعار (PNG, JPG)' : 'Click to upload logo (PNG, JPG)'}
                    </p>
                  </>
                )}
              </div>
              <input
                ref={logoInputRef}
                type="file"
                accept="image/*"
                className="hidden"
                onChange={handleLogoUpload}
              />
              {localSettings.logoUrl && (
                <button
                  type="button"
                  onClick={() => setLocal('logoUrl', '')}
                  className="text-xs text-destructive hover:opacity-80 font-medium"
                >
                  {isAr ? 'إزالة الشعار' : 'Remove logo'}
                </button>
              )}
            </div>

            {/* Receipt Header / Footer */}
            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              <FieldRow label={isAr ? 'ترويسة الوصل' : 'Receipt Header'}>
                <textarea
                  rows={3}
                  className="w-full rounded-lg border border-border bg-background ps-3 pe-3 pt-2 text-sm text-foreground font-medium focus:outline-none focus:ring-2 focus:ring-ring/30 focus:border-primary transition-colors resize-none"
                  value={localSettings.receiptHeader || ''}
                  onChange={(e) => setLocal('receiptHeader', e.target.value)}
                  placeholder={isAr ? 'نص الترويسة على الوصل...' : 'Receipt header text...'}
                />
              </FieldRow>
              <FieldRow label={isAr ? 'تذييل الوصل' : 'Receipt Footer'}>
                <textarea
                  rows={3}
                  className="w-full rounded-lg border border-border bg-background ps-3 pe-3 pt-2 text-sm text-foreground font-medium focus:outline-none focus:ring-2 focus:ring-ring/30 focus:border-primary transition-colors resize-none"
                  value={localSettings.receiptFooter || ''}
                  onChange={(e) => setLocal('receiptFooter', e.target.value)}
                  placeholder={isAr ? 'نص التذييل على الوصل...' : 'Receipt footer text...'}
                />
              </FieldRow>
              <FieldRow label={getTranslation(settingsLang, 'invoiceSheet.settings.returnDaysLabel')}>
                <div className="space-y-1">
                  <input
                    type="number"
                    min={0}
                    max={365}
                    step={1}
                    inputMode="numeric"
                    dir="ltr"
                    disabled={!canManageSystemSettings || isPersonalMode}
                    className={INPUT_CLS}
                    value={String(localSettings.returnPolicyDays ?? 0)}
                    onChange={(e) => setLocal('returnPolicyDays', e.target.value === '' ? 0 : Number(e.target.value))}
                  />
                  <p className="text-xs text-muted-foreground">{getTranslation(settingsLang, 'invoiceSheet.settings.returnDaysHint')}</p>
                </div>
              </FieldRow>
            </div>

            {/* Language & Theme (instant sync, not isDirty) */}
            <div className="grid grid-cols-1 md:grid-cols-2 gap-4 pt-2 border-t border-border/60">
              <FieldRow label={isAr ? 'لغة الواجهة' : 'Interface Language'}>
                <div className="flex items-center gap-2">
                  <Languages className="w-4 h-4 text-muted-foreground shrink-0" />
                  <select
                    className={INPUT_CLS}
                    value={effectiveLanguage}
                    onChange={(e) => handleLanguageChange(e.target.value)}
                  >
                    {SUPPORTED_LANGUAGES.map((langItem) => (
                      <option key={langItem.code} value={langItem.code}>
                        {langItem.nativeName} ({langItem.englishName})
                      </option>
                    ))}
                  </select>
                </div>
              </FieldRow>
              <FieldRow label={isAr ? 'المظهر' : 'Theme'}>
                <div className="flex gap-2">
                  {(
                    [
                      { val: 'light', icon: <Sun className="w-3.5 h-3.5" />, ar: 'فاتح', en: 'Light' },
                      { val: 'dark', icon: <Moon className="w-3.5 h-3.5" />, ar: 'داكن', en: 'Dark' },
                      { val: 'system', icon: <Monitor className="w-3.5 h-3.5" />, ar: 'تلقائي', en: 'Auto' },
                    ] as const
                  ).map((t) => (
                    <button
                      key={t.val}
                      type="button"
                      onClick={() => handleThemeChange(t.val as SupportedTheme)}
                      className={`flex-1 flex items-center justify-center gap-1.5 h-10 rounded-lg text-xs font-semibold border transition-all ${
                        settings.theme === t.val
                          ? 'border-primary bg-primary/10 text-primary'
                          : 'border-border bg-background text-muted-foreground hover:text-foreground'
                      }`}
                    >
                      {t.icon}
                      <span>{isAr ? t.ar : t.en}</span>
                    </button>
                  ))}
                </div>
              </FieldRow>
            </div>
          </SectionCard>

          {/* Data & Backup */}
          <SectionCard
            icon={<Download className="w-4 h-4" />}
            title={isAr ? 'إدارة البيانات والنسخ الاحتياطي' : 'Data & Backup Management'}
          >
            <div className="flex items-center justify-between flex-wrap gap-3 p-3.5 rounded-lg border border-border bg-muted/40">
              <div>
                <p className="text-sm font-semibold text-foreground">
                  {isAr ? 'تصدير واستعادة بيانات النظام' : 'Export & Restore System Data'}
                </p>
                <p className="text-xs text-muted-foreground mt-0.5">
                  {isAr
                    ? 'تصدير السجلات أو استعادة البيانات التجريبية'
                    : 'Export records or restore default configurations'}
                </p>
              </div>
              <button
                type="button"
                className="inline-flex items-center gap-2 h-9 px-4 rounded-lg border border-border bg-card text-sm font-semibold text-foreground hover:bg-muted transition-colors"
                onClick={() => {
                  const data = {
                    settings,
                    products: getStoredProducts(),
                    invoices: getStoredInvoices(),
                    transactions: getStoredTransactions(),
                    exportedAt: new Date().toISOString(),
                  };
                  const blob = new Blob([JSON.stringify(data, null, 2)], {
                    type: 'application/json',
                  });
                  const url = URL.createObjectURL(blob);
                  const a = document.createElement('a');
                  a.href = url;
                  a.download = `zilox_backup_${new Date().toISOString().slice(0, 10)}.json`;
                  a.click();
                }}
              >
                <Download className="w-4 h-4" />
                <span>{isAr ? 'تصدير نسخة احتياطية' : 'Export Backup'}</span>
              </button>
            </div>
          </SectionCard>

          <TenantPrivacyCard lang={isAr ? 'ar' : 'en'} />

          {/* Danger Zone */}
          <div className="bg-red-50/40 dark:bg-red-950/10 rounded-xl border border-red-200/60 dark:border-red-800/30 p-5 space-y-4">
            <div className="flex items-center gap-2.5 pb-3.5 border-b border-red-200/40 dark:border-red-800/20">
              <div className="w-7 h-7 rounded-lg bg-red-100 dark:bg-red-950/40 text-red-600 flex items-center justify-center shrink-0">
                <AlertTriangle className="w-4 h-4" />
              </div>
              <h4 className="text-sm font-bold text-red-800 dark:text-red-400 m-0">
                {isAr ? 'منطقة العمليات الحساسة' : 'Danger Zone'}
              </h4>
            </div>
            <div className="flex items-center justify-between flex-wrap gap-3">
              <div>
                <p className="text-sm font-semibold text-red-800 dark:text-red-400">
                  {getTranslation(resetUiLang, 'dangerZone.sectionTitle')}
                </p>
                <p className="text-xs text-red-600/80 dark:text-red-500/80 mt-0.5">
                  {getTranslation(resetUiLang, 'dangerZone.sectionDesc')}
                </p>
              </div>
              <button
                type="button"
                onClick={handleOpenDangerModal}
                className="inline-flex items-center gap-2 h-9 px-4 rounded-lg bg-red-600 hover:bg-red-700 text-white text-sm font-semibold transition-colors"
              >
                <Trash2 className="w-4 h-4" />
                <span>{getTranslation(resetUiLang, 'dangerZone.openModalBtn')}</span>
              </button>
            </div>
          </div>
        </div>
      )}

      {/* ── TAB 2: Financial & Currency ───────────────────────────────────── */}
      {activeTab === 'financial_currency' && (
        <div className="space-y-5">
          {/* Card A — Base Currency */}
          <SectionCard
            icon={<Coins className="w-4 h-4" />}
            title={isAr ? 'العملة الأساسية' : 'Base Currency'}
          >
            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              <FieldRow label={isAr ? 'العملة الأساسية للنظام' : 'Base System Currency'}>
                <select
                  className={INPUT_CLS}
                  value={localSettings.baseCurrency}
                  onChange={(e) => setLocal('baseCurrency', e.target.value as SupportedCurrency)}
                >
                  {Object.values(CURRENCY_REGISTRY).map((curr) => (
                    <option key={curr.code} value={curr.code}>
                      {isAr ? `${curr.nameAr} (${curr.code})` : `${curr.code} - ${curr.nameEn}`}
                    </option>
                  ))}
                </select>
              </FieldRow>
              <FieldRow label={isAr ? 'سعر صرف الدولار (USD)' : 'USD Exchange Rate'}>
                <input
                  type="number"
                  step="1"
                  min="1"
                  className={INPUT_CLS}
                  value={localSettings.exchangeRateUsdToIqd || 1520}
                  onChange={(e) => setLocal('exchangeRateUsdToIqd', Number(e.target.value))}
                />
              </FieldRow>
              <FieldRow label={isAr ? 'طريقة احتساب تكلفة المخزون' : 'Cost Valuation Method'}>
                <select
                  className={INPUT_CLS}
                  value={
                    localSettings.costValuationMethod === 'WAVG'
                      ? 'WEIGHTED_AVERAGE'
                      : localSettings.costValuationMethod
                  }
                  onChange={(e) => setLocal('costValuationMethod', e.target.value)}
                >
                  <option value="FIFO">
                    {isAr ? 'الوارد أولاً يصرف أولاً (FIFO)' : 'First-In, First-Out (FIFO)'}
                  </option>
                  <option value="WEIGHTED_AVERAGE">
                    {isAr ? 'المتوسط المرجح' : 'Weighted Average'}
                  </option>
                </select>
              </FieldRow>
              <FieldRow label={isAr ? 'معيار طباعة الباركود' : 'Default Barcode Format'}>
                <select
                  className={INPUT_CLS}
                  value={
                    localSettings.barcodeFormat === 'CODE128'
                      ? 'CODE_128'
                      : localSettings.barcodeFormat === 'EAN13'
                      ? 'EAN_13'
                      : localSettings.barcodeFormat === 'QR'
                      ? 'QR_CODE'
                      : localSettings.barcodeFormat
                  }
                  onChange={(e) => setLocal('barcodeFormat', e.target.value)}
                >
                  <option value="CODE_128">{isAr ? 'كود 128 (قياسي)' : 'Code 128'}</option>
                  <option value="EAN_13">{isAr ? 'EAN-13 (دولي)' : 'EAN-13'}</option>
                  <option value="QR_CODE">
                    {isAr ? 'رمز الاستجابة السريعة (QR)' : 'QR Code'}
                  </option>
                </select>
              </FieldRow>
            </div>
          </SectionCard>

          {/* Card B — Auto Rounding */}
          <SectionCard
            icon={<Calculator className="w-4 h-4" />}
            title={isAr ? 'التقريب التلقائي' : 'Auto Rounding'}
          >
            <SwitchRow
              title={isAr ? 'التقريب التلقائي لأقرب 250 د.ع' : 'Auto-round to nearest 250 IQD'}
              description={
                isAr
                  ? 'يُقرِّب المبلغ الكلي تلقائياً عند الدفع النقدي للتخلص من الكسور الصغيرة'
                  : 'Automatically round cash payments to nearest 250 IQD fraction'
              }
              checked={Boolean(localSettings.autoRoundCash)}
              onToggle={() => setLocal('autoRoundCash', !localSettings.autoRoundCash)}
              isAr={isAr}
            />
          </SectionCard>

          {/* Card C — Multi-Currency */}
          <SectionCard
            icon={<ArrowLeftRight className="w-4 h-4" />}
            title={isAr ? 'تعدد العملات' : 'Multi-Currency'}
          >
            {!canAccess('MultiCurrency') ? (
              <button
                type="button"
                onClick={() => openUpgradeModal('Pro', 'MultiCurrency')}
                className="w-full flex items-center justify-between p-3.5 rounded-lg border border-border bg-muted/40 hover:bg-muted/60 transition-colors cursor-pointer text-start"
              >
                <div>
                  <p className="text-sm font-semibold text-foreground">
                    {isAr ? 'تفعيل تعدد العملات' : 'Enable Multi-Currency'}
                  </p>
                  <p className="text-xs text-muted-foreground mt-0.5">
                    {isAr
                      ? 'إتاحة تسجيل المعاملات وتحديد أسعار صرف عملات ثانوية مقابل العملة الأساسية'
                      : 'Allow managing secondary currencies with custom conversion rates against base currency'}
                  </p>
                </div>
                <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-xs font-bold bg-muted text-muted-foreground border border-border shrink-0 ms-3">
                  <Lock className="w-3.5 h-3.5" />
                  <span>{proPillLabel}</span>
                </span>
              </button>
            ) : (
            <SwitchRow
              title={isAr ? 'تفعيل تعدد العملات' : 'Enable Multi-Currency'}
              description={
                isAr
                  ? 'إتاحة تسجيل المعاملات وتحديد أسعار صرف عملات ثانوية مقابل العملة الأساسية'
                  : 'Allow managing secondary currencies with custom conversion rates against base currency'
              }
              checked={Boolean(settings.multiCurrencyEnabled)}
              onToggle={handleToggleMultiCurrency}
              isAr={isAr}
            />
            )}

            {canAccess('MultiCurrency') && settings.multiCurrencyEnabled && (
              <div className="mt-2 rounded-lg border border-border p-4 space-y-3 bg-muted/20">
                <div className="flex items-center justify-between flex-wrap gap-2">
                  <span className="text-xs font-semibold text-muted-foreground">
                    {isAr
                      ? 'العملات الثانوية المعتمدة وأسعار الصرف:'
                      : 'Secondary Currencies & Conversion Rates:'}
                  </span>
                  <div className="flex items-center gap-2 flex-wrap">
                    <select
                      value={newCurrencyCode}
                      onChange={(e) => setNewCurrencyCode(e.target.value)}
                      className="h-8 rounded-lg border border-border bg-background px-2 text-xs font-medium text-foreground focus:outline-none focus:ring-2 focus:ring-ring/30"
                    >
                      {Object.values(CURRENCY_REGISTRY)
                        .filter((c) => c.code !== settings.baseCurrency)
                        .map((c) => (
                          <option key={c.code} value={c.code}>
                            {isAr ? `${c.nameAr} (${c.code})` : `${c.code} - ${c.nameEn}`}
                          </option>
                        ))}
                    </select>
                    <input
                      type="number"
                      step="0.0001"
                      min="0.000001"
                      value={newCurrencyRate}
                      onChange={(e) => setNewCurrencyRate(Number(e.target.value))}
                      placeholder={isAr ? 'سعر الصرف' : 'Rate'}
                      className="w-24 h-8 rounded-lg border border-border bg-background px-2 text-xs font-medium text-foreground focus:outline-none focus:ring-2 focus:ring-ring/30"
                    />
                    <button
                      type="button"
                      onClick={handleAddSecondaryCurrency}
                      className="inline-flex items-center gap-1 h-8 px-3 rounded-lg bg-primary text-primary-foreground text-xs font-semibold hover:bg-primary/90 transition-colors"
                    >
                      <Plus className="w-3.5 h-3.5" />
                      <span>{isAr ? 'إضافة عملة' : 'Add Currency'}</span>
                    </button>
                  </div>
                </div>

                <div className="overflow-x-auto">
                  <table className="w-full border-collapse text-xs rounded-lg overflow-hidden border border-border">
                    <thead>
                      <tr className="bg-muted text-start">
                        <th className="px-3 py-2 font-semibold text-muted-foreground text-start">
                          {isAr ? 'العملة' : 'Currency'}
                        </th>
                        <th className="px-3 py-2 font-semibold text-muted-foreground text-start">
                          {isAr ? 'الرمز' : 'Symbol'}
                        </th>
                        <th className="px-3 py-2 font-semibold text-muted-foreground text-start">
                          {isAr
                            ? settings.baseCurrency === 'IQD'
                              ? 'سعر الصرف (1 دولار = د.ع)'
                              : `سعر الصرف (1 ${settings.baseCurrency} =)`
                            : `Rate (1 ${settings.baseCurrency} =)`}
                        </th>
                        <th className="px-3 py-2 font-semibold text-muted-foreground text-center">
                          {isAr ? 'الإجراء' : 'Action'}
                        </th>
                      </tr>
                    </thead>
                    <tbody>
                      {(settings.secondaryCurrencies || []).length === 0 ? (
                        <tr>
                          <td
                            colSpan={4}
                            className="px-3 py-4 text-center text-muted-foreground"
                          >
                            {isAr
                              ? 'لا توجد عملات ثانوية مضافة حالياً'
                              : 'No secondary currencies configured'}
                          </td>
                        </tr>
                      ) : (
                        (settings.secondaryCurrencies || []).map((curr) => (
                          <tr
                            key={curr.code}
                            className="border-t border-border"
                          >
                            <td className="px-3 py-2.5 font-semibold text-foreground">
                              {isAr ? curr.nameAr : curr.nameEn} ({curr.code})
                            </td>
                            <td className="px-3 py-2.5 text-muted-foreground">{curr.symbol}</td>
                            <td className="px-3 py-2.5">
                              <input
                                type="number"
                                step="0.0001"
                                min="0.000001"
                                value={curr.exchangeRateVsBase}
                                onChange={(e) =>
                                  handleUpdateSecondaryRate(curr.code, Number(e.target.value))
                                }
                                className="w-32 h-7 rounded border border-border bg-background px-2 text-xs font-mono text-foreground focus:outline-none focus:ring-1 focus:ring-ring/40"
                              />
                            </td>
                            <td className="px-3 py-2.5 text-center">
                              <button
                                type="button"
                                onClick={() => handleRemoveSecondaryCurrency(curr.code)}
                                className="text-red-500 hover:text-red-700 transition-colors p-1 rounded"
                                title={isAr ? 'حذف' : 'Delete'}
                              >
                                <Trash2 className="w-3.5 h-3.5" />
                              </button>
                            </td>
                          </tr>
                        ))
                      )}
                    </tbody>
                  </table>
                </div>
              </div>
            )}
          </SectionCard>

          {/* Card D — Inventory & Alerts */}
          <SectionCard
            icon={<Bell className="w-4 h-4" />}
            title={isAr ? 'المخزون والتنبيهات' : 'Inventory & Alerts'}
          >
            <div className="space-y-3">
              <FieldRow label={isAr ? 'حد تنبيه نقص المخزون (قطعة)' : 'Low Stock Alert Threshold (pcs)'}>
                <input
                  type="number"
                  min={1}
                  max={500}
                  className={INPUT_CLS}
                  value={localSettings.lowStockThreshold}
                  onChange={(e) => setLocal('lowStockThreshold', Number(e.target.value))}
                />
              </FieldRow>
              <SwitchRow
                title={isAr ? 'أصوات التنبيه' : 'Sound Alerts'}
                description={
                  isAr
                    ? 'تشغيل صوت تنبيه عند حدوث أحداث مهمة في المنظومة'
                    : 'Play alert sounds when important system events occur'
                }
                checked={Boolean(localSettings.enableSoundAlerts)}
                onToggle={() => setLocal('enableSoundAlerts', !localSettings.enableSoundAlerts)}
                isAr={isAr}
              />
            </div>
          </SectionCard>

          {/* Card — VAT / Tax Settings */}
          <SectionCard
            icon={<Percent className="w-4 h-4" />}
            title={isAr ? 'إعدادات الضريبة (VAT)' : 'Tax / VAT Settings'}
          >
            <div className="space-y-3">
              <SwitchRow
                title={isAr ? 'تفعيل ضريبة القيمة المضافة على المبيعات' : 'Enable Sales Tax / VAT'}
                description={
                  isAr
                    ? 'عند التفعيل يتم احتساب نسبة الضريبة المحددة تلقائياً على فواتير نقاط البيع والمبيعات'
                    : 'When enabled, the configured tax rate is automatically applied to POS and sales invoices'
                }
                checked={Boolean(localSettings.isTaxEnabled)}
                onToggle={() => {
                  const nextEnabled = !localSettings.isTaxEnabled;
                  const nextRate = nextEnabled && (!localSettings.taxRate || localSettings.taxRate <= 0) ? 5 : (localSettings.taxRate ?? 0);
                  setLocal('isTaxEnabled', nextEnabled);
                  setLocal('taxRate', nextRate);
                }}
                isAr={isAr}
              />

              {localSettings.isTaxEnabled && (
                <FieldRow label={isAr ? 'نسبة الضريبة (%)' : 'Tax Rate (%)'}>
                  <input
                    type="number"
                    min={0}
                    max={100}
                    step={0.5}
                    className={INPUT_CLS}
                    value={localSettings.taxRate ?? 0}
                    onChange={(e) => setLocal('taxRate', Math.max(0, Math.min(100, Number(e.target.value) || 0)))}
                  />
                </FieldRow>
              )}

              <div className="flex justify-end pt-2">
                <button
                  type="button"
                  onClick={async () => {
                    const token = typeof window !== 'undefined'
                      ? (localStorage.getItem('zilox_auth_token') || localStorage.getItem('logistock_erp_jwt_token'))
                      : null;
                    const payload = {
                      isTaxEnabled: Boolean(localSettings.isTaxEnabled),
                      taxRate: Boolean(localSettings.isTaxEnabled) ? Number(localSettings.taxRate ?? 0) : 0
                    };
                    if (token) {
                      try {
                        const res = await fetch('/api/tenant/tax-settings', {
                          method: 'PUT',
                          headers: {
                            'Content-Type': 'application/json',
                            Authorization: `Bearer ${token}`
                          },
                          body: JSON.stringify(payload)
                        });
                        if (!res.ok) {
                          const errJson = await res.json().catch(() => null);
                          const code = errJson?.errorCode;
                          toast.error(code ? getTranslation(isAr ? 'ar' : 'en', `errors.${code}`) : (isAr ? 'تعذر حفظ إعدادات الضريبة' : 'Failed to save tax settings'));
                          return;
                        }
                      } catch {
                        toast.error(getTranslation(isAr ? 'ar' : 'en', 'errors.ERR_NETWORK_ERROR'));
                        return;
                      }
                    }
                    updateSetting('isTaxEnabled', payload.isTaxEnabled);
                    updateSetting('taxRate', payload.taxRate);
                    toast.success(isAr ? 'تم حفظ إعدادات الضريبة بنجاح' : 'Tax settings saved successfully');
                  }}
                  className="px-4 py-2 rounded-lg text-xs font-bold bg-primary text-primary-foreground hover:bg-primary/90 cursor-pointer"
                >
                  {isAr ? 'حفظ إعدادات الضريبة' : 'Save Tax Settings'}
                </button>
              </div>
            </div>
          </SectionCard>
        </div>
      )}

      {/* ── TAB 3: POS & Hardware ─────────────────────────────────────────── */}
      {activeTab === 'pos_hardware' && (
        <div className="space-y-5">
          {/* Card A — Default Warehouse (only if >1) */}
          {warehouses.length > 1 && (
            <SectionCard
              icon={<Warehouse className="w-4 h-4" />}
              title={isAr ? 'المستودع والإعدادات الأساسية' : 'Warehouse & Core Settings'}
            >
              <FieldRow label={isAr ? 'المستودع الافتراضي' : 'Default Warehouse'}>
                <select
                  className={INPUT_CLS}
                  value={localSettings.defaultWarehouseId}
                  onChange={(e) => setLocal('defaultWarehouseId', e.target.value)}
                >
                  {warehouses.map((w) => (
                    <option key={w.id} value={w.id}>
                      {isAr ? w.nameAr : w.nameEn || w.nameAr} ({w.id})
                    </option>
                  ))}
                </select>
              </FieldRow>
            </SectionCard>
          )}

          {/* Card B — Printer Settings */}
          <SectionCard
            icon={<Printer className="w-4 h-4" />}
            title={isAr ? 'إعدادات الطابعة' : 'Printer Settings'}
          >
            <div className="space-y-3">
              <FieldRow label={isAr ? 'عرض ورق الطباعة' : 'Paper Width'}>
                <div className="flex gap-2">
                  {(['80mm', '58mm'] as const).map((w) => (
                    <button
                      key={w}
                      type="button"
                      onClick={() => setLocal('paperWidth', w)}
                      className={`flex-1 h-10 rounded-lg border text-sm font-semibold transition-all ${
                        localSettings.paperWidth === w
                          ? 'border-primary bg-primary/10 text-primary'
                          : 'border-border bg-background text-muted-foreground hover:text-foreground'
                      }`}
                    >
                      {w}
                    </button>
                  ))}
                </div>
              </FieldRow>
              <SwitchRow
                title={isAr ? 'الطباعة التلقائية للوصل' : 'Auto-Print Receipt'}
                description={
                  isAr
                    ? 'طباعة الوصل تلقائياً عند إتمام كل عملية بيع'
                    : 'Automatically print receipt upon completing each sale'
                }
                checked={Boolean(localSettings.autoPrintReceipt)}
                onToggle={() => setLocal('autoPrintReceipt', !localSettings.autoPrintReceipt)}
                isAr={isAr}
              />
            </div>
          </SectionCard>

          {/* Card B2 — Optional Commercial Warehouse / Prep Slip Auto-Printing */}
          <SectionCard
            icon={<Printer className="w-4 h-4" />}
            title={getTranslation(settingsLang, 'prepSlip.settingsCardTitle')}
          >
            <div className="space-y-4">
              <SwitchRow
                title={getTranslation(settingsLang, 'prepSlip.enableToggleTitle')}
                description={getTranslation(settingsLang, 'prepSlip.enableToggleDesc')}
                checked={Boolean(localSettings.enablePrepSlipPrint)}
                onToggle={() => setLocal('enablePrepSlipPrint', !localSettings.enablePrepSlipPrint)}
                isAr={isAr}
              />

              {Boolean(localSettings.enablePrepSlipPrint) && (
                <div className="space-y-3 pt-2 border-t border-border/60">
                  <FieldRow label={getTranslation(settingsLang, 'prepSlip.printerSelectLabel')}>
                    <div className="flex items-center gap-2">
                      {installedPrinters.length > 0 ? (
                        <select
                          className={INPUT_CLS}
                          value={localSettings.prepPrinterName || ''}
                          onChange={(e) => setLocal('prepPrinterName', e.target.value)}
                        >
                          <option value="">
                            {getTranslation(settingsLang, 'prepSlip.printerDefaultOption')}
                          </option>
                          {installedPrinters.map((p) => (
                            <option key={p} value={p}>
                              {p}
                            </option>
                          ))}
                        </select>
                      ) : (
                        <input
                          type="text"
                          className={INPUT_CLS}
                          value={localSettings.prepPrinterName || ''}
                          onChange={(e) => setLocal('prepPrinterName', e.target.value)}
                          placeholder={getTranslation(settingsLang, 'prepSlip.printerManualPlaceholder')}
                        />
                      )}
                      {isDesktopApp() && (
                        <>
                          <button
                            type="button"
                            onClick={loadInstalledPrinters}
                            disabled={isLoadingPrinters}
                            className="h-10 px-3 rounded-lg border border-border bg-background hover:bg-muted text-xs font-semibold shrink-0 cursor-pointer"
                          >
                            {getTranslation(settingsLang, 'prepSlip.refreshPrintersBtn')}
                          </button>
                          <button
                            type="button"
                            onClick={async () => {
                              const msg = await testPrinterNative(localSettings.prepPrinterName || undefined);
                              if (msg.startsWith('OK')) {
                                toast.success(msg);
                              } else {
                                toast.error(msg);
                              }
                            }}
                            className="h-10 px-3 rounded-lg border border-primary/40 bg-primary/10 text-primary hover:bg-primary/15 text-xs font-semibold shrink-0 cursor-pointer"
                          >
                            {getTranslation(settingsLang, 'prepSlip.testPrintBtn')}
                          </button>
                        </>
                      )}
                    </div>
                  </FieldRow>

                  <FieldRow label={getTranslation(settingsLang, 'prepSlip.paperWidthLabel')}>
                    <div className="flex gap-2">
                      {(['80mm', '58mm'] as const).map((w) => (
                        <button
                          key={w}
                          type="button"
                          onClick={() => setLocal('prepSlipPaperWidth', w)}
                          className={`flex-1 h-10 rounded-lg border text-sm font-semibold transition-all cursor-pointer ${
                            (localSettings.prepSlipPaperWidth || '80mm') === w
                              ? 'border-primary bg-primary/10 text-primary'
                              : 'border-border bg-background text-muted-foreground hover:text-foreground'
                          }`}
                        >
                          {w}
                        </button>
                      ))}
                    </div>
                  </FieldRow>
                </div>
              )}
            </div>
          </SectionCard>

          {/* Card C — Cash Drawer */}
          <SectionCard
            icon={<Banknote className="w-4 h-4" />}
            title={isAr ? 'درج النقدية' : 'Cash Drawer'}
          >
            <SwitchRow
              title={isAr ? 'فتح درج النقدية عند البيع النقدي' : 'Open Cash Drawer on Cash Sale'}
              description={
                isAr
                  ? 'يفتح درج النقدية تلقائياً عند إتمام كل عملية بيع نقدية'
                  : 'Automatically open cash drawer when a cash sale is completed'
              }
              checked={Boolean(localSettings.openCashDrawerOnCashSale)}
              onToggle={() =>
                setLocal('openCashDrawerOnCashSale', !localSettings.openCashDrawerOnCashSale)
              }
              isAr={isAr}
            />
          </SectionCard>

          {/* Card C2 — Dual-Mode Cashier Shifts & Automation */}
          <ShiftAutomationSettingsCard
            lang={isAr ? 'ar' : 'en'}
            currencyCode={localSettings.baseCurrency || 'IQD'}
          />

          {/* Card D — Electronic Scales */}
          <SectionCard
            icon={<Scale className="w-4 h-4" />}
            title={isAr ? 'الموازين الإلكترونية وموازين الباركود' : 'Electronic Weighing Scales'}
          >
            {/* Scale Enable Toggle */}
            <div className="flex items-center justify-between p-3.5 rounded-lg border border-border bg-muted/40">
              <div>
                <p className="text-sm font-semibold text-foreground">
                  {isAr ? 'تفعيل دعم الموازين الإلكترونية' : 'Enable Electronic Scale Support'}
                </p>
                <p className="text-xs text-muted-foreground mt-0.5">
                  {isAr
                    ? 'دعم موازين طباعة الملصقات الباركودية والموازين المباشرة لنقاط البيع'
                    : 'Configure EAN-13 scale barcodes and direct USB checkstand scales'}
                </p>
              </div>
              <div className="flex items-center gap-2.5 shrink-0 ms-4">
                {currentScaleSettings.enabled ? (
                  <span className="inline-flex items-center px-2.5 py-0.5 rounded-full text-xs font-semibold bg-emerald-50 text-emerald-700 border border-emerald-200 dark:bg-emerald-950/50 dark:text-emerald-300 dark:border-emerald-800/60">
                    {isAr ? 'مفعلة' : 'Enabled'}
                  </span>
                ) : (
                  <span className="inline-flex items-center px-2.5 py-0.5 rounded-full text-xs font-semibold bg-muted text-muted-foreground border border-border">
                    {isAr ? 'معطلة' : 'Disabled'}
                  </span>
                )}
                <PillSwitch
                  checked={currentScaleSettings.enabled}
                  onChange={() =>
                    handleUpdateScaleSetting('enabled', !currentScaleSettings.enabled)
                  }
                />
              </div>
            </div>

            {/* Sub-settings: visible when enabled */}
            {currentScaleSettings.enabled && (
              <div className="pt-4 border-t border-border/60 flex flex-col gap-4">
                <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
                  <div className="space-y-1.5">
                    <label className="block text-xs font-semibold text-foreground">
                      {isAr
                        ? 'بادئات باركود الميزان المعتمدة (مفصولة بفاصلة):'
                        : 'Allowed Scale Prefixes (Comma-separated):'}
                    </label>
                    <input
                      type="text"
                      value={currentScaleSettings.prefix}
                      onChange={(e) => handleUpdateScaleSetting('prefix', e.target.value)}
                      placeholder="20, 21, 22, 99"
                      className="w-full h-9 rounded-lg border border-border bg-background px-3 text-xs font-mono font-semibold text-foreground focus:outline-none focus:ring-2 focus:ring-primary/30"
                    />
                    <span className="text-[11px] text-muted-foreground block">
                      {isAr
                        ? 'المعيار الدولي لباركود الموازين يبدأ عادة بـ 20 أو 21 أو 22 أو 99'
                        : 'Standard GS1 prefixes: 20, 21, 22, 99'}
                    </span>
                  </div>

                  <div className="space-y-1.5">
                    <label className="block text-xs font-semibold text-foreground">
                      {isAr
                        ? 'نوع البيانات المشفرة في ملصق الميزان:'
                        : 'Scale Label Data Encoding:'}
                    </label>
                    <select
                      value={currentScaleSettings.barcodeType}
                      onChange={(e) =>
                        handleUpdateScaleSetting('barcodeType', e.target.value as any)
                      }
                      className="w-full h-9 rounded-lg border border-border bg-background px-3 text-xs font-medium text-foreground focus:outline-none focus:ring-2 focus:ring-primary/30"
                    >
                      <option value="WEIGHT">
                        {isAr
                          ? 'وزني بالجرام (Weight in Grams) — النمط الشائع'
                          : 'Weight-Based (Grams / 1000)'}
                      </option>
                      <option value="PRICE">
                        {isAr
                          ? 'سعري بالقيمة الإجمالية (Total Price in Barcode)'
                          : 'Price-Based (Total Amount)'}
                      </option>
                    </select>
                    <span className="text-[11px] text-muted-foreground block">
                      {isAr
                        ? 'إذا كان الميزان يطبع الوزن الصافي، اختر وزني. إذا كان يطبع السعر الإجمالي، اختر سعري.'
                        : 'Choose whether the scale outputs net weight or calculated amount.'}
                    </span>
                  </div>

                  <div className="space-y-1.5">
                    <label className="block text-xs font-semibold text-foreground">
                      {isAr ? 'عدد خانات كود الصنف (PLU):' : 'PLU Item Code Length:'}
                    </label>
                    <select
                      value={currentScaleSettings.itemCodeLength}
                      onChange={(e) =>
                        handleUpdateScaleSetting('itemCodeLength', Number(e.target.value))
                      }
                      className="w-full h-9 rounded-lg border border-border bg-background px-3 text-xs font-medium text-foreground focus:outline-none focus:ring-2 focus:ring-primary/30"
                    >
                      <option value={4}>{isAr ? '4 خانات (مثال: 0105)' : '4 Digits'}</option>
                      <option value={5}>
                        {isAr ? '5 خانات (القياسي المعتمد: 00105)' : '5 Digits (Standard)'}
                      </option>
                      <option value={6}>{isAr ? '6 خانات (مثال: 000105)' : '6 Digits'}</option>
                    </select>
                  </div>
                </div>

                {/* Live Scale Barcode Tester */}
                <div className="p-3.5 rounded-lg border border-dashed border-border bg-muted/20 space-y-2.5">
                  <div className="flex items-center justify-between flex-wrap gap-2">
                    <div className="flex items-center gap-2">
                      <Zap className="w-4 h-4 text-amber-500" />
                      <strong className="text-xs font-bold text-foreground">
                        {isAr
                          ? 'مختبر فحص باركود الميزان الحي:'
                          : 'Interactive Scale Barcode Tester:'}
                      </strong>
                    </div>
                    <button
                      type="button"
                      onClick={() => setTestScaleBarcode('2100105012503')}
                      className="text-xs text-primary hover:underline font-semibold cursor-pointer"
                    >
                      {isAr
                        ? 'تجربة باركود ميزان افتراضي (2100105012503)'
                        : 'Load sample barcode'}
                    </button>
                  </div>

                  <div className="flex gap-2">
                    <input
                      type="text"
                      value={testScaleBarcode}
                      onChange={(e) => setTestScaleBarcode(e.target.value.trim())}
                      placeholder="2100105012503"
                      className="flex-1 h-9 rounded-lg border border-border bg-background px-3 text-xs font-mono font-bold text-foreground focus:outline-none focus:ring-2 focus:ring-primary/30"
                    />
                  </div>

                  {(() => {
                    const prefixes = (currentScaleSettings.prefix || '20,21,22,99')
                      .split(',')
                      .map((p) => p.trim())
                      .filter(Boolean);
                    const matchedPrefix = prefixes.find((p) => testScaleBarcode.startsWith(p));
                    const pluLen = currentScaleSettings.itemCodeLength || 5;
                    const plu = matchedPrefix
                      ? testScaleBarcode.substring(
                          matchedPrefix.length,
                          matchedPrefix.length + pluLen
                        )
                      : '';
                    const valStr = matchedPrefix
                      ? testScaleBarcode.substring(
                          matchedPrefix.length + pluLen,
                          testScaleBarcode.length - 1
                        )
                      : '';
                    const valNum = parseInt(valStr, 10);
                    const weightKg = !isNaN(valNum) ? valNum / 1000 : 0;
                    const matchedProd = storedProducts.find(
                      (p) =>
                        (p.barcode && p.barcode.includes(plu)) ||
                        (p.sku && p.sku.includes(plu)) ||
                        (p.barcode &&
                          p.barcode.endsWith(parseInt(plu, 10).toString()))
                    );

                    return (
                      <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 pt-1 text-xs">
                        <div className="p-2 rounded bg-card border border-border/60">
                          <span className="text-muted-foreground block text-[10px]">
                            {isAr ? 'البادئة:' : 'Prefix:'}
                          </span>
                          <strong className="font-mono text-foreground">
                            {matchedPrefix || (isAr ? 'غير معروفة' : 'Unknown')}
                          </strong>
                        </div>
                        <div className="p-2 rounded bg-card border border-border/60">
                          <span className="text-muted-foreground block text-[10px]">
                            {isAr ? 'كود الـ PLU:' : 'PLU Code:'}
                          </span>
                          <strong className="font-mono text-foreground">{plu || '—'}</strong>
                        </div>
                        <div className="p-2 rounded bg-card border border-border/60">
                          <span className="text-muted-foreground block text-[10px]">
                            {isAr ? 'الوزن المستخرج:' : 'Parsed Weight:'}
                          </span>
                          <strong className="font-mono text-primary">
                            {weightKg > 0 ? `${weightKg} ${isAr ? 'كغم' : 'kg'}` : '—'}
                          </strong>
                        </div>
                        <div className="p-2 rounded bg-card border border-border/60">
                          <span className="text-muted-foreground block text-[10px]">
                            {isAr ? 'مطابقة المخزون:' : 'Inventory Match:'}
                          </span>
                          <strong className="text-foreground truncate block">
                            {matchedProd
                              ? matchedProd.nameAr
                              : isAr
                              ? 'جاهز للاستخدام مع أي صنف مسجل'
                              : 'Ready'}
                          </strong>
                        </div>
                      </div>
                    );
                  })()}
                </div>
              </div>
            )}
          </SectionCard>
        </div>
      )}

      {/* ── TAB 4: Profit-Based Loyalty Program ───────────────────────────── */}
      {activeTab === 'loyalty_program' && (() => {
        const uiLang = isAr ? 'ar' : 'en';
        const lTr = (k: string) => getTranslation(uiLang, `ui.loyalty.${k}`);
        const previewProfit = (Number(loyaltyForm.profitUnitAmount) || 1000) * 5;
        const previewEarned = Math.floor((previewProfit / Math.max(1, Number(loyaltyForm.profitUnitAmount) || 1)) * (Number(loyaltyForm.pointsEarnedPerUnit) || 0));
        const currLabel = settings.baseCurrency || 'IQD';
        const redeemExamplePts = Number(loyaltyForm.pointsRedemptionUnit) || 100;
        const redeemExampleVal = Number(loyaltyForm.currencyValuePerUnit) || 1000;
        const minPts = Number(loyaltyForm.minRedeemablePoints) || 0;

        return (
          <div className="space-y-5">
            {/* Master Loyalty & Rewards Status Card */}
            <div className="rounded-2xl border border-border bg-card p-5 shadow-sm space-y-4">
              <div className="flex flex-wrap items-center justify-between gap-3">
                <div className="flex items-center gap-2.5">
                  <div className="w-9 h-9 rounded-xl bg-primary/10 text-primary flex items-center justify-center">
                    <Award className="w-5 h-5" />
                  </div>
                  <div>
                    <div className="flex items-center gap-2">
                      <h3 className="text-sm font-bold text-foreground m-0">
                        {getTranslation(uiLang, 'loyalty.toggle.headerTitle')}
                      </h3>
                      <span
                        className={`inline-flex items-center px-2.5 py-0.5 rounded-full text-[11px] font-bold border ${
                          loyaltyForm.isLoyaltyEnabled
                            ? 'bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 border-emerald-500/30'
                            : 'bg-rose-500/10 text-rose-700 dark:text-rose-300 border-rose-500/30'
                        }`}
                      >
                        {loyaltyForm.isLoyaltyEnabled
                          ? getTranslation(uiLang, 'loyalty.toggle.statusEnabled')
                          : getTranslation(uiLang, 'loyalty.toggle.statusPaused')}
                      </span>
                    </div>
                    <p className="text-xs text-muted-foreground m-0 mt-0.5">
                      {getTranslation(uiLang, 'loyalty.toggle.masterDesc')}
                    </p>
                  </div>
                </div>
                <div className="flex items-center gap-2.5">
                  <span className="text-xs font-semibold text-foreground">
                    {getTranslation(uiLang, 'loyalty.toggle.masterLabel')}
                  </span>
                  <Switch
                    checked={loyaltyForm.isLoyaltyEnabled}
                    disabled={isTogglingLoyalty}
                    onCheckedChange={(checked) => void handleToggleLoyaltySwitch({ isEnabled: checked })}
                    aria-label={getTranslation(uiLang, 'loyalty.toggle.masterLabel')}
                  />
                </div>
              </div>

              <div className="pt-3 border-t border-border/70 flex flex-wrap items-center justify-between gap-3">
                <div>
                  <p className="text-xs font-bold text-foreground m-0">
                    {getTranslation(uiLang, 'loyalty.toggle.catalogLabel')}
                  </p>
                  <p className="text-[11px] text-muted-foreground m-0 mt-0.5">
                    {getTranslation(uiLang, 'loyalty.toggle.catalogDesc')}
                  </p>
                </div>
                <Switch
                  checked={loyaltyForm.isRewardsCatalogEnabled !== false}
                  disabled={isTogglingLoyalty || !loyaltyForm.isLoyaltyEnabled}
                  onCheckedChange={(checked) => void handleToggleLoyaltySwitch({ isRewardsCatalogEnabled: checked })}
                  aria-label={getTranslation(uiLang, 'loyalty.toggle.catalogLabel')}
                />
              </div>

              {!loyaltyForm.isLoyaltyEnabled && (
                <div className="rounded-xl border border-amber-500/30 bg-amber-500/10 px-3.5 py-2.5 text-xs font-semibold text-amber-800 dark:text-amber-200 flex items-center gap-2">
                  <AlertTriangle className="w-4 h-4 shrink-0" />
                  <span>{getTranslation(uiLang, 'loyalty.toggle.pausedBanner')}</span>
                </div>
              )}
            </div>

            <div className={!loyaltyForm.isLoyaltyEnabled ? 'opacity-60 pointer-events-none select-none transition-opacity' : 'transition-opacity'}>
            <SectionCard
              icon={<Award className="w-4 h-4" />}
              title={lTr('sectionTitle')}
            >
              <p className="text-xs text-muted-foreground leading-relaxed m-0">
                {lTr('sectionSubtitle')}
              </p>

              <SwitchRow
                title={lTr('requirePinOnPosLabel')}
                description={lTr('requirePinOnPosDesc')}
                checked={loyaltyForm.requirePinOnPosRedemption !== false}
                onToggle={() => setLoyaltyForm(prev => ({ ...prev, requirePinOnPosRedemption: prev.requirePinOnPosRedemption === false }))}
                isAr={isAr}
              />

              <div className="p-3.5 rounded-xl border border-border bg-muted/30 flex flex-wrap items-center justify-between gap-3">
                <div>
                  <p className="text-xs font-bold text-foreground m-0">{lTr('installmentPointsPolicyLabel')}</p>
                  <p className="text-[11px] text-muted-foreground m-0 mt-0.5">{lTr('installmentPointsPolicyDesc')}</p>
                </div>
                <select
                  value={loyaltyForm.installmentPointsPolicy || 'FreezeUntilPaid'}
                  onChange={(e) => setLoyaltyForm(prev => ({
                    ...prev,
                    installmentPointsPolicy: e.target.value as 'FreezeUntilPaid' | 'NoPoints' | 'Immediate'
                  }))}
                  className="h-9 px-3 rounded-lg border border-border bg-background text-xs font-semibold text-foreground"
                >
                  <option value="FreezeUntilPaid">{lTr('policyFreezeUntilPaid')}</option>
                  <option value="NoPoints">{lTr('policyNoPoints')}</option>
                  <option value="Immediate">{lTr('policyImmediate')}</option>
                </select>
              </div>

              <div className="grid grid-cols-1 md:grid-cols-2 gap-4 pt-1">
                <div className="p-4 rounded-xl border border-border bg-muted/40 space-y-3">
                  <div className="flex items-center gap-2 text-xs font-bold text-primary">
                    <Sparkles className="w-4 h-4" />
                    <span>{lTr('earningRuleTitle')}</span>
                  </div>
                  <FieldRow label={`${lTr('profitUnitAmountLabel')} (${currLabel})`}>
                    <input
                      type="number"
                      min={1}
                      step="1"
                      className={`${INPUT_CLS} font-mono tabular-nums`}
                      value={loyaltyForm.profitUnitAmount}
                      onChange={(e) => setLoyaltyForm(prev => ({ ...prev, profitUnitAmount: Math.max(0, Number(e.target.value) || 0) }))}
                    />
                  </FieldRow>
                  <FieldRow label={lTr('pointsEarnedPerUnitLabel')}>
                    <input
                      type="number"
                      min={0}
                      step="1"
                      className={`${INPUT_CLS} font-mono tabular-nums`}
                      value={loyaltyForm.pointsEarnedPerUnit}
                      onChange={(e) => setLoyaltyForm(prev => ({ ...prev, pointsEarnedPerUnit: Math.max(0, Number(e.target.value) || 0) }))}
                    />
                  </FieldRow>
                </div>

                <div className="p-4 rounded-xl border border-border bg-muted/40 space-y-3">
                  <div className="flex items-center gap-2 text-xs font-bold text-amber-600 dark:text-amber-400">
                    <Coins className="w-4 h-4" />
                    <span>{lTr('redemptionRuleTitle')}</span>
                  </div>
                  <FieldRow label={lTr('pointsRedemptionUnitLabel')}>
                    <input
                      type="number"
                      min={1}
                      step="1"
                      className={`${INPUT_CLS} font-mono tabular-nums`}
                      value={loyaltyForm.pointsRedemptionUnit}
                      onChange={(e) => setLoyaltyForm(prev => ({ ...prev, pointsRedemptionUnit: Math.max(0, Number(e.target.value) || 0) }))}
                    />
                  </FieldRow>
                  <FieldRow label={`${lTr('currencyValuePerUnitLabel')} (${currLabel})`}>
                    <input
                      type="number"
                      min={0}
                      step="1"
                      className={`${INPUT_CLS} font-mono tabular-nums`}
                      value={loyaltyForm.currencyValuePerUnit}
                      onChange={(e) => setLoyaltyForm(prev => ({ ...prev, currencyValuePerUnit: Math.max(0, Number(e.target.value) || 0) }))}
                    />
                  </FieldRow>
                  <FieldRow label={lTr('minRedeemablePointsLabel')}>
                    <input
                      type="number"
                      min={0}
                      step="1"
                      className={`${INPUT_CLS} font-mono tabular-nums`}
                      value={loyaltyForm.minRedeemablePoints}
                      onChange={(e) => setLoyaltyForm(prev => ({ ...prev, minRedeemablePoints: Math.max(0, Number(e.target.value) || 0) }))}
                    />
                  </FieldRow>
                </div>
              </div>

              {/* Live Calculation Preview */}
              <div className="p-4 rounded-xl bg-amber-500/5 border border-amber-500/25 space-y-1.5">
                <div className="flex items-center gap-2 text-xs font-bold text-amber-700 dark:text-amber-400">
                  <Calculator className="w-4 h-4" />
                  <span>{lTr('livePreviewTitle')}</span>
                </div>
                <p className="text-xs text-foreground m-0 tabular-nums">
                  • {lTr('livePreviewEarnExample')
                    .replace('{profit}', `${previewProfit.toLocaleString('en-US')} ${currLabel}`)
                    .replace('{points}', previewEarned.toLocaleString('en-US'))}
                </p>
                <p className="text-xs text-muted-foreground m-0 tabular-nums">
                  • {lTr('livePreviewRedeemExample')
                    .replace('{points}', redeemExamplePts.toLocaleString('en-US'))
                    .replace('{value}', `${redeemExampleVal.toLocaleString('en-US')} ${currLabel}`)
                    .replace('{min}', minPts.toLocaleString('en-US'))}
                </p>
              </div>

              {/* White-Label Customer App Branding & QR Poster */}
              <LoyaltyWhiteLabelBrandingPanel
                lang={uiLang}
                storeName={settings.organizationName || 'Store'}
                loyaltyForm={loyaltyForm}
                onChange={setLoyaltyForm}
              />

              <div className="flex justify-end pt-1">
                <button
                  type="button"
                  disabled={isSavingLoyalty}
                  onClick={handleSaveLoyaltySettings}
                  className="inline-flex items-center gap-2 h-10 px-5 rounded-lg bg-primary text-primary-foreground text-xs font-bold hover:bg-primary/90 disabled:opacity-50 transition-colors cursor-pointer"
                >
                  {isSavingLoyalty ? <Loader2 className="w-4 h-4 animate-spin" /> : <Save className="w-4 h-4" />}
                  <span>{lTr('saveSettingsBtn')}</span>
                </button>
              </div>
            </SectionCard>
            </div>
          </div>
        );
      })()}

      {/* ── TAB 5: Active Modules & Store Customization ──────────────────────── */}
      {activeTab === 'active_modules' && (() => {
        const moduleCatalog: {
          planKey: PlanFeatureKey;
          icon: React.ReactNode;
        }[] = [
          { planKey: 'Pos', icon: <ShoppingCart className="w-4 h-4" /> },
          { planKey: 'Shifts', icon: <CalendarDays className="w-4 h-4" /> },
          { planKey: 'CreditLimits', icon: <CreditCard className="w-4 h-4" /> },
          { planKey: 'AutoShifts', icon: <CalendarClock className="w-4 h-4" /> },
          { planKey: 'AiInvoiceScanner', icon: <Sparkles className="w-4 h-4" /> },
          { planKey: 'FloorPlan2D', icon: <Warehouse className="w-4 h-4" /> },
          { planKey: 'SerialTracking', icon: <Hash className="w-4 h-4" /> },
          { planKey: 'MaintenanceWorkshop', icon: <Settings className="w-4 h-4" /> },
          { planKey: 'Installments', icon: <CalendarDays className="w-4 h-4" /> },
          { planKey: 'WhatsAppSharing', icon: <Bell className="w-4 h-4" /> },
          { planKey: 'Quotations', icon: <Receipt className="w-4 h-4" /> },
          { planKey: 'VolumePricingAndBundles', icon: <DollarSign className="w-4 h-4" /> },
          { planKey: 'LoyaltyPoints', icon: <Award className="w-4 h-4" /> },
          { planKey: 'MultiCurrency', icon: <Coins className="w-4 h-4" /> },
          { planKey: 'MultipleBanksAndCashboxes', icon: <Banknote className="w-4 h-4" /> },
          { planKey: 'Variants', icon: <Layers className="w-4 h-4" /> },
          { planKey: 'ExpiryDates', icon: <CalendarClock className="w-4 h-4" /> },
          { planKey: 'BarcodeScales', icon: <Scale className="w-4 h-4" /> },
          { planKey: 'MultiWarehouse', icon: <Warehouse className="w-4 h-4" /> },
          { planKey: 'WarehouseTransfers', icon: <ArrowLeftRight className="w-4 h-4" /> },
          { planKey: 'MultiBranch', icon: <Building2 className="w-4 h-4" /> },
          { planKey: 'PartnersAndProfitShare', icon: <DollarSign className="w-4 h-4" /> },
          { planKey: 'SalesRepCommissions', icon: <Award className="w-4 h-4" /> },
          { planKey: 'AuditLog', icon: <ShieldCheck className="w-4 h-4" /> },
          { planKey: 'PurchaseOrders', icon: <Receipt className="w-4 h-4" /> },
          { planKey: 'DispatchOrders', icon: <Warehouse className="w-4 h-4" /> },
          { planKey: 'SelfServiceBackup', icon: <DatabaseBackup className="w-4 h-4" /> },
        ];

        const handleToggleModuleVisibility = async (planKey: PlanFeatureKey, nextVisible: boolean) => {
          setTogglingModuleKey(planKey);
          try {
            const res = await toggleFeatureVisibility(planKey, nextVisible);
            if (!res.ok) {
              if (res.errorCode === 'ERR_PLAN_FEATURE_LOCKED') {
                openUpgradeModal(getRequiredPlan(planKey), 'ERR_PLAN_FEATURE_LOCKED', undefined, planKey);
              }
              toast.error(
                getTranslation(
                  settingsLang,
                  `errors.ERR.SUBSCRIPTION.${res.errorCode || 'ERR_UNKNOWN'}`,
                  getTranslation(settingsLang, 'features.customization.saveFailed')
                )
              );
              return;
            }
            toast.success(getTranslation(settingsLang, 'features.customization.savedPreference'));
          } finally {
            setTogglingModuleKey(null);
          }
        };

        return (
          <div className="space-y-4">
            <div className="flex flex-col gap-1">
              <h3 className="text-base font-bold text-foreground m-0">
                {getTranslation(settingsLang, 'features.customization.sectionTitle')}
              </h3>
              <p className="text-sm text-muted-foreground m-0">
                {getTranslation(settingsLang, 'features.customization.sectionSubtitle')}
              </p>
            </div>

            {activePlan === 'Enterprise' && (
              <div className="flex items-start gap-3 p-4 rounded-xl border border-emerald-500/30 bg-emerald-500/10 text-emerald-800 dark:text-emerald-200">
                <CheckCircle2 className="w-5 h-5 shrink-0 mt-0.5 text-emerald-600 dark:text-emerald-400" />
                <div className="space-y-0.5">
                  <div className="text-sm font-bold">
                    {getTranslation(settingsLang, 'features.customization.enterpriseBannerTitle')}
                  </div>
                  <div className="text-xs opacity-90">
                    {getTranslation(settingsLang, 'features.customization.enterpriseBannerDesc')}
                  </div>
                </div>
              </div>
            )}

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
              {moduleCatalog.map((mod) => {
                const entitled = isEntitled(mod.planKey);
                const visible = isFeatureVisible(mod.planKey);
                const reqPlan = getRequiredPlan(mod.planKey);
                const tierName =
                  reqPlan === 'Enterprise'
                    ? getTranslation(settingsLang, 'plans.tiers.Enterprise.shortName')
                    : reqPlan === 'Pro'
                      ? getTranslation(settingsLang, 'plans.tiers.Business.shortName')
                      : getTranslation(settingsLang, 'plans.tiers.Starter.shortName');
                const isBusy = togglingModuleKey === mod.planKey;

                return (
                  <div
                    key={mod.planKey}
                    data-feature-key={mod.planKey}
                    data-entitled={String(entitled)}
                    className={`flex items-center justify-between p-4 rounded-xl border bg-card shadow-sm transition-colors ${
                      entitled ? 'border-border' : 'border-border/60 bg-muted/20'
                    }`}
                  >
                    <div className="flex items-center gap-3 min-w-0">
                      <div
                        className={`w-9 h-9 rounded-lg flex items-center justify-center shrink-0 ${
                          entitled
                            ? 'bg-primary/10 text-primary'
                            : 'bg-muted text-muted-foreground'
                        }`}
                      >
                        {mod.icon}
                      </div>
                      <div className="min-w-0">
                        <div className="flex items-center gap-2 flex-wrap">
                          <p className="text-sm font-semibold text-foreground leading-snug m-0">
                            {getTranslation(settingsLang, `features.items.${mod.planKey}.title`)}
                          </p>
                          {!entitled && (
                            <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[10px] font-bold bg-amber-500/15 text-amber-700 dark:text-amber-300 border border-amber-500/30">
                              <Lock className="w-2.5 h-2.5" />
                              <span>{tierName}</span>
                            </span>
                          )}
                        </div>
                        <p className="text-xs text-muted-foreground mt-0.5 m-0">
                          {getTranslation(settingsLang, `features.items.${mod.planKey}.description`)}
                        </p>
                      </div>
                    </div>

                    <div className="ms-3 shrink-0 flex items-center gap-2.5">
                      {entitled ? (
                        <button
                          type="button"
                          role="switch"
                          aria-checked={visible}
                          disabled={isBusy}
                          title={getTranslation(
                            settingsLang,
                            visible ? 'features.customization.visibleInUi' : 'features.customization.hiddenInUi'
                          )}
                          onClick={() => handleToggleModuleVisibility(mod.planKey, !visible)}
                          className={`relative inline-flex h-6 w-11 shrink-0 cursor-pointer rounded-full border-2 border-transparent transition-colors duration-200 focus:outline-none disabled:opacity-50 ${
                            visible ? 'bg-primary' : 'bg-muted-foreground/30'
                          }`}
                        >
                          <span
                            className={`pointer-events-none inline-block h-5 w-5 transform rounded-full bg-white shadow-sm ring-0 transition duration-200 ${
                              visible
                                ? isAr
                                  ? '-translate-x-5'
                                  : 'translate-x-5'
                                : 'translate-x-0'
                            }`}
                          />
                        </button>
                      ) : (
                        <button
                          type="button"
                          onClick={() =>
                            openUpgradeModal(reqPlan, 'ERR_PLAN_FEATURE_LOCKED', undefined, mod.planKey)
                          }
                          className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg text-xs font-bold bg-amber-500/15 hover:bg-amber-500/25 text-amber-700 dark:text-amber-300 border border-amber-500/30 transition-colors cursor-pointer"
                        >
                          <Crown className="w-3.5 h-3.5" />
                          <span>{getTranslation(settingsLang, 'plans.badges.upgrade')}</span>
                        </button>
                      )}
                    </div>
                  </div>
                );
              })}
            </div>

            {/* Tenant Batch & Expiry Thresholds (FEFO) */}
            <SectionCard
              icon={<CalendarClock className="w-4 h-4" />}
              title={getTranslation(settingsLang, 'inventory.expiry.settingsSectionTitle')}
            >
              <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
                <FieldRow label={getTranslation(settingsLang, 'inventory.expiry.settingsWarningDays')}>
                  <input
                    type="number"
                    min={1}
                    max={730}
                    dir="ltr"
                    value={expiryWarningDays}
                    onChange={(e) => setExpiryWarningDays(Math.max(1, Number(e.target.value) || 60))}
                    className="w-full h-9 px-3 rounded-lg border border-border bg-background text-sm text-foreground tabular-nums outline-none focus:border-primary"
                  />
                </FieldRow>
                <FieldRow label={getTranslation(settingsLang, 'inventory.expiry.settingsCriticalDays')}>
                  <input
                    type="number"
                    min={0}
                    max={365}
                    dir="ltr"
                    value={expiryCriticalDays}
                    onChange={(e) => setExpiryCriticalDays(Math.max(0, Number(e.target.value) || 0))}
                    className="w-full h-9 px-3 rounded-lg border border-border bg-background text-sm text-foreground tabular-nums outline-none focus:border-primary"
                  />
                </FieldRow>
                <FieldRow label={getTranslation(settingsLang, 'inventory.expiry.settingsPosWarnDays')}>
                  <input
                    type="number"
                    min={0}
                    max={180}
                    dir="ltr"
                    value={posCriticalWarnDays}
                    onChange={(e) => setPosCriticalWarnDays(Math.max(0, Number(e.target.value) || 0))}
                    className="w-full h-9 px-3 rounded-lg border border-border bg-background text-sm text-foreground tabular-nums outline-none focus:border-primary"
                  />
                </FieldRow>
              </div>

              <div className="space-y-3 pt-1">
                <SwitchRow
                  title={getTranslation(settingsLang, 'inventory.expiry.settingsAllowExpiredOverride')}
                  checked={allowExpiredSaleOverride}
                  onToggle={() => setAllowExpiredSaleOverride((prev) => !prev)}
                  isAr={isAr}
                />
                <SwitchRow
                  title={getTranslation(settingsLang, 'inventory.expiry.settingsAutoQuarantine')}
                  checked={autoQuarantineExpired}
                  onToggle={() => setAutoQuarantineExpired((prev) => !prev)}
                  isAr={isAr}
                />
              </div>

              <div className="flex justify-end pt-1">
                <button
                  type="button"
                  disabled={isSavingExpirySettings}
                  onClick={handleSaveExpirySettings}
                  className="inline-flex items-center gap-2 h-10 px-5 rounded-lg bg-primary text-primary-foreground text-xs font-bold hover:bg-primary/90 disabled:opacity-50 transition-colors cursor-pointer"
                >
                  {isSavingExpirySettings ? <Loader2 className="w-4 h-4 animate-spin" /> : <Save className="w-4 h-4" />}
                  <span>{getTranslation(settingsLang, 'inventory.expiry.confirm')}</span>
                </button>
              </div>
            </SectionCard>
          </div>
        );
      })()}

      {/* ── TAB 6: Self-Service Backup & Restore ──────────────────────────── */}
      {activeTab === 'backup_restore' && (
        <div className="space-y-5">
          {!canAccess('SelfServiceBackup') ? (
            <SectionCard
              icon={<DatabaseBackup className="w-4 h-4" />}
              title={getTranslation(settingsLang, 'backup.sectionTitle')}
            >
              <div className="p-6 rounded-xl border border-border bg-muted/40 text-center space-y-3">
                <Lock className="w-7 h-7 text-muted-foreground mx-auto" />
                <p className="text-sm font-bold text-foreground m-0">
                  {getTranslation(settingsLang, 'backup.proLockedNotice')}
                </p>
                <button
                  type="button"
                  onClick={() => openUpgradeModal('Pro', 'SelfServiceBackup')}
                  className="inline-flex items-center gap-1.5 h-9 px-4 rounded-lg bg-primary text-primary-foreground text-xs font-bold hover:bg-primary/90 cursor-pointer"
                >
                  <Sparkles className="w-3.5 h-3.5" />
                  <span>{getTranslation(settingsLang, 'installmentsDue.upgradeBtn')}</span>
                </button>
              </div>
            </SectionCard>
          ) : (
            <>
              <SectionCard
                icon={<DatabaseBackup className="w-4 h-4" />}
                title={getTranslation(settingsLang, 'backup.sectionTitle')}
              >
                <p className="text-xs text-muted-foreground m-0">
                  {getTranslation(settingsLang, 'backup.sectionSubtitle')}
                </p>

                <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4 p-4 rounded-xl border border-border bg-muted/40">
                  <div className="space-y-1">
                    <span className="text-xs font-semibold text-muted-foreground block">
                      {getTranslation(settingsLang, 'backup.lastBackupLabel')}
                    </span>
                    <div className="text-sm font-bold text-foreground font-mono tabular-nums" dir="ltr">
                      {lastBackupAt
                        ? formatLatinDateTime(lastBackupAt, isAr ? 'ar' : 'en')
                        : getTranslation(settingsLang, 'backup.neverBackedUp')}
                    </div>
                  </div>

                  <button
                    type="button"
                    onClick={handleDownloadTenantBackup}
                    disabled={isExportingBackup}
                    className="inline-flex items-center justify-center gap-2 h-10 px-4 rounded-lg bg-primary text-primary-foreground text-xs font-bold hover:bg-primary/90 disabled:opacity-60 transition-colors cursor-pointer"
                  >
                    {isExportingBackup ? (
                      <Loader2 className="w-4 h-4 animate-spin" />
                    ) : (
                      <Download className="w-4 h-4" />
                    )}
                    <span>
                      {isExportingBackup
                        ? getTranslation(settingsLang, 'backup.downloadingBtn')
                        : getTranslation(settingsLang, 'backup.downloadNowBtn')}
                    </span>
                  </button>
                </div>
              </SectionCard>

              <SectionCard
                icon={<ShieldCheck className="w-4 h-4" />}
                title={getTranslation(settingsLang, 'backup.restoreSectionTitle')}
              >
                <p className="text-xs text-muted-foreground m-0">
                  {getTranslation(settingsLang, 'backup.restoreSectionSubtitle')}
                </p>

                <div className="p-3.5 rounded-xl border border-amber-500/30 bg-amber-500/10 text-amber-800 dark:text-amber-300 text-xs font-medium flex items-start gap-2.5">
                  <AlertTriangle className="w-4 h-4 shrink-0 mt-0.5" />
                  <span>{getTranslation(settingsLang, 'backup.restoreWarning')}</span>
                </div>

                {restoreErrorMsg && (
                  <div className="p-3 rounded-xl border border-destructive/30 bg-destructive/10 text-destructive text-xs font-semibold flex items-center gap-2">
                    <AlertCircle className="w-4 h-4 shrink-0" />
                    <span>{restoreErrorMsg}</span>
                  </div>
                )}

                <div className="flex flex-wrap items-center gap-3">
                  <button
                    type="button"
                    onClick={() => backupFileInputRef.current?.click()}
                    className="inline-flex items-center gap-2 h-9 px-4 rounded-lg border border-border bg-card hover:bg-muted text-foreground text-xs font-bold transition-colors cursor-pointer"
                  >
                    <Upload className="w-4 h-4" />
                    <span>{getTranslation(settingsLang, 'backup.selectBackupFileBtn')}</span>
                  </button>
                  <input
                    ref={backupFileInputRef}
                    type="file"
                    accept=".json,application/json"
                    className="hidden"
                    onChange={(e) => handleSelectRestoreBackupFile(e.target.files?.[0] || null)}
                  />
                  {restoreFile && (
                    <span className="text-xs text-muted-foreground font-mono" dir="ltr">
                      {restoreFile.name}
                    </span>
                  )}
                </div>

                {restorePreviewMeta && (
                  <div className="p-4 rounded-xl border border-border bg-muted/30 space-y-3 text-xs">
                    <div className="grid grid-cols-1 sm:grid-cols-3 gap-3">
                      <div>
                        <span className="text-muted-foreground block">
                          {getTranslation(settingsLang, 'backup.archiveTenantLabel')}
                        </span>
                        <strong className="text-foreground" dir="auto">{restorePreviewMeta.tenantName}</strong>
                      </div>
                      <div>
                        <span className="text-muted-foreground block">
                          {getTranslation(settingsLang, 'backup.archiveDateLabel')}
                        </span>
                        <strong className="font-mono text-foreground tabular-nums" dir="ltr">
                          {restorePreviewMeta.exportedAtUtc
                            ? formatLatinDateTime(restorePreviewMeta.exportedAtUtc, isAr ? 'ar' : 'en')
                            : '—'}
                        </strong>
                      </div>
                      <div>
                        <span className="text-muted-foreground block">
                          {getTranslation(settingsLang, 'backup.archiveChecksumLabel')}
                        </span>
                        <strong className="font-mono text-primary block truncate" dir="ltr">
                          {restorePreviewMeta.checksumSha256}
                        </strong>
                      </div>
                    </div>

                    <label className="flex items-center gap-2 cursor-pointer text-foreground font-semibold pt-2 border-t border-border/60">
                      <input
                        type="checkbox"
                        checked={restoreConfirmedCheck}
                        onChange={(e) => setRestoreConfirmedCheck(e.target.checked)}
                        className="rounded border-border"
                      />
                      <span>{getTranslation(settingsLang, 'backup.confirmCheckboxLabel')}</span>
                    </label>

                    <div className="space-y-1.5">
                      <label className="block font-semibold text-foreground">
                        {getTranslation(settingsLang, 'backup.confirmKeywordLabel')}
                      </label>
                      <input
                        type="text"
                        value={restoreConfirmWord}
                        onChange={(e) => setRestoreConfirmWord(e.target.value)}
                        placeholder={getTranslation(settingsLang, 'backup.confirmKeywordPlaceholder')}
                        className={INPUT_CLS}
                      />
                    </div>

                    <div className="flex justify-end pt-1">
                      <button
                        type="button"
                        onClick={handleExecuteTenantRestore}
                        disabled={
                          isRestoringBackup ||
                          !restoreConfirmedCheck ||
                          (restoreConfirmWord.trim() !== getTranslation(settingsLang, 'backup.confirmKeywordValue') &&
                            restoreConfirmWord.trim().toUpperCase() !== 'RESTORE' &&
                            restoreConfirmWord.trim() !== 'استعادة')
                        }
                        className="inline-flex items-center gap-2 h-9 px-4 rounded-lg bg-amber-600 hover:bg-amber-700 text-white text-xs font-bold disabled:opacity-50 disabled:cursor-not-allowed transition-colors cursor-pointer"
                      >
                        {isRestoringBackup ? (
                          <Loader2 className="w-4 h-4 animate-spin" />
                        ) : (
                          <RotateCcw className="w-4 h-4" />
                        )}
                        <span>
                          {isRestoringBackup
                            ? getTranslation(settingsLang, 'backup.restoringBtn')
                            : getTranslation(settingsLang, 'backup.restoreNowBtn')}
                        </span>
                      </button>
                    </div>
                  </div>
                )}
              </SectionCard>
            </>
          )}
        </div>
      )}

      {/* ── TAB 1B: Branches Management ──────────────────────────────────── */}
      {activeTab === 'branches' && (
        <BranchesManagementView lang={isAr ? 'ar' : 'en'} />
      )}

      {/* ── isDirty Sticky Action Bar ─────────────────────────────────────── */}
      {isDirty && (
        <div className="fixed bottom-0 start-0 end-0 z-50 border-t border-border bg-card/95 backdrop-blur-sm px-6 py-3 flex items-center justify-between gap-4 shadow-lg">
          <div className="flex items-center gap-2 text-sm text-amber-600 dark:text-amber-300">
            <AlertCircle className="w-4 h-4 shrink-0" />
            <span>
              {isAr ? 'توجد تعديلات غير محفوظة' : 'Unsaved changes pending'}
            </span>
          </div>
          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={handleDiscard}
              className="inline-flex items-center gap-1.5 h-9 px-4 rounded-lg border border-border bg-card text-sm font-semibold text-foreground hover:bg-muted transition-colors"
            >
              <RotateCcw className="w-4 h-4" />
              <span>{isAr ? 'تراجع' : 'Discard'}</span>
            </button>
            <button
              type="button"
              onClick={handleSaveAll}
              disabled={isSaving}
              className="inline-flex items-center gap-1.5 h-9 px-4 rounded-lg bg-primary text-white text-sm font-semibold hover:bg-primary/90 disabled:opacity-60 disabled:cursor-not-allowed transition-colors"
            >
              {isSaving ? (
                <Loader2 className="w-4 h-4 animate-spin" />
              ) : (
                <Save className="w-4 h-4" />
              )}
              <span>
                {isSaving
                  ? isAr
                    ? 'جاري الحفظ...'
                    : 'Saving...'
                  : isAr
                  ? 'حفظ التغييرات'
                  : 'Save Changes'}
              </span>
            </button>
          </div>
        </div>
      )}

      {/* ── Danger Zone Confirmation Modal ───────────────────────────────── */}
      {isDangerModalOpen && (
        <div
          style={{
            position: 'fixed',
            inset: 0,
            background: 'rgba(15, 23, 42, 0.6)',
            backdropFilter: 'blur(4px)',
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'center',
            zIndex: 9999,
            padding: '16px',
          }}
        >
          <div
            className="w-full max-w-2xl max-h-[90vh] overflow-y-auto rounded-2xl bg-card border border-red-300/70 dark:border-red-800/60 p-6 shadow-2xl space-y-4"
          >
            <div className="flex items-center justify-between gap-3">
              <div className="flex items-center gap-3">
                <div className="w-10 h-10 rounded-xl bg-red-100 dark:bg-red-950/50 text-red-600 dark:text-red-400 flex items-center justify-center shrink-0">
                  <AlertTriangle className="w-5 h-5" />
                </div>
                <div>
                  <h3 className="m-0 text-base font-bold text-red-700 dark:text-red-400">
                    {getTranslation(resetUiLang, 'dangerZone.modalTitle')}
                  </h3>
                  <p className="text-xs text-muted-foreground mt-0.5">
                    {getTranslation(resetUiLang, 'dangerZone.modalSubtitle')}
                  </p>
                </div>
              </div>
              <button
                type="button"
                disabled={isResettingData}
                onClick={() => setIsDangerModalOpen(false)}
                className="p-1.5 rounded-lg text-muted-foreground hover:text-foreground hover:bg-muted transition-colors disabled:opacity-50"
              >
                <X className="w-4 h-4" />
              </button>
            </div>

            <div className="flex items-center justify-between gap-2 px-3 py-2 rounded-lg bg-muted/60 border border-border">
              <span className="text-xs font-semibold text-foreground">
                {getTranslation(resetUiLang, 'dangerZone.selectModulesTitle')}
              </span>
              <button
                type="button"
                disabled={isResettingData}
                onClick={handleToggleAllResetModules}
                className="text-xs font-semibold text-primary hover:underline disabled:opacity-50"
              >
                {allResetModulesSelected
                  ? getTranslation(resetUiLang, 'dangerZone.clearAllBtn')
                  : getTranslation(resetUiLang, 'dangerZone.selectAllBtn')}
              </button>
            </div>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
              {(
                [
                  {
                    key: 'salesAndReturns',
                    title: getTranslation(resetUiLang, 'dangerZone.modules.salesAndReturns.title'),
                    desc: getTranslation(resetUiLang, 'dangerZone.modules.salesAndReturns.desc'),
                    checked: Boolean(effectiveResetSelection.salesAndReturns),
                    lockedByCascade: Boolean(
                      resetSelection.productsAndStock || resetSelection.customersAndLoyalty
                    ),
                    cascadeHint: getTranslation(
                      resetUiLang,
                      'dangerZone.modules.salesAndReturns.cascadeHint'
                    ),
                  },
                  {
                    key: 'purchases',
                    title: getTranslation(resetUiLang, 'dangerZone.modules.purchases.title'),
                    desc: getTranslation(resetUiLang, 'dangerZone.modules.purchases.desc'),
                    checked: Boolean(effectiveResetSelection.purchases),
                    lockedByCascade: Boolean(
                      resetSelection.productsAndStock || resetSelection.suppliers
                    ),
                    cascadeHint: getTranslation(
                      resetUiLang,
                      'dangerZone.modules.purchases.cascadeHint'
                    ),
                  },
                  {
                    key: 'suppliers',
                    title: getTranslation(resetUiLang, 'dangerZone.modules.suppliers.title'),
                    desc: getTranslation(resetUiLang, 'dangerZone.modules.suppliers.desc'),
                    checked: Boolean(effectiveResetSelection.suppliers),
                    lockedByCascade: false,
                  },
                  {
                    key: 'treasuryAndExpenses',
                    title: getTranslation(resetUiLang, 'dangerZone.modules.treasuryAndExpenses.title'),
                    desc: getTranslation(resetUiLang, 'dangerZone.modules.treasuryAndExpenses.desc'),
                    checked: Boolean(effectiveResetSelection.treasuryAndExpenses),
                    lockedByCascade: false,
                  },
                  {
                    key: 'productsAndStock',
                    title: getTranslation(resetUiLang, 'dangerZone.modules.productsAndStock.title'),
                    desc: getTranslation(resetUiLang, 'dangerZone.modules.productsAndStock.desc'),
                    checked: Boolean(effectiveResetSelection.productsAndStock),
                    lockedByCascade: false,
                  },
                  {
                    key: 'customersAndLoyalty',
                    title: getTranslation(resetUiLang, 'dangerZone.modules.customersAndLoyalty.title'),
                    desc: getTranslation(resetUiLang, 'dangerZone.modules.customersAndLoyalty.desc'),
                    checked: Boolean(effectiveResetSelection.customersAndLoyalty),
                    lockedByCascade: false,
                  },
                  {
                    key: 'partners',
                    title: getTranslation(resetUiLang, 'dangerZone.modules.partners.title'),
                    desc: getTranslation(resetUiLang, 'dangerZone.modules.partners.desc'),
                    checked: Boolean(effectiveResetSelection.partners),
                    lockedByCascade: false,
                  },
                ] as Array<{
                  key: keyof SelectiveResetOptions;
                  title: string;
                  desc: string;
                  checked: boolean;
                  lockedByCascade: boolean;
                  cascadeHint?: string;
                }>
              ).map((mod) => (
                <label
                  key={mod.key}
                  className={`flex items-start gap-2.5 p-3 rounded-xl border transition-colors ${
                    mod.checked
                      ? 'border-red-400/70 bg-red-50/60 dark:border-red-700/60 dark:bg-red-950/25'
                      : 'border-border bg-background hover:bg-muted/40'
                  } ${mod.lockedByCascade || isResettingData ? 'cursor-not-allowed opacity-90' : 'cursor-pointer'}`}
                >
                  <input
                    type="checkbox"
                    checked={mod.checked}
                    disabled={mod.lockedByCascade || isResettingData}
                    onChange={(e) => {
                      const nextChecked = e.target.checked;
                      setResetSelection((prev) => ({
                        ...prev,
                        [mod.key]: nextChecked,
                      }));
                      setResetErrorMsg('');
                    }}
                    className="mt-0.5 h-4 w-4 rounded border-border accent-red-600"
                  />
                  <div className="min-w-0 flex-1 space-y-1">
                    <div className="flex items-center justify-between gap-2 flex-wrap">
                      <span className="text-xs font-bold text-foreground">{mod.title}</span>
                      {mod.lockedByCascade && (
                        <span className="inline-flex items-center px-1.5 py-0.5 rounded text-[10px] font-semibold bg-amber-100 text-amber-800 dark:bg-amber-950/60 dark:text-amber-300">
                          {mod.cascadeHint}
                        </span>
                      )}
                    </div>
                    <p className="text-[11px] leading-relaxed text-muted-foreground m-0">
                      {mod.desc}
                    </p>
                  </div>
                </label>
              ))}
            </div>

            <div className="rounded-lg border border-border bg-muted/40 px-3 py-2 text-xs text-muted-foreground">
              {getTranslation(resetUiLang, 'dangerZone.preservedNote')}
            </div>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
              <div>
                <label className="block text-xs font-semibold text-foreground mb-1.5">
                  {getTranslation(resetUiLang, 'dangerZone.ownerPasswordLabel')}
                </label>
                <input
                  type="password"
                  autoComplete="current-password"
                  value={resetOwnerPassword}
                  disabled={isResettingData}
                  onChange={(e) => {
                    setResetOwnerPassword(e.target.value);
                    setResetErrorMsg('');
                  }}
                  placeholder={getTranslation(resetUiLang, 'dangerZone.ownerPasswordPlaceholder')}
                  className={INPUT_CLS}
                />
              </div>

              <div>
                <label className="block text-xs font-semibold text-foreground mb-1.5">
                  {getTranslation(resetUiLang, 'dangerZone.confirmKeywordLabel')}
                </label>
                <input
                  type="text"
                  value={confirmKeyword}
                  disabled={isResettingData}
                  onChange={(e) => {
                    setConfirmKeyword(e.target.value);
                    setResetErrorMsg('');
                  }}
                  placeholder={getTranslation(resetUiLang, 'dangerZone.confirmKeywordPlaceholder')}
                  className={INPUT_CLS}
                />
              </div>
            </div>

            {resetErrorMsg && (
              <div
                role="alert"
                className="flex items-center gap-2 rounded-lg border border-red-300 bg-red-50 px-3 py-2 text-xs font-semibold text-red-700 dark:border-red-800 dark:bg-red-950/40 dark:text-red-300"
              >
                <AlertCircle className="w-4 h-4 shrink-0" />
                <span>{resetErrorMsg}</span>
              </div>
            )}

            <div className="flex items-center justify-end gap-2.5 pt-2 border-t border-border">
              <button
                type="button"
                disabled={isResettingData}
                onClick={() => setIsDangerModalOpen(false)}
                className="h-9 px-4 rounded-lg border border-border bg-card text-foreground text-xs font-semibold hover:bg-muted transition-colors disabled:opacity-50"
              >
                {getTranslation(resetUiLang, 'common.cancel')}
              </button>

              <button
                type="button"
                disabled={
                  isResettingData ||
                  !anyResetModuleSelected ||
                  !resetOwnerPassword.trim() ||
                  (confirmKeyword.trim() !== 'تأكيد' && confirmKeyword.trim() !== 'CONFIRM')
                }
                onClick={handleExecuteCleanSlate}
                className="inline-flex items-center gap-2 h-9 px-4 rounded-lg bg-red-600 hover:bg-red-700 disabled:bg-red-300 dark:disabled:bg-red-950/60 disabled:cursor-not-allowed text-white text-xs font-semibold transition-colors"
              >
                {isResettingData && <Loader2 className="w-3.5 h-3.5 animate-spin" />}
                <span>
                  {isResettingData
                    ? getTranslation(resetUiLang, 'dangerZone.resettingBtn')
                    : getTranslation(resetUiLang, 'dangerZone.executeResetBtn')}
                </span>
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
