/**
 * Enterprise Permission-Based Access Control (PBAC) Schema & Catalog
 * Full production definitions across 7 enterprise operational domains.
 */

export type StandardPermissionCode =
  // 1. Point of Sale (POS)
  | 'pos.terminal.access'
  | 'pos.shifts.manage'
  | 'pos.discount.apply'
  | 'pos.price.override'
  | 'pos.drawer.open'

  // 2. Sales & Invoices (Sales)
  | 'sales.invoices.view'
  | 'sales.invoices.create'
  | 'sales.invoices.edit'
  | 'sales.invoices.delete'
  | 'sales.returns.manage'
  | 'sales.customers.manage'
  | 'sales.quotations.view'
  | 'sales.quotations.create'
  | 'sales.quotations.edit'
  | 'sales.quotations.delete'
  | 'sales.quotations.approve'
  | 'sales.quotations.convert'
  | 'sales.pricelists.view'
  | 'sales.pricelists.manage'

  // 3. Purchases & Suppliers (Purchases)
  | 'purchases.bills.view'
  | 'purchases.bills.create'
  | 'purchases.bills.edit'
  | 'purchases.bills.delete'
  | 'purchases.orders.manage'
  | 'purchases.suppliers.manage'
  | 'purchases.returns.view'
  | 'purchases.returns.create'
  | 'purchases.returns.edit'
  | 'purchases.returns.delete'
  | 'purchases.returns.approve'

  // 4. Inventory & Warehouses (Inventory)
  | 'inventory.items.view'
  | 'inventory.items.create'
  | 'inventory.items.edit'
  | 'inventory.items.delete'
  | 'inventory.items.import'
  | 'inventory.prices.view'
  | 'inventory.valuation.view'
  | 'inventory.cost_price.view'
  | 'inventory.transfers.manage'
  | 'inventory.stock.adjust'
  | 'inventory.stock.approve_adjustment'
  | 'inventory.categories.manage'
  | 'inventory.stock_counts.manage'
  | 'inventory.warehouses.manage'
  | 'inventory.receiving.manage'
  | 'warehouses.manage'
  | 'inventory.serials.view'
  | 'inventory.serials.manage'

  // 4b. Unified Delivery & Logistics
  | 'delivery.orders.view_assigned'
  | 'delivery.orders.view_all'
  | 'delivery.orders.assign'
  | 'delivery.orders.update_status'
  | 'delivery.cod.collect'
  | 'delivery.cod.settle'
  | 'delivery.stock.return'
  | 'delivery.providers.manage'

  // 5. Treasury & Cash Management (Treasury)
  | 'treasury.accounts.view'
  | 'treasury.vouchers.manage'
  | 'treasury.cashboxes.manage'
  | 'treasury.debts.view'
  | 'treasury.expenses.view'
  | 'treasury.expenses.create'
  | 'treasury.expenses.edit'
  | 'treasury.expenses.delete'
  | 'treasury.expenses.approve'
  | 'treasury.partners.manage'

  // 6. Reports & Analytics (Reports)
  | 'reports.executive.view'
  | 'reports.sales.view'
  | 'reports.inventory.view'
  | 'reports.financial.view'

  // 7. System & Settings (System)
  | 'system.dashboard.view'
  | 'system.users.manage'
  | 'system.permissions.manage'
  | 'system.audit.view'
  | 'system.settings.manage';

export interface PermissionDefinition {
  code: string;
  group: 'pos' | 'sales' | 'purchases' | 'inventory' | 'delivery' | 'treasury' | 'reports' | 'system';
  nameAr: string;
  nameEn: string;
  descriptionAr: string;
  descriptionEn: string;
}

export interface PermissionGroupSection {
  key: 'pos' | 'sales' | 'purchases' | 'inventory' | 'delivery' | 'treasury' | 'reports' | 'system';
  titleAr: string;
  titleEn: string;
  iconName: 'Zap' | 'ShoppingCart' | 'ShoppingBag' | 'Package' | 'Truck' | 'Wallet' | 'FileText' | 'ShieldCheck';
  permissions: PermissionDefinition[];
}

export interface UpdateUserPermissionsRequest {
  permissions: string[];
}

export interface UserPermissionsResponse {
  userId: string;
  username: string;
  role: string;
  permissions: string[];
  updatedAt: string;
}

// =========================================================================
// Standard Permission Presets
// =========================================================================

export const CASHIER_DEFAULT_PERMISSIONS: string[] = [
  'pos.terminal.access',
  'pos.shifts.manage',
  'pos.discount.apply',
  'sales.invoices.view',
  'sales.invoices.create',
  'sales.customers.manage',
  'inventory.items.view',
  'inventory.prices.view',
  'delivery.orders.view_all',
  'delivery.orders.assign'
];

export const DRIVER_DEFAULT_PERMISSIONS: string[] = [
  'delivery.orders.view_assigned',
  'delivery.orders.update_status',
  'delivery.cod.collect'
];

export const STOREKEEPER_DEFAULT_PERMISSIONS: string[] = [
  'inventory.items.view',
  'inventory.transfers.manage',
  'inventory.stock.adjust',
  'inventory.stock_counts.manage',
  'inventory.warehouses.manage',
  'inventory.receiving.manage',
  'inventory.serials.view',
  'inventory.serials.manage',
  'delivery.orders.view_all',
  'delivery.stock.return'
];

export const ACCOUNTANT_DEFAULT_PERMISSIONS: string[] = [
  'system.dashboard.view',
  'sales.invoices.view',
  'sales.customers.manage',
  'sales.quotations.view',
  'sales.pricelists.view',
  'purchases.bills.view',
  'purchases.bills.create',
  'purchases.bills.edit',
  'purchases.suppliers.manage',
  'purchases.returns.view',
  'purchases.returns.approve',
  'inventory.items.view',
  'inventory.prices.view',
  'inventory.valuation.view',
  'inventory.cost_price.view',
  'inventory.serials.view',
  'delivery.orders.view_all',
  'delivery.cod.settle',
  'treasury.accounts.view',
  'treasury.vouchers.manage',
  'treasury.cashboxes.manage',
  'treasury.debts.view',
  'treasury.expenses.view',
  'treasury.expenses.create',
  'treasury.expenses.edit',
  'treasury.expenses.approve',
  'treasury.partners.manage',
  'reports.executive.view',
  'reports.sales.view',
  'reports.inventory.view',
  'reports.financial.view',
  'system.audit.view'
];

export const BRANCH_MANAGER_DEFAULT_PERMISSIONS: string[] = [
  'system.dashboard.view',
  'pos.terminal.access',
  'pos.shifts.manage',
  'pos.discount.apply',
  'pos.price.override',
  'pos.drawer.open',
  'sales.invoices.view',
  'sales.invoices.create',
  'sales.invoices.edit',
  'sales.returns.manage',
  'sales.customers.manage',
  'sales.quotations.view',
  'sales.quotations.create',
  'sales.quotations.edit',
  'sales.quotations.approve',
  'sales.quotations.convert',
  'sales.pricelists.view',
  'sales.pricelists.manage',
  'purchases.bills.view',
  'purchases.bills.create',
  'purchases.bills.edit',
  'purchases.orders.manage',
  'purchases.suppliers.manage',
  'purchases.returns.view',
  'purchases.returns.create',
  'purchases.returns.approve',
  'inventory.items.view',
  'inventory.items.create',
  'inventory.items.edit',
  'inventory.prices.view',
  'inventory.valuation.view',
  'inventory.cost_price.view',
  'inventory.transfers.manage',
  'inventory.stock.adjust',
  'inventory.categories.manage',
  'inventory.stock_counts.manage',
  'inventory.warehouses.manage',
  'inventory.serials.view',
  'inventory.serials.manage',
  'delivery.orders.view_assigned',
  'delivery.orders.view_all',
  'delivery.orders.assign',
  'delivery.orders.update_status',
  'delivery.cod.collect',
  'delivery.cod.settle',
  'delivery.stock.return',
  'treasury.accounts.view',
  'treasury.vouchers.manage',
  'treasury.debts.view',
  'treasury.expenses.view',
  'treasury.expenses.create',
  'treasury.expenses.edit',
  'treasury.expenses.approve',
  'reports.executive.view',
  'reports.sales.view',
  'reports.inventory.view',
  'reports.financial.view',
  'system.users.manage',
  'system.audit.view'
];

export const ALL_SYSTEM_PERMISSIONS: string[] = [
  'pos.terminal.access',
  'pos.shifts.manage',
  'pos.discount.apply',
  'pos.price.override',
  'pos.drawer.open',

  'sales.invoices.view',
  'sales.invoices.create',
  'sales.invoices.edit',
  'sales.invoices.delete',
  'sales.returns.manage',
  'sales.customers.manage',
  'sales.quotations.view',
  'sales.quotations.create',
  'sales.quotations.edit',
  'sales.quotations.delete',
  'sales.quotations.approve',
  'sales.quotations.convert',
  'sales.pricelists.view',
  'sales.pricelists.manage',

  'purchases.bills.view',
  'purchases.bills.create',
  'purchases.bills.edit',
  'purchases.bills.delete',
  'purchases.orders.manage',
  'purchases.suppliers.manage',
  'purchases.returns.view',
  'purchases.returns.create',
  'purchases.returns.edit',
  'purchases.returns.delete',
  'purchases.returns.approve',

  'inventory.items.view',
  'inventory.items.create',
  'inventory.items.edit',
  'inventory.items.delete',
  'inventory.items.import',
  'inventory.prices.view',
  'inventory.valuation.view',
  'inventory.cost_price.view',
  'inventory.transfers.manage',
  'inventory.stock.adjust',
  'inventory.stock.approve_adjustment',
  'inventory.categories.manage',
  'inventory.stock_counts.manage',
  'inventory.warehouses.manage',
  'warehouses.manage',
  'inventory.serials.view',
  'inventory.serials.manage',

  'delivery.orders.view_assigned',
  'delivery.orders.view_all',
  'delivery.orders.assign',
  'delivery.orders.update_status',
  'delivery.cod.collect',
  'delivery.cod.settle',
  'delivery.stock.return',
  'delivery.providers.manage',

  'treasury.accounts.view',
  'treasury.vouchers.manage',
  'treasury.cashboxes.manage',
  'treasury.debts.view',
  'treasury.expenses.view',
  'treasury.expenses.create',
  'treasury.expenses.edit',
  'treasury.expenses.delete',
  'treasury.expenses.approve',
  'treasury.partners.manage',

  'reports.executive.view',
  'reports.sales.view',
  'reports.inventory.view',
  'reports.financial.view',

  'system.dashboard.view',
  'system.users.manage',
  'system.permissions.manage',
  'system.audit.view',
  'system.settings.manage'
];

// =========================================================================
// Complete Hierarchical Matrix Catalog (7 Core Sections)
// =========================================================================

export const PERMISSIONS_MATRIX_GROUPS: PermissionGroupSection[] = [
  // 1. Point of Sale (POS)
  {
    key: 'pos',
    titleAr: 'نقاط البيع السريعة (POS)',
    titleEn: 'Point of Sale (POS)',
    iconName: 'Zap',
    permissions: [
      {
        code: 'pos.terminal.access',
        group: 'pos',
        nameAr: 'الدخول لنقطة البيع السريعة',
        nameEn: 'POS Terminal Access',
        descriptionAr: 'صلاحية فتح شاشة نقطة البيع وتسجيل حركات البيع المباشرة',
        descriptionEn: 'Access and utilize retail POS cashier terminal'
      },
      {
        code: 'pos.shifts.manage',
        group: 'pos',
        nameAr: 'إدارة الورديات وإغلاق الصندوق',
        nameEn: 'Shift Management & Z-Report',
        descriptionAr: 'فتح وإغلاق ورديات الكاشير وطباعة تقرير الـ Z-Report',
        descriptionEn: 'Open/close shifts, reconcile drawer cash and print Z-reports'
      },
      {
        code: 'pos.discount.apply',
        group: 'pos',
        nameAr: 'تطبيق خصومات على الفاتورة',
        nameEn: 'Apply Cashier Discounts',
        descriptionAr: 'صلاحية تطبيق نسب الخصم المسموحة للكاشير على الفواتير',
        descriptionEn: 'Permission to grant percentage/amount discounts on cart'
      },
      {
        code: 'pos.price.override',
        group: 'pos',
        nameAr: 'تعديل أسعار البيع المباشرة',
        nameEn: 'Override Selling Price',
        descriptionAr: 'تعديل سعر بيع الصنف المباشر أثناء إصدار الفاتورة',
        descriptionEn: 'Override unit selling price directly at checkout'
      },
      {
        code: 'pos.drawer.open',
        group: 'pos',
        nameAr: 'فتح درج النقدية يدوياً',
        nameEn: 'Manual Cash Drawer Kick',
        descriptionAr: 'صلاحية فتح درج الكاش المالي دون إتمام حركة بيع',
        descriptionEn: 'Trigger hardware receipt printer cash drawer release'
      }
    ]
  },

  // 2. Sales & Invoices
  {
    key: 'sales',
    titleAr: 'المبيعات والفواتير',
    titleEn: 'Sales & Invoices',
    iconName: 'ShoppingCart',
    permissions: [
      {
        code: 'sales.invoices.view',
        group: 'sales',
        nameAr: 'استعراض فواتير المبيعات',
        nameEn: 'View Sales Invoices',
        descriptionAr: 'الاطلاع على قائمة فواتير المبيعات والبحث فيها واستعراض تفاصيلها',
        descriptionEn: 'Browse, filter, and inspect past sales invoices and receipts'
      },
      {
        code: 'sales.invoices.create',
        group: 'sales',
        nameAr: 'إنشاء واعتماد فواتير جديدة',
        nameEn: 'Create & Post Invoices',
        descriptionAr: 'إصدار فواتير بيع نقدية وآجلة من لوحة التحكم الرئيسية',
        descriptionEn: 'Issue and post new commercial sales orders and tax invoices'
      },
      {
        code: 'sales.invoices.edit',
        group: 'sales',
        nameAr: 'تعديل الفواتير المعلقة',
        nameEn: 'Edit Pending Invoices',
        descriptionAr: 'تعديل بنود الفواتير غير المعتمدة قبل ترحيلها النهائي',
        descriptionEn: 'Modify draft or pending invoices prior to final ledger lock'
      },
      {
        code: 'sales.invoices.delete',
        group: 'sales',
        nameAr: 'إلغاء وحذف فواتير المبيعات',
        nameEn: 'Void & Delete Invoices',
        descriptionAr: 'إلغاء الفواتير الصادرة وعكس أثرها المالي والمخزني',
        descriptionEn: 'Void or remove sales invoices with full ledger reversing entries'
      },
      {
        code: 'sales.returns.manage',
        group: 'sales',
        nameAr: 'إدارة المرتجعات والضمان (RMA)',
        nameEn: 'Returns & Warranty RMA',
        descriptionAr: 'قبول مرتجعات العملاء، فحص الضمان، وإصدار إشعارات دائنة',
        descriptionEn: 'Process customer returns, RMA warranties, and credit notes'
      },
      {
        code: 'sales.customers.manage',
        group: 'sales',
        nameAr: 'إدارة العملاء وسقف الذمم',
        nameEn: 'Customers & Receivables',
        descriptionAr: 'إضافة وتعديل بيانات العملاء وسقف الديون الائتمانية',
        descriptionEn: 'Manage customer database, loyalty tiers, and credit limits'
      },
      {
        code: 'sales.quotations.view',
        group: 'sales',
        nameAr: 'استعراض عروض الأسعار',
        nameEn: 'View Quotations',
        descriptionAr: 'الاطلاع على عروض الأسعار الصادرة للعملاء',
        descriptionEn: 'Browse customer price quotations'
      },
      {
        code: 'sales.quotations.create',
        group: 'sales',
        nameAr: 'إنشاء عروض أسعار',
        nameEn: 'Create Quotations',
        descriptionAr: 'إصدار عروض أسعار جديدة للعملاء',
        descriptionEn: 'Create new sales quotations'
      },
      {
        code: 'sales.quotations.edit',
        group: 'sales',
        nameAr: 'تعديل عروض الأسعار',
        nameEn: 'Edit Quotations',
        descriptionAr: 'تعديل بنود عروض الأسعار قبل التحويل',
        descriptionEn: 'Update quotation items before conversion'
      },
      {
        code: 'sales.quotations.delete',
        group: 'sales',
        nameAr: 'حذف عروض الأسعار',
        nameEn: 'Delete Quotations',
        descriptionAr: 'إلغاء أو حذف عروض الأسعار',
        descriptionEn: 'Delete or cancel quotations'
      },
      {
        code: 'sales.quotations.approve',
        group: 'sales',
        nameAr: 'اعتماد عروض الأسعار',
        nameEn: 'Approve Quotations',
        descriptionAr: 'اعتماد عروض الأسعار النهائية',
        descriptionEn: 'Approve finalized quotations'
      },
      {
        code: 'sales.quotations.convert',
        group: 'sales',
        nameAr: 'تحويل عرض السعر لفاتورة',
        nameEn: 'Convert Quotation to Invoice',
        descriptionAr: 'تحويل عرض السعر إلى فاتورة مبيعات معتمدة',
        descriptionEn: 'Convert approved quotations into invoices'
      },
      {
        code: 'sales.pricelists.view',
        group: 'sales',
        nameAr: 'استعراض قوائم الأسعار والحزم',
        nameEn: 'View Price Lists & Bundles',
        descriptionAr: 'الاطلاع على شرائح تسعير الكميات والعروض',
        descriptionEn: 'View quantity pricing tiers and bundles'
      },
      {
        code: 'sales.pricelists.manage',
        group: 'sales',
        nameAr: 'إدارة قوائم الأسعار والحزم',
        nameEn: 'Manage Price Lists & Bundles',
        descriptionAr: 'تعديل شرائح تسعير الكميات والحزم الترويجية',
        descriptionEn: 'Configure volume pricing tiers and bundles'
      }
    ]
  },

  // 3. Purchases & Suppliers
  {
    key: 'purchases',
    titleAr: 'المشتريات والموردين',
    titleEn: 'Purchases & Suppliers',
    iconName: 'ShoppingBag',
    permissions: [
      {
        code: 'purchases.bills.view',
        group: 'purchases',
        nameAr: 'استعراض فواتير الشراء الواردة',
        nameEn: 'View Purchase Invoices',
        descriptionAr: 'الاطلاع على فواتير المشتريات ومطابقة تكاليف البضاعة المستلمة',
        descriptionEn: 'View incoming supplier bills, payments, and landed costs'
      },
      {
        code: 'purchases.bills.create',
        group: 'purchases',
        nameAr: 'تسجيل فواتير الشراء وإدخال FIFO',
        nameEn: 'Create Purchase Bills',
        descriptionAr: 'إدخال فواتير شراء جديدة وتغذية المستودعات بدفعات FIFO',
        descriptionEn: 'Enter purchase bills and increment stock via FIFO cost layers'
      },
      {
        code: 'purchases.bills.edit',
        group: 'purchases',
        nameAr: 'تعديل فواتير الشراء',
        nameEn: 'Edit Purchase Bills',
        descriptionAr: 'تعديل بنود وتكاليف فواتير الشراء قبل الترحيل',
        descriptionEn: 'Update items, freight fees, or quantities on unposted bills'
      },
      {
        code: 'purchases.bills.delete',
        group: 'purchases',
        nameAr: 'حذف أو إلغاء فواتير الشراء',
        nameEn: 'Delete Purchase Bills',
        descriptionAr: 'إلغاء فاتورة شراء وعكس رصيد المورد وكميات المخزون',
        descriptionEn: 'Void purchase invoices with supplier ledger balance reversal'
      },
      {
        code: 'purchases.orders.manage',
        group: 'purchases',
        nameAr: 'إدارة أوامر الشراء المجدولة',
        nameEn: 'Purchase Orders (PO)',
        descriptionAr: 'إنشاء واعتماد أوامر الشراء الرسمية ومتابعة مواعيد التوريد',
        descriptionEn: 'Draft and approve official purchase orders and dispatch dates'
      },
      {
        code: 'purchases.suppliers.manage',
        group: 'purchases',
        nameAr: 'إدارة الموردين وسجل المستحقات',
        nameEn: 'Suppliers & Payables',
        descriptionAr: 'تسجيل الموردين ومتابعة كشوف الحساب والمستحقات المالية',
        descriptionEn: 'Manage vendor catalog, contact details, and payables ledgers'
      },
      {
        code: 'purchases.returns.view',
        group: 'purchases',
        nameAr: 'استعراض مرتجعات المشتريات',
        nameEn: 'View Purchase Returns',
        descriptionAr: 'الاطلاع على إشعارات إرجاع المشتريات للموردين',
        descriptionEn: 'View purchase returns to suppliers'
      },
      {
        code: 'purchases.returns.create',
        group: 'purchases',
        nameAr: 'إنشاء مرتجع مشتريات',
        nameEn: 'Create Purchase Returns',
        descriptionAr: 'تسجيل إرجاع بضاعة تالفة أو فائضة للمورد',
        descriptionEn: 'Create supplier return notices'
      },
      {
        code: 'purchases.returns.edit',
        group: 'purchases',
        nameAr: 'تعديل مرتجعات المشتريات',
        nameEn: 'Edit Purchase Returns',
        descriptionAr: 'تعديل مرتجعات المشتريات قبل الاعتماد',
        descriptionEn: 'Edit draft purchase returns'
      },
      {
        code: 'purchases.returns.delete',
        group: 'purchases',
        nameAr: 'حذف مرتجعات المشتريات',
        nameEn: 'Delete Purchase Returns',
        descriptionAr: 'حذف مسودات مرتجعات المشتريات',
        descriptionEn: 'Delete draft purchase returns'
      },
      {
        code: 'purchases.returns.approve',
        group: 'purchases',
        nameAr: 'اعتماد مرتجعات المشتريات',
        nameEn: 'Approve Purchase Returns',
        descriptionAr: 'اعتماد إرجاع المشتريات وتسوية الرصيد والمخزون',
        descriptionEn: 'Approve purchase returns and settle ledger'
      }
    ]
  },

  // 4. Inventory & Warehouses
  {
    key: 'inventory',
    titleAr: 'المخزون والمستودعات',
    titleEn: 'Inventory & Warehouses',
    iconName: 'Package',
    permissions: [
      {
        code: 'inventory.items.view',
        group: 'inventory',
        nameAr: 'استعراض دليل الأصناف والباركود',
        nameEn: 'View Item Catalog',
        descriptionAr: 'الاطلاع على قائمة الأصناف والأرصدة والباركودات المتاحة',
        descriptionEn: 'Browse product listings, SKU identities, and available stock'
      },
      {
        code: 'inventory.items.create',
        group: 'inventory',
        nameAr: 'إضافة أصناف جديدة للدليل',
        nameEn: 'Create New Products',
        descriptionAr: 'إنشاء بطاقة صنف جديدة وتوليد باركودات وتحديد أسعار البيع',
        descriptionEn: 'Register new inventory items and configure SKU attributes'
      },
      {
        code: 'inventory.items.edit',
        group: 'inventory',
        nameAr: 'تعديل بيانات الأصناف والأسعار',
        nameEn: 'Edit Products & Prices',
        descriptionAr: 'تعديل مواصفات الصنف، وحدات القياس، والحد الأدنى والأقصى',
        descriptionEn: 'Modify product parameters, category assignment, and units'
      },
      {
        code: 'inventory.items.delete',
        group: 'inventory',
        nameAr: 'حذف الأصناف من الدليل',
        nameEn: 'Delete Products',
        descriptionAr: 'حذف أو أرشفة الأصناف نهائياً من دليل المنتجات',
        descriptionEn: 'Permanently remove or archive items from product database'
      },
      {
        code: 'inventory.items.import',
        group: 'inventory',
        nameAr: 'استيراد الأصناف من Excel',
        nameEn: 'Bulk Excel Import',
        descriptionAr: 'رفع واستيراد قوائم الأصناف جماعياً عبر ملفات Excel/CSV',
        descriptionEn: 'Bulk upload and import inventory catalog from Excel/CSV'
      },
      {
        code: 'inventory.prices.view',
        group: 'inventory',
        nameAr: 'الاطلاع على أسعار البيع المعتمدة',
        nameEn: 'View Selling Prices',
        descriptionAr: 'إظهار عمود أسعار البيع في دليل الأصناف وبطاقة الصنف',
        descriptionEn: 'View selling prices in product catalog and item details'
      },
      {
        code: 'inventory.valuation.view',
        group: 'inventory',
        nameAr: 'الاطلاع على تقييم المخزون المالي',
        nameEn: 'View Inventory Valuation',
        descriptionAr: 'عرض بطاقات إجمالي التقييم المالي للمخزون',
        descriptionEn: 'View financial valuation KPIs for inventory'
      },
      {
        code: 'inventory.cost_price.view',
        group: 'inventory',
        nameAr: 'الاطلاع على أسعار التكلفة وهامش الربح',
        nameEn: 'View Cost Price & Margins',
        descriptionAr: 'فك حجب أسعار الشراء وتكلفة الصنف وهوامش الأرباح الإجمالية',
        descriptionEn: 'Strict permission to unmask procurement cost prices and profit margins'
      },
      {
        code: 'inventory.transfers.manage',
        group: 'inventory',
        nameAr: 'إدارة المناقلات وتتبع الطريق',
        nameEn: 'Transfers & In-Transit',
        descriptionAr: 'إنشاء واعتماد ومطابقة شحنات النقل بين الفروع والمستودعات',
        descriptionEn: 'Dispatch, track, and receive inter-warehouse inventory transfers'
      },
      {
        code: 'inventory.stock.adjust',
        group: 'inventory',
        nameAr: 'تنفيذ التسوية المخزنية',
        nameEn: 'Stock Adjustment',
        descriptionAr: 'تنفيذ قيود التسوية المخزنية المعتمدة للفائض والعجز والتالف',
        descriptionEn: 'Execute audited stock adjustment entries for surplus, deficit, or write-off'
      },
      {
        code: 'inventory.stock.approve_adjustment',
        group: 'inventory',
        nameAr: 'اعتماد تسويات الجرد النهائية',
        nameEn: 'Approve Final Stocktake Adjustments',
        descriptionAr: 'اعتماد وترحيل مسودات الجرد المخزني وتأثيرها المالي النهائي',
        descriptionEn: 'Approve submitted stocktake drafts and post final inventory adjustments'
      },
      {
        code: 'inventory.categories.manage',
        group: 'inventory',
        nameAr: 'إدارة وتعديل تصنيفات الأصناف',
        nameEn: 'Manage Product Categories',
        descriptionAr: 'إنشاء وإعادة تسمية وحذف تصنيفات الأصناف المخصصة',
        descriptionEn: 'Create, rename, and delete custom product categories'
      },
      {
        code: 'inventory.stock_counts.manage',
        group: 'inventory',
        nameAr: 'الجرد المخزني وتسوية الفروقات',
        nameEn: 'Stock Audits & Reconciliation',
        descriptionAr: 'تنفيذ جرد الأصناف وإرسال مسودات الجرد للمراجعة',
        descriptionEn: 'Create physical inventory audit sessions and submit drafts'
      },
      {
        code: 'inventory.warehouses.manage',
        group: 'inventory',
        nameAr: 'إدارة الرفوف وتسكين الأصناف (WMS)',
        nameEn: 'Shelves & Bin Management (WMS)',
        descriptionAr: 'إضافة وتعديل الرفوف وتسكين الأصناف داخل المستودع',
        descriptionEn: 'Configure racks, shelves, and bin assignments within assigned warehouses'
      },
      {
        code: 'warehouses.manage',
        group: 'inventory',
        nameAr: 'إنشاء وتعديل وحذف المستودعات',
        nameEn: 'Warehouse Structural Management',
        descriptionAr: 'صلاحية إنشاء المستودعات الجديدة وتعديل بياناتها أو حذفها (للإدارة العليا)',
        descriptionEn: 'Create, edit, branch-link, or delete warehouses (Owner/Admin)'
      },
      {
        code: 'inventory.serials.view',
        group: 'inventory',
        nameAr: 'استعراض الأرقام التسلسلية والضمان',
        nameEn: 'View Serials & Warranty',
        descriptionAr: 'الاطلاع على سجل IMEI والأرقام التسلسلية والضمان',
        descriptionEn: 'View tracked serial numbers and warranty periods'
      },
      {
        code: 'inventory.serials.manage',
        group: 'inventory',
        nameAr: 'إدارة السيريال وسجل التالف',
        nameEn: 'Manage Serials & Defective',
        descriptionAr: 'تسجيل وتعديل الأرقام التسلسلية وحالة الضمان والتالف',
        descriptionEn: 'Manage serial tracking, warranty, and defective items'
      }
    ]
  },

  // 4b. Unified Delivery & Logistics
  {
    key: 'delivery',
    titleAr: 'الشحن والتوصيل والمندوبين',
    titleEn: 'Delivery & Logistics',
    iconName: 'Truck',
    permissions: [
      {
        code: 'delivery.orders.view_assigned',
        group: 'delivery',
        nameAr: 'عرض طلبات التوصيل المسندة',
        nameEn: 'View Assigned Deliveries',
        descriptionAr: 'عرض شحنات السائق المسندة وبيانات العميل ومبلغ التحصيل فقط',
        descriptionEn: 'View deliveries assigned to current driver with contact and COD amount only'
      },
      {
        code: 'delivery.orders.view_all',
        group: 'delivery',
        nameAr: 'عرض كافة شحنات التوصيل',
        nameEn: 'View All Deliveries',
        descriptionAr: 'استعراض كافة الشحنات الداخلية والخارجية وحالات التوصيل',
        descriptionEn: 'Browse all internal driver and external courier deliveries'
      },
      {
        code: 'delivery.orders.assign',
        group: 'delivery',
        nameAr: 'إنشاء وإسناد الشحنات',
        nameEn: 'Assign Delivery Orders',
        descriptionAr: 'إنشاء شحنة وتعيين سائق داخلي أو إرسالها لشركة توصيل خارجية',
        descriptionEn: 'Create shipments and assign drivers or external couriers'
      },
      {
        code: 'delivery.orders.update_status',
        group: 'delivery',
        nameAr: 'تحديث حالة التوصيل',
        nameEn: 'Update Delivery Status',
        descriptionAr: 'تحديث حالة الشحنة إلى قيد التوصيل أو مؤجل أو تم التسليم أو راجع',
        descriptionEn: 'Transition shipment lifecycle statuses'
      },
      {
        code: 'delivery.cod.collect',
        group: 'delivery',
        nameAr: 'تحصيل مبالغ عند الاستلام (COD)',
        nameEn: 'Collect COD Cash',
        descriptionAr: 'تسجيل تحصيل مبلغ COD في عهدة السائق',
        descriptionEn: 'Record COD cash collection into driver custody'
      },
      {
        code: 'delivery.cod.settle',
        group: 'delivery',
        nameAr: 'تسوية وترحيل عهدة السائق للخزينة',
        nameEn: 'Settle Driver COD',
        descriptionAr: 'استلام النقدية من السائق أو شركة التوصيل وإيداعها بالخزينة',
        descriptionEn: 'Settle collected COD cash into treasury cashbox'
      },
      {
        code: 'delivery.stock.return',
        group: 'delivery',
        nameAr: 'إرجاع بضاعة الشحنة الراجعة للمخزن',
        nameEn: 'Return Undelivered Stock',
        descriptionAr: 'إعادة كميات الشحنة الراجعة إلى المستودع مع قيد مخزني',
        descriptionEn: 'Restock returned delivery shipments safely'
      },
      {
        code: 'delivery.providers.manage',
        group: 'delivery',
        nameAr: 'إدارة شركات التوصيل والويب هوك',
        nameEn: 'Manage Delivery Providers',
        descriptionAr: 'تكوين مزودي التوصيل الخارجيين مثل الوسيط وبرايم وربط المناطق',
        descriptionEn: 'Configure external courier adapters (Al-Waseet, Prime) and webhooks'
      }
    ]
  },

  // 5. Treasury & Cash Management
  {
    key: 'treasury',
    titleAr: 'الخزينة وإدارة النقدية',
    titleEn: 'Treasury & Cash Management',
    iconName: 'Wallet',
    permissions: [
      {
        code: 'treasury.accounts.view',
        group: 'treasury',
        nameAr: 'استعراض الصناديق والمحافظ المالية',
        nameEn: 'View Cash & Bank Accounts',
        descriptionAr: 'الاطلاع على أرصدة الصناديق النقدية والمحافظ الإلكترونية',
        descriptionEn: 'View real-time balances of cash drawers, bank accounts, and e-wallets'
      },
      {
        code: 'treasury.vouchers.manage',
        group: 'treasury',
        nameAr: 'إنشاء سندات القبض والصرف المالي',
        nameEn: 'Receipt & Payment Vouchers',
        descriptionAr: 'تسجيل سندات القبض وسندات الصرف المالي وإقفالها',
        descriptionEn: 'Generate and disburse receipt and payment financial vouchers'
      },
      {
        code: 'treasury.cashboxes.manage',
        group: 'treasury',
        nameAr: 'إدارة وتعديل الصناديق النقدية',
        nameEn: 'Manage Cash Boxes',
        descriptionAr: 'إضافة وتعديل حسابات الصناديق وتعيين أمناء العهد النقدية',
        descriptionEn: 'Create and assign physical cash drawers and custodial registers'
      },
      {
        code: 'treasury.debts.view',
        group: 'treasury',
        nameAr: 'متابعة سجل الديون وأعمار الذمم',
        nameEn: 'Debts & Aging Schedule',
        descriptionAr: 'الاطلاع على كشوفات الذمم المدينة والدائنة ومواعيد الاستحقاق',
        descriptionEn: 'Track customer and vendor aging schedules and credit obligations'
      },
      {
        code: 'treasury.expenses.view',
        group: 'treasury',
        nameAr: 'استعراض المصروفات التشغيلية والدورية',
        nameEn: 'View Operational Expenses',
        descriptionAr: 'الاطلاع على سندات المصروفات والفواتير الثابتة',
        descriptionEn: 'View expense vouchers and recurring expense rules'
      },
      {
        code: 'treasury.expenses.create',
        group: 'treasury',
        nameAr: 'تسجيل مصروفات (نثريات / سند صرف)',
        nameEn: 'Create Quick & Voucher Expenses',
        descriptionAr: 'تسجيل المصروفات النثرية السريعة أو إنشاء مسودة مصروف',
        descriptionEn: 'Record quick petty expenses or draft expense vouchers'
      },
      {
        code: 'treasury.expenses.edit',
        group: 'treasury',
        nameAr: 'تعديل مسودات المصروفات',
        nameEn: 'Edit Expense Vouchers',
        descriptionAr: 'تعديل مسودات المصروفات والمصروفات الدورية',
        descriptionEn: 'Edit draft vouchers and recurring schedules'
      },
      {
        code: 'treasury.expenses.delete',
        group: 'treasury',
        nameAr: 'حذف / إبطال المصروفات',
        nameEn: 'Delete / Void Expenses',
        descriptionAr: 'حذف قواعد المصروفات أو إبطال السندات المعتمدة',
        descriptionEn: 'Delete recurring rules or reverse vouchers'
      },
      {
        code: 'treasury.expenses.approve',
        group: 'treasury',
        nameAr: 'اعتماد وصرف المصروفات',
        nameEn: 'Approve Expense Vouchers',
        descriptionAr: 'اعتماد سندات المصروفات وخصمها من الخزينة',
        descriptionEn: 'Approve expense vouchers and deduct from treasury'
      },
      {
        code: 'treasury.partners.manage',
        group: 'treasury',
        nameAr: 'إدارة الشركاء وتوزيع الأرباح',
        nameEn: 'Partners & Profit Sharing',
        descriptionAr: 'إدارة حصص الشركاء وتسجيل السحوبات وتوزيع الأرباح',
        descriptionEn: 'Manage partner shares, withdrawals, and profit distributions'
      }
    ]
  },

  // 6. Reports & Analytics
  {
    key: 'reports',
    titleAr: 'التقارير التنفيذية والمؤشرات',
    titleEn: 'Executive Reports & Analytics',
    iconName: 'FileText',
    permissions: [
      {
        code: 'reports.executive.view',
        group: 'reports',
        nameAr: 'الاطلاع على التقارير التنفيذية',
        nameEn: 'Executive Reports & KPIs',
        descriptionAr: 'استعراض مؤشرات الأداء الحية ومقارنات الفروع الإجمالية',
        descriptionEn: 'Access macro business health dashboards, sales trends, and profit KPIs'
      },
      {
        code: 'reports.sales.view',
        group: 'reports',
        nameAr: 'تقارير المبيعات والأرباح',
        nameEn: 'Sales & Revenue Reports',
        descriptionAr: 'توليد تقارير المبيعات اليومية والشهرية ومعدلات أداء الموظفين',
        descriptionEn: 'Generate granular product sales reports and cashier performance'
      },
      {
        code: 'reports.inventory.view',
        group: 'reports',
        nameAr: 'تقارير حركة وركود المخزون',
        nameEn: 'Inventory Aging & Movements',
        descriptionAr: 'استعراض تقارير سرعة دوران الصنف والأصناف الراكدة تحت حد الطلب',
        descriptionEn: 'Audit inventory turnover velocity, slow-moving items, and stock health'
      },
      {
        code: 'reports.financial.view',
        group: 'reports',
        nameAr: 'القوائم والتقارير المالية والضريبية',
        nameEn: 'Financial Statements & Tax',
        descriptionAr: 'استخراج ميزان المراجعة وقائمة الدخل والإقرارات الضريبية',
        descriptionEn: 'Export trial balance, income statements, and tax summary reports'
      }
    ]
  },

  // 7. System & Settings
  {
    key: 'system',
    titleAr: 'إدارة النظام وسجل الرقابة',
    titleEn: 'System & Administration',
    iconName: 'ShieldCheck',
    permissions: [
      {
        code: 'system.dashboard.view',
        group: 'system',
        nameAr: 'عرض لوحة القيادة والمؤشرات العامة',
        nameEn: 'Dashboard & Live Analytics',
        descriptionAr: 'صلاحية فتح الشاشة الرئيسية للوحة القيادة ومؤشرات النظام',
        descriptionEn: 'Access executive command center and real-time operational feeds'
      },
      {
        code: 'system.users.manage',
        group: 'system',
        nameAr: 'إدارة حسابات الموظفين والفرقاء',
        nameEn: 'Staff & User Management',
        descriptionAr: 'إنشاء وتعديل وتعطيل حسابات الموظفين وإعادة تعيين كلمات المرور',
        descriptionEn: 'Create, update, suspend employee accounts and reset login passwords'
      },
      {
        code: 'system.permissions.manage',
        group: 'system',
        nameAr: 'تخصيص مصفوفة الصلاحيات (PBAC)',
        nameEn: 'Granular Permissions Matrix',
        descriptionAr: 'تعديل وتعيين الصلاحيات الدقيقة لكل موظف عبر مصفوفة التحكم',
        descriptionEn: 'Fine-tune granular permission matrix switches per employee'
      },
      {
        code: 'system.audit.view',
        group: 'system',
        nameAr: 'سجل الرقابة والتتبع غير القابل للحذف',
        nameEn: 'Immutable Audit Logs',
        descriptionAr: 'الاطلاع على سجل التدقيق الأمني لجميع حركات الإدخال والتعديل',
        descriptionEn: 'Inspect immutable system event audit trail and security logs'
      },
      {
        code: 'system.settings.manage',
        group: 'system',
        nameAr: 'إعدادات المنظومة وتخصيص الشركة',
        nameEn: 'Company & General Settings',
        descriptionAr: 'تعديل بيانات الشركة، العملات الافتراضية، وسياسات النظام',
        descriptionEn: 'Configure tenant metadata, base currency, and operating policies'
      }
    ]
  }
];
