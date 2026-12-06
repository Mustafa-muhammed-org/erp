import { UserProfile, PermissionKey, CompanyFeatures } from '../types/rbac';
import { PlanFeatureKey, SubscriptionPlan } from '../types/subscription';

export interface NavItemDef {
  id: string;
  titleAr: string;
  titleEn: string;
  path: string;
  requiredPermission: PermissionKey;
  requiredFeature?: keyof CompanyFeatures;
  planFeature?: PlanFeatureKey;
  requiredPlan?: SubscriptionPlan;
  badge?: string;
  badgeEn?: string;
  badgeClass?: string;
}

export interface NavGroupDef {
  key: string;
  titleAr: string;
  titleEn: string;
  iconName: 'Zap' | 'ShoppingCart' | 'ShoppingBag' | 'Truck' | 'Package' | 'Box' | 'Wallet' | 'Settings';
  requiredFeature?: keyof CompanyFeatures;
  items: NavItemDef[];
}

export const MAIN_DASHBOARD_ITEM: NavItemDef = {
  id: 'Dashboard',
  titleAr: 'لوحة القيادة والمؤشرات',
  titleEn: 'Dashboard & Live KPIs',
  path: '/dashboard',
  requiredPermission: 'dashboard.view'
};

export function isFeatureAllowed(
  features?: CompanyFeatures, 
  requiredFeature?: keyof CompanyFeatures
): boolean {
  if (!requiredFeature) return true;
  if (requiredFeature === 'enableSerialNumbers') {
    return Boolean(features?.enableSerialNumbers ?? features?.enableSerialTrackingModule);
  }
  if (!features) return true;
  return features[requiredFeature] !== false;
}

export const NAVIGATION_GROUPS: NavGroupDef[] = [
  // [1] قسم: نقاط البيع
  {
    key: 'pos',
    titleAr: 'نقاط البيع',
    titleEn: 'Point of Sale',
    iconName: 'Zap',
    requiredFeature: 'enablePOS',
    items: [
      {
        id: 'Cloud POS',
        titleAr: 'شاشة البيع',
        titleEn: 'POS Screen',
        path: '/pos',
        requiredPermission: 'pos.terminal.access',
        requiredFeature: 'enablePOS',
      },
      {
        id: 'Shifts & Cash Drawer',
        titleAr: 'الورديات',
        titleEn: 'Shifts',
        path: '/shifts',
        requiredPermission: 'shifts.manage',
        requiredFeature: 'enablePOS',
      }
    ]
  },

  // [2] قسم: المبيعات
  {
    key: 'sales',
    titleAr: 'المبيعات',
    titleEn: 'Sales',
    iconName: 'ShoppingCart',
    items: [
      {
        id: 'Sales Invoices',
        titleAr: 'فواتير المبيعات',
        titleEn: 'Sales Invoices',
        path: '/invoices',
        requiredPermission: 'invoices.manage'
      },
      {
        id: 'Sales Quotations',
        titleAr: 'عروض الأسعار',
        titleEn: 'Sales Quotations',
        path: '/sales/quotations',
        requiredPermission: 'quotations.manage',
        requiredFeature: 'enableQuotations',
        planFeature: 'Quotations',
        requiredPlan: 'Pro'
      },
      {
        id: 'Price Lists & Promotions',
        titleAr: 'تسعير الكميات والحزم',
        titleEn: 'Quantity Pricing & Bundles',
        path: '/sales/price-lists',
        requiredPermission: 'pricelists.manage',
        requiredFeature: 'enablePriceLists',
        planFeature: 'VolumePricingAndBundles',
        requiredPlan: 'Pro'
      },
      {
        id: 'Installments',
        titleAr: 'إدارة الأقساط',
        titleEn: 'Installments',
        path: '/sales/installments',
        requiredPermission: 'invoices.manage',
        requiredFeature: 'enableInstallments',
        planFeature: 'Installments',
        requiredPlan: 'Pro'
      },
      {
        id: 'Returns & Warranty',
        titleAr: 'المرتجعات',
        titleEn: 'Returns',
        path: '/returns',
        requiredPermission: 'returns.manage'
      },
      {
        id: 'Repairs Workshop',
        titleAr: 'ورشة الصيانة',
        titleEn: 'Repair Workshop',
        path: '/repairs',
        requiredPermission: 'repairs.tickets.view',
        planFeature: 'MaintenanceWorkshop',
        requiredPlan: 'Pro'
      },
      {
        id: 'Customers & Loyalty',
        titleAr: 'العملاء',
        titleEn: 'Customers',
        path: '/customers',
        requiredPermission: 'customers.manage'
      },
      {
        id: 'Delivery & Logistics',
        titleAr: 'الشحن والتوصيل',
        titleEn: 'Delivery & Logistics',
        path: '/delivery',
        requiredPermission: 'delivery.orders.view_assigned',
        badge: 'COD',
        badgeEn: 'COD'
      }
    ]
  },

  // [3] قسم: المشتريات
  {
    key: 'purchases',
    titleAr: 'المشتريات',
    titleEn: 'Purchases',
    iconName: 'Truck',
    items: [
      {
        id: 'Purchases & POs',
        titleAr: 'فواتير المشتريات',
        titleEn: 'Purchase Bills',
        path: '/purchases',
        requiredPermission: 'purchases.manage'
      },
      {
        id: 'Purchase Returns',
        titleAr: 'مرتجعات المشتريات',
        titleEn: 'Purchase Returns',
        path: '/purchases/returns',
        requiredPermission: 'purchases.returns',
        requiredFeature: 'enablePurchaseReturns'
      },
      {
        id: 'Purchase Orders',
        titleAr: 'أوامر الشراء',
        titleEn: 'Purchase Orders',
        path: '/purchases/orders',
        requiredPermission: 'purchases.orders.manage' as PermissionKey,
        planFeature: 'PurchaseOrders',
        requiredPlan: 'Enterprise'
      },
      {
        id: 'Suppliers',
        titleAr: 'الموردون',
        titleEn: 'Suppliers',
        path: '/suppliers',
        requiredPermission: 'purchases.suppliers.manage' as PermissionKey
      }
    ]
  },

  // [4] قسم: المخزون
  {
    key: 'warehouse',
    titleAr: 'المخزون',
    titleEn: 'Inventory',
    iconName: 'Box',
    items: [
      {
        id: 'Inventory & Items',
        titleAr: 'المنتجات',
        titleEn: 'Products',
        path: '/items',
        requiredPermission: 'inventory.view'
      },
      {
        id: 'Serial & Warranty Tracking',
        titleAr: 'الأرقام التسلسلية والضمان',
        titleEn: 'Serials & Warranty',
        path: '/inventory/serials',
        requiredPermission: 'serials.manage',
        requiredFeature: 'enableSerialNumbers',
        planFeature: 'SerialTracking',
        requiredPlan: 'Pro'
      },
      {
        id: 'Expiry Radar',
        titleAr: 'رادار الصلاحية والدفعات',
        titleEn: 'Expiry Radar & Batches',
        path: '/inventory/expiry-radar',
        requiredPermission: 'inventory.batches.view' as PermissionKey
      },
      {
        id: 'Transfers & In-Transit',
        titleAr: 'المناقلات المخزنية',
        titleEn: 'Stock Transfers',
        path: '/transfers',
        requiredPermission: 'transfers.manage',
        requiredFeature: 'multiWarehouse',
        planFeature: 'WarehouseTransfers',
        requiredPlan: 'Enterprise'
      },
      {
        id: 'Stock Counts',
        titleAr: 'الجرد والتسويات',
        titleEn: 'Audits & Adjustments',
        path: '/stock-counts',
        requiredPermission: 'stock_counts.manage'
      },
      {
        id: 'Opening Balance',
        titleAr: 'الرصيد الافتتاحي',
        titleEn: 'Opening Balance',
        path: '/inventory/opening-balance',
        requiredPermission: 'inventory.opening_balance.manage'
      },
      {
        id: 'Warehouses & Racks',
        titleAr: 'المستودعات والرفوف',
        titleEn: 'Warehouses & Racks',
        path: '/warehouses',
        requiredPermission: 'inventory.manage',
        requiredFeature: 'multiWarehouse',
      },
      {
        id: 'Inbound (Goods In)',
        titleAr: 'استلام البضائع الواردة',
        titleEn: 'Inbound Goods Receipt',
        path: '/warehouse/inbound',
        requiredPermission: 'inventory.receiving.manage'
      },
      {
        id: 'Dispatch Queue',
        titleAr: 'أوامر التجهيز والصرف',
        titleEn: 'Dispatch Orders',
        path: '/warehouse/dispatch-queue',
        requiredPermission: 'transfers.manage',
        requiredFeature: 'multiWarehouse',
        planFeature: 'DispatchOrders',
        requiredPlan: 'Enterprise'
      }
    ]
  },

  // [5] قسم: الخزينة والمالية
  {
    key: 'finance',
    titleAr: 'الخزينة والمالية',
    titleEn: 'Treasury & Finance',
    iconName: 'Wallet',
    items: [
      {
        id: 'Finance & Treasury',
        titleAr: 'الصناديق والبنوك',
        titleEn: 'Cash & Banks',
        path: '/finance',
        requiredPermission: 'finance.ledger'
      },
      {
        id: 'Operational Expenses',
        titleAr: 'المصروفات التشغيلية',
        titleEn: 'Operational Expenses',
        path: '/finance/expenses',
        requiredPermission: 'expenses.manage',
        requiredFeature: 'enableExpenses'
      },
      {
        id: 'Finance Vouchers',
        titleAr: 'سندات القبض والصرف',
        titleEn: 'Receipt & Payment Vouchers',
        path: '/finance/vouchers',
        requiredPermission: 'finance.ledger'
      },
      {
        id: 'Partners & Profit Sharing',
        titleAr: 'الشركاء وتوزيع الأرباح',
        titleEn: 'Partners & Profit Sharing',
        path: '/finance/partners',
        requiredPermission: 'finance.partners.manage',
        planFeature: 'PartnersAndProfitShare',
        requiredPlan: 'Enterprise'
      }
    ]
  },

  // [6] قسم: الإدارة والتقارير
  {
    key: 'system',
    titleAr: 'الإدارة والتقارير',
    titleEn: 'Administration & Reports',
    iconName: 'Settings',
    items: [
      {
        id: 'Reports',
        titleAr: 'التقارير والتحليلات الذكية',
        titleEn: 'Executive Reports & AI',
        path: '/reports',
        requiredPermission: 'reports.executive',
        planFeature: 'AiExecutiveAdvisor',
        requiredPlan: 'Pro'
      },
      {
        id: 'Branches Management',
        titleAr: 'إدارة الفروع',
        titleEn: 'Branches Management',
        path: '/branches',
        requiredPermission: 'system.settings.manage'
      },
      {
        id: 'Users & Staff',
        titleAr: 'المستخدمون والصلاحيات',
        titleEn: 'Users & Permissions',
        path: '/users-staff',
        requiredPermission: 'system.users.manage',
        badge: 'أمان',
        badgeEn: 'Security',
        badgeClass: 'accent'
      },
      {
        id: 'Audit Log',
        titleAr: 'سجل التدقيق والرقابة',
        titleEn: 'Audit Log',
        path: '/admin/audit-logs',
        requiredPermission: 'system.audit.view',
        planFeature: 'AuditLog',
        requiredPlan: 'Enterprise'
      },
      {
        id: 'Settings',
        titleAr: 'الإعدادات العامة',
        titleEn: 'General Settings',
        path: '/settings',
        requiredPermission: 'system.settings.manage'
      }
    ]
  }
];

export function resolveUserPermissions(user?: UserProfile | null): string[] {
  if (!user) return [];
  const raw = user.permissions ?? user.permissionsList;
  return Array.isArray(raw) ? raw : [];
}

const ROUTE_PATH_ALIASES: Record<string, string> = {
  '/dashboard': 'Dashboard',
  '/pos': 'Cloud POS',
  '/shifts': 'Shifts & Cash Drawer',
  '/pos/shifts': 'Shifts & Cash Drawer',
  '/invoices': 'Sales Invoices',
  '/sales/invoices': 'Sales Invoices',
  '/delivery': 'Delivery & Logistics',
  '/sales/delivery': 'Delivery & Logistics',
  '/purchases': 'Purchases & POs',
  '/purchases/bills': 'Purchases & POs',
  '/purchases/returns': 'Purchase Returns',
  '/purchases/orders': 'Purchase Orders',
  '/purchases/suppliers': 'Suppliers',
  '/suppliers': 'Suppliers',
  '/items': 'Inventory & Items',
  '/inventory': 'Inventory & Items',
  '/inventory/products': 'Inventory & Items',
  '/inventory/serials': 'Serial & Warranty Tracking',
  '/inventory/expiry-radar': 'Expiry Radar',
  '/transfers': 'Transfers & In-Transit',
  '/inventory/transfers': 'Transfers & In-Transit',
  '/stock-counts': 'Stock Counts',
  '/inventory/adjustments': 'Stock Counts',
  '/warehouses': 'Warehouses & Racks',
  '/inventory/warehouses': 'Warehouses & Racks',
  '/inventory/opening-balance': 'Opening Balance',
  '/warehouse/dispatch-queue': 'Dispatch Queue',
  '/inventory/dispatch': 'Dispatch Queue',
  '/finance': 'Finance & Treasury',
  '/finance/accounts': 'Finance & Treasury',
  '/finance/expenses': 'Operational Expenses',
  '/finance/vouchers': 'Finance Vouchers',
  '/finance/partners': 'Partners & Profit Sharing',
  '/reports': 'Reports',
  '/branches': 'Branches Management',
  '/settings/branches': 'Branches Management',
  '/users-staff': 'Users & Staff',
  '/admin/users': 'Users & Staff',
  '/admin/audit-logs': 'Audit Log',
  '/settings': 'Settings',
  '/admin/settings': 'Settings',
  '/my-settings': 'My Settings',
  '/account/settings': 'My Settings',
};

export function resolveNavIdFromPath(pathname: string): string | null {
  const normalized = pathname.toLowerCase().replace(/\/+$/, '') || '/';
  if (normalized === '/' || normalized === '/dashboard') {
    return null;
  }
  for (const group of NAVIGATION_GROUPS) {
    const matchedItem = group.items.find(it => it.path.toLowerCase() === normalized);
    if (matchedItem) return matchedItem.id;
  }
  return ROUTE_PATH_ALIASES[normalized] || null;
}

export function resolvePathFromNavId(navId: string): string {
  if (navId === 'Dashboard' || navId === '/' || navId === '/dashboard') {
    return MAIN_DASHBOARD_ITEM.path;
  }
  for (const group of NAVIGATION_GROUPS) {
    const matchedItem = group.items.find(it => it.id === navId);
    if (matchedItem) return matchedItem.path;
  }
  if (navId === 'My Settings') {
    return '/my-settings';
  }
  if (navId === 'Invoices & Billing' || navId === 'Create Invoice' || navId === 'Sales Invoices') {
    return '/invoices';
  }
  return MAIN_DASHBOARD_ITEM.path;
}

export function checkUserHasPermission(permissions: string[] | undefined | null, required: string): boolean {
  if (!required) return true;
  const safeList = Array.isArray(permissions) ? permissions : [];
  const set = new Set(safeList.map(p => String(p).toLowerCase().trim()));
  const target = required.toLowerCase().trim();

  if (set.has(target) || set.has('*') || set.has('all')) return true;

  switch (target) {
    case 'pos.terminal.access':
    case 'pos.terminal':
      return set.has('pos.terminal.access') || set.has('pos.terminal');
    case 'shifts.manage':
    case 'pos.shifts.manage':
      return set.has('pos.shifts.manage') || set.has('shifts.manage');
    case 'invoices.manage':
      return set.has('sales.invoices.view') || set.has('sales.invoices.create') || set.has('invoices.manage');
    case 'sales.invoices.view':
      return set.has('sales.invoices.view') || set.has('invoices.manage');
    case 'sales.invoices.create':
      return set.has('sales.invoices.create') || set.has('invoices.manage');
    case 'returns.manage':
    case 'sales.returns.manage':
      return set.has('sales.returns.manage') || set.has('returns.manage');
    case 'customers.manage':
    case 'sales.customers.manage':
      return set.has('sales.customers.manage') || set.has('customers.manage');
    case 'purchases.manage':
    case 'purchases.bills.view':
    case 'purchases.bills.create':
      return set.has('purchases.bills.view') || set.has('purchases.bills.create') || set.has('purchases.manage');
    case 'purchases.orders.manage':
      return set.has('purchases.orders.manage') || set.has('purchases.manage');
    case 'purchases.suppliers.manage':
      return set.has('purchases.suppliers.manage') || set.has('purchases.manage');
    case 'purchases.returns':
    case 'purchases.returns.view':
      return set.has('purchases.returns.view') || set.has('purchases.returns.create') || set.has('purchases.returns') || set.has('purchases.manage');
    case 'quotations.manage':
    case 'sales.quotations.view':
      return set.has('sales.quotations.view') || set.has('sales.quotations.create') || set.has('quotations.manage');
    case 'pricelists.manage':
    case 'sales.pricelists.view':
      return set.has('sales.pricelists.view') || set.has('sales.pricelists.manage') || set.has('pricelists.manage');
    case 'inventory.view':
    case 'inventory.items.view':
      return set.has('inventory.items.view') || set.has('inventory.view');
    case 'inventory.prices.view':
    case 'inventory.view_prices':
      return set.has('inventory.prices.view') || set.has('inventory.view_prices') || set.has('inventory.cost_price.view');
    case 'inventory.valuation.view':
    case 'inventory.view_valuation':
      return set.has('inventory.valuation.view') || set.has('inventory.view_valuation') || set.has('inventory.cost_price.view');
    case 'serials.manage':
    case 'inventory.serials.view':
    case 'inventory.serials.manage':
      return set.has('inventory.serials.view') || set.has('inventory.serials.manage') || set.has('serials.manage');
    case 'inventory.manage':
    case 'inventory.items.create':
    case 'inventory.items.edit':
    case 'inventory.items.delete':
      return set.has('inventory.items.create') || set.has('inventory.items.edit') || set.has('inventory.items.delete') || set.has('inventory.warehouses.manage') || set.has('inventory.manage');
    case 'inventory.items.import':
      return set.has('inventory.items.import');
    case 'inventory.stock.approve_adjustment':
      return set.has('inventory.stock.approve_adjustment');
    case 'inventory.opening_balance.manage':
      return set.has('inventory.opening_balance.manage');
    case 'warehouses.manage':
      return set.has('warehouses.manage');
    case 'transfers.manage':
    case 'inventory.transfers.manage':
      return set.has('inventory.transfers.manage') || set.has('transfers.manage') || set.has('logistics.dispatch');
    case 'delivery.orders.view_assigned':
      return set.has('delivery.orders.view_assigned') || set.has('delivery.orders.view_all') || set.has('logistics.dispatch');
    case 'delivery.orders.view_all':
      return set.has('delivery.orders.view_all') || set.has('logistics.dispatch');
    case 'delivery.orders.assign':
    case 'delivery.orders.update_status':
    case 'delivery.cod.collect':
    case 'delivery.cod.settle':
    case 'delivery.stock.return':
    case 'delivery.providers.manage':
      return set.has(target);
    case 'stock_counts.manage':
    case 'inventory.stock_counts.manage':
      return set.has('inventory.stock_counts.manage') || set.has('stock_counts.manage');
    case 'finance.ledger':
    case 'treasury.accounts.view':
      return set.has('treasury.accounts.view') || set.has('finance.ledger');
    case 'expenses.manage':
    case 'treasury.expenses.view':
      return set.has('treasury.expenses.view') || set.has('treasury.expenses.create') || set.has('treasury.expenses.approve') || set.has('expenses.manage') || set.has('finance.ledger');
    case 'finance.partners.manage':
    case 'treasury.partners.manage':
      return set.has('treasury.partners.manage') || set.has('finance.partners.manage') || set.has('partners.manage');
    case 'reports.executive':
    case 'reports.executive.view':
      return set.has('reports.executive.view') || set.has('reports.executive');
    case 'dashboard.view':
    case 'system.dashboard.view':
      return set.has('system.dashboard.view') || set.has('dashboard.view');
    case 'settings.audit':
    case 'system.audit.view':
      return set.has('system.audit.view') || set.has('settings.audit');
    case 'system.users.manage':
      return set.has('system.users.manage') || set.has('settings.audit');
    case 'system.settings.manage':
      return set.has('system.settings.manage') || set.has('settings.audit');
    default:
      return false;
  }
}

export function isRouteAllowed(user: UserProfile, routeId: string): boolean {
  if (user.role === 'PlatformSuperAdmin') return true;

  // Tenant Feature Flags Guard
  if (user.features) {
    if ((routeId === 'Cloud POS' || routeId === 'POS Terminal' || routeId === '/pos' || routeId === 'Shifts & Cash Drawer' || routeId === '/shifts') && user.features.enablePOS === false) {
      return false;
    }
    if ((routeId === 'Installments' || routeId === '/sales/installments') && user.features.enableInstallments === false) {
      return false;
    }
    if ((routeId === 'Transfers & In-Transit' || routeId === '/transfers' || routeId === 'Warehouses & Racks' || routeId === '/warehouses' || routeId === 'Dispatch Queue' || routeId === '/warehouse/dispatch-queue') && user.features.multiWarehouse === false) {
      return false;
    }
  }

  if (user.role === 'SuperAdmin') return true;

  if (routeId === 'My Settings' || routeId === '/my-settings' || routeId === '/account/settings') {
    return true;
  }

  const userPerms = resolveUserPermissions(user);

  if (routeId === 'Dashboard') {
    return checkUserHasPermission(userPerms, 'dashboard.view');
  }

  if (routeId === 'Cloud POS' || routeId === 'POS Terminal' || routeId === '/pos') {
    return checkUserHasPermission(userPerms, 'pos.terminal.access');
  }

  // Find the item in all groups
  for (const group of NAVIGATION_GROUPS) {
    const item = group.items.find(i => i.id === routeId);
    if (item) {
      return checkUserHasPermission(userPerms, item.requiredPermission);
    }
  }

  // Supporting views & aliases
  if (routeId === 'Create Invoice') {
    return checkUserHasPermission(userPerms, 'sales.invoices.create');
  }

  if (routeId === 'Sales Invoices' || routeId === 'Invoices & Billing') {
    return checkUserHasPermission(userPerms, 'invoices.manage');
  }

  if (routeId === 'Inbound (Goods In)') {
    return checkUserHasPermission(userPerms, 'inventory.receiving.manage');
  }

  if (routeId === 'Opening Balance' || routeId === '/inventory/opening-balance') {
    if (user.role === 'Storekeeper' || user.role === 'Cashier' || user.role === 'BranchManager') {
      return false;
    }
    return user.role === 'Accountant' && checkUserHasPermission(userPerms, 'inventory.opening_balance.manage');
  }

  if (routeId === 'Warehouses & Racks' || routeId === 'Outbound (Goods Out)' || routeId === 'Dispatch Queue') {
    return checkUserHasPermission(userPerms, 'inventory.view') || checkUserHasPermission(userPerms, 'inventory.manage') || checkUserHasPermission(userPerms, 'transfers.manage');
  }

  if (routeId === 'Suppliers') {
    return checkUserHasPermission(userPerms, 'purchases.suppliers.manage');
  }

  if (routeId === 'Purchase Orders') {
    return checkUserHasPermission(userPerms, 'purchases.orders.manage');
  }

  if (routeId === 'Finance Vouchers') {
    return checkUserHasPermission(userPerms, 'finance.ledger');
  }

  return false;
}

export function getPermittedNavigation(user: UserProfile) {
  const isPlatformSuper = user.role === 'PlatformSuperAdmin';
  const isSuper = user.role === 'SuperAdmin' || isPlatformSuper;
  const userPerms = resolveUserPermissions(user);
  const isDashboardAllowed = isSuper || checkUserHasPermission(userPerms, MAIN_DASHBOARD_ITEM.requiredPermission);

  const permittedGroups = NAVIGATION_GROUPS
    .filter(group => isPlatformSuper || isFeatureAllowed(user.features, group.requiredFeature))
    .map(group => {
      const permittedItems = group.items.filter(item => {
        const featureOk = isPlatformSuper || isFeatureAllowed(user.features, item.requiredFeature);
        if (!featureOk) return false;
        if (item.id === 'Opening Balance') {
          if (isSuper) return true;
          if (user.role !== 'Accountant') return false;
          return checkUserHasPermission(userPerms, 'inventory.opening_balance.manage');
        }
        return isSuper || checkUserHasPermission(userPerms, item.requiredPermission);
      });
      return {
        ...group,
        items: permittedItems
      };
    })
    .filter(group => group.items.length > 0);

  return {
    isDashboardAllowed,
    dashboardItem: MAIN_DASHBOARD_ITEM,
    groups: permittedGroups
  };
}

