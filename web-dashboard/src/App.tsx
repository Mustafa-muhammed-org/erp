import React, { useState, useEffect, useRef, useMemo } from 'react';
import {
  LayoutGrid,
  Package,
  Warehouse as WarehouseIcon,
  ArrowDownToLine,
  ArrowUpFromLine,
  Calculator,
  Users,
  FileText,
  Settings,
  ChevronDown,
  Search,
  Bell,
  Calendar,
  ChevronRight,
  AlertTriangle,
  Send,
  Boxes,
  Globe,
  Plus,
  CheckCircle2,
  LogOut,
  UserCheck,
  ReceiptText,
  QrCode,
  Bot,
  Eye,
  EyeOff,
  Copy,
  Check,
  ShoppingCart,
  ArrowLeftRight,
  Truck,
  Clock,
  RotateCcw,
  ShieldCheck,
  Shield,
  ShoppingBag,
  Award,
  DollarSign,
  Wallet,
  Receipt,
  Edit3,
  Sun,
  Moon,
  Building2,
  TrendingUp,
  Command
} from 'lucide-react';
import { SettingsProvider, useSettings } from './context/settings-context';
import { getTranslation } from './lib/i18n';
import { toLatinDigits, formatLatinNumber } from './lib/formatters';
import {
  getStoredJwtToken,
  getTenantAuthHeaders,
  isJwtExpiringSoon,
  isJwtSupportSession,
  logoutRemoteSession,
  saveStoredJwtToken,
  silentRefreshSession,
} from './lib/api-client';
import CommandPaletteModal from './components/modals/CommandPaletteModal';
import MiniSparkline from './components/ui/MiniSparkline';
import { parseDateSafely } from './utils/dateFormatter';
import { Toaster, toast } from 'sonner';
import BarcodeSvg from './components/BarcodeSvg';
import DashboardReceivablesCard from './components/DashboardReceivablesCard';
import WeeklyStockChart from './components/WeeklyStockChart';
import { RecentTransactionsTable } from './components/RecentTransactionsTable';
import DashboardPartnersWidget from './components/DashboardPartnersWidget';
import DashboardSystemAlertsPanel from './components/DashboardSystemAlertsPanel';
import { RecurringExpenseRule } from './types/businessModules';
import { fetchDueRecurringExpenses } from './services/recurringExpensesService';
import { fetchDashboardSummary, DashboardSummaryResponse } from './services/partnersService';
import { useTenantFeatures } from './hooks/useAuth';
import { usePermissions } from './hooks/usePermissions';
import { TenantPlanProvider } from './context/TenantPlanContext';
import { ZiloxRealtimeProvider, useZiloxRealtime } from './context/ZiloxRealtimeContext';
import { useTenantPlan } from './hooks/useTenantPlan';
import SubscriptionUpgradeModal from './components/modals/SubscriptionUpgradeModal';
import TransactionModal, { TransactionDetail } from './components/TransactionModal';
import BarcodeScannerModal from './components/BarcodeScannerModal';
import { UserNav } from './components/UserNav';
import { AppSidebar } from './components/layout/AppSidebar';
import ProductDetailsModal from './components/ProductDetailsModal';
import ErrorBoundary from './components/common/ErrorBoundary';
import StockAdjustmentModal from './components/modals/StockAdjustmentModal';
import AddProductModal from './components/AddProductModal';
import GeminiCopilotModal from './components/GeminiCopilotModal';
import InterWarehouseTransferModal from './components/modals/InterWarehouseTransferModal';
import OutboundDispatchModal from './components/modals/OutboundDispatchModal';
import EditWarehouseModal from './components/modals/EditWarehouseModal';
import QuickExpenseModal from './components/modals/QuickExpenseModal';
import { QuickOperationsBar } from './components/QuickOperationsBar';
import InventoryView from './components/views/InventoryView';
import ExpiryRadarView from './components/views/ExpiryRadarView';
import OpeningBalanceView from './components/views/OpeningBalanceView';
import ForbiddenView from './components/views/ForbiddenView';
import InvoicesView from './components/views/InvoicesView';
import SalesInvoicesView from './components/views/SalesInvoicesView';
import CreateInvoiceView from './components/views/CreateInvoiceView';
import InstallmentsView from './components/views/InstallmentsView';
import LoginView from './components/views/LoginView';
import LandingPageView from './components/views/LandingPageView';
import PricingCalculatorView from './components/views/PricingCalculatorView';
import SelfServiceRegisterView from './components/views/SelfServiceRegisterView';
import UsersStaffView from './components/views/UsersStaffView';
import { UserRole, UserProfile, UserAccount, SYSTEM_ROLES_CONFIG, buildUserProfileFromAccount } from './types/rbac';
import {
  checkUserHasPermission,
  getPermittedNavigation,
  isRouteAllowed,
  resolveNavIdFromPath,
  resolvePathFromNavId,
  resolveUserPermissions
} from './config/navigationSchema';
import InvoiceDetailsModal from './components/modals/InvoiceDetailsModal';
import CreateInvoiceModal from './components/modals/CreateInvoiceModal';
import WarehousesRacksView from './components/views/WarehousesRacksView';
import InboundView from './components/views/InboundView';
import OutboundView from './components/views/OutboundView';
import WarehouseDispatchQueueView from './components/views/WarehouseDispatchQueueView';
import StockCountsView from './components/views/StockCountsView';
import SuppliersView from './components/views/SuppliersView';
import ReportsView from './components/views/ReportsView';
import SettingsView from './components/views/SettingsView';
import AuditLogView from './components/views/AuditLogView';
import TransfersView from './components/views/TransfersView';
import BranchesManagementView from './components/views/BranchesManagementView';
import { BranchProvider, useBranch } from './context/BranchContext';
import { BranchSwitcher } from './components/layout/BranchSwitcher';
import { BranchComparisonPanel } from './components/dashboard/BranchComparisonPanel';
import PosTerminalView from './components/views/PosTerminalView';
import ShiftsView from './components/views/ShiftsView';
import ReturnsWarrantyView from './components/views/ReturnsWarrantyView';
import DeliveryLogisticsView from './components/views/DeliveryLogisticsView';
import IncomingPurchasesView from './components/views/IncomingPurchasesView';
import PurchaseOrdersView from './components/views/PurchaseOrdersView';
import CustomersLoyaltyView from './components/views/CustomersLoyaltyView';
import FinanceTreasuryView from './components/views/FinanceTreasuryView';
import ExpensesView from './components/views/ExpensesView';
import PartnersView from './components/views/PartnersView';
import QuotationsView from './components/views/QuotationsView';
import PriceListsView from './components/views/PriceListsView';
import PurchaseReturnsView from './components/views/PurchaseReturnsView';
import SerialTrackingView from './components/views/SerialTrackingView';
import PublicLoyaltyCardPage from './components/views/PublicLoyaltyCardPage';
import PublicStoreLoyaltyPortal from './components/views/PublicStoreLoyaltyPortal';
import SaasAdminLayout, { SaasAdminTab } from './layouts/SaasAdminLayout';
import TenantsManagementView from './components/views/superadmin/TenantsManagementView';
import PlatformUsersView from './components/views/superadmin/PlatformUsersView';
import { PlansView, BillingView, ServerHealthView } from './components/views/superadmin/SaasControlPlaneSubViews';
import { Tenant } from './services/tenantService';
import { evaluateRouteAccess } from './middleware';
import { getRoleDefaultNav, getCleanUsername } from './auth/login-handler';
import { Product, SalesInvoice, Warehouse } from './types/warehouse';
import { localizeTxType, localizeTxStatus, localizeUnit, localizeWarehouse } from './lib/localeHelpers';
import {
  getStoredProducts,
  saveStoredProducts,
  getStoredInvoices,
  saveStoredInvoices,
  getStoredTransactions,
  saveStoredTransactions,
  getNextTransactionId,
  getStoredOutboundOrders,
  saveStoredOutboundOrders,
  getStoredLang,
  saveStoredLang,
  getStoredAuthSession,
  saveStoredAuthSession,
  clearStoredAuthSession,
  resetAllClientTenantState,
  getStoredWarehouses,
  saveStoredWarehouses,
  createWarehouse,
  updateWarehouse,
  deleteWarehouse,
  getStoredSelectedWarehouseId,
  saveStoredSelectedWarehouseId,
  clearStoredSelectedWarehouseId,
  validateAndResolveActiveWarehouse,
  getStoredUsers,
  getAllStoredUsersMaster,
  saveStoredUsers,
  getStoredActiveShift,
  recordShiftSale,
  getStoredProductBundles,
  applyLocalCheckoutLoyalty,
  resolveProductUnitCost,
  getStoredTreasuryAccounts,
  getStoredCustomers,
  getInstallmentStats,
  getStoredExpenseVouchers,
  getStoredQuickExpenses,
  recordLocalAuditLog
} from './services/storageService';
import { syncWarehouseToServer, warehouseApiRef, WarehouseSyncResult } from './services/warehouseSync';
import { syncWarehousesFromServer } from './services/purchasesService';
import './App.css';

const DATE_RANGE_OPTIONS = [
  { id: 'today', key: 'ui.dashboard.periodToday' },
  { id: 'week', key: 'ui.dashboard.periodWeek' },
  { id: 'month', key: 'ui.dashboard.periodMonth' },
  { id: 'last_month', key: 'ui.dashboard.periodLastMonth' },
  { id: 'year', key: 'ui.dashboard.periodYear' },
  { id: 'custom', key: 'ui.dashboard.periodCustom' }
];

const NAV_TITLES: Record<string, { ar: string; en: string }> = {
  'Dashboard': { ar: 'لوحة القيادة والمؤشرات الحية', en: 'Dashboard & Live KPIs' },
  'Cloud POS': { ar: 'شاشة البيع', en: 'POS Screen' },
  'Shifts & Cash Drawer': { ar: 'الورديات', en: 'Shifts' },
  'Sales Invoices': { ar: 'فواتير المبيعات', en: 'Sales Invoices' },
  'Sales Quotations': { ar: 'عروض الأسعار', en: 'Sales Quotations' },
  'Price Lists & Promotions': { ar: 'تسعير الكميات والحزم', en: 'Quantity Pricing & Bundles' },
  'Create Invoice': { ar: 'فواتير المبيعات', en: 'Sales Invoices' },
  'Invoices & Billing': { ar: 'فواتير المبيعات', en: 'Sales Invoices' },
  'Installments': { ar: 'إدارة الأقساط', en: 'Installments' },
  'Returns & Warranty': { ar: 'المرتجعات', en: 'Returns' },
  'Customers & Loyalty': { ar: 'العملاء', en: 'Customers' },
  'Purchases & POs': { ar: 'فواتير المشتريات', en: 'Purchase Bills' },
  'Purchase Returns': { ar: 'مرتجعات المشتريات', en: 'Purchase Returns' },
  'Purchase Orders': { ar: 'أوامر الشراء', en: 'Purchase Orders' },
  'Suppliers': { ar: 'الموردون', en: 'Suppliers' },
  'Inventory & Items': { ar: 'المنتجات', en: 'Products' },
  'Serial & Warranty Tracking': { ar: 'الأرقام التسلسلية والضمان', en: 'Serial & Warranty Tracking' },
  'Expiry Radar': { ar: 'رادار الصلاحية والدفعات', en: 'Expiry Radar & Batches' },
  'Transfers & In-Transit': { ar: 'المناقلات المخزنية', en: 'Stock Transfers' },
  'Stock Counts': { ar: 'الجرد والتسويات', en: 'Audits & Adjustments' },
  'Opening Balance': { ar: 'الرصيد الافتتاحي', en: 'Opening Balance' },
  'Warehouses & Racks': { ar: 'المستودعات والرفوف', en: 'Warehouses & Racks' },
  'Finance & Treasury': { ar: 'الصناديق والبنوك', en: 'Cash & Banks' },
  'Operational Expenses': { ar: 'المصروفات التشغيلية', en: 'Operational Expenses' },
  'Finance Vouchers': { ar: 'سندات القبض والصرف', en: 'Receipt & Payment Vouchers' },
  'Partners & Profit Sharing': { ar: 'الشركاء وتوزيع الأرباح', en: 'Partners & Profit Sharing' },
  'Reports': { ar: 'التقارير', en: 'Reports' },
  'Branches Management': { ar: 'إدارة الفروع', en: 'Branches Management' },
  'Users & Staff': { ar: 'المستخدمون والصلاحيات', en: 'Users & Permissions' },
  'Audit Log': { ar: 'سجل التدقيق والرقابة', en: 'Audit Log' },
  'Settings': { ar: 'إعدادات المنظومة', en: 'System Settings' },
  'My Settings': { ar: 'إعدادات حسابي', en: 'My Account Settings' },
  'Delivery & Logistics': { ar: 'الشحن والتوصيل', en: 'Delivery & Logistics' },
  'Inbound (Goods In)': { ar: 'استلام البضائع الواردة', en: 'Inbound Goods Receipt' },
  'Outbound (Goods Out)': { ar: 'المنصرف وأذونات الصرف', en: 'Outbound Dispatch' },
  'Dispatch Queue': { ar: 'أوامر التجهيز والصرف', en: 'Dispatch Orders' }
};

function getPublicCardTokenFromUrl(): string | null {
  if (typeof window === 'undefined') return null;
  const match = window.location.pathname.match(/^\/card\/([^/?#]+)\/?$/i);
  if (match && match[1]) {
    try {
      return decodeURIComponent(match[1]);
    } catch {
      return match[1];
    }
  }
  return null;
}

function getPublicPortalSlugFromUrl(): string | null {
  if (typeof window === 'undefined') return null;
  const match = window.location.pathname.match(/^\/l\/([^/?#]+)\/?$/i);
  if (match && match[1]) {
    try {
      return decodeURIComponent(match[1]);
    } catch {
      return match[1];
    }
  }
  return null;
}

function getInitialPublicRoute(): 'landing' | 'login' | 'pricing' | 'register' {
  if (typeof window === 'undefined') return 'landing';
  const path = window.location.pathname.toLowerCase();
  const search = new URLSearchParams(window.location.search);
  const routeParam = search.get('route') || search.get('view');
  
  if (path === '/login' || routeParam === 'login') return 'login';
  if (path.includes('pricing') || routeParam === 'pricing') return 'pricing';
  if (path.includes('register') || routeParam === 'register') return 'register';
  return 'landing';
}

function parseRegisterParamsFromUrl() {
  if (typeof window === 'undefined') return {};
  const search = new URLSearchParams(window.location.search);
  const planParam = search.get('plan');
  const plan = (planParam === 'Starter' || planParam === 'Enterprise' || planParam === 'Pro') ? planParam : undefined;
  const warehouses = parseInt(search.get('warehouses') || '') || undefined;
  const users = parseInt(search.get('users') || '') || undefined;
  const wms = search.has('wms') ? search.get('wms') === 'true' : undefined;
  const pos = search.has('pos') ? search.get('pos') === 'true' : undefined;
  const cycle = search.get('cycle') === 'monthly' ? 'monthly' : search.get('cycle') === 'yearly' ? 'yearly' : undefined;
  const currency = search.get('currency') || undefined;

  return { plan, warehouses, users, wms, pos, cycle, currency };
}

function DashboardApp() {
  const { effectiveLanguage, updateSetting, isAr, settings, formatMoney, currencySymbol, currencyLabel, effectiveTheme, setTheme, setLocale } = useSettings();
  const { activeBranchId, isAllBranchesMode } = useBranch();
  const lang: 'ar' | 'en' = effectiveLanguage === 'ar' ? 'ar' : 'en';
  const [activeNav, setActiveNav] = useState<string>(() => {
    if (typeof window !== 'undefined') {
      const matchedNav = resolveNavIdFromPath(window.location.pathname);
      if (matchedNav) return matchedNav;
    }
    const session = getStoredAuthSession();
    if (session) {
      return getRoleDefaultNav(session.role);
    }
    return 'Dashboard';
  });
  const [selectedWarehouseId, setSelectedWarehouseId] = useState<string>(() => {
    const stored = getStoredSelectedWarehouseId();
    if (!stored || stored === 'ALL') return 'ALL';
    const whs = getStoredWarehouses();
    const resolution = validateAndResolveActiveWarehouse(whs, stored);
    return resolution.wasInvalidFallback ? 'ALL' : resolution.activeWarehouseId;
  });
  const [selectedDateRangeId, setSelectedDateRangeId] = useState<string>('today');
  const [customDateFrom, setCustomDateFrom] = useState<string>(() => {
    const now = new Date();
    return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-01`;
  });
  const [customDateTo, setCustomDateTo] = useState<string>(() => new Date().toISOString().slice(0, 10));
  const [searchTerm, setSearchTerm] = useState('');
  const [expensesInitialTab, setExpensesInitialTab] = useState<'VOUCHERS' | 'RECURRING'>('VOUCHERS');
  const [dueRecurringExpenses, setDueRecurringExpenses] = useState<RecurringExpenseRule[]>([]);
  const [dashboardSummary, setDashboardSummary] = useState<DashboardSummaryResponse | null>(null);
  const [localInventoryNonce, setLocalInventoryNonce] = useState(0);
  const { isFeatureEnabled } = useTenantFeatures();
  const { plan: tenantPlan, canAccess, isFeatureVisible, usage: planUsage, openUpgradeModal } = useTenantPlan();
  const { inventoryVersion, financeVersion } = useZiloxRealtime();
  const isSerialModuleEnabled = isFeatureVisible('SerialTracking');
  const isInstallmentsEnabled = isFeatureVisible('Installments');

  // Public Routes (Landing Page, Pricing Calculator, Self-Service Onboarding, Login, Digital Loyalty Wallet)
  const [publicPortalSlug] = useState<string | null>(() => getPublicPortalSlugFromUrl());
  const [publicCardToken, setPublicCardToken] = useState<string | null>(() => getPublicCardTokenFromUrl());
  const [publicRoute, setPublicRoute] = useState<'landing' | 'login' | 'pricing' | 'register'>(() => getInitialPublicRoute());
  const [registerParams, setRegisterParams] = useState<any>(() => parseRegisterParamsFromUrl());

  const navigateToPublic = (route: 'landing' | 'login' | 'pricing' | 'register', params?: any) => {
    setPublicRoute(route);
    if (params) setRegisterParams(params);

    if (typeof window !== 'undefined') {
      let newUrl = route === 'landing' ? '/' : `/${route}`;
      if (route === 'register' && params) {
        const query = new URLSearchParams();
        if (params.plan) query.set('plan', params.plan);
        if (params.warehouses) query.set('warehouses', String(params.warehouses));
        if (params.users) query.set('users', String(params.users));
        if (params.wms !== undefined) query.set('wms', String(params.wms));
        if (params.pos !== undefined) query.set('pos', String(params.pos));
        if (params.cycle) query.set('cycle', params.cycle);
        if (params.currency) query.set('currency', params.currency);
        const qStr = query.toString();
        if (qStr) newUrl += `?${qStr}`;
      }
      window.history.pushState({ route }, '', newUrl);
    }
  };

  useEffect(() => {
    const handlePopState = () => {
      setPublicCardToken(getPublicCardTokenFromUrl());
      setPublicRoute(getInitialPublicRoute());
      setRegisterParams(parseRegisterParamsFromUrl());
    };
    window.addEventListener('popstate', handlePopState);
    return () => window.removeEventListener('popstate', handlePopState);
  }, []);

  // Persistent Multi-User Authentication & Session State (Strict Zero-Auto-Admin)
  const [currentUser, setCurrentUser] = useState<UserProfile | null>(() => {
    return getStoredAuthSession();
  });

  // Keep currentUser synchronized across tabs and live feature toggles
  useEffect(() => {
    const syncSession = () => {
      const fresh = getStoredAuthSession();
      setCurrentUser((prev) => {
        if (!prev && !fresh) return prev;
        if (prev && fresh && JSON.stringify(prev) === JSON.stringify(fresh)) return prev;
        return fresh;
      });
    };
    window.addEventListener('storage', syncSession);
    window.addEventListener('zilox_auth_changed', syncSession);
    window.addEventListener('zilox_query_invalidate', syncSession);
    window.addEventListener('zilox_features_updated', syncSession);
    const syncProducts = () => {
      setProducts(getStoredProducts());
    };
    window.addEventListener('zilox_products_updated', syncProducts);
    return () => {
      window.removeEventListener('storage', syncSession);
      window.removeEventListener('zilox_auth_changed', syncSession);
      window.removeEventListener('zilox_query_invalidate', syncSession);
      window.removeEventListener('zilox_features_updated', syncSession);
      window.removeEventListener('zilox_products_updated', syncProducts);
    };
  }, []);

  // Guard role routes: Prevent Cashier / Storekeeper from ever getting stuck on /dashboard
  // and redirect unauthorized direct visits to Company Settings into Personal Settings with notice.
  useEffect(() => {
    if (currentUser) {
      const safeLanding = getRoleDefaultNav(currentUser.role);
      if (safeLanding !== 'Dashboard' && activeNav === 'Dashboard') {
        setActiveNav(safeLanding);
      }

      const isSuperUser = currentUser.role === 'SuperAdmin' || currentUser.role === 'PlatformSuperAdmin';
      const canManageSystemSettings =
        isSuperUser || checkUserHasPermission(resolveUserPermissions(currentUser), 'system.settings.manage');

      if (!canManageSystemSettings && activeNav === 'Settings') {
        setActiveNav('My Settings');
        showToast(getTranslation(lang, 'mySettings.unauthorizedSystemRedirect'));
        return;
      }

      if (activeNav !== 'My Settings' && !isRouteAllowed(currentUser, activeNav)) {
        setActiveNav(safeLanding);
        return;
      }

      // Feature Flags Route Guard: Auto redirect if current screen's module is not entitled on lower tiers
      if (tenantPlan !== 'Enterprise' && currentUser.role !== 'PlatformSuperAdmin') {
        if ((activeNav === 'Cloud POS' || activeNav === 'Shifts & Cash Drawer') && currentUser.features?.enablePOS === false) {
          setActiveNav('Sales Invoices');
        } else if (activeNav === 'Installments' && !canAccess('Installments')) {
          setActiveNav('Sales Invoices');
        } else if (activeNav === 'Transfers & In-Transit' && !canAccess('WarehouseTransfers')) {
          setActiveNav('Inventory & Items');
        } else if (activeNav === 'Dispatch Queue' && !canAccess('DispatchOrders')) {
          setActiveNav('Inventory & Items');
        }

        if (!canAccess('MultiCurrency') && settings.multiCurrencyEnabled) {
          updateSetting('multiCurrencyEnabled', false, { silent: true });
        }
      }
    }
  }, [currentUser, activeNav]);

  const [saasAdminTab, setSaasAdminTab] = useState<SaasAdminTab>('tenants');
  const [impersonatingSuperAdminProfile, setImpersonatingSuperAdminProfile] = useState<UserProfile | null>(() => {
    try {
      const raw = sessionStorage.getItem('zilox_impersonating_superadmin');
      return raw ? JSON.parse(raw) : null;
    } catch {
      return null;
    }
  });

  const permittedNav = useMemo(() => {
    return currentUser ? getPermittedNavigation(currentUser) : null;
  }, [currentUser]);

  useEffect(() => {
    const onRequireRelogin = (e: Event) => {
      const code = (e as CustomEvent<{ errorCode?: string }>)?.detail?.errorCode || 'ERR_UNAUTHORIZED';
      handleLogout(code);
    };
    window.addEventListener('zilox_require_relogin', onRequireRelogin);
    return () => window.removeEventListener('zilox_require_relogin', onRequireRelogin);
  }, []);

  useEffect(() => {
    if (!currentUser || currentUser.isSupportSession) return;
    const timer = window.setInterval(() => {
      const token = getStoredJwtToken();
      if (!token || isJwtSupportSession(token)) return;
      if (isJwtExpiringSoon(token, 20 * 60 * 1000)) {
        void silentRefreshSession();
      }
    }, 5 * 60 * 1000);
    return () => window.clearInterval(timer);
  }, [currentUser]);

  const purgeTenantLocalCaches = () => {
    setProducts([]);
    setInvoices([]);
    setTransactions([]);
    setWarehouses([]);
    try {
      const keysToRemove: string[] = [];
      for (let i = 0; i < localStorage.length; i++) {
        const k = localStorage.key(i);
        if (k && k.startsWith('zilox_tenant_')) {
          keysToRemove.push(k);
        }
      }
      keysToRemove.forEach(k => localStorage.removeItem(k));
    } catch {
      // ignore storage access issues
    }
  };

  const handleLogout = (reasonCode?: unknown) => {
    const code = typeof reasonCode === 'string' && reasonCode ? reasonCode : '';
    if (!code) {
      void logoutRemoteSession();
    }
    resetAllClientTenantState();
    sessionStorage.removeItem('zilox_impersonating_superadmin_token');
    setImpersonatingSuperAdminProfile(null);
    setCurrentUser(null);
    setActiveNav('Dashboard');
    purgeTenantLocalCaches();
    setSelectedWarehouseId('ALL');
    navigateToPublic('login');

    if (code) {
      const msg =
        (code === 'ERR_ACCOUNT_DISABLED' || code === 'ERR_ACCOUNT_INACTIVE' || code === 'ERR_TENANT_SUSPENDED'
          ? getTranslation(lang, 'auth.errors.accountDisabled', '')
          : '') ||
        getTranslation(lang, `errors.ERR.AUTH.${code}`, '') ||
        getTranslation(lang, `errors.ERR.SECURITY.${code}`, '') ||
        getTranslation(lang, `errors.ERR.PRIVACY.${code}`, '') ||
        getTranslation(lang, 'auth.errors.sessionRevoked', '') ||
        getTranslation(lang, 'errors.ERR.SECURITY.ERR_UNAUTHORIZED');
      showToast(msg);
      return;
    }

    showToast(isAr ? 'تم تسجيل الخروج بنجاح' : 'Signed out successfully');
  };

  const handleImpersonateTenant = async (tenant: Tenant, supportCode?: string): Promise<boolean> => {
    const allUsers: UserAccount[] = getAllStoredUsersMaster();
    const cleanSlug = tenant.slug.toLowerCase();
    let tenantUser = allUsers.find((u: UserAccount) => u.tenantSlug?.toLowerCase() === cleanSlug && (u.role === 'SuperAdmin' || u.role === 'BranchManager'))
      || allUsers.find((u: UserAccount) => u.tenantSlug?.toLowerCase() === cleanSlug)
      || allUsers.find((u: UserAccount) => u.username.toLowerCase().endsWith(`@${cleanSlug}`));

    if (!tenantUser) {
      const uname = tenant.adminUsername?.includes('@') ? tenant.adminUsername.split('@')[0] : (tenant.adminUsername || 'admin');
      tenantUser = {
        id: `USR-${tenant.id.slice(0, 8)}-ADMIN`,
        fullName: tenant.adminFullName || 'المدير العام للمنشأة',
        username: uname,
        email: `${uname}@${tenant.slug}.zilox.com`,
        password: '123',
        role: 'SuperAdmin',
        branchId: 'WH-01',
        branchName: 'المستودع الرئيسي',
        assignedBranches: ['WH-01'],
        isActive: true,
        createdAt: tenant.createdAt ? tenant.createdAt.split('T')[0] : '2026-01-01',
        tenantSlug: tenant.slug
      };
      allUsers.push(tenantUser);
      saveStoredUsers(allUsers);
    }

    if (tenantUser) {
      const profile: any = buildUserProfileFromAccount(tenantUser);
      profile.tenantId = tenant.id;
      profile.tenantSlug = tenant.slug;
      profile.tenantName = tenant.name;
      profile.businessPreset = tenant.businessPreset;
      profile.businessPresetName = tenant.businessPresetName;
      profile.features = tenant.features;

      if (currentUser?.role === 'PlatformSuperAdmin') {
        sessionStorage.setItem('zilox_impersonating_superadmin', JSON.stringify(currentUser));
        const currentAdminToken =
          localStorage.getItem('zilox_auth_token') ||
          localStorage.getItem('logistock_erp_jwt_token') ||
          localStorage.getItem('token') ||
          '';
        if (currentAdminToken) {
          sessionStorage.setItem('zilox_impersonating_superadmin_token', currentAdminToken);
        }
        setImpersonatingSuperAdminProfile(currentUser);
      }

      // Issue a live 30-minute Read-Only Support JWT from backend (Zero-Trust Consent Gate)
      try {
        let res = await fetch(`/api/super-admin/tenants/${encodeURIComponent(tenant.id)}/support-session`, {
          method: 'POST',
          headers: getTenantAuthHeaders(),
          body: JSON.stringify({ supportCode: supportCode || '' })
        });
        if (res.status === 404) {
          res = await fetch(`/api/v1/auth/superadmin/tenants/${encodeURIComponent(tenant.id)}/impersonate`, {
            method: 'POST',
            headers: getTenantAuthHeaders(),
            body: JSON.stringify({ supportCode: supportCode || '' })
          });
        }
        const data = await res.json().catch(() => null);
        if (!res.ok) {
          const code = data?.errorCode || 'ERR_SUPPORT_CODE_INVALID_OR_EXPIRED';
          const translated = getTranslation(lang, `errors.ERR.PRIVACY.${code}`, '')
            || getTranslation(lang, `errors.ERR.AUTH.${code}`, '')
            || getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN');
          showToast(translated);
          return false;
        }
        const issuedToken = data?.token || data?.Token;
        if (issuedToken) {
          saveStoredJwtToken(issuedToken);
          profile.token = issuedToken;
        }
        if (data?.user?.tenantId) profile.tenantId = data.user.tenantId;
        profile.isSupportSession = true;
        profile.supportAccessMode = data?.accessMode || 'ReadOnly';
      } catch {
        showToast(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
        return false;
      }

      purgeTenantLocalCaches();
      setCurrentUser(profile);
      saveStoredAuthSession(profile);
      setActiveNav(profile.defaultRoute || 'Dashboard');
      showToast(getTranslation(lang, 'superAdmin.impersonation.enteredToast').replace('{name}', tenant.name));
      return true;
    } else {
      showToast(getTranslation(lang, 'superAdmin.errors.ERR_USER_NOT_FOUND'));
      return false;
    }
  };

  const handleReturnToPlatformSuperAdmin = () => {
    if (impersonatingSuperAdminProfile) {
      purgeTenantLocalCaches();

      const originalToken = sessionStorage.getItem('zilox_impersonating_superadmin_token');
      if (originalToken) {
        saveStoredJwtToken(originalToken);
      }
      sessionStorage.removeItem('zilox_impersonating_superadmin_token');
      sessionStorage.removeItem('zilox_impersonating_superadmin');

      setCurrentUser(impersonatingSuperAdminProfile);
      saveStoredAuthSession(impersonatingSuperAdminProfile);
      setImpersonatingSuperAdminProfile(null);
      setSaasAdminTab('tenants');
      showToast(getTranslation(lang, 'superAdmin.impersonation.returnedToast'));
    }
  };

  const handleLoginSuccess = (profile: UserProfile, account: UserAccount) => {
    // Purge all tenant caches immediately to guarantee zero bleeding across login sessions
    purgeTenantLocalCaches();

    setCurrentUser(profile);
    saveStoredAuthSession(profile);
    const assignedWh = profile.defaultWarehouseId || profile.branchId;
    if (assignedWh && assignedWh !== 'ALL' && assignedWh !== 'PLATFORM') {
      setSelectedWarehouseId(assignedWh);
    } else {
      setSelectedWarehouseId('ALL');
    }
    const targetRoute = getRoleDefaultNav(profile.role);
    profile.defaultRoute = targetRoute;
    profile.username = getCleanUsername(profile.username);
    setActiveNav(targetRoute);
    showToast(isAr 
      ? `مرحباً بك، ${profile.fullName}! (${profile.roleNameAr})` 
      : `Welcome back, ${profile.fullName}! (${profile.roleNameEn})`);
  };

  
  // Mutually Exclusive Dropdown & Popover State
  type ActiveMenu = 'branch' | 'warehouse' | 'date' | 'notifications' | 'profile' | null;
  const [activeMenu, setActiveMenu] = useState<ActiveMenu>(null);

  const toggleMenu = (menu: ActiveMenu) => {
    setActiveMenu((prev) => (prev === menu ? null : menu));
  };

  const closeMenu = () => {
    setActiveMenu(null);
  };

  // Modals
  const [selectedTxForModal, setSelectedTxForModal] = useState<TransactionDetail | null>(null);
  const [selectedProductForModal, setSelectedProductForModal] = useState<Product | null>(null);
  const [adjustingProductForModal, setAdjustingProductForModal] = useState<Product | null>(null);
  const [selectedInvoiceForModal, setSelectedInvoiceForModal] = useState<SalesInvoice | null>(null);
  const [editingPosInvoice, setEditingPosInvoice] = useState<SalesInvoice | null>(null);
  const [isScannerOpen, setIsScannerOpen] = useState(false);
  const [scannerInitialBarcode, setScannerInitialBarcode] = useState('');
  const [isAddProductOpen, setIsAddProductOpen] = useState(false);
  const [addProductModalMode, setAddProductModalMode] = useState<'new_product' | 'restock'>('new_product');
  const [addProductTargetWarehouse, setAddProductTargetWarehouse] = useState<string>(() => getStoredWarehouses()[0]?.id || '');
  const [isCreateInvoiceOpen, setIsCreateInvoiceOpen] = useState(false);
  const [isCopilotOpen, setIsCopilotOpen] = useState(false);
  const [toastMessage, setToastMessage] = useState('');
  const [showValuation, setShowValuation] = useState<boolean>(true);
  const [isTransferModalOpen, setIsTransferModalOpen] = useState<boolean>(false);
  const [transferInitialProductId, setTransferInitialProductId] = useState<string | undefined>(undefined);
  const [isDispatchModalOpen, setIsDispatchModalOpen] = useState<boolean>(false);
  const [isQuickExpenseOpen, setIsQuickExpenseOpen] = useState<boolean>(false);
  const [copiedSku, setCopiedSku] = useState<string>('');
  const [poToReceivePrefill, setPoToReceivePrefill] = useState<any | null>(null);
  const [isCommandPaletteOpen, setIsCommandPaletteOpen] = useState<boolean>(false);
  const [serialLookupQuery, setSerialLookupQuery] = useState<string>('');
  const [isSidebarCollapsed, setIsSidebarCollapsed] = useState<boolean>(() => {
    try {
      return localStorage.getItem('zilox_sidebar_collapsed') === 'true';
    } catch {
      return false;
    }
  });

  const handleToggleSidebarCollapse = () => {
    setIsSidebarCollapsed(prev => {
      const next = !prev;
      try {
        localStorage.setItem('zilox_sidebar_collapsed', String(next));
      } catch {
        // ignore
      }
      return next;
    });
  };

  // Collapsible Sidebar Groups State (Only POS & Inventory expanded by default)
  const [expandedGroups, setExpandedGroups] = useState<Record<string, boolean>>({
    pos: true,
    sales: false,
    purchases: false,
    warehouse: true,
    finance: false,
    system: false
  });

  const toggleGroup = (key: string) => {
    setExpandedGroups(prev => ({ ...prev, [key]: !prev[key] }));
  };

  // Auto-expand matching parent group when navigating
  useEffect(() => {
    if (['Cloud POS', 'Shifts & Cash Drawer'].includes(activeNav)) {
      setExpandedGroups(prev => ({ ...prev, pos: true }));
    } else if (['Invoices & Billing', 'Sales Invoices', 'Create Invoice', 'Installments', 'Returns & Warranty', 'Customers & Loyalty', 'Sales Quotations', 'Price Lists & Promotions'].includes(activeNav)) {
      setExpandedGroups(prev => ({ ...prev, sales: true }));
    } else if (['Purchases & POs', 'Purchase Orders', 'Suppliers', 'Purchase Returns'].includes(activeNav)) {
      setExpandedGroups(prev => ({ ...prev, purchases: true }));
    } else if (['Inventory & Items', 'Expiry Radar', 'Transfers & In-Transit', 'Stock Counts', 'Opening Balance', 'Warehouses & Racks', 'Dispatch Queue', 'Serial & Warranty Tracking'].includes(activeNav)) {
      setExpandedGroups(prev => ({ ...prev, warehouse: true }));
    } else if (['Finance & Treasury', 'Finance Vouchers', 'Operational Expenses', 'Partners & Profit Sharing'].includes(activeNav)) {
      setExpandedGroups(prev => ({ ...prev, finance: true }));
    } else if (['Reports', 'Branches Management', 'Users & Staff', 'Audit Log', 'Settings'].includes(activeNav)) {
      setExpandedGroups(prev => ({ ...prev, system: true }));
    }
    if (activeNav !== 'Operational Expenses') {
      setExpensesInitialTab('VOUCHERS');
    }
  }, [activeNav]);

  // Keep browser URL synced with active authenticated screen so Cmd+Shift+R stays on the current page
  useEffect(() => {
    if (typeof window === 'undefined' || publicCardToken || !currentUser || currentUser.role === 'PlatformSuperAdmin') {
      return;
    }
    const targetPath = resolvePathFromNavId(activeNav);
    const currentPath = window.location.pathname.toLowerCase().replace(/\/+$/, '') || '/';
    if (currentPath !== targetPath.toLowerCase()) {
      window.history.replaceState({ nav: activeNav }, '', targetPath);
    }
  }, [activeNav, currentUser, publicCardToken]);

  // Auto-close open menu on click outside or on Escape key
  useEffect(() => {
    if (!activeMenu) return;

    const handlePointerDownOutside = (event: MouseEvent | TouchEvent) => {
      const target = event.target as HTMLElement | null;
      if (!target) return;

      const isInside = target.closest(
        '.dropdown-container, .notification-bell-container, .dropdown-menu-floating, .notification-popover'
      );

      if (!isInside) {
        setActiveMenu(null);
      }
    };

    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setActiveMenu(null);
      }
    };

    document.addEventListener('mousedown', handlePointerDownOutside);
    document.addEventListener('touchstart', handlePointerDownOutside);
    document.addEventListener('keydown', handleKeyDown);

    return () => {
      document.removeEventListener('mousedown', handlePointerDownOutside);
      document.removeEventListener('touchstart', handlePointerDownOutside);
      document.removeEventListener('keydown', handleKeyDown);
    };
  }, [activeMenu]);

  // Auto-close open menu on route change
  useEffect(() => {
    setActiveMenu(null);
  }, [activeNav]);

  // Data State - Loaded from LocalStorage and permanently saved
  const [products, setProducts] = useState<Product[]>(() => getStoredProducts());
  const [invoices, setInvoices] = useState<SalesInvoice[]>(() => getStoredInvoices());
  const [transactions, setTransactions] = useState<TransactionDetail[]>(() => getStoredTransactions());
  const [warehouses, setWarehouses] = useState<Warehouse[]>(() => getStoredWarehouses());

  // Synchronously purge branch-scoped caches when active branch changes so Branch A data never flashes in Branch B
  const prevBranchRef = useRef<string | null>(null);
  useEffect(() => {
    if (prevBranchRef.current !== null && prevBranchRef.current !== activeBranchId) {
      setInvoices([]);
      setTransactions([]);
      setWarehouses([]);
      setDashboardSummary(null);
      setSelectedWarehouseId('ALL');
      clearStoredSelectedWarehouseId();
      setProducts((prev) =>
        prev.map((p) => ({
          ...p,
          currentStock: 0,
          internalStock: 0,
          linkedStock: 0,
          sellableStock: 0,
          warehouseId: '',
          warehouseName: '',
        }))
      );
    }
    prevBranchRef.current = activeBranchId;
  }, [activeBranchId]);

  // Sync Sales Invoices from PostgreSQL backend on login and when opening Invoices view
  useEffect(() => {
    const token = getStoredJwtToken();
    if (!currentUser || !token) return;
    const canViewInvoices =
      currentUser.role === 'SuperAdmin' ||
      currentUser.role === 'PlatformSuperAdmin' ||
      checkUserHasPermission(resolveUserPermissions(currentUser), 'sales.invoices.view');
    if (!canViewInvoices) {
      return;
    }
    if (
      activeNav !== 'Sales Invoices' &&
      activeNav !== 'Invoices & Billing' &&
      activeNav !== 'Dashboard'
    ) {
      return;
    }

    let cancelled = false;
    fetch('/api/invoices?limit=200', { headers: getTenantAuthHeaders() })
      .then(async (res) => {
        if (!res.ok) return null;
        return res.json();
      })
      .then((rows) => {
        if (cancelled || !Array.isArray(rows)) return;
        const mapped: SalesInvoice[] = rows.map((r: any) => {
          const pm = String(r.paymentMethod || 'CASH').toLowerCase();
          const ps = String(r.paymentStatus || 'PAID').toUpperCase();
          const invStatus = String(r.status || 'ACTIVE').toUpperCase();
          const status: SalesInvoice['status'] =
            invStatus === 'CANCELLED'
              ? 'cancelled'
              : ps === 'REFUNDED' || r.returnStatus === 'FULL_RETURN'
              ? 'refunded'
              : ps === 'CREDIT' || pm === 'credit' || pm === 'installment'
              ? 'credit'
              : ps === 'PENDING'
              ? 'pending'
              : 'paid';
          return {
            id: String(r.id),
            invoiceNo: String(r.invoiceNumber || r.id),
            customerId: r.customerId ? String(r.customerId) : undefined,
            customerName: r.customerName || (lang === 'ar' ? 'عميل نقدي' : 'Walk-in Customer'),
            customerPhone: r.customerPhone || undefined,
            warehouseName: r.warehouseName || '',
            items: Array.isArray(r.items)
              ? r.items.map((it: any) => ({
                  productId: String(it.productId),
                  sku: it.sku || '',
                  nameAr: it.productName || '',
                  nameEn: it.productName || '',
                  quantity: Number(it.quantity || 0),
                  unit: 'pcs',
                  unitPrice: Number(it.unitPrice || 0),
                  total: Number(it.totalPrice ?? (Number(it.unitPrice || 0) * Number(it.quantity || 0))),
                }))
              : [],
            itemsCount: Number(r.itemsCount || (Array.isArray(r.items) ? r.items.length : 0)),
            subtotal: Number(r.subtotal ?? r.totalAmount ?? 0),
            tax: Number(r.taxAmount ?? 0),
            discount: Number(r.discountAmount ?? 0),
            total: Number(r.totalAmount ?? 0),
            paymentMethod: pm as SalesInvoice['paymentMethod'],
            shiftId: r.shiftId || null,
            sourceModule: r.source === 'StandardInvoice' ? 'STANDARD_INVOICE' : 'POS',
            dispenseMode: r.dispenseMode || 'IN_STORE',
            fulfillmentStatus: r.fulfillmentStatus || 'FULFILLED',
            invoiceStatus: invStatus,
            dispatchStatus: r.dispatchStatus ? String(r.dispatchStatus).toUpperCase() : undefined,
            cancelledAt: r.cancelledAt ? String(r.cancelledAt) : undefined,
            cancelReason: r.cancelReason ? String(r.cancelReason) : undefined,
            returnStatus: r.returnStatus || 'NONE',
            returnedAmount: Number(r.returnedAmount || 0),
            status,
            date: r.createdAt || new Date().toISOString(),
            createdBy: r.cashierName || 'System',
          };
        });
        setInvoices(mapped);
      })
      .catch(() => {
        if (!cancelled) setInvoices([]);
      });

    return () => {
      cancelled = true;
    };
  }, [currentUser, activeNav, lang, financeVersion, activeBranchId]);

  const isWarehouseScopedUser = Boolean(
    currentUser && currentUser.role === 'Storekeeper' && !currentUser.allBranches
  );
  const canSelectAllWarehouses = warehouses.length > 1 && !isWarehouseScopedUser;

  // Guard: Automatically clear and fallback if selected warehouse was deleted or deactivated,
  // or if a single-warehouse/isolated user currently points at 'ALL'.
  useEffect(() => {
    if (selectedWarehouseId !== 'ALL') {
      const isStillActive = warehouses.some(w => w.id === selectedWarehouseId && (w as any).isActive !== false && w.status !== 'maintenance');
      if (!isStillActive) {
        clearStoredSelectedWarehouseId();
        const fallbackId = !canSelectAllWarehouses && warehouses.length > 0 ? warehouses[0].id : 'ALL';
        setSelectedWarehouseId(fallbackId);
      }
    } else if (!canSelectAllWarehouses && warehouses.length > 0) {
      setSelectedWarehouseId(warehouses[0].id);
    }
  }, [warehouses, selectedWarehouseId, canSelectAllWarehouses]);

  const [editingWarehouseId, setEditingWarehouseId] = useState<string | null>(null);
  const editingWarehouse = useMemo(() => warehouses.find(w => w.id === editingWarehouseId) || null, [warehouses, editingWarehouseId]);

  const searchInputRef = useRef<HTMLInputElement>(null);

  const showToast = (msg: string) => {
    setToastMessage(msg);
    toast(msg);
    setTimeout(() => setToastMessage(''), 3500);
  };

  // Dynamic Warehouse Filter Options including newly created warehouses
  const warehouseFilterOptions = useMemo(() => {
    const items = warehouses.map(w => ({
      id: w.id,
      ar: localizeWarehouse(w.nameAr || w.id, 'ar'),
      en: localizeWarehouse(w.nameEn || w.nameAr || w.id, 'en')
    }));
    if (!canSelectAllWarehouses) {
      return items;
    }
    return [
      {
        id: 'ALL',
        ar: getTranslation('ar', 'branches.allAccessibleWarehouses'),
        en: getTranslation('en', 'branches.allAccessibleWarehouses')
      },
      ...items
    ];
  }, [warehouses, canSelectAllWarehouses]);

  // Warehouse CRUD Handlers
  const handleCreateWarehouse = async (data: {
    code?: string;
    type?: 'WAREHOUSE' | 'BRANCH' | 'STORE';
    nameAr: string;
    nameEn?: string;
    city: string;
    cityAr?: string;
    cityEn?: string;
    manager: string;
    managerEn?: string;
    phone: string;
    capacity: number;
    storageType?: string;
    status?: 'active' | 'maintenance';
    linkedBranchIds?: string[];
  }): Promise<boolean> => {
    const canManageWhStructure =
      currentUser?.role === 'SuperAdmin' ||
      currentUser?.role === 'PlatformSuperAdmin' ||
      checkUserHasPermission(resolveUserPermissions(currentUser), 'warehouses.manage');
    if (!canManageWhStructure) {
      toast.error(getTranslation(lang, 'errors.ERR.INVENTORY.ERR_FORBIDDEN_PERMISSION_DENIED'));
      return false;
    }

    if (planUsage.maxWarehouses !== null && warehouses.length >= planUsage.maxWarehouses) {
      openUpgradeModal(
        'Enterprise',
        'ERR_PLAN_WAREHOUSE_LIMIT_REACHED',
        { current: warehouses.length, max: planUsage.maxWarehouses }
      );
      return false;
    }

    try {
      const res = await fetch('/api/v1/warehouses', {
        method: 'POST',
        headers: {
          ...getTenantAuthHeaders(),
          'Content-Type': 'application/json'
        },
        body: JSON.stringify({
          name: data.nameAr.trim(),
          location: data.cityAr || data.city || null,
          managerName: data.manager?.trim() || null,
          contactPhone: data.phone?.trim() || null,
          storageType: data.storageType || 'Standard',
          type: 'WAREHOUSE',
          totalCapacity: Number(data.capacity) || 10000,
          linkedBranchIds: Array.isArray(data.linkedBranchIds) ? data.linkedBranchIds : undefined
        })
      });

      const body = await res.json().catch(() => null);
      if (!res.ok || !body?.id) {
        const domain = body?.domain || 'INVENTORY';
        const code = body?.errorCode || 'ERR_UNKNOWN';
        const errMsg = getTranslation(
          lang,
          `errors.ERR.${domain}.${code}`,
          getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN')
        );
        toast.error(errMsg);
        return false;
      }

      const createdWh: Warehouse = {
        id: String(body.id),
        code: String(body.code || ''),
        type: 'WAREHOUSE',
        isStoreInternal: false,
        locationType: 'RealWarehouse',
        linkedBranchIds: Array.isArray(body.linkedBranchIds)
          ? body.linkedBranchIds.map(String)
          : (Array.isArray(data.linkedBranchIds) ? data.linkedBranchIds : []),
        nameAr: String(body.name || data.nameAr.trim()),
        nameEn: data.nameEn?.trim() || String(body.name || data.nameAr.trim()),
        city: data.city?.trim() || '',
        cityAr: data.cityAr || data.city || '',
        cityEn: data.cityEn || data.city || '',
        manager: data.manager?.trim() || '',
        managerEn: data.managerEn || data.manager || '',
        phone: data.phone?.trim() || '',
        storageType: (body.storageType as any) || (data.storageType === 'ColdStorage' ? 'ColdStorage' : 'Standard'),
        capacity: Number(data.capacity) || 10000,
        occupied: 0,
        itemsCount: 0,
        status: data.status || 'active'
      };

      const updatedList = [...warehouses, createdWh];
      setWarehouses(updatedList);
      saveStoredWarehouses(updatedList);
      window.dispatchEvent(new CustomEvent('zilox_branches_mutated'));
      showToast(isAr
        ? `تم تسجيل المستودع بنجاح: ${createdWh.nameAr} (${createdWh.code})`
        : `Warehouse registered: ${createdWh.nameAr} (${createdWh.code})`);
      return true;
    } catch {
      toast.error(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
      return false;
    }
  };

  // Warehouses are kept locally first; this tells the user when the server copy was not saved.
  const reportWarehouseSync = (result: WarehouseSyncResult) => {
    if (result.ok) return;
    showToast(isAr
      ? `تم الحفظ على هذا الجهاز فقط، وتعذّر الحفظ على الخادم (${result.errorCode})`
      : `Saved on this device only; the server did not save it (${result.errorCode})`);
  };

  const handleUpdateWarehouse = async (id: string, updates: Partial<Warehouse>) => {
    const canManageWhStructure =
      currentUser?.role === 'SuperAdmin' ||
      currentUser?.role === 'PlatformSuperAdmin' ||
      checkUserHasPermission(resolveUserPermissions(currentUser), 'warehouses.manage');
    if (!canManageWhStructure) {
      toast.error(getTranslation(lang, 'errors.ERR.INVENTORY.ERR_FORBIDDEN_PERMISSION_DENIED'));
      return;
    }
    try {
      const previous = warehouses.find(w => w.id === id);
      const updated = updateWarehouse(id, updates);
      setWarehouses(getStoredWarehouses());
      showToast(isAr
        ? `تم تحديث بيانات المستودع: ${updated.nameAr}`
        : `Warehouse updated: ${updated.nameAr}`);
      reportWarehouseSync(await syncWarehouseToServer(updated, previous ? warehouseApiRef(previous) : undefined));
    } catch (err: any) {
      showToast(`${err?.message || 'Error updating warehouse'}`);
    }
  };

  const handleDeleteWarehouse = (id: string) => {
    const canManageWhStructure =
      currentUser?.role === 'SuperAdmin' ||
      currentUser?.role === 'PlatformSuperAdmin' ||
      checkUserHasPermission(resolveUserPermissions(currentUser), 'warehouses.manage');
    if (!canManageWhStructure) {
      toast.error(getTranslation(lang, 'errors.ERR.INVENTORY.ERR_FORBIDDEN_PERMISSION_DENIED'));
      return;
    }
    try {
      const res = deleteWarehouse(id);
      if (res.success) {
        setWarehouses(getStoredWarehouses());
        setSelectedWarehouseId('ALL');
        showToast(isAr ? 'تم حذف المستودع بنجاح من النظام' : 'Warehouse deleted successfully');
      } else {
        alert(res.message);
        showToast(res.message || (isAr ? 'لا يمكن حذف المستودع' : 'Error deleting warehouse'));
      }
    } catch (err: any) {
      alert(err?.message || (isAr ? 'حدث خطأ أثناء محاولة حذف المستودع' : 'Error deleting warehouse'));
      showToast(err?.message || (isAr ? 'حدث خطأ أثناء محاولة حذف المستودع' : 'Error deleting warehouse'));
    }
  };

  // Monitor live online/offline sync status
  useEffect(() => {
    const handleOnline = () => {
      showToast(isAr ? ' استعادة الاتصال بالإنترنت والمزامنة اللحظية' : ' Internet restored & synced');
    };
    const handleOffline = () => {
      showToast(isAr ? ' انقطع الاتصال - تم التحويل إلى وضع العمل دون اتصال' : ' Offline Mode active');
    };
    window.addEventListener('online', handleOnline);
    window.addEventListener('offline', handleOffline);
    return () => {
      window.removeEventListener('online', handleOnline);
      window.removeEventListener('offline', handleOffline);
    };
  }, [isAr]);

  // Automatic LocalStorage sync effects
  useEffect(() => {
    saveStoredProducts(products);
  }, [products]);

  useEffect(() => {
    saveStoredInvoices(invoices);
  }, [invoices]);

  useEffect(() => {
    saveStoredTransactions(transactions);
  }, [transactions]);

  // Fetch genuine StockMovements ledger sorted newest-first from backend PostgreSQL when authenticated
  useEffect(() => {
    if (!currentUser) return;
    let cancelled = false;
    const token = getStoredJwtToken();
    if (!token) return;

    const headers = getTenantAuthHeaders();
    if (settings.tenantCountryCode) headers['X-Tenant-Country'] = settings.tenantCountryCode;

    fetch('/api/inventory/movements?limit=150', { headers })
      .then(res => (res.ok ? res.json() : null))
      .then((rows: any[] | null) => {
        if (cancelled || !Array.isArray(rows)) return;
        const dbMovements: TransactionDetail[] = rows.map(r => ({
          id: String(r.movementNumber || r.id),
          movementNumber: r.movementNumber ? String(r.movementNumber) : undefined,
          sku: String(r.sku || ''),
          productName: String(r.productName || ''),
          type: (r.type as TransactionDetail['type']) || 'Inbound',
          rawType: r.rawType ? String(r.rawType) : undefined,
          qty: Number(r.qty) || 0,
          unit: String(r.unit || 'قطعة'),
          unitCost: Number(r.unitCost) || 0,
          location: String(r.location || ''),
          fromLocation: String(r.fromLocation || ''),
          toLocation: String(r.toLocation || ''),
          status: String(r.status || 'Received'),
          timestamp: String(r.movementDate || r.createdAt || r.timestamp),
          movementDate: String(r.movementDate || r.createdAt || r.timestamp),
          createdAt: String(r.createdAt || r.movementDate || r.timestamp),
          date: String(r.movementDate || r.createdAt || r.timestamp),
          operator: String(r.operatorName || r.operator || 'System'),
          referenceNo: r.referenceNo ? String(r.referenceNo) : undefined
        }));

        // Strictly replace with server rows for the active tenant (never merge stale local rows)
        setTransactions(dbMovements.sort((a, b) => {
          const ta = parseDateSafely(a.movementDate || a.createdAt || a.date || a.timestamp)?.getTime() || 0;
          const tb = parseDateSafely(b.movementDate || b.createdAt || b.date || b.timestamp)?.getTime() || 0;
          return tb - ta;
        }));
      })
      .catch(err => {
        console.warn('[Movements sync]', err);
      });

    const canReadProductCost =
      currentUser?.role === 'SuperAdmin' ||
      currentUser?.role === 'PlatformSuperAdmin' ||
      checkUserHasPermission(resolveUserPermissions(currentUser), 'inventory.cost_price.view');
    fetch(`/api/products${canReadProductCost ? '?includeCost=true' : ''}`, { headers })
      .then(res => (res.ok ? res.json() : null))
      .then((rows: any[] | null) => {
        if (cancelled || !Array.isArray(rows)) return;
        const mappedProducts: Product[] = rows.map(p => {
          const resolvedStock = Number(p.totalQuantity ?? p.TotalQuantity ?? p.totalStock ?? p.currentStock ?? 0);
          const minLevel = Number(p.minStockLevel ?? 5);
          return {
          id: String(p.id),
          sku: String(p.sku || ''),
          barcode: String(p.barcode || ''),
          nameAr: String(p.name || ''),
          nameEn: String(p.name || ''),
          category: String(p.categoryName || p.category?.name || 'General'),
          categoryEn: String(p.categoryName || p.category?.name || 'General'),
          costPrice: Number(p.costPrice) || 0,
          sellingPrice: Number(p.sellingPrice) || 0,
          minSellingPrice: Number(p.minSellingPrice) || 0,
          unit: String(p.unitOfMeasure || 'قطعة'),
          unitEn: String(p.unitOfMeasure || 'Piece'),
          currentStock: resolvedStock,
          internalStock: p.internalStock !== undefined ? Number(p.internalStock) : undefined,
          linkedStock: p.linkedStock !== undefined ? Number(p.linkedStock) : undefined,
          sellableStock: p.sellableStock !== undefined ? Number(p.sellableStock) : undefined,
          minStockAlert: minLevel,
          warehouseId: String(p.warehouseId || ''),
          warehouseName: String(p.warehouseName || ''),
          warehouseNameEn: String(p.warehouseName || ''),
          warehouseStocks: Array.isArray(p.warehouseStocks)
            ? p.warehouseStocks.map((ws: any) => ({
                warehouseId: String(ws.warehouseId || ''),
                warehouseName: ws.warehouseName ? String(ws.warehouseName) : undefined,
                quantity: Number(ws.quantity) || 0,
                reservedQuantity: Number(ws.reservedQuantity) || 0,
                availableQuantity: Number(ws.availableQuantity ?? ws.quantity) || 0,
                shelfId: ws.shelfId ? String(ws.shelfId) : null,
                shelfLocation: ws.shelfLocation ? String(ws.shelfLocation) : null
              }))
            : undefined,
          status: (resolvedStock <= 0 ? 'out_of_stock' : resolvedStock <= minLevel ? 'low' : 'available'),
          shelf: p.shelfLocation ? String(p.shelfLocation) : '',
          requiresSerialNumber: Boolean(p.requiresSerialNumber),
          warrantyMonths: Number(p.warrantyMonths) || 0,
          hasExpiryDate: Boolean(p.hasExpiryDate),
          defaultShelfLifeDays: p.defaultShelfLifeDays != null ? Number(p.defaultShelfLifeDays) : null,
          expiryAlertDaysWarning: p.expiryAlertDaysWarning != null ? Number(p.expiryAlertDaysWarning) : null,
          expiryAlertDaysCritical: p.expiryAlertDaysCritical != null ? Number(p.expiryAlertDaysCritical) : null,
          updatedAt: String(p.updatedAt || new Date().toISOString().slice(0, 10)),
        };
        });
        setProducts(mappedProducts);
      })
      .catch(err => {
        console.warn('[Products sync]', err);
      });

    return () => {
      cancelled = true;
    };
  }, [currentUser?.username, settings.tenantCountryCode, inventoryVersion, localInventoryNonce, activeBranchId]);

  // Synchronize warehouses with server UUIDs so purchases, shelves, and inventory operations reference real DB rows
  useEffect(() => {
    if (!currentUser) return;
    let cancelled = false;
    const token = getStoredJwtToken();
    if (!token) return;

    const runSync = () => {
      syncWarehousesFromServer()
        .then(synced => {
          if (cancelled || !synced) return;
          const explicitIds = Array.isArray(currentUser.assignedWarehouseIds)
            ? currentUser.assignedWarehouseIds.filter(Boolean).map(id => String(id).toLowerCase())
            : [];
          const scopedList = (!currentUser.allBranches && explicitIds.length > 0)
            ? synced.filter(w => explicitIds.includes(w.id.toLowerCase()))
            : synced;
          setWarehouses(scopedList);
          const forceSingleSelection =
            scopedList.length <= 1 || (currentUser.role === 'Storekeeper' && !currentUser.allBranches);
          setSelectedWarehouseId(prev => {
            if (prev === 'ALL') {
              return forceSingleSelection && scopedList.length > 0 ? scopedList[0].id : prev;
            }
            const match = scopedList.find(w => w.id === prev || w.code.toLowerCase() === prev.toLowerCase());
            if (match) return match.id;
            return forceSingleSelection && scopedList.length > 0 ? scopedList[0].id : 'ALL';
          });
        })
        .catch(err => {
          console.warn('[Warehouses sync]', err);
        });
    };

    runSync();
    window.addEventListener('zilox_branches_mutated', runSync);

    return () => {
      cancelled = true;
      window.removeEventListener('zilox_branches_mutated', runSync);
    };
  }, [currentUser?.username, activeBranchId]);

  useEffect(() => {
    saveStoredLang(lang);
    document.documentElement.setAttribute('lang', lang);
    document.documentElement.setAttribute('dir', lang === 'ar' ? 'rtl' : 'ltr');
  }, [lang]);

  // Keyboard shortcuts: [Cmd/Ctrl + K] for Global Command Bar, [Q] to focus quick search
  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      // 1. Global Cmd+K / Ctrl+K works from anywhere
      if ((e.metaKey || e.ctrlKey) && (e.key === 'k' || e.key === 'K' || e.code === 'KeyK')) {
        e.preventDefault();
        e.stopPropagation();
        setIsCommandPaletteOpen(prev => !prev);
        return;
      }

      // 2. Ignore single-letter shortcut if emitted from within any form field or editable area
      const target = (e.target || document.activeElement) as HTMLElement | null;
      if (target) {
        const tagName = target.tagName ? target.tagName.toUpperCase() : '';
        if (['INPUT', 'TEXTAREA', 'SELECT'].includes(tagName) || target.isContentEditable) {
          return;
        }
      }

      // 3. [Q] opens quick command bar
      if (e.key === 'q' || e.key === 'Q') {
        e.preventDefault();
        setIsCommandPaletteOpen(true);
      }
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, []);

  // Automatic barcode scan detection handler
  const handleBarcodeSearch = (val: string) => {
    const normalizedVal = toLatinDigits(val);
    const term = normalizedVal.trim().toLowerCase();
    if (!term) return;
    const matched = products.find(p => 
      p.barcode?.toLowerCase() === term ||
      p.sku?.toLowerCase() === term ||
      p.id?.toLowerCase() === term
    );
    if (matched) {
      setSelectedProductForModal(matched);
      showToast(isAr 
        ? ` تم التقاط وقراءة الباركود تلقائياً: ${matched.nameAr} [${matched.sku}]` 
        : ` Barcode Auto-detected: ${matched.nameAr} [${matched.sku}]`);
    } else {
      showToast(isAr ? `تصفية البحث: "${val}"` : `Filtering items for: "${val}"`);
    }
  };

  const handleRestockProduct = (productId: string, qtyToAdd: number, warehouseId: string, supplier: string, poRef: string) => {
    let matchedName = 'صنف وارد';
    let matchedSku = 'SKU';
    let matchedLocation = 'المستودع الرئيسي';
    let matchedUnit = isAr ? 'قطعة' : 'unit';

    setProducts(prevProducts => {
      return prevProducts.map(p => {
        if (p.id === productId) {
          matchedName = p.nameAr;
          matchedSku = p.sku;
          matchedLocation = p.warehouseName;
          matchedUnit = p.unit || (isAr ? 'قطعة' : 'unit');
          const newStock = p.currentStock + qtyToAdd;
          return {
            ...p,
            currentStock: newStock,
            status: newStock <= 0 ? 'out_of_stock' : newStock <= p.minStockAlert ? 'low' : 'available',
            updatedAt: new Date().toISOString().slice(0, 10)
          };
        }
        return p;
      });
    });

    const newTx: TransactionDetail = {
      id: getNextTransactionId(),
      sku: matchedSku,
      productName: matchedName,
      type: 'Inbound',
      qty: qtyToAdd,
      unit: matchedUnit,
      location: matchedLocation,
      fromLocation: supplier ? `مورد: ${supplier}` : (isAr ? 'مورد معتمد' : 'Authorized Supplier'),
      toLocation: matchedLocation,
      status: 'Received',
      timestamp: new Date().toISOString(),
      movementDate: new Date().toISOString(),
      createdAt: new Date().toISOString(),
      date: new Date().toISOString(),
      operator: supplier || (isAr ? 'أمين المخزن' : 'Storekeeper'),
      referenceNo: poRef
    };
    setTransactions(prev => {
      const updated = [newTx, ...prev];
      saveStoredTransactions(updated);
      return updated;
    });

    showToast(lang === 'ar' 
      ? `تم توريد وحفظ ${qtyToAdd} ${matchedUnit} بنجاح للمستودع عبر إذن استلام (${poRef})!` 
      : `Received & saved ${qtyToAdd} ${matchedUnit} into warehouse under (${poRef})!`);
  };

  const handleCreateInvoice = async (newInvoice: SalesInvoice): Promise<boolean> => {
    if (!hasPermission('sales.invoices.create')) {
      toast.error(getTranslation(lang, 'ui.salesInvoiceForm.forbiddenCreate'));
      return false;
    }

    // 1. Resolve authentic operator from invoice or logged in user session
    const effectiveOperator = newInvoice.operator?.trim()
      || currentUser?.fullName?.trim()
      || currentUser?.username?.trim()
      || (isAr ? 'أمين الصندوق' : 'Cashier');

    // Strictly bind Standard Sales Invoice to the current active open shift
    const liveShift = getStoredActiveShift();
    if (!liveShift || liveShift.status !== 'ACTIVE') {
      toast.error(getTranslation(lang, 'ui.invoiceShiftGate.noActiveShiftTitle'));
      return false;
    }

    const token = getStoredJwtToken();
    const uuidRegex = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
    const isWarehouseDispatch = newInvoice.dispenseMode === 'WAREHOUSE_DISPATCH';
    const matchedWh =
      warehouses.find((w) => w.id === (newInvoice.targetWarehouseId || newInvoice.warehouseId)) ||
      warehouses.find((w) => w.nameAr === newInvoice.warehouseName || w.nameEn === newInvoice.warehouseName);

    const requestWarehouseId =
      (newInvoice.warehouseId && uuidRegex.test(newInvoice.warehouseId) ? newInvoice.warehouseId : null) ||
      (matchedWh && uuidRegex.test(matchedWh.id) ? matchedWh.id : null);
    const requestTargetWarehouseId = isWarehouseDispatch
      ? ((newInvoice.targetWarehouseId && uuidRegex.test(newInvoice.targetWarehouseId) ? newInvoice.targetWarehouseId : null) ||
         requestWarehouseId)
      : null;

    let serverInvoiceId: string | null = null;
    let serverInvoiceNo: string | null = null;
    let serverWarehouseName: string | null = null;
    let serverFulfillmentStatus: SalesInvoice['fulfillmentStatus'] | null = null;

    if (token && requestWarehouseId) {
      const apiPayload = {
        branchId:
          (newInvoice.branchId && uuidRegex.test(newInvoice.branchId) ? newInvoice.branchId : null) ||
          (activeBranchId && activeBranchId !== 'ALL' && uuidRegex.test(activeBranchId) ? activeBranchId : null),
        warehouseId: requestWarehouseId,
        targetWarehouseId: requestTargetWarehouseId,
        dispenseMode: newInvoice.dispenseMode || 'IN_STORE',
        fulfillmentMode: isWarehouseDispatch ? 'WarehouseDispatch' : 'InStore',
        customerId: uuidRegex.test(newInvoice.customerId || '') ? newInvoice.customerId : null,
        customerName: newInvoice.customerName || null,
        shiftId: newInvoice.shiftId || liveShift.id,
        source: 'StandardInvoice',
        treasuryAccountId: uuidRegex.test(newInvoice.treasuryAccountId || '') ? newInvoice.treasuryAccountId : null,
        cashierId: currentUser?.username || 'ADMIN',
        cashierName: effectiveOperator,
        paymentMethod: (newInvoice.paymentMethod || 'CASH').toUpperCase(),
        invoiceDiscountAmount: Math.max(0, (Number(newInvoice.discount) || 0) - (Number(newInvoice.loyaltyDiscountAmount) || 0)),
        redeemPoints: Number(newInvoice.loyaltyPointsRedeemed) || 0,
        prepNotes: newInvoice.notes || null,
        delivery: newInvoice.delivery || null,
        items: (newInvoice.items || [])
          .filter(it => uuidRegex.test(it.productId))
          .map(it => ({
            productId: it.productId,
            quantity: it.quantity,
            unitPrice: it.unitPrice,
            pricingSource: it.baseUnitPrice !== undefined && it.unitPrice !== it.baseUnitPrice && !it.isQuantityTierApplied
              ? 'manual_override'
              : (it.isQuantityTierApplied ? 'volume_tier' : 'retail'),
            discountType: 'NONE',
            discountValue: 0
          }))
      };

      try {
        const apiRes = await fetch('/api/invoices', {
          method: 'POST',
          headers: getTenantAuthHeaders(),
          body: JSON.stringify(apiPayload)
        });
        const body = await apiRes.json().catch(() => null);
        if (!apiRes.ok) {
          const code = body?.errorCode || 'ERR_CREATE_STANDARD_INVOICE_FAILED';
          const directErr = getTranslation(lang, `errors.${code}`, '');
          const authErr = getTranslation(lang, `auth.errors.${code}`, '');
          const branchErr = getTranslation(lang, `errors.ERR.BRANCH.${code}`, '');
          const errMsg =
            (directErr && directErr !== `errors.${code}` ? directErr : '') ||
            (authErr && authErr !== `auth.errors.${code}` ? authErr : '') ||
            (branchErr && branchErr !== `errors.ERR.BRANCH.${code}` ? branchErr : '') ||
            body?.message ||
            getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN');
          toast.error(errMsg);
          return false;
        }
        serverInvoiceId = body?.invoiceId ? String(body.invoiceId) : null;
        serverInvoiceNo = body?.invoiceNumber ? String(body.invoiceNumber) : null;
        serverWarehouseName = body?.warehouseName ? String(body.warehouseName) : null;
        serverFulfillmentStatus = body?.fulfillmentStatus === 'PENDING_DISPATCH' ? 'PENDING_DISPATCH' : 'FULFILLED';
      } catch {
        toast.error(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
        return false;
      }
    }

    const storedBundlesForLoyalty = getStoredProductBundles();
    const lineProfitsSum = (newInvoice.items || []).reduce((sum, it) => {
      const prod = products.find(p => p.id === it.productId || p.sku === it.sku);
      const unitCost = resolveProductUnitCost(prod, products, storedBundlesForLoyalty);
      return sum + (Number(it.unitPrice) - unitCost) * Number(it.quantity);
    }, 0);

    const requestedRedeemPts = Number(newInvoice.loyaltyPointsRedeemed) || 0;
    const loyaltyDiscountAlreadyApplied = Number(newInvoice.loyaltyDiscountAmount) || 0;
    const otherInvoiceDisc = Math.max(0, (Number(newInvoice.discount) || 0) - loyaltyDiscountAlreadyApplied);

    let loyaltyOutcome = {
      pointsEarned: Number(newInvoice.loyaltyPointsEarned) || 0,
      pointsRedeemed: requestedRedeemPts,
      loyaltyDiscountAmount: loyaltyDiscountAlreadyApplied,
      realizedProfit: Math.max(0, lineProfitsSum - (Number(newInvoice.discount) || 0)),
      balanceAfter: 0
    };
    try {
      loyaltyOutcome = applyLocalCheckoutLoyalty({
        customerId: newInvoice.customerId,
        customerName: newInvoice.customerName,
        isDefaultCashCustomer: !newInvoice.customerId || newInvoice.customerId === 'CUST-WALKIN',
        invoiceId: newInvoice.id,
        invoiceNo: newInvoice.invoiceNo,
        lineProfitsSum,
        invoiceLevelDiscount: otherInvoiceDisc,
        maxRedeemCap: Math.max(0, (Number(newInvoice.subtotal) || 0) - otherInvoiceDisc),
        requestedRedeemPoints: requestedRedeemPts,
        operator: effectiveOperator
      });
    } catch {}

    const finalizedInvoice: SalesInvoice = {
      ...newInvoice,
      id: serverInvoiceId || newInvoice.id,
      invoiceNo: serverInvoiceNo || newInvoice.invoiceNo,
      warehouseName: serverWarehouseName || newInvoice.warehouseName,
      fulfillmentStatus: serverFulfillmentStatus || newInvoice.fulfillmentStatus,
      shiftId: newInvoice.shiftId || liveShift.id,
      sourceModule: 'STANDARD_INVOICE',
      loyaltyPointsEarned: loyaltyOutcome.pointsEarned,
      loyaltyPointsRedeemed: loyaltyOutcome.pointsRedeemed,
      loyaltyDiscountAmount: loyaltyOutcome.loyaltyDiscountAmount,
      realizedProfit: loyaltyOutcome.realizedProfit,
      operator: effectiveOperator
    };

    setInvoices(prev => [finalizedInvoice, ...prev]);

    (finalizedInvoice.items || []).forEach(it => {
      if (it.baseUnitPrice !== undefined && it.unitPrice !== it.baseUnitPrice && !it.isQuantityTierApplied) {
        recordLocalAuditLog({
          actionType: 'POS_PRICE_OVERRIDE',
          entityName: 'sales_invoice_items',
          entityId: finalizedInvoice.invoiceNo,
          oldValues: {
            itemName: it.nameAr || it.nameEn || it.sku,
            originalPrice: it.baseUnitPrice,
            qty: it.quantity
          },
          newValues: {
            itemName: it.nameAr || it.nameEn || it.sku,
            customPrice: it.unitPrice,
            qty: it.quantity,
            sku: it.sku
          },
          userName: effectiveOperator
        });
      }
    });

    if (Number(finalizedInvoice.discount) > 0) {
      recordLocalAuditLog({
        actionType: 'POS_INVOICE_DISCOUNT',
        entityName: 'sales_invoices',
        entityId: finalizedInvoice.invoiceNo,
        oldValues: {
          subtotal: finalizedInvoice.subtotal,
          itemsCount: finalizedInvoice.itemsCount
        },
        newValues: {
          discountAmount: finalizedInvoice.discount,
          totalAfterDiscount: finalizedInvoice.total,
          shiftId: finalizedInvoice.shiftId
        },
        userName: effectiveOperator
      });
    }

    const isWarehouseDispatchMode = finalizedInvoice.dispenseMode === 'WAREHOUSE_DISPATCH';
    const isStockDeductedImmediately = finalizedInvoice.fulfillmentStatus !== 'PENDING_DISPATCH';

    // 2. Deduct stock and record movements immediately whenever fulfilled (including RealWarehouse invoices)
    if (isStockDeductedImmediately) {
      const storedBundles = getStoredProductBundles();

      setProducts(prevProducts => {
        const deductionByProductId = new Map<string, number>();
        for (const itemInInv of (finalizedInvoice.items || [])) {
          const matchedProd = prevProducts.find(p => p.id === itemInInv.productId || p.sku === itemInInv.sku);
          const bundleComps = storedBundles.filter(b => b.parentProductId === (matchedProd?.id || itemInInv.productId));
          if (matchedProd?.isBundle || bundleComps.length > 0) {
            for (const bc of bundleComps) {
              const reqQty = Math.ceil((Number(bc.quantity) || 1) * itemInInv.quantity);
              const compTarget = prevProducts.find(p => !p.isBundle && (p.id === bc.childProductId || (bc.childProductSku && p.sku === bc.childProductSku)));
              if (compTarget) {
                deductionByProductId.set(compTarget.id, (deductionByProductId.get(compTarget.id) || 0) + reqQty);
              }
            }
          } else if (matchedProd) {
            deductionByProductId.set(matchedProd.id, (deductionByProductId.get(matchedProd.id) || 0) + itemInInv.quantity);
          }
        }

        return prevProducts.map(p => {
          const deductQty = deductionByProductId.get(p.id);
          if (deductQty && !p.isBundle) {
            const targetWhId = requestTargetWarehouseId || requestWarehouseId || p.warehouseId;
            const updatedStocks = Array.isArray(p.warehouseStocks)
              ? p.warehouseStocks
                  .map(ws =>
                    ws.warehouseId === targetWhId
                      ? {
                          ...ws,
                          quantity: Math.max(0, ws.quantity - deductQty),
                          availableQuantity: Math.max(0, (ws.availableQuantity ?? ws.quantity) - deductQty)
                        }
                      : ws
                  )
                  .filter(ws => ws.quantity > 0)
              : p.warehouseStocks;
            const newStock = Array.isArray(updatedStocks)
              ? updatedStocks.reduce((s, ws) => s + Math.max(0, Number(ws.quantity) || 0), 0)
              : Math.max(0, p.currentStock - deductQty);
            return {
              ...p,
              warehouseStocks: updatedStocks,
              currentStock: newStock,
              status: newStock <= 0 ? 'out_of_stock' : newStock <= p.minStockAlert ? 'low' : 'available'
            };
          }
          return p;
        });
      });

      if (token) {
        setLocalInventoryNonce(n => n + 1);
      }

      // 3. Generate atomic Outbound Stock Movements for each item (expanding bundles into physical components + COGS)
      const newTxs: TransactionDetail[] = [];
      const nowIso = new Date().toISOString();

      if (finalizedInvoice.items && finalizedInvoice.items.length > 0) {
        let txIdx = 0;
        finalizedInvoice.items.forEach((item) => {
          const matchedProd = products.find(p => p.id === item.productId || p.sku === item.sku);
          const bundleComps = storedBundles.filter(b => b.parentProductId === (matchedProd?.id || item.productId));
          if (matchedProd?.isBundle || bundleComps.length > 0) {
            const bundleLabel = isAr
              ? (item.nameAr || matchedProd?.nameAr || item.sku)
              : (item.nameEn || matchedProd?.nameEn || item.sku);
            bundleComps.forEach(bc => {
              const compProd = products.find(p => !p.isBundle && (p.id === bc.childProductId || (bc.childProductSku && p.sku === bc.childProductSku)));
              const reqQty = Math.ceil((Number(bc.quantity) || 1) * (item.quantity || 1));
              const compName = compProd
                ? (isAr ? compProd.nameAr : (compProd.nameEn || compProd.nameAr))
                : bc.childProductName;
              newTxs.push({
                id: getNextTransactionId(txIdx++),
                sku: compProd?.sku || bc.childProductSku || 'BND-COMP',
                productName: `${compName} (${bundleLabel})`,
                type: 'Outbound',
                qty: -Math.abs(reqQty),
                unit: compProd?.unit || (isAr ? 'قطعة' : 'unit'),
                unitCost: compProd?.costPrice ?? bc.componentCostPrice ?? 0,
                location: finalizedInvoice.warehouseName,
                fromLocation: finalizedInvoice.warehouseName,
                toLocation: finalizedInvoice.customerName || (isAr ? 'عميل نقدي عام' : 'Retail Customer'),
                status: 'Dispatched',
                timestamp: nowIso,
                movementDate: nowIso,
                createdAt: nowIso,
                date: nowIso,
                operator: effectiveOperator,
                referenceNo: finalizedInvoice.invoiceNo
              });
            });
          } else {
            const prodName = isAr 
              ? (item.nameAr || matchedProd?.nameAr || item.nameEn || matchedProd?.nameEn || item.sku)
              : (item.nameEn || matchedProd?.nameEn || item.nameAr || matchedProd?.nameAr || item.sku);
            const itemUnit = item.unit || matchedProd?.unit || (isAr ? 'قطعة' : 'unit');

            newTxs.push({
              id: getNextTransactionId(txIdx++),
              sku: item.sku || matchedProd?.sku || 'INV-SALE',
              productName: prodName,
              type: 'Outbound',
              qty: -Math.abs(item.quantity || 1),
              unit: itemUnit,
              unitCost: matchedProd?.costPrice ?? 0,
              location: finalizedInvoice.warehouseName,
              fromLocation: finalizedInvoice.warehouseName,
              toLocation: finalizedInvoice.customerName || (isAr ? 'عميل نقدي عام' : 'Retail Customer'),
              status: 'Dispatched',
              timestamp: nowIso,
              movementDate: nowIso,
              createdAt: nowIso,
              date: nowIso,
              operator: effectiveOperator,
              referenceNo: finalizedInvoice.invoiceNo
            });
          }
        });
      } else {
        newTxs.push({
          id: getNextTransactionId(0),
          sku: 'INV-SALE',
          productName: isAr ? 'فاتورة مبيعات' : 'Sales Invoice',
          type: 'Outbound',
          qty: -Math.abs(finalizedInvoice.itemsCount || 1),
          unit: isAr ? 'قطعة' : 'unit',
          location: finalizedInvoice.warehouseName,
          fromLocation: finalizedInvoice.warehouseName,
          toLocation: finalizedInvoice.customerName || (isAr ? 'عميل نقدي عام' : 'Customer'),
          status: 'Dispatched',
          timestamp: nowIso,
          movementDate: nowIso,
          createdAt: nowIso,
          date: nowIso,
          operator: effectiveOperator,
          referenceNo: finalizedInvoice.invoiceNo
        });
      }

      setTransactions(prev => {
        const updated = [...newTxs, ...prev];
        saveStoredTransactions(updated);
        return updated;
      });
    }

    // 4. Route Paid Sales Invoice into the Active Shift Drawer (transferred to Main Safe once upon closing shift / Z-Report)
    if (finalizedInvoice.status === 'paid' && finalizedInvoice.shiftId) {
      recordShiftSale(
        finalizedInvoice.paymentMethod || 'CASH',
        Number(finalizedInvoice.total) || 0,
        finalizedInvoice.shiftId
      );
    }

    setSelectedInvoiceForModal(finalizedInvoice);
    showToast(
      isWarehouseDispatchMode && finalizedInvoice.fulfillmentStatus === 'PENDING_DISPATCH'
        ? (lang === 'ar' ? `تم إصدار الفاتورة رقم ${finalizedInvoice.invoiceNo} وإرسال أمر التجهيز لطابور المستودع بنجاح!` : `Invoice ${finalizedInvoice.invoiceNo} issued & queued for warehouse dispatch!`)
        : (lang === 'ar' ? `تم إصدار الفاتورة رقم ${finalizedInvoice.invoiceNo} وخصم المخزون من ${finalizedInvoice.warehouseName} بنجاح!` : `Invoice ${finalizedInvoice.invoiceNo} issued & stock deducted from ${finalizedInvoice.warehouseName}!`)
    );
    return true;
  };

  const handleTransferStock = (data: {
    productId: string;
    fromWarehouse: string;
    toWarehouse: string;
    fromWarehouseId?: string;
    toWarehouseId?: string;
    quantity: number;
    carrier: string;
    reference: string;
  }) => {
    let pName = 'صنف محول';
    let pSku = 'SKU-TRF';
    let pUnit = isAr ? 'قطعة' : 'unit';

    setProducts(prev => prev.map(p => {
      if (p.id === data.productId) {
        pName = p.nameAr;
        pSku = p.sku;
        pUnit = p.unit || (isAr ? 'قطعة' : 'unit');
      }
      return p;
    }));

    const newTx: TransactionDetail = {
      id: getNextTransactionId(),
      sku: pSku,
      productName: pName,
      type: 'Transfer',
      qty: data.quantity,
      unit: pUnit,
      location: data.toWarehouse,
      fromLocation: data.fromWarehouse,
      toLocation: data.toWarehouse,
      status: 'Received',
      timestamp: new Date().toISOString(),
      movementDate: new Date().toISOString(),
      createdAt: new Date().toISOString(),
      date: new Date().toISOString(),
      operator: data.carrier || (isAr ? 'مسؤول النقل الداخلي' : 'Internal Logistics'),
      referenceNo: data.reference
    };

    setTransactions(prev => {
      const updated = [newTx, ...prev];
      saveStoredTransactions(updated);
      return updated;
    });

    showToast(isAr 
      ? `تم ترحيل وتحويل ${data.quantity} ${pUnit} من ${data.fromWarehouse} إلى ${data.toWarehouse} بنجاح!` 
      : `Transferred ${data.quantity} ${pUnit} from ${data.fromWarehouse} to ${data.toWarehouse}!`);
  };

  const handleOutboundDispatch = (data: {
    productId: string;
    fromWarehouse: string;
    destination: string;
    quantity: number;
    carrier: string;
    soNumber: string;
  }) => {
    let pName = 'صنف منصرف';
    let pSku = 'SKU-OUT';
    let pUnit = isAr ? 'قطعة' : 'unit';

    setProducts(prev => prev.map(p => {
      if (p.id === data.productId) {
        pName = p.nameAr;
        pSku = p.sku;
        pUnit = p.unit || (isAr ? 'قطعة' : 'unit');
        const newStock = Math.max(0, p.currentStock - data.quantity);
        return {
          ...p,
          currentStock: newStock,
          status: newStock <= 0 ? 'out_of_stock' : newStock <= p.minStockAlert ? 'low' : 'available'
        };
      }
      return p;
    }));

    const newTx: TransactionDetail = {
      id: getNextTransactionId(),
      sku: pSku,
      productName: pName,
      type: 'Outbound',
      qty: -data.quantity,
      unit: pUnit,
      location: data.fromWarehouse,
      fromLocation: data.fromWarehouse,
      toLocation: data.destination,
      status: 'Dispatched',
      timestamp: new Date().toISOString(),
      movementDate: new Date().toISOString(),
      createdAt: new Date().toISOString(),
      date: new Date().toISOString(),
      operator: data.carrier || (isAr ? 'سائق أسطول الشحن' : 'Freight Carrier'),
      referenceNo: data.soNumber
    };

    setTransactions(prev => {
      const updated = [newTx, ...prev];
      saveStoredTransactions(updated);
      return updated;
    });

    const newOutboundOrder = {
      id: `DO-${Date.now().toString().slice(-4)}`,
      soNumber: data.soNumber,
      customer: data.destination || (isAr ? 'عميل استلام' : 'Consignee Customer'),
      destination: data.destination,
      items: pName,
      qty: data.quantity,
      carrier: data.carrier || (isAr ? 'أسطول النقل الداخلي' : 'Fleet Carrier'),
      status: 'Dispatched'
    };
    saveStoredOutboundOrders([newOutboundOrder, ...getStoredOutboundOrders()]);
    showToast(isAr 
      ? `تم اعتماد إذن الصرف وشحن ${data.quantity} ${pUnit} إلى ${data.destination} بنجاح!` 
      : `Dispatched ${data.quantity} ${pUnit} to ${data.destination}!`);
  };

  const filteredTransactions = transactions.filter(t => 
    t.id.includes(searchTerm) ||
    t.sku?.toLowerCase().includes(searchTerm.toLowerCase()) ||
    t.productName.toLowerCase().includes(searchTerm.toLowerCase()) ||
    t.location.toLowerCase().includes(searchTerm.toLowerCase()) ||
    t.fromLocation?.toLowerCase().includes(searchTerm.toLowerCase()) ||
    t.toLocation?.toLowerCase().includes(searchTerm.toLowerCase())
  );

  // Dynamically compute warehouses with occupied and itemsCount from real physical products (exclude virtual bundles)
  const computedWarehouses = useMemo(() => {
    return warehouses.map(w => {
      const whProducts = products.filter(p => !p.isBundle && (p.warehouseId === w.id || p.warehouseName === w.nameAr || p.warehouseName === w.nameEn));
      const itemsCount = whProducts.length;
      const occupied = whProducts.reduce((sum, p) => sum + (Number(p.currentStock) || 0), 0);
      return {
        ...w,
        itemsCount,
        occupied
      };
    });
  }, [warehouses, products]);

  // Dynamic Valuation calculation from physical products only (bundles derive value from components)
  const totalStockValuation = useMemo(() => {
    const filtered = selectedWarehouseId === 'ALL'
      ? products
      : products.filter(p => p.warehouseId === selectedWarehouseId);
    return filtered.filter(p => !p.isBundle).reduce((acc, p) => acc + (Number(p.costPrice || 0) * Number(p.currentStock || 0)), 0);
  }, [products, selectedWarehouseId]);

  // Dynamic Low stock alerts count (physical products only)
  const lowStockCount = useMemo(() => {
    const filtered = selectedWarehouseId === 'ALL'
      ? products
      : products.filter(p => p.warehouseId === selectedWarehouseId);
    return filtered.filter(p => !p.isBundle && Number(p.currentStock || 0) <= Number(p.minStockAlert || 0)).length;
  }, [products, selectedWarehouseId]);

  const { hasPermission } = usePermissions(currentUser);
  const canViewProfits = useMemo(() => {
    if (!currentUser) return false;
    if (currentUser.role === 'SuperAdmin' || currentUser.role === 'PlatformSuperAdmin' || currentUser.role === 'BranchManager' || currentUser.role === 'Accountant') {
      return true;
    }
    return (
      hasPermission('inventory.cost_price.view') ||
      hasPermission('reports.financial.view') ||
      hasPermission('finance.partners.manage') ||
      hasPermission('reports.executive.view')
    );
  }, [currentUser, hasPermission]);

  const localDashboardMetrics = useMemo(() => {
    const now = new Date();
    const startOfToday = new Date(now.getFullYear(), now.getMonth(), now.getDate(), 0, 0, 0, 0);
    const tomorrowStart = new Date(startOfToday.getTime() + 86400000);
    let periodStart: Date;
    let periodEndExclusive = tomorrowStart;

    if (selectedDateRangeId === 'today') {
      periodStart = startOfToday;
    } else if (selectedDateRangeId === 'week') {
      periodStart = new Date(startOfToday.getTime() - 6 * 86400000);
    } else if (selectedDateRangeId === 'last_month') {
      const thisMonthStart = new Date(now.getFullYear(), now.getMonth(), 1, 0, 0, 0, 0);
      periodStart = new Date(now.getFullYear(), now.getMonth() - 1, 1, 0, 0, 0, 0);
      periodEndExclusive = thisMonthStart;
    } else if (selectedDateRangeId === 'year') {
      periodStart = new Date(now.getFullYear(), 0, 1, 0, 0, 0, 0);
    } else if (selectedDateRangeId === 'custom') {
      const parsedFrom = customDateFrom ? parseDateSafely(customDateFrom) : null;
      const parsedTo = customDateTo ? parseDateSafely(customDateTo) : null;
      const baseFrom = parsedFrom && !isNaN(parsedFrom.getTime())
        ? new Date(parsedFrom.getFullYear(), parsedFrom.getMonth(), parsedFrom.getDate(), 0, 0, 0, 0)
        : new Date(now.getFullYear(), now.getMonth(), 1, 0, 0, 0, 0);
      const baseTo = parsedTo && !isNaN(parsedTo.getTime())
        ? new Date(parsedTo.getFullYear(), parsedTo.getMonth(), parsedTo.getDate(), 0, 0, 0, 0)
        : startOfToday;
      if (baseFrom <= baseTo) {
        periodStart = baseFrom;
        periodEndExclusive = new Date(baseTo.getTime() + 86400000);
      } else {
        periodStart = baseTo;
        periodEndExclusive = new Date(baseFrom.getTime() + 86400000);
      }
    } else {
      periodStart = new Date(now.getFullYear(), now.getMonth(), 1, 0, 0, 0, 0);
    }

    const inPeriod = (rawDate?: string) => {
      if (!rawDate) return false;
      const d = parseDateSafely(rawDate);
      return Boolean(d && !isNaN(d.getTime()) && d >= periodStart && d < periodEndExclusive);
    };

    const selectedWarehouseObj = selectedWarehouseId === 'ALL'
      ? null
      : warehouses.find(w => w.id === selectedWarehouseId) || null;
    const periodInvoices = invoices.filter(inv => {
      if (inv.status === 'refunded') return false;
      const whMatch =
        selectedWarehouseId === 'ALL' ||
        !selectedWarehouseObj ||
        !inv.warehouseName ||
        inv.warehouseName === selectedWarehouseObj.nameEn ||
        inv.warehouseName === selectedWarehouseObj.nameAr ||
        inv.warehouseName === selectedWarehouseObj.code;
      return whMatch && inPeriod(inv.createdAt || inv.date);
    });

    const periodSales = periodInvoices.reduce((sum, inv) => sum + Number(inv.total ?? 0), 0);
    const storedBundles = getStoredProductBundles();
    const periodCogs = periodInvoices.reduce((sum, inv) => {
      const items = Array.isArray(inv.items) ? inv.items : [];
      return sum + items.reduce((itemSum, it) => {
        const prod = products.find(p => p.id === it.productId || p.sku === it.sku);
        const unitCost = resolveProductUnitCost(prod, products, storedBundles);
        return itemSum + unitCost * Number(it.quantity || 0);
      }, 0);
    }, 0);

    const vouchers = getStoredExpenseVouchers().filter(ev => ev.status === 'Approved' && inPeriod(ev.approvedAt || ev.createdAt));
    const quickExpenses = getStoredQuickExpenses().filter(qe => inPeriod(qe.createdAt));
    const periodExpenses =
      vouchers.reduce((s, v) => s + Number(v.amount ?? 0) * Number(v.exchangeRate || 1), 0) +
      quickExpenses.reduce((s, q) => s + Number(q.amount ?? 0), 0);

    const accounts = getStoredTreasuryAccounts();
    let treasuryCash = 0;
    let treasuryBank = 0;
    for (const acc of accounts) {
      if (acc.isActive === false) continue;
      const bal = Number(acc.currentBalance ?? acc.balance ?? 0);
      const t = String(acc.accountType ?? acc.type ?? 'CASH').toUpperCase();
      if (t === 'BANK' || t === 'BANKACCOUNT' || t === 'WALLET' || t === 'DIGITALWALLET') {
        treasuryBank += bal;
      } else {
        treasuryCash += bal;
      }
    }

    const customersList = getStoredCustomers().filter(c => !c.isDefaultCashCustomer && Number(c.balance ?? c.currentBalance ?? 0) > 0);
    const receivablesBalance = customersList.reduce((s, c) => s + Number(c.balance ?? c.currentBalance ?? 0), 0);
    const instStats = getInstallmentStats();

    return {
      periodSales,
      invoicesCount: periodInvoices.length,
      netProfit: periodSales - periodCogs - periodExpenses,
      treasuryCash,
      treasuryBank,
      treasuryTotal: treasuryCash + treasuryBank,
      receivablesBalance,
      receivablesCustomersCount: customersList.length,
      overdueCount: instStats.overdueCount,
      overdueAmount: instStats.overdueAmount,
      installmentsRemaining: instStats.totalRemainingAmount
    };
  }, [invoices, products, selectedDateRangeId, selectedWarehouseId, customDateFrom, customDateTo]);

  useEffect(() => {
    let active = true;
    if (!currentUser || activeNav !== 'Dashboard') return;
    fetchDashboardSummary(
      selectedDateRangeId,
      selectedWarehouseId,
      selectedDateRangeId === 'custom' ? { from: customDateFrom, to: customDateTo } : undefined,
      !isAllBranchesMode && activeBranchId ? activeBranchId : undefined
    )
      .then(data => {
        if (active) setDashboardSummary(data);
      })
      .catch(() => {
        if (active) setDashboardSummary(null);
      });
    return () => {
      active = false;
    };
  }, [currentUser?.id, activeNav, selectedDateRangeId, selectedWarehouseId, customDateFrom, customDateTo, invoices.length, transactions.length, financeVersion, inventoryVersion, activeBranchId, isAllBranchesMode]);

  // Dynamic Shipments & Logistics counters
  const shipmentStats = useMemo(() => {
    const inboundPending = transactions.filter(t => t.type === 'Inbound' && t.status === 'Pending').length;
    const inboundReceived = transactions.filter(t => t.type === 'Inbound' && (t.status === 'Received' || t.status === 'Completed')).length;
    const outboundPicking = transactions.filter(t => t.type === 'Outbound' && (t.status === 'Picking' || t.status === 'Pending' || t.status === 'Ready for Dispatch')).length;
    const outboundShipped = transactions.filter(t => t.type === 'Outbound' && (t.status === 'Dispatched' || t.status === 'Completed' || t.status === 'Received')).length;
    return {
      inboundPending,
      inboundReceived,
      outboundPicking,
      outboundShipped
    };
  }, [transactions]);

  const totalNotifications = useMemo(() => {
    return (lowStockCount > 0 ? 1 : 0) + (shipmentStats.outboundPicking > 0 ? 1 : 0) + (dueRecurringExpenses.length > 0 ? 1 : 0);
  }, [lowStockCount, shipmentStats.outboundPicking, dueRecurringExpenses.length]);

  const refreshDueRecurring = useMemo(() => () => {
    fetchDueRecurringExpenses()
      .then(items => setDueRecurringExpenses(items))
      .catch(() => setDueRecurringExpenses([]));
  }, []);

  useEffect(() => {
    refreshDueRecurring();
    const onUpdated = () => refreshDueRecurring();
    if (typeof window !== 'undefined') {
      window.addEventListener('erp_recurring_expenses_updated', onUpdated);
    }
    return () => {
      if (typeof window !== 'undefined') {
        window.removeEventListener('erp_recurring_expenses_updated', onUpdated);
      }
    };
  }, [refreshDueRecurring, currentUser?.id]);

  const handleAdjustStock = (productId: string, delta: number) => {
    let matchedName = 'صنف مخزني';
    let matchedSku = 'SKU';
    let matchedLocation = 'المستودع الرئيسي';
    let matchedUnit = isAr ? 'قطعة' : 'unit';

    setProducts(prev => prev.map(p => {
      if (p.id === productId) {
        matchedName = p.nameAr;
        matchedSku = p.sku;
        matchedLocation = p.warehouseName;
        matchedUnit = p.unit || (isAr ? 'قطعة' : 'unit');
        const updated = Math.max(0, p.currentStock + delta);
        return {
          ...p,
          currentStock: updated,
          status: updated <= 0 ? 'out_of_stock' : updated <= p.minStockAlert ? 'low' : 'available'
        };
      }
      return p;
    }));

    const newTx: TransactionDetail = {
      id: getNextTransactionId(),
      sku: matchedSku,
      productName: matchedName,
      type: 'Adjustment',
      qty: Math.abs(delta),
      unit: matchedUnit,
      location: matchedLocation,
      fromLocation: matchedLocation,
      toLocation: delta > 0 ? (isAr ? 'فائض تسوية جردية' : 'Surplus Adjustment') : (isAr ? 'عجز وتالف جردي' : 'Deficit / Waste Adjustment'),
      status: 'Received',
      timestamp: new Date().toISOString(),
      movementDate: new Date().toISOString(),
      createdAt: new Date().toISOString(),
      date: new Date().toISOString(),
      operator: isAr ? 'لجنة الجرد والمطابقة' : 'Audit Committee'
    };
    setTransactions(prev => {
      const updated = [newTx, ...prev];
      saveStoredTransactions(updated);
      return updated;
    });

    showToast(isAr ? `تم تعديل وحفظ رصيد الصنف بمقدار (${delta > 0 ? `+${delta}` : delta})` : `Stock adjusted & saved (${delta > 0 ? `+${delta}` : delta})`);
  };

  const handleBulkReconcileStock = (
    reconciledItems: { productId: string; warehouseId?: string; newStock: number; delta: number; warehouseName: string; operatorName?: string }[]
  ) => {
    if (reconciledItems.length === 0) return;

    // 1. Update live products catalog with audited counted quantities
    setProducts(prev => {
      const next: Product[] = prev.map(p => {
        const matched = reconciledItems.find(
          r => r.productId === p.id && (!r.warehouseId || p.warehouseId === r.warehouseId)
        );
        if (matched) {
          const updated = Math.max(0, matched.newStock);
          const nextStatus: Product['status'] =
            updated <= 0 ? 'out_of_stock' : updated <= p.minStockAlert ? 'low' : 'available';
          return {
            ...p,
            currentStock: updated,
            status: nextStatus
          };
        }
        return p;
      });
      saveStoredProducts(next);
      return next;
    });

    // 2. Generate formal atomic stock adjustment journal records in transaction ledger
    const newTxs: TransactionDetail[] = reconciledItems.map((item, idx) => {
      const prod = products.find(p => p.id === item.productId);
      return {
        id: getNextTransactionId(idx),
        sku: prod?.sku || 'SKU',
        productName: prod?.nameAr || 'صنف مخزني',
        type: 'Adjustment',
        qty: Math.abs(item.delta),
        unit: prod?.unit || (isAr ? 'قطعة' : 'unit'),
        location: item.warehouseName || prod?.warehouseName || 'المستودع',
        fromLocation: item.warehouseName || prod?.warehouseName || 'المستودع',
        toLocation: item.delta > 0 ? (isAr ? 'فائض تسوية جردية معتمد' : 'Surplus Stock Adjustment') : (isAr ? 'عجز وتسوية جردية معتمدة' : 'Deficit Stock Adjustment'),
        status: 'Received',
        timestamp: new Date().toISOString(),
        movementDate: new Date().toISOString(),
        createdAt: new Date().toISOString(),
        date: new Date().toISOString(),
        operator: item.operatorName || (isAr ? 'لجنة الجرد والمطابقة' : 'Audit Committee')
      };
    });

    setTransactions(prev => {
      const updated = [...newTxs, ...prev];
      saveStoredTransactions(updated);
      return updated;
    });
    showToast(isAr ? `تم اعتماد تسوية ${reconciledItems.length} صنف بنجاح وتحديث الأرصدة والقيود في النظام!` : `Successfully reconciled ${reconciledItems.length} items & updated stock!`);
  };

  // Public White-Label Store Loyalty Portal Route (/l/[slug]) — Strictly Standalone & Anonymous
  if (publicPortalSlug) {
    return <PublicStoreLoyaltyPortal slug={publicPortalSlug} />;
  }

  // Public Mobile-First Customer Loyalty Wallet Route (/card/[token]) — Strictly Standalone & Anonymous
  if (publicCardToken) {
    return (
      <PublicLoyaltyCardPage
        token={publicCardToken}
        onNavigateToken={(nextToken) => {
          if (typeof window !== 'undefined') {
            window.history.pushState(
              { publicCardToken: nextToken },
              '',
              `/card/${encodeURIComponent(nextToken)}`
            );
          }
          setPublicCardToken(nextToken);
        }}
      />
    );
  }

  // If no user is authenticated, render Public Routing (Landing Page, Pricing, Register, or Login)
  if (!currentUser) {
    if (publicRoute === 'login') {
      return (
        <LoginView 
          onLoginSuccess={handleLoginSuccess}
          lang={lang}
          onNavigateToHome={() => navigateToPublic('landing')}
        />
      );
    }

    if (publicRoute === 'pricing') {
      return (
        <PricingCalculatorView 
          onNavigateToRegister={(params) => navigateToPublic('register', params)}
          onNavigateToLogin={() => navigateToPublic('login')}
          onNavigateToHome={() => navigateToPublic('landing')}
          initialParams={registerParams || undefined}
        />
      );
    }

    if (publicRoute === 'register') {
      return (
        <SelfServiceRegisterView 
          initialConfig={registerParams || parseRegisterParamsFromUrl()}
          onNavigateToPricing={() => navigateToPublic('pricing')}
          onNavigateToLogin={() => navigateToPublic('login')}
          onNavigateToHome={() => navigateToPublic('landing')}
          onRegisterSuccess={handleLoginSuccess}
        />
      );
    }

    // Default route ('/' or 'landing')
    return (
      <LandingPageView 
        onNavigateToLogin={() => navigateToPublic('login')}
        onNavigateToRegister={(params) => navigateToPublic('register', params)}
        onNavigateToPricing={() => navigateToPublic('pricing')}
      />
    );
  }

  // 1. DUAL-LAYOUT ROUTE SHELL 1: SaaS Control Plane Isolation (PlatformSuperAdmin)
  // Completely isolated visually & architecturally from the store/POS/inventory system
  if (currentUser.role === 'PlatformSuperAdmin') {
    return (
      <SaasAdminLayout
        activeTab={saasAdminTab}
        onTabChange={setSaasAdminTab}
        currentUser={currentUser}
        onLogout={handleLogout}
        lang={lang}
        onToggleLang={() => setLocale(lang === 'ar' ? 'en' : 'ar')}
        theme={effectiveTheme}
        onToggleTheme={() => setTheme(effectiveTheme === 'dark' ? 'light' : 'dark')}
      >
        {saasAdminTab === 'tenants' && (
          <TenantsManagementView 
            lang={lang} 
            onImpersonate={handleImpersonateTenant} 
          />
        )}
        {saasAdminTab === 'users' && (
          <PlatformUsersView
            lang={lang}
            onImpersonateTenant={handleImpersonateTenant}
          />
        )}
        {saasAdminTab === 'plans' && <PlansView lang={lang} />}
        {saasAdminTab === 'billing' && <BillingView lang={lang} />}
        {saasAdminTab === 'health' && <ServerHealthView lang={lang} />}
      </SaasAdminLayout>
    );
  }

  // 2. DUAL-LAYOUT ROUTE SHELL 2: Tenant Retail & ERP Store
  if (!permittedNav) {
    return null;
  }

  return (
    <div className={`logistock-app ${lang === 'ar' ? 'rtl-layout' : ''}`}>
      {/* Persistent Amber Impersonation Banner */}
      {impersonatingSuperAdminProfile && (
        <div
          role="status"
          className="col-span-full bg-amber-400 dark:bg-amber-500 text-amber-950 border-b border-amber-500 px-5 py-2.5 flex items-center justify-between gap-3 text-xs font-bold z-[9999]"
        >
          <div className="flex items-center gap-2 min-w-0">
            <span className="truncate">{getTranslation(lang, 'superAdmin.impersonation.bannerTitle')}</span>
            <span className="px-2 py-0.5 rounded-md bg-amber-950/15 text-amber-950 font-extrabold shrink-0" dir="ltr">
              {currentUser.tenantName || currentUser.tenantSlug} (@{currentUser.tenantSlug})
            </span>
          </div>

          <button
            type="button"
            onClick={handleReturnToPlatformSuperAdmin}
            className="px-3 py-1 rounded-lg bg-amber-950 text-amber-50 hover:bg-amber-900 text-xs font-bold transition-colors cursor-pointer shrink-0"
          >
            {getTranslation(lang, 'superAdmin.impersonation.returnBtn')}
          </button>
        </div>
      )}

      {/* Toast Banner */}
      {toastMessage && (
        <div className="toast-banner glass-panel">
          <CheckCircle2 size={18} className="green-text" />
          <span>{toastMessage}</span>
        </div>
      )}

      {/* Global Unified Topbar Header - Executive SaaS Command Bar & Controls */}
      <header className="topbar bg-card text-foreground border-border">
        {/* Brand Section */}
        <div
          className="topbar-brand"
          onClick={() => setActiveNav('Dashboard')}
          style={{ cursor: 'pointer' }}
          title={getTranslation(lang, 'ui.header.backToDashboard')}
        >
          <div className="brand-cube-icon">
            <Boxes size={20} strokeWidth={1.9} className="cube-svg" />
          </div>
          <span className="brand-name">
            {currentUser?.tenantName?.trim() || getTranslation(lang, 'ui.brand.name')}
          </span>
        </div>

        <div className="topbar-divider" />

        <div className="topbar-title-block">
          <h1 className="page-title">
            {activeNav === 'Dashboard'
              ? getTranslation(lang, 'ui.header.dashboardTitle')
              : (NAV_TITLES[activeNav] ? (isAr ? NAV_TITLES[activeNav].ar : NAV_TITLES[activeNav].en) : activeNav)}
          </h1>
          <p className="page-subtitle">
            {getTranslation(lang, 'ui.header.dashboardSubtitle')}
          </p>
        </div>

          <div className="topbar-center">
            {/* Global Multi-Branch Switcher (Static assigned warehouse badge for single-scope Storekeepers) */}
            <BranchSwitcher
              lang={lang}
              isOpen={activeMenu === 'branch'}
              onToggle={() => toggleMenu('branch')}
              onSelectBranch={(_branchId, label) => {
                closeMenu();
                showToast(`${getTranslation(lang, 'header.switchedBranchToast')}: ${label}`);
              }}
              canManageBranches={currentUser.role === 'SuperAdmin' || (currentUser.permissions || []).includes('system.settings.manage')}
              onOpenBranchesSettings={() => {
                closeMenu();
                setActiveNav('Branches Management');
              }}
              assignedWarehouseLabel={
                (warehouses.find(w => w.id === selectedWarehouseId) || warehouses[0])
                  ? (isAr
                      ? (warehouses.find(w => w.id === selectedWarehouseId) || warehouses[0]).nameAr
                      : ((warehouses.find(w => w.id === selectedWarehouseId) || warehouses[0]).nameEn ||
                          (warehouses.find(w => w.id === selectedWarehouseId) || warehouses[0]).nameAr))
                  : currentUser.branchName
              }
            />

            {/* Executive Cmd+K Command Bar Trigger */}
            <button
              type="button"
              className="command-bar-trigger"
              onClick={() => setIsCommandPaletteOpen(true)}
              aria-label={getTranslation(lang, 'ui.header.commandBarPlaceholder')}
            >
              <span className="flex items-center gap-2 min-w-0">
                <Search size={14} className="shrink-0 text-muted-foreground" />
                <span className="truncate">{getTranslation(lang, 'ui.header.commandBarPlaceholder')}</span>
              </span>
              <kbd className="command-bar-kbd" dir="ltr">
                {getTranslation(lang, 'ui.header.commandBarShortcut')}
              </kbd>
            </button>
          </div>

          <div className="topbar-controls">
            {/* Quick Theme Switcher Button */}
            <button
              type="button"
              className="icon-btn-square"
              onClick={() => setTheme(effectiveTheme === 'dark' ? 'light' : 'dark')}
              title={effectiveTheme === 'dark' ? getTranslation(lang, 'ui.header.switchToLight') : getTranslation(lang, 'ui.header.switchToDark')}
            >
              {effectiveTheme === 'dark' ? <Sun size={16} /> : <Moon size={16} />}
            </button>

            {/* Calendar Range Filter */}
            <div className="dropdown-container">
              <button
                type="button"
                className="icon-btn-square"
                onClick={() => toggleMenu('date')}
                title={getTranslation(lang, 'ui.header.dateRangeTitle')}
              >
                <Calendar size={16} />
              </button>

              {activeMenu === 'date' && (
                <div className="dropdown-menu-floating glass-panel fade-in" style={{ width: '185px' }}>
                  {DATE_RANGE_OPTIONS.map((opt) => (
                    <div
                      key={opt.id}
                      className={`dropdown-menu-item ${selectedDateRangeId === opt.id ? 'selected' : ''}`}
                      onClick={() => {
                        setSelectedDateRangeId(opt.id);
                        closeMenu();
                        showToast(getTranslation(lang, opt.key));
                      }}
                    >
                      {getTranslation(lang, opt.key)}
                    </div>
                  ))}
                </div>
              )}
            </div>

            {/* Notification Bell with Dynamic Live Alerts */}
            <div className="notification-bell-container">
              <button
                type="button"
                className="bell-btn"
                onClick={() => toggleMenu('notifications')}
                title={getTranslation(lang, 'ui.header.notificationsTitle')}
              >
                <Bell size={16} />
                {totalNotifications > 0 && (
                  <span className="bell-badge-count">{totalNotifications}</span>
                )}
              </button>

              {activeMenu === 'notifications' && (
                <div className="notification-popover glass-panel fade-in" style={{ minWidth: '260px' }}>
                  {totalNotifications > 0 ? (
                    <>
                      {lowStockCount > 0 && (
                        <div
                          className="notif-line warning clickable"
                          onClick={() => {
                            setActiveNav('Inventory & Items');
                            closeMenu();
                            showToast(getTranslation(lang, 'ui.dashboard.openingLowStockToast'));
                          }}
                        >
                          <AlertTriangle size={14} className="icon-orange shrink-0" />
                          <span>
                            {getTranslation(lang, 'ui.header.lowStockAlerts')} (<span className="tabular-nums">{lowStockCount}</span>)
                          </span>
                        </div>
                      )}
                      {shipmentStats.outboundPicking > 0 && (
                        <div
                          className="notif-line success clickable"
                          onClick={() => {
                            setActiveNav('Outbound (Goods Out)');
                            closeMenu();
                          }}
                        >
                          <Send size={14} className="icon-green shrink-0" />
                          <span>
                            {getTranslation(lang, 'ui.header.pendingDispatchAlerts')} (<span className="tabular-nums">{shipmentStats.outboundPicking}</span>)
                          </span>
                        </div>
                      )}
                      {dueRecurringExpenses.length > 0 && (
                        <div
                          className="notif-line warning clickable"
                          onClick={() => {
                            setExpensesInitialTab('RECURRING');
                            setActiveNav('Operational Expenses');
                            closeMenu();
                          }}
                        >
                          <Clock size={14} className="icon-orange shrink-0" />
                          <span>
                            {getTranslation(lang, 'ui.recurringExpenses.headerDueAlertLabel')} (<span className="tabular-nums">{dueRecurringExpenses.length}</span>)
                          </span>
                        </div>
                      )}
                    </>
                  ) : (
                    <div className="py-3 px-4 text-center flex flex-col items-center gap-1.5">
                      <Bell size={18} className="text-muted-foreground opacity-60" />
                      <span className="text-xs font-semibold text-foreground">
                        {getTranslation(lang, 'ui.header.noNotifications')}
                      </span>
                      <small className="text-[11px] text-emerald-500 font-medium">
                        {getTranslation(lang, 'ui.header.stockBalanced')}
                      </small>
                    </div>
                  )}
                </div>
              )}
            </div>

            {/* Clean UserNav Component */}
            <UserNav
              user={currentUser}
              isAr={isAr}
              onNavigate={(route) => setActiveNav(route)}
              onLogout={handleLogout}
            />
          </div>
        </header>

        {/* Workspace Area: Collapsible Sidebar + Scrollable Main Content */}
        <div className="app-workspace">
          <AppSidebar
            activeNav={activeNav}
            setActiveNav={setActiveNav}
            currentUser={currentUser}
            lang={lang}
            expandedGroups={expandedGroups}
            onToggleGroup={toggleGroup}
            isCollapsed={isSidebarCollapsed}
            onToggleCollapse={handleToggleSidebarCollapse}
          />

          {/* Main Content Viewport */}
          <main className="main-content">
            {/* Dynamic Route Guard: Strict RBAC Permission Check */}
        {!isRouteAllowed(currentUser, activeNav) ? (
          <ForbiddenView
            requestedNav={NAV_TITLES[activeNav] ? (isAr ? NAV_TITLES[activeNav].ar : NAV_TITLES[activeNav].en) : activeNav}
            user={currentUser}
            onNavigateHome={() => {
              const safeNav = getRoleDefaultNav(currentUser.role);
              setActiveNav(safeNav);
            }}
            lang={lang}
          />
        ) : (
          <>
            {/* View 1: Executive Dashboard */}
            {activeNav === 'Dashboard' && (() => {
              const effectivePeriodSales = dashboardSummary ? dashboardSummary.totalRevenue : localDashboardMetrics.periodSales;
              const effectiveInvoicesCount = dashboardSummary ? dashboardSummary.invoicesCount : localDashboardMetrics.invoicesCount;
              const effectiveNetProfit = dashboardSummary ? dashboardSummary.netProfit : localDashboardMetrics.netProfit;
              const effectiveTreasuryCash = dashboardSummary ? dashboardSummary.treasuryCashBalance : localDashboardMetrics.treasuryCash;
              const effectiveTreasuryBank = dashboardSummary ? dashboardSummary.treasuryBankBalance : localDashboardMetrics.treasuryBank;
              const effectiveTreasuryTotal = dashboardSummary ? dashboardSummary.treasuryTotalBalance : localDashboardMetrics.treasuryTotal;
              const effectiveInventoryValuation = dashboardSummary ? dashboardSummary.inventoryValuation : totalStockValuation;
              const effectiveLowStockCount = dashboardSummary ? dashboardSummary.lowStockCount : lowStockCount;
              const effectiveReceivablesBalance = dashboardSummary ? dashboardSummary.receivablesTotalBalance : localDashboardMetrics.receivablesBalance;
              const effectiveReceivablesCount = dashboardSummary ? dashboardSummary.receivablesCustomersCount : localDashboardMetrics.receivablesCustomersCount;
              const effectiveOverdueCount = dashboardSummary ? dashboardSummary.overdueInstallmentsCount : localDashboardMetrics.overdueCount;
              const effectiveOverdueAmount = dashboardSummary ? dashboardSummary.overdueInstallmentsAmount : localDashboardMetrics.overdueAmount;
              const effectiveInstallmentsRemaining = dashboardSummary ? dashboardSummary.totalInstallmentsRemaining : localDashboardMetrics.installmentsRemaining;
              const activePeriodOpt = DATE_RANGE_OPTIONS.find(o => o.id === selectedDateRangeId) || DATE_RANGE_OPTIONS[0];
              const activePeriodLabel = getTranslation(lang, activePeriodOpt.key);

              return (
          <div className="dashboard-tab-content fade-in space-y-5">
            {/* Global Dashboard Period & Warehouse Filter Header */}
            <div
              className="flex flex-wrap items-center justify-between gap-3 bg-card border border-border rounded-2xl px-4 py-3"
              style={{ boxShadow: 'var(--shadow-card)' }}
            >
              {/* Segmented Period Filter */}
              <div className="flex flex-wrap items-center gap-2">
                <div className="flex flex-wrap items-center gap-1 p-1 rounded-xl bg-muted border border-border">
                  {DATE_RANGE_OPTIONS.map((opt) => {
                    const isActive = selectedDateRangeId === opt.id;
                    return (
                      <button
                        key={opt.id}
                        type="button"
                        onClick={() => setSelectedDateRangeId(opt.id)}
                        className={`px-3 py-1.5 rounded-lg text-xs transition-all cursor-pointer border-0 ${
                          isActive
                            ? 'bg-card text-foreground font-bold shadow-xs'
                            : 'bg-transparent text-muted-foreground hover:text-foreground font-medium'
                        }`}
                      >
                        {getTranslation(lang, opt.key)}
                      </button>
                    );
                  })}
                </div>

                {selectedDateRangeId === 'custom' && (
                  <div className="flex items-center gap-2 px-3 py-1.5 rounded-xl bg-muted/50 border border-border">
                    <span className="text-[11px] font-medium text-muted-foreground">{getTranslation(lang, 'ui.dashboard.periodFrom')}</span>
                    <input
                      type="date"
                      dir="ltr"
                      value={customDateFrom}
                      onChange={(e) => setCustomDateFrom(e.target.value)}
                      className="bg-transparent text-xs font-mono text-foreground border-0 outline-none"
                    />
                    <span className="text-[11px] font-medium text-muted-foreground">{getTranslation(lang, 'ui.dashboard.periodTo')}</span>
                    <input
                      type="date"
                      dir="ltr"
                      value={customDateTo}
                      onChange={(e) => setCustomDateTo(e.target.value)}
                      className="bg-transparent text-xs font-mono text-foreground border-0 outline-none"
                    />
                  </div>
                )}
              </div>

              {/* Warehouse Filter */}
              <div className="flex items-center gap-2">
                <WarehouseIcon size={15} className="text-muted-foreground shrink-0" />
                <select
                  value={selectedWarehouseId}
                  onChange={(e) => {
                    setSelectedWarehouseId(e.target.value);
                    saveStoredSelectedWarehouseId(e.target.value);
                  }}
                  className="h-9 rounded-lg border border-border bg-background px-3 text-xs font-semibold text-foreground focus:outline-none focus:border-primary cursor-pointer"
                >
                  {warehouseFilterOptions.map((wh) => (
                    <option key={wh.id} value={wh.id}>
                      {wh.id === 'ALL' ? getTranslation(lang, 'branches.allAccessibleWarehouses') : (isAr ? wh.ar : wh.en)}
                    </option>
                  ))}
                </select>
              </div>
            </div>

            {/* Dashboard Quick Operations Bar */}
            <QuickOperationsBar
              onPos={() => setActiveNav('Cloud POS')}
              onInboundReceipt={() => setActiveNav('Purchases & POs')}
              onNewProduct={() => {
                setAddProductModalMode('new_product');
                setIsAddProductOpen(true);
              }}
              onQuickExpense={() => setIsQuickExpenseOpen(true)}
              onTransfer={() => {
                if (!canAccess('WarehouseTransfers')) {
                  openUpgradeModal('Enterprise', 'ERR_PLAN_FEATURE_LOCKED', undefined, 'WarehouseTransfers');
                  return;
                }
                setIsTransferModalOpen(true);
              }}
              onSerialLookup={isSerialModuleEnabled ? () => {
                setSerialLookupQuery('');
                setActiveNav('Serial & Warranty Tracking');
              } : undefined}
              isAr={isAr}
              lang={lang}
            />

            {/* Operational & System Alerts (Due Recurring Fixed Bills) */}
            <DashboardSystemAlertsPanel
              lang={lang}
              dueRecurringExpenses={dueRecurringExpenses}
              onRefreshDue={refreshDueRecurring}
              onNavigateExpenses={() => {
                setExpensesInitialTab('RECURRING');
                setActiveNav('Operational Expenses');
              }}
            />

            {/* Row 1: Executive Business KPI Cards (Full Localized Numbers) */}
            <div className={`grid grid-cols-1 sm:grid-cols-2 ${canViewProfits ? 'xl:grid-cols-4' : 'xl:grid-cols-3'} gap-4`}>
              {/* KPI 1: Period Sales */}
              <div
                className="kpi-card clickable"
                onClick={() => setActiveNav('Sales Invoices')}
                title={getTranslation(lang, 'ui.dashboard.periodSales')}
              >
                <div className="kpi-card-header">
                  <span className="kpi-card-title">{getTranslation(lang, 'ui.dashboard.periodSales')}</span>
                  <span className="kpi-trend-pill indigo">
                    <ShoppingCart size={12} />
                    <span>{activePeriodLabel}</span>
                  </span>
                </div>
                <div className="kpi-main-number tabular-nums m-0">
                  {formatMoney(effectivePeriodSales)}
                </div>
                <div className="kpi-card-footer text-muted mt-1">
                  <span className="tabular-nums">
                    {formatLatinNumber(effectiveInvoicesCount)} {getTranslation(lang, 'ui.dashboard.invoiceUnit')}
                  </span>
                </div>
              </div>

              {/* KPI 2: Net Profit (Profit/Cost permission only) */}
              {canViewProfits && (
                <div
                  className="kpi-card kpi-card-green clickable"
                  onClick={() => {
                    if (!canAccess('PartnersAndProfitShare')) {
                      openUpgradeModal('Enterprise', 'ERR_PLAN_FEATURE_LOCKED', undefined, 'PartnersAndProfitShare');
                      return;
                    }
                    setActiveNav('Partners & Profit Sharing');
                  }}
                  title={getTranslation(lang, 'ui.dashboard.netProfit')}
                >
                  <div className="kpi-card-header">
                    <span className="kpi-card-title">{getTranslation(lang, 'ui.dashboard.netProfit')}</span>
                    <div className="flex items-center gap-1.5">
                      <span className={`kpi-trend-pill ${effectiveNetProfit >= 0 ? 'positive' : 'warning'}`}>
                        <TrendingUp size={11} />
                        <span>{activePeriodLabel}</span>
                      </span>
                      <button
                        type="button"
                        className="btn-toggle-eye"
                        onClick={(e) => {
                          e.stopPropagation();
                          setShowValuation(!showValuation);
                        }}
                        title={showValuation ? getTranslation(lang, 'ui.dashboard.hideValueTitle') : getTranslation(lang, 'ui.dashboard.showValueTitle')}
                      >
                        {showValuation ? <Eye size={14} /> : <EyeOff size={14} />}
                      </button>
                    </div>
                  </div>
                  <div className={`kpi-main-number tabular-nums m-0 ${effectiveNetProfit < 0 ? 'text-destructive' : ''}`}>
                    {showValuation ? (
                      formatMoney(effectiveNetProfit)
                    ) : (
                      <span className="confidential-masked">
                        •••••••• <span className="confidential-tag">{getTranslation(lang, 'ui.dashboard.confidential')}</span>
                      </span>
                    )}
                  </div>
                  <div className="kpi-card-footer text-muted mt-1">
                    <span>{getTranslation(lang, 'ui.dashboard.netProfitFormula')}</span>
                  </div>
                </div>
              )}

              {/* KPI 3: Treasury Balance */}
              <div
                className="kpi-card clickable"
                onClick={() => setActiveNav('Finance & Treasury')}
                title={getTranslation(lang, 'ui.dashboard.treasuryBalance')}
              >
                <div className="kpi-card-header">
                  <span className="kpi-card-title">{getTranslation(lang, 'ui.dashboard.treasuryBalance')}</span>
                  <span className="kpi-trend-pill positive">
                    <Wallet size={12} />
                    <span>{getTranslation(lang, 'ui.dashboard.trendLive')}</span>
                  </span>
                </div>
                <div className="kpi-main-number tabular-nums m-0">
                  {formatMoney(effectiveTreasuryTotal)}
                </div>
                <div className="kpi-card-footer text-muted mt-1">
                  <span className="tabular-nums">
                    {getTranslation(lang, 'ui.dashboard.cashBreakdown')}: {formatMoney(effectiveTreasuryCash)} • {getTranslation(lang, 'ui.dashboard.bankBreakdown')}: {formatMoney(effectiveTreasuryBank)}
                  </span>
                </div>
              </div>

              {/* KPI 4: Inventory Value & Low Stock */}
              <div
                className={`kpi-card ${effectiveLowStockCount > 0 ? 'kpi-card-orange' : ''} clickable`}
                onClick={() => setActiveNav('Inventory & Items')}
                title={getTranslation(lang, 'ui.dashboard.inventoryAndLowStock')}
              >
                <div className="kpi-card-header">
                  <span className="kpi-card-title">{getTranslation(lang, 'ui.dashboard.inventoryAndLowStock')}</span>
                  <button
                    type="button"
                    className="btn-toggle-eye"
                    onClick={(e) => {
                      e.stopPropagation();
                      if (canViewProfits) {
                        setShowValuation(!showValuation);
                      } else {
                        showToast(getTranslation(lang, 'ui.dashboard.accessRestrictedValuation'));
                      }
                    }}
                    title={showValuation ? getTranslation(lang, 'ui.dashboard.hideValueTitle') : getTranslation(lang, 'ui.dashboard.showValueTitle')}
                  >
                    {showValuation && canViewProfits ? <Eye size={14} /> : <EyeOff size={14} />}
                  </button>
                </div>
                <div className="kpi-main-number tabular-nums m-0">
                  {showValuation && canViewProfits ? (
                    formatMoney(effectiveInventoryValuation)
                  ) : (
                    <span className="confidential-masked">
                      •••••••• <span className="confidential-tag">{getTranslation(lang, 'ui.dashboard.confidential')}</span>
                    </span>
                  )}
                </div>
                <div className="mt-2 flex items-center justify-between gap-2">
                  <button
                    type="button"
                    onClick={(e) => {
                      e.stopPropagation();
                      setActiveNav('Inventory & Items');
                      if (effectiveLowStockCount > 0) {
                        showToast(getTranslation(lang, 'ui.dashboard.openingLowStockToast'));
                      }
                    }}
                    className={`inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-xs font-semibold tabular-nums border cursor-pointer transition-colors ${
                      effectiveLowStockCount > 0
                        ? 'bg-amber-500/10 text-amber-600 dark:text-amber-400 border-amber-500/25 hover:bg-amber-500/20'
                        : 'bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border-emerald-500/25'
                    }`}
                  >
                    {effectiveLowStockCount > 0 ? (
                      <>
                        <AlertTriangle size={12} />
                        <span>
                          {getTranslation(lang, 'ui.dashboard.lowStockPill').replace('{count}', String(effectiveLowStockCount))}
                        </span>
                      </>
                    ) : (
                      <>
                        <CheckCircle2 size={12} />
                        <span>{getTranslation(lang, 'ui.dashboard.healthyStockPill')}</span>
                      </>
                    )}
                  </button>
                </div>
              </div>
            </div>

            {/* Row 2: Weekly Movement Chart + Receivables & Installments Summary */}
            <div className="charts-row">
              <div className="chart-box left-chart">
                <WeeklyStockChart lang={lang} transactions={transactions} />
              </div>

              <div className="chart-box right-chart">
                <DashboardReceivablesCard
                  lang={lang}
                  customerCreditTotal={effectiveReceivablesBalance}
                  creditCustomersCount={effectiveReceivablesCount}
                  overdueInstallmentsCount={effectiveOverdueCount}
                  overdueInstallmentsAmount={effectiveOverdueAmount}
                  totalInstallmentsRemaining={effectiveInstallmentsRemaining}
                  showInstallments={isInstallmentsEnabled}
                  onNavigateCustomers={() => setActiveNav('Customers & Loyalty')}
                  onNavigateInstallments={() => setActiveNav('Installments')}
                />
              </div>
            </div>

            {/* Executive Partners & Profit Sharing Summary (Owner/Manager RBAC only) */}
            <DashboardPartnersWidget
              lang={lang}
              currentUser={currentUser}
              selectedDateRangeId={selectedDateRangeId}
              selectedWarehouseId={selectedWarehouseId}
              customDateFrom={customDateFrom}
              customDateTo={customDateTo}
              onNavigatePartners={() => setActiveNav('Partners & Profit Sharing')}
            />

            {/* Consolidated Side-by-Side Branch Comparison */}
            <BranchComparisonPanel
              lang={lang}
              period={selectedDateRangeId}
              customDateFrom={customDateFrom}
              customDateTo={customDateTo}
              refreshTrigger={invoices.length + financeVersion}
            />

            {/* Row 3: Recent Stock Transactions Table (9 Mandatory Columns & 1-Click Copy ID) */}
            <RecentTransactionsTable
              transactions={filteredTransactions}
              products={products}
              lang={lang}
              onSelectTx={setSelectedTxForModal}
              showToast={showToast}
            />
          </div>
              );
            })()}

        {/* View 2: Inventory & Items */}
        {activeNav === 'Inventory & Items' && (
          <InventoryView
            products={products}
            lang={lang}
            canViewCostPrice={currentUser.canViewCostPrice}
            isReadOnly={currentUser.isReadOnlyCatalog}
            selectedWarehouseId={selectedWarehouseId}
            onSelectWarehouse={(whId) => setSelectedWarehouseId(whId)}
            onEditWarehouse={(whId) => setEditingWarehouseId(whId)}
            onOpenOpeningBalance={() => setActiveNav('Opening Balance')}
            warehouses={warehouses}
            onOpenAddModal={(preselectedWhId) => {
              setAddProductModalMode('new_product');
              if (preselectedWhId) {
                setAddProductTargetWarehouse(preselectedWhId);
              } else if (selectedWarehouseId !== 'ALL') {
                setAddProductTargetWarehouse(selectedWarehouseId);
              }
              setIsAddProductOpen(true);
            }}
            onOpenProductDetails={(prod) => setSelectedProductForModal(prod)}
            onOpenSerialTracking={(prod) => {
              setSerialLookupQuery(prod.sku);
              setActiveNav('Serial & Warranty Tracking');
            }}
            onOpenQuickTransfer={(prod) => {
              setTransferInitialProductId(prod.id);
              setIsTransferModalOpen(true);
            }}
            onUpdateProducts={(updated) => {
              setProducts(updated);
              saveStoredProducts(updated);
            }}
            transactions={transactions}
          />
        )}

        {/* View 3: Transfers & In-Transit */}
        {activeNav === 'Transfers & In-Transit' && (
          <TransfersView 
            lang={lang} 
            products={products} 
            warehouses={warehouses}
            onUpdateProducts={(updated) => {
              setProducts(updated);
              saveStoredProducts(updated);
            }}
            onInventoryMutated={() => setLocalInventoryNonce(v => v + 1)}
          />
        )}

        {/* View: Sales Invoices Register */}
        {(activeNav === 'Sales Invoices' || activeNav === 'Invoices & Billing') && (
          <SalesInvoicesView 
            invoices={invoices}
            products={products}
            lang={lang}
            onOpenCreateModal={() => {
              const liveShift = getStoredActiveShift();
              if (!liveShift || liveShift.status !== 'ACTIVE') {
                showToast(getTranslation(lang, 'ui.invoiceShiftGate.noActiveShiftTitle'));
                return;
              }
              setIsCreateInvoiceOpen(true);
            }}
            onNavigateToCreate={() => {
              const liveShift = getStoredActiveShift();
              if (!liveShift || liveShift.status !== 'ACTIVE') {
                showToast(getTranslation(lang, 'ui.invoiceShiftGate.noActiveShiftTitle'));
                return;
              }
              setActiveNav('Create Invoice');
            }}
            onNavigateToShifts={() => setActiveNav('Shifts & Cash Drawer')}
            onOpenInvoiceDetails={(inv) => setSelectedInvoiceForModal(inv)}
            onEditInvoice={(inv) => {
              setEditingPosInvoice(inv);
              setActiveNav('Cloud POS');
            }}
            onInvoiceReturned={(invoiceId, returnStatus, returnedAmount) => {
              setInvoices((prev) =>
                prev.map((i) =>
                  i.id === invoiceId
                    ? { ...i, returnStatus: returnStatus as SalesInvoice['returnStatus'], returnedAmount: (i.returnedAmount || 0) + returnedAmount }
                    : i
                )
              );
            }}
            onInvoiceCancelled={(invoiceId, reason) => {
              const nowIso = new Date().toISOString();
              setInvoices((prev) =>
                prev.map((i) =>
                  i.id === invoiceId
                    ? {
                        ...i,
                        status: 'cancelled',
                        invoiceStatus: 'CANCELLED',
                        dispatchStatus: 'CANCELLED',
                        fulfillmentStatus: 'CANCELLED',
                        cancelledAt: nowIso,
                        cancelReason: reason,
                      }
                    : i
                )
              );
              window.dispatchEvent(new CustomEvent('zilox_realtime_inventory'));
              window.dispatchEvent(new CustomEvent('zilox_realtime_finance'));
            }}
          />
        )}

        {/* View: Create Invoice Screen (strictly blocked for Storekeeper-only accounts) */}
        {activeNav === 'Create Invoice' && hasPermission('sales.invoices.create') && (
          <CreateInvoiceView 
            products={products}
            warehouses={warehouses}
            lang={lang}
            currentUser={currentUser}
            onInvoiceCreated={async (newInvoice) => {
              const ok = await handleCreateInvoice(newInvoice);
              if (ok) {
                setActiveNav('Sales Invoices');
              }
              return ok;
            }}
            onCancel={() => setActiveNav('Sales Invoices')}
            onNavigateToShifts={() => setActiveNav('Shifts & Cash Drawer')}
          />
        )}

        {/* View: Installments Management (إدارة الأقساط وجدول الاستحقاقات) */}
        {activeNav === 'Installments' && (
          <InstallmentsView lang={lang} />
        )}

        {/* View 5: Cloud POS Terminal */}
        {activeNav === 'Cloud POS' && (
          <PosTerminalView 
            products={products}
            warehouses={warehouses}
            setProducts={setProducts}
            setTransactions={setTransactions}
            setInvoices={setInvoices}
            lang={lang} 
            currentUser={currentUser}
            onNavigateToShifts={() => setActiveNav('Shifts & Cash Drawer')}
            editingInvoice={editingPosInvoice}
            onCancelEditInvoice={() => setEditingPosInvoice(null)}
            onInvoiceUpdated={(invoiceId, newTotal) => {
              setInvoices((prev) =>
                prev.map((i) => (i.id === invoiceId ? { ...i, total: newTotal } : i))
              );
              setEditingPosInvoice(null);
              setActiveNav('Sales Invoices');
            }}
          />
        )}

        {/* View 6: Shifts & Cash Drawer */}
        {activeNav === 'Shifts & Cash Drawer' && (
          <ShiftsView lang={lang} currentUser={currentUser} />
        )}

        {/* View 8: Returns & Warranty */}
        {activeNav === 'Returns & Warranty' && (
          <ReturnsWarrantyView
            lang={lang}
            products={products}
            warehouses={warehouses}
            setProducts={setProducts}
            setTransactions={setTransactions}
            currentUser={currentUser}
          />
        )}

        {/* View 9: Delivery & Logistics */}
        {activeNav === 'Delivery & Logistics' && (
          <DeliveryLogisticsView lang={lang} currentUser={currentUser} showToast={showToast} />
        )}

        {/* View 10: Incoming Purchase Invoices (فواتير الشراء الواردة وتوريد المخزون) */}
        {activeNav === 'Purchases & POs' && (
          <IncomingPurchasesView 
            lang={lang} 
            products={products}
            setProducts={setProducts}
            warehouses={warehouses}
            setTransactions={setTransactions}
            prefillFromPO={poToReceivePrefill}
            onClearPrefill={() => setPoToReceivePrefill(null)}
          />
        )}

        {/* View 10.2: Scheduled Purchase Orders (أوامر الشراء المجدولة) */}
        {activeNav === 'Purchase Orders' && (
          <PurchaseOrdersView 
            lang={lang} 
            products={products}
            warehouses={warehouses}
            onConvertToInvoice={(po) => {
              const convertedItems = (po.items || []).map((it, idx) => ({
                id: `PI-${Date.now()}-${idx + 1}`,
                productId: it.productId,
                sku: it.sku,
                barcode: it.barcode || '',
                nameAr: it.nameAr,
                nameEn: it.nameEn || it.nameAr,
                uom: it.uom || 'قطعة',
                quantity: it.quantity || 1,
                unitCost: it.estimatedUnitCost || 0,
                currentSellingPrice: 0,
                newSellingPrice: Math.round((it.estimatedUnitCost || 0) * 1.3),
                lineTotal: it.lineTotal || 0,
                isNewProduct: false
              }));

              setPoToReceivePrefill({
                supplierId: po.supplierId,
                supplierName: po.supplierName,
                supplierRefNo: po.poNumber,
                destinationWarehouseId: po.targetWarehouseId,
                items: convertedItems,
                notes: `توريد واستلام بضاعة أمر الشراء ${po.poNumber}`,
                sourcePoId: po.id,
                sourcePoNumber: po.poNumber
              });
              setActiveNav('Purchases & POs');
            }}
          />
        )}

        {/* View 11: Customers & Loyalty */}
        {activeNav === 'Customers & Loyalty' && (
          <CustomersLoyaltyView lang={lang} />
        )}

        {/* View 12: Finance & Treasury */}
        {(activeNav === 'Finance & Treasury' || activeNav === 'Finance Vouchers') && (
          <FinanceTreasuryView 
            lang={lang} 
            initialTab={activeNav === 'Finance Vouchers' ? 'VOUCHERS' : 'ACCOUNTS'}
          />
        )}

        {/* View: Operational Expenses */}
        {activeNav === 'Operational Expenses' && (
          <ExpensesView lang={lang} initialTab={expensesInitialTab} />
        )}

        {/* View: Partners & Profit Sharing */}
        {activeNav === 'Partners & Profit Sharing' && (
          <PartnersView lang={lang} />
        )}

        {/* View: Sales Quotations */}
        {activeNav === 'Sales Quotations' && (
          <QuotationsView 
            lang={lang} 
            onNavigateToInvoices={() => setActiveNav('Sales Invoices')}
          />
        )}

        {/* View: Price Lists & Promotions */}
        {activeNav === 'Price Lists & Promotions' && (
          <PriceListsView lang={lang} />
        )}

        {/* View: Purchase Returns */}
        {activeNav === 'Purchase Returns' && (
          <PurchaseReturnsView lang={lang} />
        )}

        {/* View: Serial & Warranty Tracking */}
        {activeNav === 'Serial & Warranty Tracking' && (
          <SerialTrackingView lang={lang} initialSerialLookup={serialLookupQuery} />
        )}

        {/* View: Expiry Radar & Batches */}
        {activeNav === 'Expiry Radar' && (
          <ExpiryRadarView warehouses={warehouses} lang={lang} />
        )}

        {/* View: Opening Balance (Owner/Admin only) */}
        {activeNav === 'Opening Balance' && (
          <OpeningBalanceView
            lang={lang}
            warehouses={warehouses}
            products={products}
            selectedWarehouseId={selectedWarehouseId}
            onCommitted={() => setLocalInventoryNonce(n => n + 1)}
          />
        )}

        {/* View: Warehouses & Racks */}
        {activeNav === 'Warehouses & Racks' && (
          <WarehousesRacksView 
            lang={lang} 
            warehouses={warehouses}
            products={products}
            canViewCostPrice={currentUser.canViewCostPrice}
            selectedWarehouseId={selectedWarehouseId}
            onSelectWarehouse={(whId) => setSelectedWarehouseId(whId)}
            onNavigateToInventory={(whId) => {
              setSelectedWarehouseId(whId);
              setActiveNav('Inventory & Items');
            }}
            onAddWarehouse={handleCreateWarehouse}
            onUpdateWarehouse={handleUpdateWarehouse}
            onDeleteWarehouse={handleDeleteWarehouse}
            onOpenAddGoods={(mode, whId) => {
              if (mode === 'restock') {
                setActiveNav('Purchases & POs');
              } else {
                setAddProductModalMode(mode);
                setAddProductTargetWarehouse(whId);
                setIsAddProductOpen(true);
              }
            }}
          />
        )}

        {/* View: Inbound Goods In (استلام البضائع الواردة - 4-Stage Blind Receiving) */}
        {activeNav === 'Inbound (Goods In)' && (
          <InboundView
            lang={lang}
            warehouses={warehouses}
            onReceiveShipment={(receiptNo) => showToast(getTranslation(lang, 'ui.inboundGoods.successToast').replace('{number}', receiptNo))}
            onOpenNewInbound={() => {
              setActiveNav('Purchases & POs');
            }}
          />
        )}

        {/* View: Outbound Goods Out */}
        {activeNav === 'Outbound (Goods Out)' && (
          <OutboundView 
            lang={lang} 
            onDispatchOrder={(id) => showToast(lang === 'ar' ? `تم اعتماد وصرف الطلبية ${id} بنجاح!` : `Order ${id} packaged & dispatched!`)} 
            onOpenNewDispatch={() => setIsDispatchModalOpen(true)}
            onNavigateToDispatchQueue={() => setActiveNav('Dispatch Queue')}
          />
        )}

        {/* View: Warehouse Dispatch Queue (طابور مهام أمين المخزن للصرف والتسليم) */}
        {(activeNav === 'Dispatch Queue' || activeNav === 'Warehouse Dispatch Queue' || activeNav === '/warehouse/dispatch-queue') && (
          <WarehouseDispatchQueueView 
            lang={lang}
            currentUser={currentUser}
            warehouses={warehouses}
            setProducts={setProducts}
            setTransactions={setTransactions}
            setInvoices={setInvoices}
            showToast={showToast}
          />
        )}

        {/* View 4: Stock Counts */}
        {activeNav === 'Stock Counts' && (
          <StockCountsView 
            lang={lang} 
            products={products}
            warehouses={warehouses}
            onBulkReconcileStock={handleBulkReconcileStock}
            currentUser={currentUser}
          />
        )}

        {/* View: Suppliers */}
        {activeNav === 'Suppliers' && (
          <SuppliersView lang={lang} />
        )}

        {/* View 13: Reports */}
        {activeNav === 'Reports' && (
          <ReportsView 
            lang={lang} 
            onOpenAiAssistant={() => setIsCopilotOpen(true)}
            tenantPlan={currentUser?.plan as any}
          />
        )}

        {/* View: Branches Management */}
        {activeNav === 'Branches Management' && (
          <BranchesManagementView
            lang={lang}
            currentUser={currentUser}
          />
        )}

        {/* View: Users & Staff Management (Manager / Admin RBAC) */}
        {activeNav === 'Users & Staff' && (
          <UsersStaffView 
            currentUser={currentUser}
            lang={lang}
            showToast={showToast}
          />
        )}

        {/* View: System Audit Trail & Activity Log */}
        {activeNav === 'Audit Log' && (
          <AuditLogView lang={lang} />
        )}

        {/* View 14: System Settings (Admin/Owner Only) */}
        {activeNav === 'Settings' && (
          <SettingsView lang={lang} warehouses={warehouses} currentUser={currentUser} mode="system" />
        )}

        {/* View 15: Personal Account Settings (All Authenticated Users including Cashiers) */}
        {activeNav === 'My Settings' && (
          <SettingsView lang={lang} warehouses={warehouses} currentUser={currentUser} mode="personal" />
        )}
      </>
    )}
  </main>
</div>


      {/* Transaction Details Modal */}
      <TransactionModal
        transaction={selectedTxForModal}
        onClose={() => setSelectedTxForModal(null)}
        lang={lang}
      />

      {/* Barcode Scanner Modal */}
      <BarcodeScannerModal
        isOpen={isScannerOpen}
        onClose={() => setIsScannerOpen(false)}
        products={products}
        initialBarcode={scannerInitialBarcode}
        lang={lang}
        onAdjustStock={handleAdjustStock}
        onOpenAdjustment={hasPermission('inventory.stock.adjust') ? (prod) => {
          setIsScannerOpen(false);
          setAdjustingProductForModal(prod);
        } : undefined}
      />

      {/* Product Details & Printable Barcode Modal */}
      <ProductDetailsModal
        product={selectedProductForModal}
        isOpen={selectedProductForModal !== null}
        onClose={() => setSelectedProductForModal(null)}
        lang={lang}
        onAdjustStock={handleAdjustStock}
        onOpenAdjustment={hasPermission('inventory.stock.adjust') ? (prod) => {
          setSelectedProductForModal(null);
          setAdjustingProductForModal(prod);
        } : undefined}
      />

      {/* Certified Stock Adjustment Modal (Audit Compliant) */}
      {hasPermission('inventory.stock.adjust') && (
        <StockAdjustmentModal
          product={adjustingProductForModal}
          isOpen={adjustingProductForModal !== null}
          onClose={() => setAdjustingProductForModal(null)}
          warehouses={warehouses}
          lang={lang}
          onAdjustmentSuccess={(updatedProduct) => {
            setProducts(prev => prev.map(p => p.id === updatedProduct.id ? updatedProduct : p));
            setAdjustingProductForModal(null);
          }}
        />
      )}

      {/* Invoice Details & Printable A4 Tax Modal */}
      <InvoiceDetailsModal
        invoice={selectedInvoiceForModal}
        isOpen={selectedInvoiceForModal !== null}
        onClose={() => setSelectedInvoiceForModal(null)}
        lang={lang}
      />

      {/* Create Sales Invoice Modal */}
      {isCreateInvoiceOpen && hasPermission('sales.invoices.create') && (
        <CreateInvoiceModal
          isOpen={isCreateInvoiceOpen}
          onClose={() => setIsCreateInvoiceOpen(false)}
          products={products}
          warehouses={warehouses}
          lang={lang}
          onCreateInvoice={handleCreateInvoice}
          onNavigateToShifts={() => setActiveNav('Shifts & Cash Drawer')}
        />
      )}

      {/* Inter-Warehouse Transfer Modal */}
      <InterWarehouseTransferModal
        isOpen={isTransferModalOpen}
        onClose={() => {
          setIsTransferModalOpen(false);
          setTransferInitialProductId(undefined);
        }}
        products={products}
        warehouses={warehouses}
        lang={lang}
        initialProductId={transferInitialProductId}
        onTransfer={handleTransferStock}
      />

      {/* Outbound Dispatch Modal */}
      <OutboundDispatchModal
        isOpen={isDispatchModalOpen}
        onClose={() => setIsDispatchModalOpen(false)}
        products={products}
        lang={lang}
        onDispatch={handleOutboundDispatch}
      />

      {/* Add Product & Inbound Goods Modal */}
      <AddProductModal
        isOpen={isAddProductOpen}
        onClose={() => setIsAddProductOpen(false)}
        warehouses={warehouses}
        products={products}
        lang={lang}
        initialMode={addProductModalMode}
        initialWarehouseId={addProductTargetWarehouse}
        onAddProduct={(newProd) => {
          setProducts(prev => {
            const updated = [newProd, ...prev];
            saveStoredProducts(updated);
            return updated;
          });
          if (!newProd.isBundle && Number(newProd.currentStock) > 0) {
            const nowIso = new Date().toISOString();
            const openId = `MOV-OPEN-${nowIso.slice(0, 10).replace(/-/g, '')}-${Math.floor(1000 + Math.random() * 9000)}`;
            const newTx: TransactionDetail = {
              id: openId,
              sku: newProd.sku,
              productName: newProd.nameAr,
              type: 'Inbound',
              qty: newProd.currentStock,
              unit: newProd.unit || (isAr ? 'قطعة' : 'unit'),
              location: newProd.warehouseName,
              fromLocation: isAr ? 'رصيد افتتاحي — مورد معتمد' : 'Opening Stock — Supplier',
              toLocation: newProd.warehouseName,
              status: 'Received',
              timestamp: nowIso,
              movementDate: nowIso,
              createdAt: nowIso,
              date: nowIso,
              referenceNo: newProd.sku,
              operator: currentUser?.fullName || currentUser?.username || (isAr ? 'مسؤول الاستلام' : 'Receiver Officer')
            };
            setTransactions(prev => {
              const updated = [newTx, ...prev];
              saveStoredTransactions(updated);
              return updated;
            });
          }
          showToast(lang === 'ar' ? `تم تسجيل وحفظ الصنف (${newProd.nameAr}) في النظام بنجاح!` : `Saved ${newProd.nameAr} to inventory!`);
        }}
        onRestockProduct={handleRestockProduct}
      />
      {/* Gemini AI Copilot Modal */}
      <GeminiCopilotModal
        isOpen={isCopilotOpen}
        onClose={() => setIsCopilotOpen(false)}
        products={products}
        invoices={invoices}
        lang={lang}
        plan={currentUser?.plan as any}
        companyName={currentUser?.tenantName}
      />

      {/* Global Edit Warehouse Modal */}
      {editingWarehouse && (
        <EditWarehouseModal
          lang={lang}
          warehouse={editingWarehouse}
          isOpen={!!editingWarehouse}
          onClose={() => setEditingWarehouseId(null)}
          onUpdateWarehouse={(id, updates) => {
            handleUpdateWarehouse(id, updates);
            setEditingWarehouseId(null);
          }}
        />
      )}

      {/* Global Cmd+K Executive Command Palette */}
      <CommandPaletteModal
        isOpen={isCommandPaletteOpen}
        onClose={() => setIsCommandPaletteOpen(false)}
        lang={lang}
        currentUser={currentUser}
        products={products}
        invoices={invoices}
        onNavigate={(navId) => {
          if (navId !== 'Serial & Warranty Tracking') {
            setSerialLookupQuery('');
          }
          setActiveNav(navId);
        }}
        onSelectProduct={(prod) => setSelectedProductForModal(prod)}
        onSelectInvoice={(inv) => setSelectedInvoiceForModal(inv)}
        onLookupSerial={(serial) => {
          setSerialLookupQuery(serial);
          setActiveNav('Serial & Warranty Tracking');
        }}
        onNewSale={() => {
          if (hasPermission('sales.invoices.create')) {
            setIsCreateInvoiceOpen(true);
          } else {
            showToast(getTranslation(lang, 'ui.salesInvoiceForm.forbiddenCreate'));
          }
        }}
        onNewExpense={() => setIsQuickExpenseOpen(true)}
        onNewProduct={() => {
          setAddProductModalMode('new_product');
          setIsAddProductOpen(true);
        }}
      />

      {/* Quick Expense Modal */}
      <QuickExpenseModal
        isOpen={isQuickExpenseOpen}
        onClose={() => setIsQuickExpenseOpen(false)}
        lang={lang}
      />
    </div>
  );
}

export default function App() {
  return (
    <SettingsProvider>
      <ErrorBoundary>
        <ZiloxRealtimeProvider>
          <TenantPlanProvider>
            <BranchProvider>
              <DashboardApp />
              <SubscriptionUpgradeModal />
            </BranchProvider>
          </TenantPlanProvider>
        </ZiloxRealtimeProvider>
      </ErrorBoundary>
      <Toaster position="top-center" richColors closeButton />
    </SettingsProvider>
  );
}
