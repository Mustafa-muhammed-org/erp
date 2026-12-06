namespace ERP.Warehouse.Api.Domain.Constants;

/// <summary>
/// Enterprise Permission-Based Access Control (PBAC) Constants Catalog.
/// Provides strictly typed, granular permission codes across the 7 core ERP domains.
/// </summary>
public static class Permissions
{
    // =========================================================================
    // 1. Point of Sale (POS)
    // =========================================================================
    public static class POS
    {
        public const string Terminal = "pos.terminal.access";
        public const string TerminalAccess = "pos.terminal.access";
        public const string ShiftsManage = "pos.shifts.manage";
        public const string DiscountApply = "pos.discount.apply";
        public const string PriceOverride = "pos.price.override";
        public const string ExpiredSaleOverride = "pos.expired_sale.override";
        public const string DrawerOpen = "pos.drawer.open";
    }

    // =========================================================================
    // 2. Sales & Invoices
    // =========================================================================
    public static class Sales
    {
        public const string InvoicesView = "sales.invoices.view";
        public const string InvoicesCreate = "sales.invoices.create";
        public const string InvoicesEdit = "sales.invoices.edit";
        public const string InvoicesDelete = "sales.invoices.delete";
        public const string ReturnsManage = "sales.returns.manage";
        public const string CustomersManage = "sales.customers.manage";
        public const string QuotationsView = "sales.quotations.view";
        public const string QuotationsCreate = "sales.quotations.create";
        public const string QuotationsEdit = "sales.quotations.edit";
        public const string QuotationsDelete = "sales.quotations.delete";
        public const string QuotationsApprove = "sales.quotations.approve";
        public const string QuotationsConvert = "sales.quotations.convert";
        public const string PriceListsView = "sales.pricelists.view";
        public const string PriceListsManage = "sales.pricelists.manage";
    }

    // =========================================================================
    // 3. Purchases & Suppliers
    // =========================================================================
    public static class Purchases
    {
        public const string BillsView = "purchases.bills.view";
        public const string BillsCreate = "purchases.bills.create";
        public const string BillsEdit = "purchases.bills.edit";
        public const string BillsDelete = "purchases.bills.delete";
        public const string OrdersManage = "purchases.orders.manage";
        public const string SuppliersManage = "purchases.suppliers.manage";
        public const string ReturnsView = "purchases.returns.view";
        public const string ReturnsCreate = "purchases.returns.create";
        public const string ReturnsEdit = "purchases.returns.edit";
        public const string ReturnsDelete = "purchases.returns.delete";
        public const string ReturnsApprove = "purchases.returns.approve";
    }

    // =========================================================================
    // 4. Inventory & Warehouses
    // =========================================================================
    public static class Inventory
    {
        public const string ItemsView = "inventory.items.view";
        public const string ItemsCreate = "inventory.items.create";
        public const string ItemsEdit = "inventory.items.edit";
        public const string ItemsDelete = "inventory.items.delete";
        public const string BulkImport = "inventory.items.import";
        public const string PricesView = "inventory.prices.view";
        public const string ViewPrices = PricesView;
        public const string ValuationView = "inventory.valuation.view";
        public const string ViewValuation = ValuationView;
        public const string CostPriceView = "inventory.cost_price.view";
        public const string ViewCost = CostPriceView;
        public const string TransfersManage = "inventory.transfers.manage";
        public const string StockAdjust = "inventory.stock.adjust";
        public const string ApproveAdjustment = "inventory.stock.approve_adjustment";
        public const string CategoriesManage = "inventory.categories.manage";
        public const string StockCountsManage = "inventory.stock_counts.manage";
        public const string WarehousesManage = "inventory.warehouses.manage";
        public const string ReceivingManage = "inventory.receiving.manage";
        public const string OpeningBalanceManage = "inventory.opening_balance.manage";
        public const string SerialsView = "inventory.serials.view";
        public const string SerialsManage = "inventory.serials.manage";
        public const string BatchesView = "inventory.batches.view";
        public const string BatchesManage = "inventory.batches.manage";
    }

    public static class Warehouses
    {
        public const string Manage = "warehouses.manage";
    }

    // =========================================================================
    // 4b. Unified Delivery & Logistics
    // =========================================================================
    public static class Delivery
    {
        public const string OrdersViewAssigned = "delivery.orders.view_assigned";
        public const string OrdersViewAll = "delivery.orders.view_all";
        public const string OrdersAssign = "delivery.orders.assign";
        public const string OrdersUpdateStatus = "delivery.orders.update_status";
        public const string CodCollect = "delivery.cod.collect";
        public const string CodSettle = "delivery.cod.settle";
        public const string StockReturn = "delivery.stock.return";
        public const string ProvidersManage = "delivery.providers.manage";
    }

    // =========================================================================
    // 5. Treasury & Cash Management
    // =========================================================================
    public static class Treasury
    {
        public const string AccountsView = "treasury.accounts.view";
        public const string VouchersManage = "treasury.vouchers.manage";
        public const string CashBoxesManage = "treasury.cashboxes.manage";
        public const string DebtsView = "treasury.debts.view";
        public const string ExpensesView = "treasury.expenses.view";
        public const string ExpensesCreate = "treasury.expenses.create";
        public const string ExpensesEdit = "treasury.expenses.edit";
        public const string ExpensesDelete = "treasury.expenses.delete";
        public const string ExpensesApprove = "treasury.expenses.approve";
        public const string PartnersManage = "treasury.partners.manage";
    }

    // =========================================================================
    // 5b. Repair & Maintenance Workshop
    // =========================================================================
    public static class Repairs
    {
        public const string View = "repairs.tickets.view";
        public const string Create = "repairs.tickets.create";
        public const string Manage = "repairs.tickets.manage";
        public const string Deliver = "repairs.tickets.deliver";
        public const string Cancel = "repairs.tickets.cancel";
    }

    // =========================================================================
    // 6. Reports & Analytics
    // =========================================================================
    public static class Reports
    {
        public const string ExecutiveView = "reports.executive.view";
        public const string SalesReports = "reports.sales.view";
        public const string InventoryReports = "reports.inventory.view";
        public const string FinancialReports = "reports.financial.view";
    }

    // =========================================================================
    // 7. System & Settings
    // =========================================================================
    public static class System
    {
        public const string DashboardView = "system.dashboard.view";
        public const string UsersManage = "system.users.manage";
        public const string PermissionsManage = "system.permissions.manage";
        public const string AuditLogView = "system.audit.view";
        public const string SettingsManage = "system.settings.manage";
    }

    // =========================================================================
    // Backward Compatibility Aliases with Legacy System Strings
    // =========================================================================
    public const string DashboardView = "system.dashboard.view";
    public const string InventoryView = "inventory.items.view";
    public const string InventoryManage = "inventory.items.edit";
    public const string InventoryCostPriceView = "inventory.cost_price.view";
    public const string TransfersManage = "inventory.transfers.manage";
    public const string StockCountsManage = "inventory.stock_counts.manage";
    public const string PosTerminalAccess = "pos.terminal.access";
    public const string ShiftsManage = "pos.shifts.manage";
    public const string InvoicesManage = "sales.invoices.create";
    public const string ReturnsManage = "sales.returns.manage";
    public const string LogisticsDispatch = Delivery.OrdersViewAssigned;
    public const string PurchasesManage = "purchases.bills.create";
    public const string CustomersManage = "sales.customers.manage";
    public const string FinanceLedger = "treasury.accounts.view";
    public const string ReportsExecutive = "reports.executive.view";
    public const string SettingsAudit = "system.audit.view";

    /// <summary>
    /// Returns the complete catalog of all standard granular permissions.
    /// </summary>
    public static IReadOnlyList<string> GetAll()
    {
        return new List<string>
        {
            POS.Terminal,
            POS.ShiftsManage,
            POS.DiscountApply,
            POS.PriceOverride,
            POS.ExpiredSaleOverride,
            POS.DrawerOpen,

            Sales.InvoicesView,
            Sales.InvoicesCreate,
            Sales.InvoicesEdit,
            Sales.InvoicesDelete,
            Sales.ReturnsManage,
            Sales.CustomersManage,
            Sales.QuotationsView,
            Sales.QuotationsCreate,
            Sales.QuotationsEdit,
            Sales.QuotationsDelete,
            Sales.QuotationsApprove,
            Sales.QuotationsConvert,
            Sales.PriceListsView,
            Sales.PriceListsManage,

            Purchases.BillsView,
            Purchases.BillsCreate,
            Purchases.BillsEdit,
            Purchases.BillsDelete,
            Purchases.OrdersManage,
            Purchases.SuppliersManage,
            Purchases.ReturnsView,
            Purchases.ReturnsCreate,
            Purchases.ReturnsEdit,
            Purchases.ReturnsDelete,
            Purchases.ReturnsApprove,

            Inventory.ItemsView,
            Inventory.ItemsCreate,
            Inventory.ItemsEdit,
            Inventory.ItemsDelete,
            Inventory.BulkImport,
            Inventory.PricesView,
            Inventory.ValuationView,
            Inventory.CostPriceView,
            Inventory.TransfersManage,
            Inventory.StockAdjust,
            Inventory.ApproveAdjustment,
            Inventory.CategoriesManage,
            Inventory.StockCountsManage,
            Inventory.WarehousesManage,
            Inventory.ReceivingManage,
            Inventory.OpeningBalanceManage,
            Warehouses.Manage,
            Inventory.SerialsView,
            Inventory.SerialsManage,
            Inventory.BatchesView,
            Inventory.BatchesManage,

            Delivery.OrdersViewAssigned,
            Delivery.OrdersViewAll,
            Delivery.OrdersAssign,
            Delivery.OrdersUpdateStatus,
            Delivery.CodCollect,
            Delivery.CodSettle,
            Delivery.StockReturn,
            Delivery.ProvidersManage,

            Treasury.AccountsView,
            Treasury.VouchersManage,
            Treasury.CashBoxesManage,
            Treasury.DebtsView,
            Treasury.ExpensesView,
            Treasury.ExpensesCreate,
            Treasury.ExpensesEdit,
            Treasury.ExpensesDelete,
            Treasury.ExpensesApprove,
            Treasury.PartnersManage,

            Repairs.View,
            Repairs.Create,
            Repairs.Manage,
            Repairs.Deliver,
            Repairs.Cancel,

            Reports.ExecutiveView,
            Reports.SalesReports,
            Reports.InventoryReports,
            Reports.FinancialReports,

            System.DashboardView,
            System.UsersManage,
            System.PermissionsManage,
            System.AuditLogView,
            System.SettingsManage
        };
    }

    public static IReadOnlyList<string> GetDefaultsByRoleName(string? roleName) =>
        (roleName ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "platformsuperadmin" or "superadmin" or "owner" => GetAll(),
            "branchmanager" => GetBranchManagerDefaults(),
            "accountant" => GetAccountantDefaults(),
            "storekeeper" => GetStorekeeperDefaults(),
            "driver" => GetDriverDefaults(),
            _ => GetCashierDefaults()
        };

    public static IReadOnlyList<string> GetDriverDefaults() => new List<string>
    {
        Delivery.OrdersViewAssigned,
        Delivery.OrdersUpdateStatus,
        Delivery.CodCollect
    };

    /// <summary>
    /// Standard Default Presets for rapid role assignment.
    /// </summary>
    public static IReadOnlyList<string> GetCashierDefaults() => new List<string>
    {
        POS.Terminal,
        POS.ShiftsManage,
        POS.DiscountApply,
        Sales.InvoicesView,
        Sales.InvoicesCreate,
        Sales.CustomersManage,
        Inventory.ItemsView,
        Inventory.PricesView,
        Inventory.BatchesView,
        Delivery.OrdersViewAll,
        Delivery.OrdersAssign,
        Repairs.View,
        Repairs.Create,
        Repairs.Deliver
    };

    public static IReadOnlyList<string> GetStorekeeperDefaults() => new List<string>
    {
        Inventory.ItemsView,
        Inventory.TransfersManage,
        Inventory.StockAdjust,
        Inventory.StockCountsManage,
        Inventory.WarehousesManage,
        Inventory.ReceivingManage,
        Inventory.SerialsView,
        Inventory.SerialsManage,
        Inventory.BatchesView,
        Inventory.BatchesManage,
        Delivery.OrdersViewAll,
        Delivery.StockReturn,
        Repairs.View,
        Repairs.Manage
    };

    public static IReadOnlyList<string> GetAccountantDefaults() => new List<string>
    {
        System.DashboardView,
        Sales.InvoicesView,
        Sales.CustomersManage,
        Sales.QuotationsView,
        Sales.PriceListsView,
        Purchases.BillsView,
        Purchases.BillsCreate,
        Purchases.BillsEdit,
        Purchases.SuppliersManage,
        Purchases.ReturnsView,
        Purchases.ReturnsApprove,
        Inventory.ItemsView,
        Inventory.PricesView,
        Inventory.ValuationView,
        Inventory.CostPriceView,
        Inventory.SerialsView,
        Inventory.BatchesView,
        Inventory.BatchesManage,
        Treasury.AccountsView,
        Treasury.VouchersManage,
        Treasury.CashBoxesManage,
        Treasury.DebtsView,
        Treasury.ExpensesView,
        Treasury.ExpensesCreate,
        Treasury.ExpensesEdit,
        Treasury.ExpensesApprove,
        Treasury.PartnersManage,
        Repairs.View,
        Delivery.OrdersViewAll,
        Delivery.CodSettle,
        Reports.ExecutiveView,
        Reports.SalesReports,
        Reports.InventoryReports,
        Reports.FinancialReports,
        System.AuditLogView
    };

    public static IReadOnlyList<string> GetBranchManagerDefaults() => new List<string>
    {
        System.DashboardView,
        POS.Terminal,
        POS.ShiftsManage,
        POS.DiscountApply,
        POS.PriceOverride,
        POS.DrawerOpen,
        Sales.InvoicesView,
        Sales.InvoicesCreate,
        Sales.InvoicesEdit,
        Sales.ReturnsManage,
        Sales.CustomersManage,
        Sales.QuotationsView,
        Sales.QuotationsCreate,
        Sales.QuotationsEdit,
        Sales.QuotationsApprove,
        Sales.QuotationsConvert,
        Sales.PriceListsView,
        Sales.PriceListsManage,
        Purchases.BillsView,
        Purchases.BillsCreate,
        Purchases.BillsEdit,
        Purchases.OrdersManage,
        Purchases.SuppliersManage,
        Purchases.ReturnsView,
        Purchases.ReturnsCreate,
        Purchases.ReturnsApprove,
        Inventory.ItemsView,
        Inventory.ItemsCreate,
        Inventory.ItemsEdit,
        Inventory.PricesView,
        Inventory.ValuationView,
        Inventory.CostPriceView,
        Inventory.TransfersManage,
        Inventory.StockAdjust,
        Inventory.CategoriesManage,
        Inventory.StockCountsManage,
        Inventory.WarehousesManage,
        Inventory.ReceivingManage,
        Inventory.SerialsView,
        Inventory.SerialsManage,
        Inventory.BatchesView,
        Inventory.BatchesManage,
        Delivery.OrdersViewAssigned,
        Delivery.OrdersViewAll,
        Delivery.OrdersAssign,
        Delivery.OrdersUpdateStatus,
        Delivery.CodCollect,
        Delivery.CodSettle,
        Delivery.StockReturn,
        Treasury.AccountsView,
        Treasury.VouchersManage,
        Treasury.DebtsView,
        Treasury.ExpensesView,
        Treasury.ExpensesCreate,
        Treasury.ExpensesEdit,
        Treasury.ExpensesApprove,
        Repairs.View,
        Repairs.Create,
        Repairs.Manage,
        Repairs.Deliver,
        Repairs.Cancel,
        Reports.ExecutiveView,
        Reports.SalesReports,
        Reports.InventoryReports,
        Reports.FinancialReports,
        System.UsersManage,
        System.AuditLogView
    };
}
