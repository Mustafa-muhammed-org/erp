import { UserAccount, DEFAULT_USER_ACCOUNTS, BusinessPreset, CompanyFeatures } from '../types/rbac';
import { getAllStoredUsersMaster, saveStoredUsers, getScopedKey } from './storageService';
import { getStoredJwtToken, saveStoredJwtToken } from '../lib/api-client';
import { toLatinDigits } from '../lib/formatters';
import {
  normalizePracticalPassword,
  normalizePracticalUsername,
  resolveAuthErrorMessage
} from '../lib/authValidation';
import { normalizeSubscriptionPlan } from '../types/subscription';

export interface Tenant {
  id: string;
  name: string;
  slug: string;
  countryCode: string;
  currency: string;
  plan: 'Starter' | 'Pro' | 'Enterprise';
  planType?: number;
  billingCycle?: 'Monthly' | 'Annual' | 'Lifetime';
  billingCycleType?: number;
  expiresAt: string;
  trialEndsAt?: string | null;
  maxBranches: number;
  maxUsers: number;
  activeBranchesCount: number;
  activeUsersCount: number;
  isActive: boolean;
  status?: 'active' | 'trial' | 'expired' | 'pending' | 'suspended';
  createdAt: string;
  adminFullName: string;
  adminUsername: string;
  contactInfo?: string;
  subscriptionTerm?: 'trial_14' | 'annual_12' | 'monthly_1';
  businessPreset?: BusinessPreset;
  businessPresetName?: string;
  features?: CompanyFeatures;
}

export const BUSINESS_PRESETS_CONFIG: Record<BusinessPreset, { nameAr: string; nameEn: string; descriptionAr: string; features: CompanyFeatures }> = {
  Grocery: {
    nameAr: 'سوبرماركت وبقالة غذائية',
    nameEn: 'Grocery & Supermarket',
    descriptionAr: 'نقاط بيع سريعة مع موازين باركود وتواريخ صلاحية ومستودع رئيسي مباشر',
    features: {
      enablePOS: true,
      multiWarehouse: false,
      maxWarehouses: 1,
      enableInstallments: false,
      enableSerialNumbers: false,
      enableVariants: false,
      enableMultiCurrency: false,
      enableCreditLimits: false,
      enableBarcodeScales: true,
      enableExpiryDates: true,
    }
  },
  Electronics: {
    nameAr: 'إلكترونيات وأجهزة ذكية',
    nameEn: 'Electronics & Mobile',
    descriptionAr: 'تتبع سيريال وIMEI، أقساط، عملات متعددة وتعدد مستودعات وائتمان',
    features: {
      enablePOS: true,
      multiWarehouse: true,
      maxWarehouses: 5,
      enableInstallments: true,
      enableSerialNumbers: true,
      enableVariants: false,
      enableMultiCurrency: true,
      enableCreditLimits: true,
      enableBarcodeScales: true,
      enableExpiryDates: false,
    }
  },
  Fashion: {
    nameAr: 'أزياء وملابس ومقاسات',
    nameEn: 'Fashion & Apparel',
    descriptionAr: 'نقاط بيع، مصفوفة المقاسات والألوان مع واجهة بيع مبسطة',
    features: {
      enablePOS: true,
      multiWarehouse: false,
      maxWarehouses: 1,
      enableInstallments: false,
      enableSerialNumbers: false,
      enableVariants: true,
      enableMultiCurrency: false,
      enableCreditLimits: false,
      enableBarcodeScales: true,
      enableExpiryDates: false,
    }
  },
  Hardware: {
    nameAr: 'مواد بناء وتجهيزات وأدوات',
    nameEn: 'Hardware & Tools',
    descriptionAr: 'تعدد مستودعات، تتبع الأرقام التسلسلية والضمان، حدود ائتمانية وعملات متعددة',
    features: {
      enablePOS: false,
      multiWarehouse: true,
      maxWarehouses: 10,
      enableInstallments: false,
      enableSerialNumbers: true,
      enableVariants: false,
      enableMultiCurrency: true,
      enableCreditLimits: true,
      enableBarcodeScales: true,
      enableExpiryDates: false,
    }
  },
  Wholesale: {
    nameAr: 'تجارة جملة وتوزيع',
    nameEn: 'Wholesale & Distribution',
    descriptionAr: 'مستودعات متعددة، ذمم وائتمان، مقاسات وطرود، عملات متعددة',
    features: {
      enablePOS: false,
      multiWarehouse: true,
      maxWarehouses: 10,
      enableInstallments: false,
      enableSerialNumbers: false,
      enableVariants: true,
      enableMultiCurrency: true,
      enableCreditLimits: true,
      enableBarcodeScales: true,
      enableExpiryDates: false,
    }
  },
  Custom: {
    nameAr: 'مخصص (تكوين يدوي كامل)',
    nameEn: 'Custom Configuration',
    descriptionAr: 'تخصيص حر لكافة مفاتيح التشغيل والعزل التشغيلي',
    features: {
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
    }
  }
};

export const createDefaultFeaturesForPreset = (preset: BusinessPreset): CompanyFeatures => {
  const conf = BUSINESS_PRESETS_CONFIG[preset] || BUSINESS_PRESETS_CONFIG.Custom;
  return { ...conf.features };
};

const STORAGE_KEY_TENANTS = 'zilox_saas_tenants_registry_v1';

export const INITIAL_DEMO_TENANTS: Tenant[] = [
  {
    id: 'a1b2c3d4-e5f6-7890-abcd-ef1234567890',
    name: 'مؤسسة مصطفى للتجارة والحلول البرمجية',
    slug: 'm',
    countryCode: 'IQ',
    currency: 'IQD',
    plan: 'Enterprise',
    expiresAt: new Date(Date.now() + 365 * 24 * 60 * 60 * 1000).toISOString(),
    maxBranches: 10,
    maxUsers: 30,
    activeBranchesCount: 1,
    activeUsersCount: 1,
    isActive: true,
    createdAt: '2026-01-01T00:00:00.000Z',
    adminFullName: 'مصطفى قاسم',
    adminUsername: 'admin@m',
    businessPreset: 'Electronics',
    businessPresetName: 'إلكترونيات وأجهزة ذكية',
    features: createDefaultFeaturesForPreset('Electronics')
  }
];

export const formatExpiryDate = (dateString: string, isAr: boolean = true) => {
  try {
    const date = new Date(dateString);
    if (isNaN(date.getTime())) return dateString;
    return new Intl.DateTimeFormat(isAr ? 'ar-IQ' : 'en-US', {
      year: 'numeric',
      month: 'short',
      day: 'numeric',
      numberingSystem: 'latn'
    }).format(date); // e.g. 23 شباط 2027
  } catch {
    return dateString;
  }
};

export function getStoredTenants(): Tenant[] {
  if (typeof window === 'undefined') return INITIAL_DEMO_TENANTS;
  try {
    const raw = localStorage.getItem(STORAGE_KEY_TENANTS);
    if (!raw) {
      saveStoredTenants(INITIAL_DEMO_TENANTS);
      return INITIAL_DEMO_TENANTS;
    }
    const parsed = JSON.parse(raw);
    let list: Tenant[] = Array.isArray(parsed) && parsed.length > 0 ? parsed : INITIAL_DEMO_TENANTS;
    // Purge fake demo tenants from storage
    const cleaned = list.filter(t => t && t.slug !== 'baghdad' && t.slug !== 'erbil' && t.slug !== 'basra');
    if (cleaned.length !== list.length) {
      saveStoredTenants(cleaned.length > 0 ? cleaned : INITIAL_DEMO_TENANTS);
      list = cleaned.length > 0 ? cleaned : INITIAL_DEMO_TENANTS;
    }
    return list.map(t => {
      const preset: BusinessPreset = t.businessPreset || 'Custom';
      return {
        ...t,
        name: t.name.replace(/\s*\(معلقة\)\s*/g, '').trim(),
        businessPreset: preset,
        businessPresetName: BUSINESS_PRESETS_CONFIG[preset]?.nameAr || 'مخصص',
        features: t.features || createDefaultFeaturesForPreset(preset)
      };
    });
  } catch (err) {
    console.error('Failed to load tenants from storage', err);
    return INITIAL_DEMO_TENANTS;
  }
}

export function saveStoredTenants(tenants: Tenant[]): void {
  if (typeof window === 'undefined') return;
  try {
    localStorage.setItem(STORAGE_KEY_TENANTS, JSON.stringify(tenants));
  } catch (err) {
    console.error('Failed to save tenants', err);
  }
}

export function toggleTenantStatus(tenantId: string): { success: boolean; tenant?: Tenant; message: string } {
  const tenants = getStoredTenants();
  const idx = tenants.findIndex(t => t.id === tenantId);
  if (idx === -1) {
    return { success: false, message: 'المنشأة غير موجودة' };
  }

  tenants[idx].isActive = !tenants[idx].isActive;
  saveStoredTenants(tenants);

  return {
    success: true,
    tenant: tenants[idx],
    message: tenants[idx].isActive
      ? `تم تفعيل حساب منشأة "${tenants[idx].name}" بنجاح.`
      : `تم تعليق حساب منشأة "${tenants[idx].name}" بنجاح.`
  };
}

export function updateTenantQuotas(
  tenantId: string, 
  maxBranches: number, 
  maxUsers: number
): { success: boolean; tenant?: Tenant; message: string } {
  const tenants = getStoredTenants();
  const idx = tenants.findIndex(t => t.id === tenantId);
  if (idx === -1) {
    return { success: false, message: 'المنشأة غير موجودة' };
  }

  tenants[idx].maxBranches = maxBranches;
  tenants[idx].maxUsers = maxUsers;
  saveStoredTenants(tenants);

  return {
    success: true,
    tenant: tenants[idx],
    message: `تم تحديث الحصص لمنشأة "${tenants[idx].name}" (الفروع: ${maxBranches}، المستخدمين: ${maxUsers}).`
  };
}

export interface CreateTenantInput {
  name: string;
  slug: string;
  countryCode: string;
  currency: string;
  plan: 'Starter' | 'Pro' | 'Enterprise';
  subscriptionTerm?: 'trial_14' | 'annual_12' | 'monthly_1';
  contactInfo?: string;
  maxBranches: number;
  maxUsers: number;
  adminFullName: string;
  adminUsername: string;
  adminPassword: string;
}

export function createNewTenant(input: CreateTenantInput): { success: boolean; tenant?: Tenant; message: string } {
  const tenants = getStoredTenants();
  const cleanSlug = input.slug.trim().toLowerCase();

  if (tenants.some(t => t.slug.toLowerCase() === cleanSlug)) {
    return { success: false, message: `رمز المنشأة (${cleanSlug}) محجوز مسبقاً، يرجى اختيار رمز آخر.` };
  }

  const newTenantId = `tenant-${Date.now().toString(36)}`;
  const fullAdminUsername = `${input.adminUsername.trim().toLowerCase()}@${cleanSlug}`;

  // Calculate expiration based on subscription term
  let termDays = 30; // default 1 month
  if (input.subscriptionTerm === 'trial_14') {
    termDays = 14;
  } else if (input.subscriptionTerm === 'annual_12') {
    termDays = 365;
  } else if (input.subscriptionTerm === 'monthly_1') {
    termDays = 30;
  }

  const expiresAt = new Date(Date.now() + termDays * 24 * 60 * 60 * 1000).toISOString();

  const countryCode = (input.countryCode || 'IQ').toUpperCase();
  const currency = input.currency || (countryCode === 'IQ' ? 'IQD' : 'USD');
  const timezone = countryCode === 'IQ' ? 'Asia/Baghdad (UTC+3)' : 'Asia/Baghdad (UTC+3)';
  const countryName = countryCode === 'IQ' ? 'العراق' : countryCode;
  const cityName = countryCode === 'IQ' ? 'بغداد' : '';

  const newTenant: Tenant = {
    id: newTenantId,
    name: input.name.trim(),
    slug: cleanSlug,
    countryCode,
    currency,
    plan: input.plan || 'Pro',
    subscriptionTerm: input.subscriptionTerm || 'annual_12',
    contactInfo: input.contactInfo?.trim() || '',
    expiresAt,
    maxBranches: input.maxBranches || 3,
    maxUsers: input.maxUsers || 10,
    activeBranchesCount: 1,
    activeUsersCount: 1,
    isActive: true,
    createdAt: new Date().toISOString(),
    adminFullName: input.adminFullName.trim(),
    adminUsername: fullAdminUsername
  };

  tenants.unshift(newTenant);
  saveStoredTenants(tenants);

  // Initialize strictly isolated storage records for this newly created tenant
  if (typeof window !== 'undefined') {
    localStorage.setItem(getScopedKey('products', cleanSlug), JSON.stringify([]));
    localStorage.setItem(getScopedKey('invoices', cleanSlug), JSON.stringify([]));
    localStorage.setItem(getScopedKey('transactions', cleanSlug), JSON.stringify([]));
    localStorage.setItem(getScopedKey('purchase_invoices', cleanSlug), JSON.stringify([]));
    localStorage.setItem(getScopedKey('stock_counts', cleanSlug), JSON.stringify([]));
    localStorage.setItem(getScopedKey('suppliers', cleanSlug), JSON.stringify([]));
    localStorage.setItem(getScopedKey('warehouses', cleanSlug), JSON.stringify([
      {
        id: 'WH-01',
        code: 'WH-01',
        nameAr: 'المستودع الرئيسي',
        nameEn: 'Main Warehouse',
        country: countryName,
        countryCode,
        state: cityName,
        city: cityName,
        cityAr: cityName,
        cityEn: cityName,
        address: '',
        postalCode: '',
        timezone,
        currency,
        storageType: 'Standard',
        manager: input.adminFullName.trim(),
        managerEn: input.adminFullName.trim(),
        phone: input.contactInfo?.trim() || '',
        capacity: 10000,
        occupied: 0,
        itemsCount: 0,
        status: 'active'
      }
    ]));
    localStorage.setItem(getScopedKey('treasury_accounts', cleanSlug), JSON.stringify([
      { 
        id: 'ACC-01', 
        name: 'Main Cash Safe', 
        nameAr: 'صندوق الكاش الرئيسي', 
        nameEn: 'Main Cash Safe', 
        type: 'CASH', 
        balanceUsd: 0, 
        balanceIqd: 0, 
        currency 
      }
    ]));
  }

  // Seed the first admin user in users store
  const existingUsers = getAllStoredUsersMaster();
  const contact = input.contactInfo?.trim() || '';
  const isEmail = contact.includes('@');
  const newAdminAccount: UserAccount = {
    id: `USR-ADMIN-${Date.now().toString(36).toUpperCase()}`,
    fullName: input.adminFullName.trim(),
    username: fullAdminUsername,
    password: input.adminPassword || '123',
    email: isEmail ? contact : `${input.adminUsername.trim().toLowerCase()}@${cleanSlug}.zilox.com`,
    phone: !isEmail && contact ? contact : '',
    role: 'SuperAdmin',
    branchId: 'ALL',
    branchName: 'كافة الفروع والمستودعات',
    defaultWarehouseId: 'WH-01',
    assignedBranches: ['WH-01'],
    tenantSlug: cleanSlug,
    tenantName: newTenant.name,
    isActive: true,
    createdAt: new Date().toISOString().split('T')[0],
    notes: 'حساب المدير الأول المنشأ آلياً عند تسجيل الشركة'
  };

  existingUsers.push(newAdminAccount);
  saveStoredUsers(existingUsers);

  return {
    success: true,
    tenant: newTenant,
    message: `تم إنشاء منشأة "${newTenant.name}" وتأسيس حساب المدير (${fullAdminUsername}) بنجاح.`
  };
}

export interface SelfServiceRegisterInput {
  companyName: string;
  slug: string;
  countryCode: string;
  currency: string;
  plan?: 'Starter' | 'Pro' | 'Enterprise';
  maxWarehouses: number;
  maxUsers: number;
  wmsEnabled: boolean;
  posEnabled: boolean;
  billingCycle: 'monthly' | 'yearly';
  adminFullName: string;
  adminUsername: string;
  adminPassword: string;
  contactInfo?: string;
}

export async function checkSlugAvailabilityApi(slug: string): Promise<{ isAvailable: boolean; message: string }> {
  const cleanSlug = slug.trim().toLowerCase();
  if (!cleanSlug) {
    return { isAvailable: false, message: 'رمز المنشأة مطلوب' };
  }

  // 1. Check local storage first
  const localTenants = getStoredTenants();
  if (localTenants.some(t => t.slug.toLowerCase() === cleanSlug)) {
    return { 
      isAvailable: false, 
      message: `الرمز (@${cleanSlug}) محجوز مسبقاً، يرجى اختيار رمز آخر.` 
    };
  }

  // 2. Check backend API if available
  try {
    const res = await fetch(`/api/v1/public/tenants/check-slug/${encodeURIComponent(cleanSlug)}`);
    if (res.ok) {
      const data = await res.json();
      return { isAvailable: data.isAvailable, message: data.message };
    }
  } catch {
    // API not reachable in pure static demo mode, local check is authoritative
  }

  return { isAvailable: true, message: `الرمز (@${cleanSlug}) متاح للاستخدام!` };
}

export async function registerSelfServiceTenant(input: SelfServiceRegisterInput): Promise<{
  success: boolean;
  tenant?: Tenant;
  userAccount?: UserAccount;
  userProfile?: import('../types/rbac').UserProfile;
  token?: string;
  requiresEmailVerification?: boolean;
  verificationEmailSent?: boolean;
  verificationErrorCode?: string;
  email?: string;
  /** false when the server could not be reached and the tenant exists only in this browser */
  savedOnServer?: boolean;
  errorCode?: string;
  details?: { minLength?: number; [key: string]: unknown };
  message: string;
}> {
  const cleanSlug = toLatinDigits(input.slug).trim().toLowerCase();
  const suffix = `@${cleanSlug}`;
  let cleanAdmin = normalizePracticalUsername(input.adminUsername).toLowerCase();
  if (cleanAdmin.endsWith(suffix) && cleanAdmin.length > suffix.length) {
    cleanAdmin = cleanAdmin.slice(0, -suffix.length).trim();
  }
  const cleanPassword = normalizePracticalPassword(input.adminPassword);
  const cleanContact = toLatinDigits(input.contactInfo || '').trim();
  const fullUsername = cleanAdmin.includes('@') ? cleanAdmin : `${cleanAdmin}@${cleanSlug}`;

  // Calculate plan tier based on explicit input or quotas
  let planTier: 'Starter' | 'Pro' | 'Enterprise' = input.plan || 'Pro';
  if (!input.plan) {
    if (input.maxWarehouses > 5 || input.maxUsers > 20) {
      planTier = 'Enterprise';
    } else if (input.maxWarehouses > 1 || input.maxUsers > 2) {
      planTier = 'Pro';
    } else {
      planTier = 'Starter';
    }
  }

  // 14-day trial expiration
  const trialEndsAt = new Date(Date.now() + 14 * 24 * 60 * 60 * 1000).toISOString();

  // Attempt backend API call first (authoritative PostgreSQL + ACID transaction)
  let backendToken: string | undefined;
  let backendTenantId: string | undefined;
  let backendUserId: string | undefined;
  let backendUsername: string | undefined;
  let requiresEmailVerification = false;
  let verificationEmailSent = false;
  let verificationErrorCode: string | undefined;
  let verificationEmail: string | undefined;
  try {
    const res = await fetch('/api/v1/public/tenants/register', {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        companyName: input.companyName.trim(),
        slug: cleanSlug,
        countryCode: input.countryCode || 'IQ',
        currency: input.currency || 'IQD',
        plan: planTier,
        maxWarehouses: input.maxWarehouses || 1,
        maxUsers: input.maxUsers || 3,
        wmsEnabled: input.wmsEnabled,
        posEnabled: input.posEnabled,
        billingCycle: input.billingCycle || 'yearly',
        adminFullName: input.adminFullName.trim(),
        adminUsername: cleanAdmin,
        adminPassword: cleanPassword,
        contactInfo: cleanContact
      })
    });
    if (!res.ok) {
      const err = await res.json().catch(() => null);
      const errCode = err?.errorCode || `HTTP_${res.status}`;
      return {
        success: false,
        errorCode: errCode,
        details: err?.details,
        message: resolveAuthErrorMessage(err || errCode, 'ar', 'ERR_TENANT_REGISTER_FAILED')
      };
    }
    const data = await res.json();
    requiresEmailVerification = Boolean(data?.requiresEmailVerification);
    verificationEmailSent = Boolean(data?.verificationEmailSent);
    if (typeof data?.verificationErrorCode === 'string' && data.verificationErrorCode) {
      verificationErrorCode = data.verificationErrorCode;
    }
    if (typeof data?.email === 'string' && data.email) {
      verificationEmail = data.email;
    } else if (typeof data?.user?.email === 'string' && data.user.email) {
      verificationEmail = data.user.email;
    }
    if (data.token && !requiresEmailVerification) {
      backendToken = data.token;
      saveStoredJwtToken(data.token);
    }
    if (data?.tenant?.id) {
      backendTenantId = String(data.tenant.id);
    }
    if (data?.user?.id) {
      backendUserId = String(data.user.id);
    }
    if (data?.user?.username) {
      backendUsername = String(data.user.username);
    }
  } catch {
    // Only fall back to local demo persistence when server is unreachable (network exception)
    const tenants = getStoredTenants();
    if (tenants.some(t => t.slug.toLowerCase() === cleanSlug)) {
      return {
        success: false,
        errorCode: 'ERR_TENANT_SLUG_TAKEN',
        message: resolveAuthErrorMessage('ERR_TENANT_SLUG_TAKEN', 'ar')
      };
    }
  }

  // Persist locally for instant seamless authentication in the client SPA
  const selfCountryCode = (input.countryCode || 'IQ').toUpperCase();
  const selfCurrency = input.currency || (selfCountryCode === 'IQ' ? 'IQD' : 'USD');
  const selfTimezone = selfCountryCode === 'IQ' ? 'Asia/Baghdad (UTC+3)' : 'Asia/Baghdad (UTC+3)';
  const selfCountryName = selfCountryCode === 'IQ' ? 'العراق' : selfCountryCode;
  const selfCityName = selfCountryCode === 'IQ' ? 'بغداد' : '';

  const tenants = getStoredTenants().filter(t => t.slug.toLowerCase() !== cleanSlug);
  const newTenant: Tenant = {
    id: backendTenantId || `tenant-${Date.now().toString(36)}`,
    name: input.companyName.trim(),
    slug: cleanSlug,
    countryCode: selfCountryCode,
    currency: selfCurrency,
    plan: planTier,
    subscriptionTerm: 'trial_14',
    status: 'trial',
    trialEndsAt,
    contactInfo: cleanContact,
    expiresAt: trialEndsAt,
    maxBranches: input.maxWarehouses || 1,
    maxUsers: input.maxUsers || 3,
    activeBranchesCount: 1,
    activeUsersCount: 1,
    isActive: true,
    createdAt: new Date().toISOString(),
    adminFullName: input.adminFullName.trim(),
    adminUsername: backendUsername || fullUsername
  };

  tenants.unshift(newTenant);
  saveStoredTenants(tenants);

  // Initialize strictly isolated storage records for this new tenant
  if (typeof window !== 'undefined') {
    localStorage.setItem(getScopedKey('products', cleanSlug), JSON.stringify([]));
    localStorage.setItem(getScopedKey('invoices', cleanSlug), JSON.stringify([]));
    localStorage.setItem(getScopedKey('transactions', cleanSlug), JSON.stringify([]));
    localStorage.setItem(getScopedKey('purchase_invoices', cleanSlug), JSON.stringify([]));
    localStorage.setItem(getScopedKey('stock_counts', cleanSlug), JSON.stringify([]));
    localStorage.setItem(getScopedKey('suppliers', cleanSlug), JSON.stringify([]));
    localStorage.setItem(getScopedKey('warehouses', cleanSlug), JSON.stringify([
      {
        id: 'WH-01',
        code: 'WH-01',
        nameAr: 'المستودع الرئيسي',
        nameEn: 'Main Warehouse',
        country: selfCountryName,
        countryCode: selfCountryCode,
        state: selfCityName,
        city: selfCityName,
        cityAr: selfCityName,
        cityEn: selfCityName,
        address: '',
        postalCode: '',
        timezone: selfTimezone,
        currency: selfCurrency,
        storageType: 'Standard',
        manager: input.adminFullName.trim(),
        managerEn: input.adminFullName.trim(),
        phone: input.contactInfo?.trim() || '',
        capacity: 10000,
        occupied: 0,
        itemsCount: 0,
        status: 'active'
      }
    ]));
    localStorage.setItem(getScopedKey('treasury_accounts', cleanSlug), JSON.stringify([
      { 
        id: 'ACC-01', 
        name: 'Main Cash Safe', 
        nameAr: 'صندوق الكاش الرئيسي', 
        nameEn: 'Main Cash Safe', 
        type: 'CASH', 
        balanceUsd: 0, 
        balanceIqd: 0, 
        currency: selfCurrency 
      }
    ]));
  }

  // Create admin user account
  const existingUsers = getAllStoredUsersMaster();
  const contact = input.contactInfo?.trim() || '';
  const isEmail = contact.includes('@');
  
  const newAdminAccount: UserAccount = {
    id: backendUserId || `USR-ADMIN-${Date.now().toString(36).toUpperCase()}`,
    fullName: input.adminFullName.trim(),
    username: fullUsername,
    password: input.adminPassword || '123',
    email: isEmail ? contact : `${cleanAdmin}@${cleanSlug}.zilox.com`,
    phone: !isEmail && contact ? contact : '',
    role: 'SuperAdmin',
    branchId: 'WH-01',
    branchName: 'المستودع الرئيسي',
    defaultWarehouseId: 'WH-01',
    assignedBranches: ['WH-01'],
    tenantSlug: cleanSlug,
    tenantName: newTenant.name,
    isActive: true,
    createdAt: new Date().toISOString().split('T')[0],
    notes: 'حساب مالك المنشأة الأول المنشأ آلياً عبر بوابة التسجيل الذاتي (تجربة 14 يوماً)'
  };

  existingUsers.push(newAdminAccount);
  saveStoredUsers(existingUsers);

  const { buildUserProfileFromAccount } = await import('../types/rbac');
  const userProfile: any = buildUserProfileFromAccount(newAdminAccount);
  userProfile.tenantId = newTenant.id;
  userProfile.tenantSlug = cleanSlug;
  userProfile.tenantName = newTenant.name;
  if (backendToken) {
    userProfile.token = backendToken;
  }

  return {
    success: true,
    tenant: newTenant,
    userAccount: newAdminAccount,
    userProfile,
    token: backendToken,
    requiresEmailVerification,
    verificationEmailSent,
    verificationErrorCode,
    email: verificationEmail,
    savedOnServer: Boolean(backendTenantId),
    message: `تهانينا! تم إنشاء حساب منشأة "${newTenant.name}" بنجاح، وتفعيل فترة التجربة المجانية لمدة 14 يوماً.`
  };
}

export function getPlatformMetrics() {
  const tenants = getStoredTenants();
  const total = tenants.length;
  const active = tenants.filter(t => t.isActive).length;
  const suspended = total - active;
  
  const sevenDaysFromNow = Date.now() + 7 * 24 * 60 * 60 * 1000;
  const expiringSoon = tenants.filter(t => {
    const exp = new Date(t.expiresAt).getTime();
    return t.isActive && exp > Date.now() && exp <= sevenDaysFromNow;
  }).length;

  const totalBranches = tenants.reduce((acc, t) => acc + t.activeBranchesCount, 0);
  const totalUsers = tenants.reduce((acc, t) => acc + t.activeUsersCount, 0);

  return {
    totalTenants: total,
    activeTenants: active,
    suspendedTenants: suspended,
    expiringSoonTenants: expiringSoon,
    totalBranches,
    totalUsers
  };
}

export async function updateTenantSubscriptionApi(
  tenantId: string,
  plan: 'Starter' | 'Pro' | 'Enterprise',
  billingCycle: 'Monthly' | 'Annual' | 'Lifetime',
  expiresAt?: string | null
): Promise<boolean> {
  if (typeof window === 'undefined') return false;
  try {
    const token =
      localStorage.getItem('token') ||
      localStorage.getItem('zilox_token') ||
      localStorage.getItem('zilox_auth_token') ||
      localStorage.getItem('logistock_erp_jwt_token');

    const res = await fetch(`/api/admin/tenants/${encodeURIComponent(tenantId)}/subscription`, {
      method: 'PUT',
      headers: {
        'Content-Type': 'application/json',
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
      body: JSON.stringify({
        plan,
        billingCycle,
        expiresAt: billingCycle === 'Lifetime' ? null : (expiresAt || null),
      }),
    });
    return res.ok;
  } catch {
    return false;
  }
}

export function updateTenantPlan(
  tenantId: string,
  newPlan: 'Starter' | 'Pro' | 'Enterprise',
  billingCycle: 'Monthly' | 'Annual' | 'Lifetime' = 'Monthly',
  expiresAt?: string | null
): { success: boolean; tenant?: Tenant; message: string } {
  const tenants = getStoredTenants();
  const idx = tenants.findIndex(t => t.id === tenantId);
  if (idx === -1) {
    return { success: false, message: 'المنشأة غير موجودة' };
  }

  const nextMaxBranches = newPlan === 'Enterprise' ? 9999 : 1;
  const nextMaxUsers = newPlan === 'Starter' ? 2 : newPlan === 'Pro' ? 5 : 9999;
  const nextMaxWarehouses = newPlan === 'Enterprise' ? 9999 : 1;

  tenants[idx].plan = newPlan;
  tenants[idx].planType = newPlan === 'Starter' ? 1 : newPlan === 'Enterprise' ? 3 : 2;
  tenants[idx].billingCycle = billingCycle;
  tenants[idx].billingCycleType = billingCycle === 'Annual' ? 2 : billingCycle === 'Lifetime' ? 3 : 1;
  if (billingCycle === 'Lifetime') {
    tenants[idx].expiresAt = new Date(Date.now() + 3650 * 24 * 60 * 60 * 1000).toISOString();
  } else if (expiresAt) {
    tenants[idx].expiresAt = new Date(expiresAt).toISOString();
  }
  tenants[idx].maxBranches = nextMaxBranches;
  tenants[idx].maxUsers = nextMaxUsers;
  if (tenants[idx].features) {
    tenants[idx].features = {
      ...tenants[idx].features!,
      maxWarehouses: nextMaxWarehouses,
      multiWarehouse: newPlan === 'Enterprise',
      enableInstallments: newPlan !== 'Starter',
      enableMultiCurrency: newPlan !== 'Starter',
      enableSerialNumbers: newPlan !== 'Starter',
      enableQuotations: newPlan !== 'Starter',
      enablePriceLists: newPlan !== 'Starter',
    };
  }
  saveStoredTenants(tenants);

  // Persist to PostgreSQL backend and refresh entitlements
  void updateTenantSubscriptionApi(tenantId, newPlan, billingCycle, expiresAt).then((ok) => {
    if (ok && typeof window !== 'undefined') {
      window.dispatchEvent(new CustomEvent('zilox_subscription_updated', { detail: { tenantId, plan: newPlan } }));
    }
  });

  // Sync active session if it matches updated tenant
  if (typeof window !== 'undefined') {
    const target = tenants[idx];
    ['logistock_erp_v3_auth_session', 'zilox_auth_session'].forEach(k => {
      const raw = localStorage.getItem(k);
      if (raw) {
        try {
          const session = JSON.parse(raw);
          if (session && (session.tenantId === target.id || session.tenantSlug === target.slug)) {
            session.plan = newPlan;
            if (target.features) session.features = target.features;
            localStorage.setItem(k, JSON.stringify(session));
          }
        } catch {}
      }
    });
    window.dispatchEvent(new CustomEvent('zilox_subscription_updated'));
    window.dispatchEvent(new CustomEvent('zilox_query_invalidate', { detail: { queryKey: ['currentUser', 'auth', 'subscription'] } }));
  }

  return {
    success: true,
    tenant: tenants[idx],
    message: `تم تحديث باقة المنشأة "${tenants[idx].name}" إلى (${newPlan} • ${billingCycle}) بنجاح.`
  };
}

export function deleteTenant(tenantId: string): { success: boolean; message: string } {
  const tenants = getStoredTenants();
  const target = tenants.find(t => t.id === tenantId);
  if (!target) {
    return { success: false, message: 'المنشأة غير موجودة' };
  }

  const updated = tenants.filter(t => t.id !== tenantId);
  saveStoredTenants(updated);

  return {
    success: true,
    message: `تم حذف المنشأة "${target.name}" نهائياً من سجلات المنصة.`
  };
}

export function getTenantById(tenantId: string): Tenant | null {
  const tenants = getStoredTenants();
  return tenants.find(t => t.id === tenantId || t.slug === tenantId) || null;
}

export async function updateTenantPreset(
  tenantId: string, 
  preset: BusinessPreset
): Promise<{ success: boolean; tenant?: Tenant; message: string }> {
  const tenants = getStoredTenants();
  const idx = tenants.findIndex(t => t.id === tenantId || t.slug === tenantId);
  if (idx === -1) {
    return { success: false, message: 'المنشأة غير موجودة' };
  }

  const target = tenants[idx];
  const newFeatures = createDefaultFeaturesForPreset(preset);
  target.businessPreset = preset;
  target.businessPresetName = BUSINESS_PRESETS_CONFIG[preset]?.nameAr || 'مخصص';
  target.features = newFeatures;

  saveStoredTenants(tenants);

  // Attempt backend API call with instantaneous Redis invalidation
  try {
    const token = localStorage.getItem('token') || localStorage.getItem('zilox_token');
    await fetch(`/api/super-admin/tenants/${target.id}/preset`, {
      method: 'PUT',
      headers: {
        'Content-Type': 'application/json',
        ...(token ? { Authorization: `Bearer ${token}` } : {})
      },
      body: JSON.stringify({ preset })
    });
  } catch {
    // Continue with local storage persistence
  }

  // Update current session if the active user belongs to this tenant
  if (typeof window !== 'undefined') {
    const sessionRaw = localStorage.getItem('zilox_auth_session');
    if (sessionRaw) {
      try {
        const session = JSON.parse(sessionRaw);
        if (session.tenantId === target.id || session.tenantSlug === target.slug) {
          session.businessPreset = preset;
          session.businessPresetName = target.businessPresetName;
          session.features = newFeatures;
          localStorage.setItem('zilox_auth_session', JSON.stringify(session));
          window.dispatchEvent(new CustomEvent('zilox_query_invalidate', { detail: { queryKey: ['currentUser', 'auth'] } }));
        }
      } catch {}
    }
  }

  return {
    success: true,
    tenant: target,
    message: `تم تطبيق باقة (${BUSINESS_PRESETS_CONFIG[preset]?.nameAr || preset}) لمنشأة "${target.name}" بنجاح.`
  };
}

export async function updateTenantFeatures(
  tenantId: string,
  features: Partial<CompanyFeatures>
): Promise<{ success: boolean; tenant?: Tenant; message: string }> {
  const tenants = getStoredTenants();
  const idx = tenants.findIndex(t => t.id === tenantId || t.slug === tenantId);
  if (idx === -1) {
    return { success: false, message: 'المنشأة غير موجودة' };
  }

  const target = tenants[idx];
  const currentFeatures = target.features || createDefaultFeaturesForPreset(target.businessPreset || 'Custom');
  const mergedFeatures: CompanyFeatures = {
    ...currentFeatures,
    ...features
  };

  target.businessPreset = 'Custom';
  target.businessPresetName = BUSINESS_PRESETS_CONFIG.Custom.nameAr;
  target.features = mergedFeatures;

  saveStoredTenants(tenants);

  // Call backend API for Redis sync
  try {
    const token = localStorage.getItem('token') || localStorage.getItem('zilox_token');
    await fetch(`/api/super-admin/tenants/${target.id}/features`, {
      method: 'PUT',
      headers: {
        'Content-Type': 'application/json',
        ...(token ? { Authorization: `Bearer ${token}` } : {})
      },
      body: JSON.stringify(mergedFeatures)
    });
  } catch {
    // Continue
  }

  // Update current session if matching
  if (typeof window !== 'undefined') {
    const sessionKeys = ['logistock_erp_v3_auth_session', 'zilox_auth_session'];
    sessionKeys.forEach(k => {
      const sessionRaw = localStorage.getItem(k);
      if (sessionRaw) {
        try {
          const session = JSON.parse(sessionRaw);
          if (session.tenantId === target.id || session.tenantSlug === target.slug || !session.tenantId) {
            session.businessPreset = 'Custom';
            session.businessPresetName = BUSINESS_PRESETS_CONFIG.Custom.nameAr;
            session.features = mergedFeatures;
            localStorage.setItem(k, JSON.stringify(session));
          }
        } catch {}
      }
    });

    // Also sync multiCurrencyEnabled in user preferences
    try {
      const prefsRaw = localStorage.getItem('zilox_user_preferences');
      if (prefsRaw) {
        const prefs = JSON.parse(prefsRaw);
        if (typeof mergedFeatures.enableMultiCurrency === 'boolean') {
          prefs.multiCurrencyEnabled = mergedFeatures.enableMultiCurrency;
          localStorage.setItem('zilox_user_preferences', JSON.stringify(prefs));
        }
      }
    } catch {}

    window.dispatchEvent(new CustomEvent('zilox_query_invalidate', { detail: { queryKey: ['currentUser', 'auth'] } }));
  }

  return {
    success: true,
    tenant: target,
    message: `تم حفظ مفاتيح التشغيل المخصصة لمنشأة "${target.name}" بنجاح وتحديث الكاش اللحظي.`
  };
}

const SERVER_ID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/**
 * True for a tenant that was only ever saved in this browser: self-service registration
 * falls back to local storage (id "tenant-…") when the backend cannot be reached.
 */
export function isLocalOnlyTenant(tenant: Pick<Tenant, 'id'>): boolean {
  return !SERVER_ID_PATTERN.test(tenant.id);
}

/**
 * Registers a local-only tenant on the server using its stored details and the admin's
 * credentials, then adopts the server tenant id locally. Tenant data stays in place because
 * local storage is keyed by slug, not id.
 */
export async function fetchSuperAdminTenantsApi(): Promise<{
  tenants: Tenant[];
  metrics: {
    totalTenants: number;
    activeTenants: number;
    activeCount: number;
    trialCount: number;
    expiredCount: number;
    suspendedTenants: number;
    suspendedCount: number;
    expiringSoonTenants: number;
    expiringSoonCount: number;
    totalEmployees: number;
    totalBranches: number;
  };
}> {
  const token = getStoredJwtToken();
  if (!token) {
    throw new Error('ERR_TENANTS_FETCH_FAILED');
  }

  const [listRes, summaryRes] = await Promise.all([
    fetch('/api/super-admin/tenants', {
      headers: { Authorization: `Bearer ${token}` },
    }),
    fetch('/api/super-admin/tenants/summary', {
      headers: { Authorization: `Bearer ${token}` },
    }).catch(() => null),
  ]);

  if (!listRes.ok) {
    const err = await listRes.json().catch(() => null);
    throw new Error(listRes.status === 401 ? 'ERR_SESSION_EXPIRED' : (err?.errorCode || 'ERR_TENANTS_FETCH_FAILED'));
  }

  const json = await listRes.json();
  const summaryJson = summaryRes && summaryRes.ok ? await summaryRes.json().catch(() => null) : null;
  const s = summaryJson?.summary || {};
  const rawList: any[] = Array.isArray(json?.tenants) ? json.tenants : [];
  const mapped: Tenant[] = rawList.map((t) => ({
    id: String(t.id),
    name: String(t.name || ''),
    slug: String(t.slug || ''),
    countryCode: String(t.countryCode || 'IQ'),
    currency: String(t.currency || 'IQD'),
    plan: normalizeSubscriptionPlan(t.planTier ?? t.planType ?? t.plan),
    planType: t.planType,
    billingCycle: t.billingCycle,
    billingCycleType: t.billingCycleType,
    expiresAt: t.expiresAt || new Date(Date.now() + 30 * 86400000).toISOString(),
    trialEndsAt: t.trialEndsAt || null,
    maxBranches: Number(t.maxBranches ?? 1),
    maxUsers: Number(t.maxUsers ?? 2),
    activeBranchesCount: Number(t.activeBranchesCount ?? 0),
    activeUsersCount: Number(t.activeUsersCount ?? 0),
    isActive: t.isActive !== false,
    status: t.status || (t.isActive === false ? 'suspended' : 'active'),
    createdAt: t.createdAt || new Date().toISOString(),
    adminFullName: String(t.adminFullName || ''),
    adminUsername: String(t.adminUsername || `admin@${t.slug || ''}`),
    contactInfo: String(t.contactInfo || ''),
    businessPreset: t.businessPreset,
    businessPresetName: t.businessPresetName,
    features: t.features,
  }));

  mapped.sort((a, b) => new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime());

  const m = json?.metrics || {};
  const activeCount = Number(s.activeCount ?? m.activeCount ?? mapped.filter((x) => x.isActive && x.status !== 'trial').length);
  const trialCount = Number(s.trialCount ?? m.trialCount ?? mapped.filter((x) => x.isActive && x.status === 'trial').length);
  const expiredCount = Number(s.expiredCount ?? m.expiredCount ?? mapped.filter((x) => x.status === 'expired').length);
  const suspendedCount = Number(s.suspendedCount ?? m.suspendedCount ?? mapped.filter((x) => !x.isActive).length);
  const expiringSoonCount = Number(s.expiringSoonCount ?? m.expiringSoonCount ?? 0);

  return {
    tenants: mapped,
    metrics: {
      totalTenants: Number(s.totalTenants ?? m.totalTenants ?? mapped.length),
      activeTenants: Number(s.activeAndTrialCount ?? m.activeTenants ?? (activeCount + trialCount)),
      activeCount,
      trialCount,
      expiredCount,
      suspendedTenants: suspendedCount,
      suspendedCount,
      expiringSoonTenants: expiringSoonCount,
      expiringSoonCount,
      totalEmployees: Number(s.totalEmployees ?? m.totalEmployees ?? mapped.filter((x) => x.isActive).reduce((acc, x) => acc + (x.activeUsersCount || 0), 0)),
      totalBranches: Number(s.totalBranches ?? m.totalBranches ?? mapped.filter((x) => x.isActive).reduce((acc, x) => acc + (x.activeBranchesCount || 0), 0)),
    },
  };
}

function getSuperAdminAuthHeaders(): Record<string, string> {
  const token = getStoredJwtToken();
  return {
    'Content-Type': 'application/json',
    ...(token ? { Authorization: `Bearer ${token}` } : {}),
  };
}

export async function renewOrChangeTenantPlanApi(
  tenantId: string,
  payload: {
    plan: 'Starter' | 'Business' | 'Enterprise' | 'Pro';
    billingCycle: 'Monthly' | 'Annual' | 'Lifetime';
    status: 'active' | 'trial' | 'suspended';
    expiresAt?: string | null;
  }
): Promise<{ ok: boolean; errorCode?: string }> {
  const res = await fetch(`/api/super-admin/tenants/${encodeURIComponent(tenantId)}/renew-or-change-plan`, {
    method: 'POST',
    headers: getSuperAdminAuthHeaders(),
    body: JSON.stringify(payload),
  });
  const data = await res.json().catch(() => null);
  return res.ok ? { ok: true } : { ok: false, errorCode: data?.errorCode || 'ERR_SUBSCRIPTION_UPDATE_FAILED' };
}

export async function updateTenantQuotasApi(
  tenantId: string,
  maxBranches: number,
  maxUsers: number
): Promise<{ ok: boolean; errorCode?: string }> {
  const res = await fetch(`/api/super-admin/tenants/${encodeURIComponent(tenantId)}/quotas`, {
    method: 'PATCH',
    headers: getSuperAdminAuthHeaders(),
    body: JSON.stringify({ maxBranches, maxUsers }),
  });
  const data = await res.json().catch(() => null);
  return res.ok ? { ok: true } : { ok: false, errorCode: data?.errorCode || 'ERR_SUBSCRIPTION_UPDATE_FAILED' };
}

export async function toggleTenantStatusApi(
  tenantId: string
): Promise<{ ok: boolean; isActive?: boolean; errorCode?: string }> {
  const res = await fetch(`/api/super-admin/tenants/${encodeURIComponent(tenantId)}/toggle-status`, {
    method: 'PATCH',
    headers: getSuperAdminAuthHeaders(),
  });
  const data = await res.json().catch(() => null);
  return res.ok ? { ok: true, isActive: data?.isActive } : { ok: false, errorCode: data?.errorCode || 'ERR_LOAD_FAILED' };
}

export async function resetTenantOwnerPasswordApi(
  tenantId: string
): Promise<{ ok: boolean; resetCode?: string; expiresAt?: string; username?: string; errorCode?: string }> {
  const res = await fetch(`/api/super-admin/tenants/${encodeURIComponent(tenantId)}/reset-owner-password`, {
    method: 'POST',
    headers: getSuperAdminAuthHeaders(),
  });
  const data = await res.json().catch(() => null);
  return res.ok
    ? { ok: true, resetCode: data?.resetCode, expiresAt: data?.expiresAt, username: data?.username }
    : { ok: false, errorCode: data?.errorCode || 'ERR_LOAD_FAILED' };
}

export async function startSupportSessionApi(
  tenantId: string,
  supportCode: string
): Promise<{
  ok: boolean;
  token?: string;
  user?: any;
  accessMode?: string;
  expiresAt?: string;
  errorCode?: string;
}> {
  const res = await fetch(`/api/super-admin/tenants/${encodeURIComponent(tenantId)}/support-session`, {
    method: 'POST',
    headers: getSuperAdminAuthHeaders(),
    body: JSON.stringify({ supportCode: toLatinDigits(supportCode).trim() }),
  });
  const data = await res.json().catch(() => null);
  return res.ok
    ? { ok: true, token: data?.token, user: data?.user, accessMode: data?.accessMode || 'ReadOnly', expiresAt: data?.expiresAt }
    : { ok: false, errorCode: data?.errorCode || 'ERR_SUPPORT_CODE_INVALID_OR_EXPIRED' };
}

export interface TenantPrivacyStatus {
  strictPrivacyLock: boolean;
  activeToken: {
    id: string;
    accessMode: string;
    expiresAt: string;
    createdAt: string;
    isConsumed: boolean;
  } | null;
}

export async function fetchPrivacyStatusApi(): Promise<TenantPrivacyStatus> {
  const res = await fetch('/api/company/privacy', { headers: getSuperAdminAuthHeaders() });
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new Error(data?.errorCode || 'ERR_LOAD_FAILED');
  return {
    strictPrivacyLock: data?.strictPrivacyLock ?? true,
    activeToken: data?.activeToken ?? null,
  };
}

export async function updatePrivacyLockApi(strictPrivacyLock: boolean): Promise<{ ok: boolean; strictPrivacyLock?: boolean; errorCode?: string }> {
  const res = await fetch('/api/company/privacy/lock', {
    method: 'PUT',
    headers: getSuperAdminAuthHeaders(),
    body: JSON.stringify({ strictPrivacyLock }),
  });
  const data = await res.json().catch(() => null);
  return res.ok ? { ok: true, strictPrivacyLock: data?.strictPrivacyLock } : { ok: false, errorCode: data?.errorCode || 'ERR_LOAD_FAILED' };
}

export async function generateSupportTokenApi(): Promise<{ ok: boolean; supportCode?: string; expiresAt?: string; errorCode?: string }> {
  const res = await fetch('/api/company/privacy/support-token', {
    method: 'POST',
    headers: getSuperAdminAuthHeaders(),
  });
  const data = await res.json().catch(() => null);
  return res.ok ? { ok: true, supportCode: data?.supportCode, expiresAt: data?.expiresAt } : { ok: false, errorCode: data?.errorCode || 'ERR_LOAD_FAILED' };
}

export async function revokeSupportAccessApi(): Promise<{ ok: boolean; errorCode?: string }> {
  const res = await fetch('/api/company/privacy/revoke', {
    method: 'POST',
    headers: getSuperAdminAuthHeaders(),
  });
  const data = await res.json().catch(() => null);
  return res.ok ? { ok: true } : { ok: false, errorCode: data?.errorCode || 'ERR_LOAD_FAILED' };
}

export async function deleteTenantApi(
  tenantId: string,
  confirmationSlug: string
): Promise<{ ok: boolean; errorCode?: string }> {
  const res = await fetch(
    `/api/super-admin/tenants/${encodeURIComponent(tenantId)}?confirmationSlug=${encodeURIComponent(confirmationSlug)}`,
    {
      method: 'DELETE',
      headers: getSuperAdminAuthHeaders(),
    }
  );
  const data = await res.json().catch(() => null);
  return res.ok ? { ok: true } : { ok: false, errorCode: data?.errorCode || 'ERR_TENANT_DELETE_FAILED' };
}

export interface GlobalPlatformUserItem {
  id: string;
  fullName: string;
  username: string;
  rawUsername: string;
  phone: string;
  email: string;
  role: string;
  tenantId: string;
  tenantSlug: string;
  tenantName: string;
  branchId: string;
  isActive: boolean;
  createdAt: string;
  lastLoginAt: string | null;
}

export async function fetchGlobalUsersApi(): Promise<{
  summary: { totalUsers: number; activeUsers: number; ownersCount: number; cashiersCount: number };
  users: GlobalPlatformUserItem[];
}> {
  const res = await fetch('/api/super-admin/users', { headers: getSuperAdminAuthHeaders() });
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new Error(data?.errorCode || 'ERR_LOAD_FAILED');
  return {
    summary: data?.summary || { totalUsers: 0, activeUsers: 0, ownersCount: 0, cashiersCount: 0 },
    users: Array.isArray(data?.users) ? data.users : [],
  };
}

export async function resetGlobalUserPasswordApi(
  userId: string
): Promise<{ ok: boolean; resetCode?: string; expiresAt?: string; username?: string; errorCode?: string }> {
  const res = await fetch(`/api/super-admin/users/${encodeURIComponent(userId)}/issue-reset-token`, {
    method: 'POST',
    headers: getSuperAdminAuthHeaders(),
  });
  const data = await res.json().catch(() => null);
  return res.ok
    ? { ok: true, resetCode: data?.resetCode, expiresAt: data?.expiresAt, username: data?.username }
    : { ok: false, errorCode: data?.errorCode || 'ERR_LOAD_FAILED' };
}

export async function toggleGlobalUserStatusApi(
  userId: string
): Promise<{ ok: boolean; isActive?: boolean; errorCode?: string }> {
  const res = await fetch(`/api/super-admin/users/${encodeURIComponent(userId)}/toggle-status`, {
    method: 'PATCH',
    headers: getSuperAdminAuthHeaders(),
  });
  const data = await res.json().catch(() => null);
  return res.ok ? { ok: true, isActive: data?.isActive } : { ok: false, errorCode: data?.errorCode || 'ERR_LOAD_FAILED' };
}

export interface PlatformPlanConfigItem {
  planKey: 'Starter' | 'Business' | 'Enterprise';
  monthlyPriceIqd: number;
  annualPriceIqd: number;
  monthlyPriceUsd: number;
  annualPriceUsd: number;
  maxUsers: number | null;
  maxWarehouses: number | null;
  maxBranches: number | null;
  monthlyAiRequests: number;
  includedFeatures: string[];
  subscribersCount: number;
  updatedAt?: string;
}

export async function fetchPlatformPlansApi(): Promise<{
  availableFeatureKeys: string[];
  plans: PlatformPlanConfigItem[];
}> {
  const res = await fetch('/api/super-admin/plans', { headers: getSuperAdminAuthHeaders() });
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new Error(data?.errorCode || 'ERR_LOAD_FAILED');
  return {
    availableFeatureKeys: Array.isArray(data?.availableFeatureKeys) ? data.availableFeatureKeys : [],
    plans: Array.isArray(data?.plans) ? data.plans : [],
  };
}

export async function updatePlatformPlanApi(
  planKey: string,
  payload: Omit<PlatformPlanConfigItem, 'planKey' | 'subscribersCount' | 'updatedAt'>
): Promise<{ ok: boolean; syncedTenantsCount?: number; errorCode?: string }> {
  const res = await fetch(`/api/super-admin/plans/${encodeURIComponent(planKey)}`, {
    method: 'PUT',
    headers: getSuperAdminAuthHeaders(),
    body: JSON.stringify(payload),
  });
  const data = await res.json().catch(() => null);
  return res.ok ? { ok: true, syncedTenantsCount: data?.syncedTenantsCount ?? 0 } : { ok: false, errorCode: data?.errorCode || 'ERR_SUBSCRIPTION_UPDATE_FAILED' };
}

export interface PlatformBillingPaymentItem {
  id: string;
  tenantId: string;
  tenantName: string;
  planTier: string;
  billingCycle: string;
  amount: number;
  currency: string;
  paymentMethod: string;
  receiptNumber: string;
  notes: string;
  paidAt: string;
  recordedBy: string;
}

export async function fetchBillingSummaryApi(): Promise<{
  kpis: {
    monthlyRevenueIqd: number;
    monthlyRevenueUsd: number;
    activeSubscriptionsCount: number;
    upcomingRenewalsCount: number;
  };
  upcomingRenewals: Array<{ tenantId: string; tenantName: string; slug: string; planTier: string; expiresAt: string }>;
  payments: PlatformBillingPaymentItem[];
}> {
  const res = await fetch('/api/super-admin/billing/summary', { headers: getSuperAdminAuthHeaders() });
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new Error(data?.errorCode || 'ERR_LOAD_FAILED');
  return {
    kpis: data?.kpis || { monthlyRevenueIqd: 0, monthlyRevenueUsd: 0, activeSubscriptionsCount: 0, upcomingRenewalsCount: 0 },
    upcomingRenewals: Array.isArray(data?.upcomingRenewals) ? data.upcomingRenewals : [],
    payments: Array.isArray(data?.payments) ? data.payments : [],
  };
}

export async function recordBillingPaymentApi(payload: {
  tenantId: string;
  planTier: string;
  billingCycle: string;
  amount: number;
  currency: string;
  paymentMethod: string;
  receiptNumber?: string;
  notes?: string;
  renewTenantSubscription: boolean;
}): Promise<{ ok: boolean; errorCode?: string }> {
  const res = await fetch('/api/super-admin/billing/payments', {
    method: 'POST',
    headers: getSuperAdminAuthHeaders(),
    body: JSON.stringify(payload),
  });
  const data = await res.json().catch(() => null);
  return res.ok ? { ok: true } : { ok: false, errorCode: data?.errorCode || 'ERR_PAYMENT_RECORD_FAILED' };
}

export interface PlatformSystemHealthData {
  checkedAtUtc: string;
  api: { status: string; uptimeSeconds: number; memoryMb: number; runtime: string };
  database: { status: string; latencyMs: number; sizeBytes: number; provider: string };
  redis: { status: string; configured: boolean; latencyMs: number };
  metrics: { activeTenantsCount: number; totalTenantsCount: number; totalUsersCount: number };
}

export async function fetchSystemHealthApi(): Promise<PlatformSystemHealthData> {
  const res = await fetch('/api/super-admin/system-health', { headers: getSuperAdminAuthHeaders() });
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new Error(data?.errorCode || 'ERR_LOAD_FAILED');
  return data;
}

export async function exportPlatformBackupApi(): Promise<Blob> {
  const token = getStoredJwtToken();
  const res = await fetch('/api/super-admin/backup/export', {
    headers: token ? { Authorization: `Bearer ${token}` } : {},
  });
  if (!res.ok) throw new Error('ERR_LOAD_FAILED');
  return await res.blob();
}

export async function createSuperAdminTenantApi(input: CreateTenantInput): Promise<{
  success: boolean;
  tenant?: Tenant;
  errorCode?: string;
  details?: { minLength?: number };
}> {
  const token = getStoredJwtToken();
  if (!token) {
    return { success: false, errorCode: 'ERR_TENANT_REGISTER_FAILED' };
  }

  const res = await fetch('/api/super-admin/tenants', {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      Authorization: `Bearer ${token}`,
    },
    body: JSON.stringify({
      name: input.name.trim(),
      slug: toLatinDigits(input.slug).trim().toLowerCase(),
      countryCode: input.countryCode,
      currency: input.currency,
      plan: input.plan,
      billingCycle:
        input.subscriptionTerm === 'monthly_1' ? 'Monthly' : 'Annual',
      subscriptionTerm: input.subscriptionTerm,
      contactInfo: toLatinDigits(input.contactInfo || '').trim(),
      adminFullName: input.adminFullName.trim(),
      adminUsername: normalizePracticalUsername(input.adminUsername).toLowerCase(),
      adminPassword: normalizePracticalPassword(input.adminPassword),
    }),
  });

  const data = await res.json().catch(() => null);
  if (!res.ok) {
    return {
      success: false,
      errorCode: data?.errorCode || 'ERR_TENANT_REGISTER_FAILED',
      details: data?.details,
    };
  }

  return {
    success: true,
    tenant: data?.tenant,
  };
}

export async function syncLocalTenantToServer(
  tenant: Tenant,
  adminUsername: string,
  adminPassword: string
): Promise<{ ok: boolean; errorCode?: string; message?: string }> {
  try {
    const res = await fetch('/api/v1/public/tenants/register', {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        companyName: tenant.name,
        slug: tenant.slug,
        countryCode: tenant.countryCode || 'IQ',
        currency: tenant.currency || 'IQD',
        maxWarehouses: tenant.maxBranches || 1,
        maxUsers: tenant.maxUsers || 3,
        wmsEnabled: tenant.features?.multiWarehouse ?? true,
        posEnabled: tenant.features?.enablePOS ?? true,
        billingCycle: 'yearly',
        adminFullName: tenant.adminFullName || adminUsername,
        adminUsername,
        adminPassword,
        contactInfo: tenant.contactInfo || ''
      })
    });
    const data = await res.json().catch(() => null);
    if (!res.ok || !data?.tenant?.id) {
      return {
        ok: false,
        errorCode: data?.errorCode || `HTTP_${res.status}`,
        message: typeof data?.message === 'string' ? data.message : undefined
      };
    }

    const serverId = String(data.tenant.id);
    saveStoredTenants(getStoredTenants().map(t => (t.slug === tenant.slug ? { ...t, id: serverId } : t)));
    return { ok: true };
  } catch {
    return { ok: false, errorCode: 'ERR_NETWORK' };
  }
}
