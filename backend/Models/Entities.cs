using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ERP.Warehouse.Api.Models;

public static class WarehouseStorageTypes
{
    public const string Standard = "Standard";
    public const string ColdStorage = "ColdStorage";

    public static string Normalize(string? value) =>
        string.Equals(value?.Trim(), ColdStorage, StringComparison.OrdinalIgnoreCase)
            ? ColdStorage
            : Standard;
}

public enum WarehouseLocationType
{
    StoreInternal = 0,
    RealWarehouse = 1
}

[Table("warehouses")]
public class Warehouse : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }
    public Branch? Branch { get; set; }

    [Column("is_store_internal")]
    public bool IsStoreInternal { get; set; } = false;

    [Column("location_type")]
    public WarehouseLocationType LocationType { get; set; } = WarehouseLocationType.RealWarehouse;

    [Column("owner_branch_id")]
    public Guid? OwnerBranchId { get; set; }
    public Branch? OwnerBranch { get; set; }

    public ICollection<BranchWarehouseLink> BranchLinks { get; set; } = new List<BranchWarehouseLink>();

    [Required]
    [MaxLength(50)]
    [Column("code")]
    public string Code { get; set; } = string.Empty;

    [Required]
    [MaxLength(255)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(255)]
    [Column("location")]
    public string? Location { get; set; }

    [NotMapped]
    public string? LocationAddress
    {
        get => Location;
        set => Location = value;
    }

    [MaxLength(150)]
    [Column("manager_name")]
    public string? ManagerName { get; set; }

    [MaxLength(50)]
    [Column("contact_phone")]
    public string? ContactPhone { get; set; }

    [MaxLength(20)]
    [Column("type")]
    public string Type { get; set; } = "STORE"; // STORE, WAREHOUSE

    [MaxLength(30)]
    [Column("storage_type")]
    public string StorageType { get; set; } = WarehouseStorageTypes.Standard; // Standard | ColdStorage

    [Column("total_capacity")]
    public decimal TotalCapacity { get; set; } = 10000;

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime? UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<WarehouseStock> Stocks { get; set; } = new List<WarehouseStock>();
}

[Table("categories")]
public class Category : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(150)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(50)]
    [Column("code")]
    public string Code { get; set; } = string.Empty;

    [Column("description")]
    public string? Description { get; set; }

    [Column("is_default")]
    public bool IsDefault { get; set; } = false;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime? UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<Product> Products { get; set; } = new List<Product>();
}

[Table("products")]
public class Product : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("sku")]
    public string Sku { get; set; } = string.Empty;

    [MaxLength(100)]
    [Column("barcode")]
    public string? Barcode { get; set; }

    [Required]
    [MaxLength(255)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [Column("category_id")]
    public Guid? CategoryId { get; set; }
    public Category? Category { get; set; }

    [Column("cost_price")]
    public decimal CostPrice { get; set; }

    [Column("selling_price")]
    public decimal SellingPrice { get; set; }

    [Column("min_selling_price")]
    public decimal MinSellingPrice { get; set; } = 0.00m;

    [Column("min_profit_margin")]
    public decimal MinProfitMargin { get; set; } = 0.00m;

    [Column("max_cashier_discount_percent")]
    public decimal MaxCashierDiscountPercent { get; set; } = 5.0m;

    [Column("unit_of_measure")]
    public string UnitOfMeasure { get; set; } = "قطعة (Piece)";

    [Column("min_stock_level")]
    public int MinStockLevel { get; set; } = 10;

    [Column("max_stock_level")]
    public int MaxStockLevel { get; set; } = 500;

    [Column("requires_serial_number")]
    public bool RequiresSerialNumber { get; set; } = false;

    [NotMapped]
    public bool RequiresSerialTracking
    {
        get => RequiresSerialNumber;
        set => RequiresSerialNumber = value;
    }

    [Column("warranty_months")]
    public int WarrantyMonths { get; set; } = 0;

    [Column("has_expiry_date")]
    public bool HasExpiryDate { get; set; } = false;

    [Column("default_shelf_life_days")]
    public int? DefaultShelfLifeDays { get; set; }

    [Column("expiry_alert_days_warning")]
    public int? ExpiryAlertDaysWarning { get; set; }

    [Column("expiry_alert_days_critical")]
    public int? ExpiryAlertDaysCritical { get; set; }

    [Column("is_bundle")]
    public bool IsBundle { get; set; } = false;

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime? UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<WarehouseStock> WarehouseStocks { get; set; } = new List<WarehouseStock>();
    public ICollection<ProductBundleItem> BundleComponents { get; set; } = new List<ProductBundleItem>();
    public ICollection<ProductQuantityTier> QuantityTiers { get; set; } = new List<ProductQuantityTier>();
}

[Table("warehouse_stock")]
public class WarehouseStock : ITenantEntity
{
    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("quantity")]
    public int Quantity { get; set; }

    [Column("reserved_quantity")]
    public int ReservedQuantity { get; set; } = 0;

    [NotMapped]
    public int AvailableToPromise => Math.Max(0, Quantity - ReservedQuantity);

    [Column("shelf_location")]
    public string? ShelfLocation { get; set; }

    [Column("shelf_id")]
    public Guid? ShelfId { get; set; }
    public WarehouseShelf? Shelf { get; set; }

    [Column("last_counted_at")]
    public DateTime LastCountedAt { get; set; } = DateTime.UtcNow;
}

[Table("warehouse_shelves")]
public class WarehouseShelf : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Required]
    [MaxLength(150)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(50)]
    [Column("code")]
    public string? Code { get; set; }

    [MaxLength(500)]
    [Column("notes")]
    public string? Notes { get; set; }

    [MaxLength(100)]
    [Column("zone")]
    public string? Zone { get; set; }

    [MaxLength(30)]
    [Column("status")]
    public string? Status { get; set; } = "Available";

    [Column("max_capacity")]
    public int? MaxCapacity { get; set; }

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime? UpdatedAt { get; set; }
}

[Table("warehouse_floor_layouts")]
public class WarehouseFloorLayout : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("grid_cols")]
    public int GridCols { get; set; } = 24;

    [Column("grid_rows")]
    public int GridRows { get; set; } = 16;

    [Column("cell_size_meters")]
    public decimal CellSizeMeters { get; set; } = 0.50m;

    [Column("length_meters")]
    public decimal? LengthMeters { get; set; }

    [Column("width_meters")]
    public decimal? WidthMeters { get; set; }

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

[Table("warehouse_floor_elements")]
public class WarehouseFloorElement : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Required]
    [MaxLength(30)]
    [Column("element_type")]
    public string ElementType { get; set; } = "RACK";

    [MaxLength(50)]
    [Column("code")]
    public string? Code { get; set; }

    [Required]
    [MaxLength(150)]
    [Column("label")]
    public string Label { get; set; } = string.Empty;

    [MaxLength(100)]
    [Column("zone_name")]
    public string? ZoneName { get; set; }

    [Column("pos_x")]
    public int PosX { get; set; }

    [Column("pos_y")]
    public int PosY { get; set; }

    [Column("width_cells")]
    public int WidthCells { get; set; } = 2;

    [Column("height_cells")]
    public int HeightCells { get; set; } = 1;

    [Column("rotation")]
    public int Rotation { get; set; }

    [Column("levels_count")]
    public int LevelsCount { get; set; } = 4;

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

[Table("warehouse_floor_bin_allocations")]
public class WarehouseFloorBinAllocation : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Required]
    [Column("element_id")]
    public Guid ElementId { get; set; }
    public WarehouseFloorElement? Element { get; set; }

    [Column("level_number")]
    public int LevelNumber { get; set; } = 1;

    [Required]
    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("quantity")]
    public int Quantity { get; set; }

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

[Table("inventory_transactions")]
public class InventoryTransaction : ITenantEntity
{
    [Key]
    [Column("transaction_id")]
    public Guid TransactionId { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Required]
    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Required]
    [Column("quantity_change")]
    public int QuantityChange { get; set; }

    [Required]
    [Column("transaction_type")]
    public string TransactionType { get; set; } = "STOCK_ADJUSTMENT";

    [Required]
    [Column("reason")]
    public string Reason { get; set; } = string.Empty;

    [Column("reference_user_id")]
    public string? ReferenceUserId { get; set; }

    [Column("notes")]
    public string? Notes { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

[Table("stock_movements")]
public class StockMovement : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Required]
    [Column("movement_number")]
    public string MovementNumber { get; set; } = string.Empty;

    [Required]
    [Column("movement_type")]
    public string MovementType { get; set; } = "IN"; // IN, OUT, TRANSFER, ADJUSTMENT

    [Column("from_warehouse_id")]
    public Guid? FromWarehouseId { get; set; }

    [Column("to_warehouse_id")]
    public Guid? ToWarehouseId { get; set; }

    [Column("reference_number")]
    public string? ReferenceNumber { get; set; }

    [MaxLength(60)]
    [Column("reference_type")]
    public string? ReferenceType { get; set; }

    [Column("notes")]
    public string? Notes { get; set; }

    [Column("created_by")]
    public string? CreatedBy { get; set; }

    [Column("movement_date")]
    public DateTime MovementDate { get; set; } = DateTime.UtcNow;

    public ICollection<StockMovementItem> Items { get; set; } = new List<StockMovementItem>();
}

[Table("stock_movement_items")]
public class StockMovementItem : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("movement_id")]
    public Guid MovementId { get; set; }
    public StockMovement? Movement { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("quantity")]
    public int Quantity { get; set; }

    [Column("unit_cost")]
    public decimal UnitCost { get; set; }

    [Column("batch_id")]
    public Guid? BatchId { get; set; }
    public InventoryBatch? Batch { get; set; }
}

public enum InvoiceSource
{
    POS = 0,
    StandardInvoice = 1
}

[Table("sales_invoices")]
public class SalesInvoice : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Required]
    [Column("invoice_number")]
    public string InvoiceNumber { get; set; } = string.Empty;

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }

    [MaxLength(20)]
    [Column("dispense_mode")]
    public string DispenseMode { get; set; } = "IN_STORE"; // IN_STORE, WAREHOUSE_DISPATCH

    [MaxLength(20)]
    [Column("fulfillment_status")]
    public string FulfillmentStatus { get; set; } = "FULFILLED"; // FULFILLED, PENDING_DISPATCH

    [Column("cashier_id")]
    public string CashierId { get; set; } = string.Empty;

    [Column("cashier_name")]
    public string? CashierName { get; set; }

    [Column("customer_id")]
    public Guid? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    [MaxLength(255)]
    [Column("customer_name")]
    public string? CustomerName { get; set; }

    [MaxLength(100)]
    [Column("shift_id")]
    public string? ShiftId { get; set; }

    [MaxLength(30)]
    [Column("source")]
    public string Source { get; set; } = nameof(InvoiceSource.POS);

    [Column("treasury_account_id")]
    public Guid? TreasuryAccountId { get; set; }
    public CashBox? TreasuryAccount { get; set; }

    [Column("subtotal")]
    public decimal Subtotal { get; set; }

    [Column("tax_amount")]
    public decimal TaxAmount { get; set; }

    [Column("discount_amount")]
    public decimal DiscountAmount { get; set; }

    [Column("total_amount")]
    public decimal TotalAmount { get; set; }

    [Column("loyalty_points_earned", TypeName = "numeric(18, 4)")]
    public decimal LoyaltyPointsEarned { get; set; } = 0.0000m;

    [Column("loyalty_points_redeemed", TypeName = "numeric(18, 4)")]
    public decimal LoyaltyPointsRedeemed { get; set; } = 0.0000m;

    [Column("loyalty_discount_amount", TypeName = "numeric(18, 4)")]
    public decimal LoyaltyDiscountAmount { get; set; } = 0.0000m;

    [Column("realized_profit", TypeName = "numeric(18, 4)")]
    public decimal RealizedProfit { get; set; } = 0.0000m;

    [Column("payment_status")]
    public string PaymentStatus { get; set; } = "PAID";

    [Column("payment_method")]
    public string PaymentMethod { get; set; } = "CASH";

    [MaxLength(32)]
    [Column("return_status")]
    public string ReturnStatus { get; set; } = "NONE";

    [Column("returned_amount", TypeName = "numeric(18, 4)")]
    public decimal ReturnedAmount { get; set; } = 0.0000m;

    [MaxLength(150)]
    [Column("created_by")]
    public string CreatedBy { get; set; } = "System";

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("daily_prep_number")]
    public int? DailyPrepNumber { get; set; }

    [Column("prep_notes")]
    public string? PrepNotes { get; set; }

    [MaxLength(40)]
    [Column("delivery_status")]
    public string? DeliveryStatus { get; set; }

    [MaxLength(30)]
    [Column("status")]
    public string Status { get; set; } = "ACTIVE"; // ACTIVE, CANCELLED

    [Column("cancelled_at")]
    public DateTime? CancelledAt { get; set; }

    [MaxLength(150)]
    [Column("cancelled_by")]
    public string? CancelledBy { get; set; }

    [Column("cancel_reason")]
    public string? CancelReason { get; set; }

    public ICollection<SalesInvoiceItem> Items { get; set; } = new List<SalesInvoiceItem>();
}

[Table("sales_invoice_items")]
public class SalesInvoiceItem : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("invoice_id")]
    public Guid InvoiceId { get; set; }

    [Column("source_warehouse_id")]
    public Guid? SourceWarehouseId { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("quantity")]
    public int Quantity { get; set; }

    [Column("original_price")]
    public decimal OriginalPrice { get; set; }

    [Column("discount_type")]
    public string DiscountType { get; set; } = "NONE"; // NONE, PERCENT, FIXED

    [Column("discount_value")]
    public decimal DiscountValue { get; set; } = 0.00m;

    [Column("discount_amount")]
    public decimal DiscountAmount { get; set; } = 0.00m;

    [Column("unit_price")]
    public decimal UnitPrice { get; set; }

    [Column("total_price")]
    public decimal TotalPrice { get; set; }

    [Column("unit_cost_price", TypeName = "numeric(18, 4)")]
    public decimal UnitCostPrice { get; set; } = 0.0000m;

    [Column("was_manager_override")]
    public bool WasManagerOverride { get; set; } = false;

    [Column("approved_by_manager_id")]
    public string? ApprovedByManagerId { get; set; }

    [Column("serial_numbers", TypeName = "jsonb")]
    public string SerialNumbersJson { get; set; } = "[]";
}

public enum StaffRole
{
    Cashier,
    Supervisor,
    Admin
}

[Table("staff_users")]
public class StaffUser : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("staff_code")]
    public string StaffCode { get; set; } = string.Empty;

    [Required]
    [MaxLength(100)]
    [Column("full_name")]
    public string FullName { get; set; } = string.Empty;

    [Required]
    [Column("role")]
    public StaffRole Role { get; set; } = StaffRole.Cashier;

    [Column("pin_hash")]
    public string PinHash { get; set; } = string.Empty;

    [Column("max_discount_percent")]
    public decimal MaxDiscountPercent { get; set; } = 5.0m;

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

[Table("discount_audit_logs")]
public class DiscountAuditLog : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [Column("invoice_number")]
    public string InvoiceNumber { get; set; } = string.Empty;

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("product_sku")]
    public string ProductSku { get; set; } = string.Empty;

    [Column("product_name")]
    public string ProductName { get; set; } = string.Empty;

    [Required]
    [Column("discount_type")]
    public string DiscountType { get; set; } = "PERCENT"; // PERCENT, FIXED

    [Column("discount_value")]
    public decimal DiscountValue { get; set; }

    [Column("discount_amount_money")]
    public decimal DiscountAmountMoney { get; set; }

    [Column("original_retail_price")]
    public decimal OriginalRetailPrice { get; set; }

    [Column("final_selling_price")]
    public decimal FinalSellingPrice { get; set; }

    [Required]
    [Column("cashier_id")]
    public string CashierId { get; set; } = string.Empty;

    [Column("cashier_name")]
    public string? CashierName { get; set; }

    [Column("customer_id")]
    public Guid? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    [MaxLength(255)]
    [Column("customer_name")]
    public string? CustomerName { get; set; }

    [MaxLength(100)]
    [Column("shift_id")]
    public string? ShiftId { get; set; }

    [MaxLength(30)]
    [Column("source")]
    public string Source { get; set; } = nameof(InvoiceSource.POS);

    [Column("treasury_account_id")]
    public Guid? TreasuryAccountId { get; set; }
    public CashBox? TreasuryAccount { get; set; }

    [Column("was_manager_override")]
    public bool WasManagerOverride { get; set; }

    [Column("approved_by_manager_id")]
    public string? ApprovedByManagerId { get; set; }

    [Column("approved_by_manager_name")]
    public string? ApprovedByManagerName { get; set; }

    [Column("override_reason")]
    public string? OverrideReason { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

[Table("suppliers")]
public class Supplier : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("code")]
    public string Code { get; set; } = string.Empty;

    [Required]
    [MaxLength(255)]
    [Column("company_name")]
    public string CompanyName { get; set; } = string.Empty;

    [MaxLength(150)]
    [Column("contact_person")]
    public string? ContactPerson { get; set; }

    [MaxLength(50)]
    [Column("phone")]
    public string? Phone { get; set; }

    [MaxLength(150)]
    [Column("email")]
    public string? Email { get; set; }

    [Column("current_balance")]
    public decimal CurrentBalance { get; set; } = 0.0000m;

    [NotMapped]
    public decimal Balance
    {
        get => CurrentBalance;
        set => CurrentBalance = value;
    }

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

[Table("purchase_bills")]
public class PurchaseBill : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("bill_number")]
    public string BillNumber { get; set; } = string.Empty;

    [Column("supplier_id")]
    public Guid SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("supplier_ref_no")]
    public string SupplierRefNo { get; set; } = string.Empty;

    [Column("invoice_date")]
    public DateTime InvoiceDate { get; set; } = DateTime.UtcNow;

    [Column("target_warehouse_id")]
    public Guid TargetWarehouseId { get; set; }
    public Warehouse? TargetWarehouse { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("payment_terms")]
    public string PaymentTerms { get; set; } = "CASH"; // CASH, CREDIT, PARTIAL

    [Required]
    [MaxLength(20)]
    [Column("payment_type")]
    public string PaymentType { get; set; } = "Cash"; // Cash, Credit, Partial

    [Column("subtotal", TypeName = "numeric(18, 4)")]
    public decimal Subtotal { get; set; }

    [Column("discount_amount", TypeName = "numeric(18, 4)")]
    public decimal DiscountAmount { get; set; }

    [Column("shipping_cost", TypeName = "numeric(18, 4)")]
    public decimal ShippingCost { get; set; }

    [Column("net_total", TypeName = "numeric(18, 4)")]
    public decimal NetTotal { get; set; }

    [Column("paid_amount", TypeName = "numeric(18, 4)")]
    public decimal PaidAmount { get; set; }

    [Column("balance_due", TypeName = "numeric(18, 4)")]
    public decimal BalanceDue { get; set; }

    [Column("remaining_amount", TypeName = "numeric(18, 4)")]
    public decimal RemainingAmount { get; set; }

    [Column("cash_account_id")]
    public Guid? CashAccountId { get; set; }
    public CashBox? CashAccount { get; set; }

    [MaxLength(100)]
    [Column("treasury_account_id")]
    public string? TreasuryAccountId { get; set; }

    [MaxLength(50)]
    [Column("bill_status")]
    public string BillStatus { get; set; } = "POSTED";

    [MaxLength(40)]
    [Column("receiving_status")]
    public string ReceivingStatus { get; set; } = "RECEIVED"; // PENDING_RECEIPT, RECEIVED, RECEIVED_WITH_DISCREPANCY, CANCELLED

    [Column("goods_receipt_id")]
    public Guid? GoodsReceiptId { get; set; }

    [Column("has_receiving_discrepancy")]
    public bool HasReceivingDiscrepancy { get; set; }

    [Column("cancelled_at")]
    public DateTimeOffset? CancelledAt { get; set; }

    [MaxLength(150)]
    [Column("cancelled_by")]
    public string? CancelledBy { get; set; }

    [MaxLength(500)]
    [Column("cancel_reason")]
    public string? CancelReason { get; set; }

    [Column("notes")]
    public string? Notes { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<PurchaseBillItem> Items { get; set; } = new List<PurchaseBillItem>();
}

[Table("purchase_bill_items")]
public class PurchaseBillItem : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("bill_id")]
    public Guid BillId { get; set; }
    public PurchaseBill? Bill { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("item_sku")]
    public string ItemSku { get; set; } = string.Empty;

    [MaxLength(100)]
    [Column("item_barcode")]
    public string? ItemBarcode { get; set; }

    [Required]
    [MaxLength(255)]
    [Column("item_name")]
    public string ItemName { get; set; } = string.Empty;

    [MaxLength(50)]
    [Column("unit_of_measure")]
    public string UnitOfMeasure { get; set; } = "قطعة";

    [Column("quantity")]
    public int Quantity { get; set; }

    [Column("unit_cost")]
    public decimal UnitCost { get; set; }

    [Column("selling_price")]
    public decimal SellingPrice { get; set; }

    [Column("line_total")]
    public decimal LineTotal { get; set; }

    [Column("is_newly_created_product")]
    public bool IsNewlyCreatedProduct { get; set; }

    [Column("batch_splits_json", TypeName = "jsonb")]
    public string? BatchSplitsJson { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

[Table("fifo_cost_batches")]
public class FifoCostBatch : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("purchase_bill_id")]
    public Guid? PurchaseBillId { get; set; }
    public PurchaseBill? PurchaseBill { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("batch_reference")]
    public string BatchReference { get; set; } = string.Empty;

    [Column("batch_date")]
    public DateTime BatchDate { get; set; } = DateTime.UtcNow;

    [Column("initial_quantity")]
    public int InitialQuantity { get; set; }

    [Column("remaining_quantity")]
    public int RemainingQuantity { get; set; }

    [Column("unit_cost")]
    public decimal UnitCost { get; set; }

    [Column("is_exhausted")]
    public bool IsExhausted { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

[Table("supplier_ledgers")]
public class SupplierLedger : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("supplier_id")]
    public Guid SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("transaction_type")]
    public string TransactionType { get; set; } = "PURCHASE_BILL"; // PURCHASE_BILL, PAYMENT_VOUCHER

    [Column("reference_id")]
    public Guid? ReferenceId { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("reference_number")]
    public string ReferenceNumber { get; set; } = string.Empty;

    [Column("debit")]
    public decimal Debit { get; set; } = 0.00m;

    [Column("credit")]
    public decimal Credit { get; set; } = 0.00m;

    [Column("running_balance")]
    public decimal RunningBalance { get; set; }

    [Column("notes")]
    public string? Notes { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// DTOs for Inbound Purchase Bill Processing
public record CreatePurchaseBillDto(
    Guid? SupplierId,
    string SupplierRefNo,
    DateTime InvoiceDate,
    Guid? TargetWarehouseId,
    string PaymentTerms,
    decimal Subtotal,
    decimal DiscountAmount,
    decimal ShippingCost,
    decimal NetTotal,
    decimal PaidAmount,
    decimal BalanceDue,
    string? TreasuryAccountId,
    string? Notes,
    List<PurchaseBillItemInputDto> Items,
    string? NewSupplierName = null,
    string? NewSupplierPhone = null,
    string? Currency = null,
    string? PaymentType = null,
    decimal? RemainingAmount = null,
    Guid? CashAccountId = null,
    string? TargetWarehouseCode = null,
    Guid? BranchId = null
);

public record CancelPurchaseBillDto(
    string? Reason = null
);

public record CreateSupplierDto(
    string CompanyName,
    string? ContactPerson = null,
    string? Phone = null,
    string? Email = null
);

public record SupplierPaymentRequestDto(
    decimal Amount,
    Guid CashAccountId,
    DateTime? PaymentDate = null,
    string? ReferenceNumber = null,
    string? Notes = null
);

public record PurchaseBillItemInputDto(
    Guid? ProductId,
    string Sku,
    string? Barcode,
    string Name,
    string? CategoryName,
    string UnitOfMeasure,
    decimal Quantity,
    decimal UnitCost,
    decimal? SellingPrice,
    decimal LineTotal,
    bool IsNewProduct,
    List<string>? SerialNumbers = null,
    bool? RequiresSerialNumber = null,
    bool? RequiresSerialTracking = null,
    int? WarrantyMonths = null,
    bool? HasExpiryDate = null,
    int? DefaultShelfLifeDays = null,
    string? BatchNumber = null,
    DateOnly? ProductionDate = null,
    DateOnly? ExpiryDate = null,
    bool AllowExpiredQuarantineOverride = false,
    List<BatchSplitInputDto>? BatchSplits = null
);

// ============================================================================
// Multi-Tenant Identity Entities
// Standard ERP Format: [username]@[company_slug] (e.g. mustafa@m, admin@m)
// ============================================================================

[Table("tenants")]
public class Tenant
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    [MaxLength(150)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(50)]
    [Column("slug")]
    public string Slug { get; set; } = string.Empty;

    [MaxLength(10)]
    [Column("country_code")]
    public string CountryCode { get; set; } = "IQ";

    [MaxLength(10)]
    [Column("currency")]
    public string Currency { get; set; } = "IQD";

    [MaxLength(50)]
    [Column("plan")]
    public string Plan { get; set; } = "Pro";

    [Column("plan_type")]
    public SubscriptionPlan PlanType { get; set; } = SubscriptionPlan.Pro;

    [Column("trial_ends_at")]
    public DateTime? TrialEndsAt { get; set; } = DateTime.UtcNow.AddDays(14);

    [Column("expires_at")]
    public DateTime? ExpiresAt { get; set; } = DateTime.UtcNow.AddDays(14);

    [Column("subscription_expires_at")]
    public DateTime? SubscriptionExpiresAt { get; set; }

    [Column("max_branches")]
    public int MaxBranches { get; set; } = 5;

    [Column("max_users")]
    public int MaxUsers { get; set; } = 20;

    [Column("business_preset")]
    public BusinessPreset BusinessPreset { get; set; } = BusinessPreset.Custom;

    [Column("features", TypeName = "jsonb")]
    public CompanyFeatures Features { get; set; } = new();

    [Column("features_enabled", TypeName = "jsonb")]
    public string FeaturesEnabled { get; set; } = "{\"wms\": false, \"pos\": true}";

    [Column("ui_visibility_json", TypeName = "jsonb")]
    public Dictionary<string, bool>? UiVisibility { get; set; }

    [Column("is_tax_enabled")]
    public bool IsTaxEnabled { get; set; } = false;

    [Column("tax_rate", TypeName = "numeric(5, 2)")]
    public decimal TaxRate { get; set; } = 0.00m;

    [MaxLength(20)]
    [Column("billing_cycle")]
    public string BillingCycle { get; set; } = "yearly";

    [Column("billing_cycle_type")]
    public ERP.Warehouse.Api.Models.BillingCycle BillingCycleType { get; set; } = ERP.Warehouse.Api.Models.BillingCycle.Monthly;

    [MaxLength(150)]
    [Column("contact_info")]
    public string? ContactInfo { get; set; }

    [MaxLength(1000)]
    [Column("logo_url")]
    public string? LogoUrl { get; set; }

    [Column("last_backup_at")]
    public DateTimeOffset? LastBackupAt { get; set; }

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("strict_privacy_lock")]
    public bool StrictPrivacyLock { get; set; } = true;

    [Required]
    [MaxLength(64)]
    [Column("security_stamp")]
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<User> Users { get; set; } = new List<User>();
}

[Table("cash_boxes")]
public class CashBox : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }
    public Branch? Branch { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("code")]
    public string Code { get; set; } = "CB-01";

    [Required]
    [MaxLength(150)]
    [Column("name")]
    public string Name { get; set; } = "صندوق الكاش الافتراضي";

    [Column("warehouse_id")]
    public Guid? WarehouseId { get; set; }

    [MaxLength(10)]
    [Column("currency")]
    public string Currency { get; set; } = "IQD";

    [Required]
    [MaxLength(30)]
    [Column("account_type")]
    public string AccountType { get; set; } = "Cashbox"; // Cashbox, BankAccount, DigitalWallet

    [MaxLength(30)]
    [Column("account_subtype")]
    public string? AccountSubtype { get; set; } // CASH, ZAINCASH, QICARD, BANK

    [MaxLength(100)]
    [Column("wallet_or_account_number")]
    public string? WalletOrAccountNumber { get; set; }

    [Column("is_default_pos")]
    public bool IsDefaultPos { get; set; } = false;

    [MaxLength(500)]
    [Column("notes")]
    public string? Notes { get; set; }

    [Column("current_balance")]
    public decimal CurrentBalance { get; set; } = 0.0000m;

    [NotMapped]
    public decimal Balance
    {
        get => CurrentBalance;
        set => CurrentBalance = value;
    }

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

[Table("treasury_transactions")]
public class TreasuryTransaction : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Column("cash_box_id")]
    public Guid CashBoxId { get; set; }
    public CashBox? CashBox { get; set; }

    [Column("expense_voucher_id")]
    public Guid? ExpenseVoucherId { get; set; }
    public ExpenseVoucher? ExpenseVoucher { get; set; }

    [Column("purchase_bill_id")]
    public Guid? PurchaseBillId { get; set; }
    public PurchaseBill? PurchaseBill { get; set; }

    [Column("supplier_id")]
    public Guid? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    [Column("customer_id")]
    public Guid? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    [Required]
    [MaxLength(30)]
    [Column("transaction_type")]
    public string TransactionType { get; set; } = "PAYMENT"; // PAYMENT, RECEIPT, REFUND

    [Column("amount", TypeName = "numeric(18, 4)")]
    public decimal Amount { get; set; }

    [Column("balance_after", TypeName = "numeric(18, 4)")]
    public decimal BalanceAfter { get; set; }

    [MaxLength(100)]
    [Column("reference_number")]
    public string? ReferenceNumber { get; set; }

    [MaxLength(200)]
    [Column("party_name")]
    public string? PartyName { get; set; }

    [Column("voucher_date")]
    public DateTimeOffset VoucherDate { get; set; } = DateTimeOffset.UtcNow;

    [Column("transfer_group_id")]
    public Guid? TransferGroupId { get; set; }

    /// <summary>
    /// The cashier shift whose drawer took this cash. Set only for receipts that no sales invoice or
    /// repair ticket already ties to the shift (cash installment collections), so the shift's expected
    /// cash counts each amount once.
    /// </summary>
    [Column("cashier_shift_id")]
    public Guid? CashierShiftId { get; set; }

    [MaxLength(500)]
    [Column("notes")]
    public string? Notes { get; set; }

    [MaxLength(150)]
    [Column("created_by")]
    public string? CreatedBy { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public record TreasuryVoucherRequestDto(
    Guid AccountId,
    decimal Amount,
    string? PartyName = null,
    string? Reference = null,
    string? Notes = null,
    DateTimeOffset? VoucherDate = null,
    Guid? CustomerId = null,
    Guid? SupplierId = null,
    string? PartyType = null
);

public static class CustomerLedgerTransactionTypes
{
    public const string CreditSale = "CREDIT_SALE";
    public const string ReceiptVoucher = "RECEIPT_VOUCHER";
    public const string CreditNote = "CREDIT_NOTE";
    public const string OpeningBalance = "OPENING_BALANCE";

    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        CreditSale,
        ReceiptVoucher,
        CreditNote,
        OpeningBalance
    };
}

[Table("customer_ledgers")]
public class CustomerLedger : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("customer_id")]
    public Guid CustomerId { get; set; }
    public Customer? Customer { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("transaction_type")]
    public string TransactionType { get; set; } = "RECEIPT_VOUCHER";

    [Column("reference_id")]
    public Guid? ReferenceId { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("reference_number")]
    public string ReferenceNumber { get; set; } = string.Empty;

    [Column("debit", TypeName = "numeric(18, 4)")]
    public decimal Debit { get; set; } = 0.0000m;

    [Column("credit", TypeName = "numeric(18, 4)")]
    public decimal Credit { get; set; } = 0.0000m;

    [Column("running_balance", TypeName = "numeric(18, 4)")]
    public decimal RunningBalance { get; set; } = 0.0000m;

    [Column("notes")]
    public string? Notes { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public record TreasuryTransferRequestDto(
    Guid FromAccountId,
    Guid ToAccountId,
    decimal Amount,
    string? Reference = null,
    string? Notes = null,
    DateTimeOffset? VoucherDate = null,
    decimal? ExchangeRate = null
);

public record CreateTreasuryAccountDto(
    string Name,
    string AccountType = "Cashbox",
    string? Currency = "IQD",
    decimal? OpeningBalance = null,
    decimal InitialBalance = 0m,
    string? Code = null,
    string? WalletOrAccountNumber = null,
    bool IsDefaultPos = false,
    string? Notes = null,
    Guid? BranchId = null
);

public record UpdateTreasuryAccountDto(
    string Name,
    string AccountType = "Cashbox",
    string? Currency = "IQD",
    bool? IsActive = null,
    string? WalletOrAccountNumber = null,
    bool? IsDefaultPos = null,
    string? Notes = null,
    Guid? BranchId = null
);

[Table("cash_expenses")]
public class CashExpense : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("amount")]
    public decimal Amount { get; set; }

    [MaxLength(10)]
    [Column("currency")]
    public string Currency { get; set; } = "IQD";

    [Required]
    [MaxLength(100)]
    [Column("expense_category_id")]
    public string ExpenseCategoryId { get; set; } = string.Empty;

    [MaxLength(150)]
    [Column("category_name")]
    public string CategoryName { get; set; } = string.Empty;

    [MaxLength(100)]
    [Column("shift_id")]
    public string? ShiftId { get; set; }

    [MaxLength(30)]
    [Column("source")]
    public string Source { get; set; } = nameof(InvoiceSource.POS);

    [Column("treasury_account_id")]
    public Guid? TreasuryAccountId { get; set; }
    public CashBox? TreasuryAccount { get; set; }

    [Column("cash_box_id")]
    public Guid? CashBoxId { get; set; }

    [MaxLength(500)]
    [Column("notes")]
    public string? Notes { get; set; }

    [MaxLength(100)]
    [Column("created_by")]
    public string? CreatedBy { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

[Table("users")]
public class User : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("username")]
    public string Username { get; set; } = string.Empty;

    [Required]
    [MaxLength(255)]
    [Column("password_hash")]
    public string PasswordHash { get; set; } = string.Empty;

    [Required]
    [MaxLength(150)]
    [Column("full_name")]
    public string FullName { get; set; } = string.Empty;

    [MaxLength(150)]
    [Column("email")]
    public string? Email { get; set; }

    [MaxLength(50)]
    [Column("phone")]
    public string? Phone { get; set; }

    [Required]
    [Column("role")]
    public UserRole Role { get; set; } = UserRole.Cashier;

    [MaxLength(50)]
    [Column("branch_id")]
    public string BranchId { get; set; } = "WH-01";

    [MaxLength(50)]
    [Column("default_warehouse_id")]
    public string DefaultWarehouseId { get; set; } = "WH-01";

    [MaxLength(255)]
    [Column("avatar_url")]
    public string? AvatarUrl { get; set; }

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("last_login_at")]
    public DateTime? LastLoginAt { get; set; }

    [Column("notes")]
    public string? Notes { get; set; }

    [Column("must_change_password")]
    public bool MustChangePassword { get; set; } = false;

    [Column("email_confirmed")]
    public bool EmailConfirmed { get; set; } = true;

    [Column("all_branches")]
    public bool AllBranches { get; set; } = false;

    [MaxLength(255)]
    [Column("password_reset_token_hash")]
    public string? PasswordResetTokenHash { get; set; }

    [Column("password_reset_expires_at")]
    public DateTime? PasswordResetExpiresAt { get; set; }

    [Required]
    [MaxLength(64)]
    [Column("security_stamp")]
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
}

[Table("tenant_support_tokens")]
public class TenantSupportToken : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(255)]
    [Column("code_hash")]
    public string CodeHash { get; set; } = string.Empty;

    [Required]
    [MaxLength(30)]
    [Column("access_mode")]
    public string AccessMode { get; set; } = "ReadOnly";

    [Column("generated_by_user_id")]
    public Guid GeneratedByUserId { get; set; }

    [Column("expires_at")]
    public DateTimeOffset ExpiresAt { get; set; }

    [Column("revoked_at")]
    public DateTimeOffset? RevokedAt { get; set; }

    [Column("consumed_at")]
    public DateTimeOffset? ConsumedAt { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

[Table("warehouse_dispatch_orders")]
public class WarehouseDispatchOrder : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Column("invoice_id")]
    public Guid InvoiceId { get; set; }
    public SalesInvoice? Invoice { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("invoice_number")]
    public string InvoiceNumber { get; set; } = string.Empty;

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [MaxLength(150)]
    [Column("customer_name")]
    public string? CustomerName { get; set; }

    [MaxLength(150)]
    [Column("cashier_name")]
    public string? CashierName { get; set; }

    [Required]
    [Column("items_snapshot", TypeName = "jsonb")]
    public string ItemsSnapshot { get; set; } = "[]";

    [Column("total_quantity")]
    public int TotalQuantity { get; set; } = 1;

    [MaxLength(20)]
    [Column("status")]
    public string Status { get; set; } = "PENDING"; // PENDING, PREPARED, FULFILLED, CANCELLED

    [Column("notes")]
    public string? Notes { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("prepared_at")]
    public DateTime? PreparedAt { get; set; }

    [MaxLength(150)]
    [Column("prepared_by")]
    public string? PreparedBy { get; set; }

    [Column("fulfilled_at")]
    public DateTime? FulfilledAt { get; set; }

    [MaxLength(150)]
    [Column("fulfilled_by")]
    public string? FulfilledBy { get; set; }

    [Column("handed_over_at")]
    public DateTime? HandedOverAt { get; set; }

    [MaxLength(150)]
    [Column("handed_over_by")]
    public string? HandedOverBy { get; set; }

    [Column("handover_driver_id")]
    public Guid? HandoverDriverId { get; set; }

    [MaxLength(150)]
    [Column("handover_driver_name")]
    public string? HandoverDriverName { get; set; }

    [MaxLength(100)]
    [Column("handover_reference")]
    public string? HandoverReference { get; set; }

    [Column("handover_notes")]
    public string? HandoverNotes { get; set; }

    [Column("cancelled_at")]
    public DateTime? CancelledAt { get; set; }

    [MaxLength(150)]
    [Column("cancelled_by")]
    public string? CancelledBy { get; set; }

    [Column("cancel_reason")]
    public string? CancelReason { get; set; }

    [Column("previous_items_snapshot", TypeName = "jsonb")]
    public string? PreviousItemsSnapshot { get; set; }

    [Column("revision_number")]
    public int RevisionNumber { get; set; } = 1;

    [Column("last_edited_at")]
    public DateTime? LastEditedAt { get; set; }
}

[Table("rma_return_requests")]
public class RmaReturnRequest : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("rma_number")]
    public string RmaNumber { get; set; } = string.Empty;

    [Column("invoice_id")]
    public Guid InvoiceId { get; set; }
    public SalesInvoice? Invoice { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("invoice_number")]
    public string InvoiceNumber { get; set; } = string.Empty;

    /// <summary>The invoice line this return belongs to. Null on rows written before script 60.</summary>
    [Column("invoice_item_id")]
    public Guid? InvoiceItemId { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [MaxLength(100)]
    [Column("sku")]
    public string Sku { get; set; } = string.Empty;

    [MaxLength(200)]
    [Column("product_name")]
    public string ProductName { get; set; } = string.Empty;

    [MaxLength(100)]
    [Column("serial_number")]
    public string SerialNumber { get; set; } = string.Empty;

    [MaxLength(150)]
    [Column("customer_name")]
    public string CustomerName { get; set; } = string.Empty;

    [MaxLength(50)]
    [Column("customer_phone")]
    public string CustomerPhone { get; set; } = string.Empty;

    [Column("return_quantity")]
    public int ReturnQuantity { get; set; } = 1;

    [Column("refund_amount")]
    public decimal RefundAmount { get; set; }

    [MaxLength(10)]
    [Column("currency")]
    public string Currency { get; set; } = "IQD";

    [MaxLength(50)]
    [Column("warranty_status")]
    public string WarrantyStatus { get; set; } = "VALID_UNDER_WARRANTY";

    [MaxLength(50)]
    [Column("decision")]
    public string Decision { get; set; } = "PENDING_INSPECTION";

    [Column("warehouse_id")]
    public Guid? WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("batch_id")]
    public Guid? BatchId { get; set; }
    public InventoryBatch? Batch { get; set; }

    [Column("restocked_at")]
    public DateTime? RestockedAt { get; set; }

    [MaxLength(150)]
    [Column("restocked_by")]
    public string? RestockedBy { get; set; }

    [Column("return_reason")]
    public string ReturnReason { get; set; } = string.Empty;

    [MaxLength(30)]
    [Column("condition_grade")]
    public string? ConditionGrade { get; set; } // SELLABLE, DAMAGED, PARTIAL

    [Column("sellable_quantity")]
    public int SellableQuantity { get; set; } = 0;

    [Column("damaged_quantity")]
    public int DamagedQuantity { get; set; } = 0;

    [Column("inspection_notes")]
    public string? InspectionNotes { get; set; }

    [Column("inspected_at")]
    public DateTime? InspectedAt { get; set; }

    [MaxLength(150)]
    [Column("inspected_by")]
    public string? InspectedBy { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

[Table("employee_financial_transactions")]
public class EmployeeFinancialTransaction : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [Column("employee_id")]
    public Guid EmployeeId { get; set; }

    [MaxLength(150)]
    [Column("employee_name")]
    public string EmployeeName { get; set; } = string.Empty;

    [Required]
    [Column("transaction_date")]
    public DateTime TransactionDate { get; set; } = DateTime.UtcNow;

    [Required]
    [MaxLength(50)]
    [Column("reference_number")]
    public string ReferenceNumber { get; set; } = string.Empty;

    [Required]
    [MaxLength(50)]
    [Column("transaction_type")]
    public string TransactionType { get; set; } = string.Empty; // سلفة نقدية، راتب شهري، عمولة مبيعات، خصم، عجز وردية

    [MaxLength(500)]
    [Column("description")]
    public string Description { get; set; } = string.Empty;

    [Column("debit", TypeName = "decimal(18,2)")]
    public decimal Debit { get; set; } = 0; // مدين (عليه)

    [Column("credit", TypeName = "decimal(18,2)")]
    public decimal Credit { get; set; } = 0; // دائن (له)

    [MaxLength(10)]
    [Column("currency")]
    public string Currency { get; set; } = "IQD";

    [MaxLength(100)]
    [Column("created_by")]
    public string CreatedBy { get; set; } = "System";

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// ============================================================================
// Customers & Price Tier Linking
// ============================================================================

[Table("customers")]
public class Customer : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("code")]
    public string Code { get; set; } = string.Empty;

    [Required]
    [MaxLength(255)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(50)]
    [Column("phone")]
    public string? Phone { get; set; }

    [MaxLength(150)]
    [Column("email")]
    public string? Email { get; set; }

    [MaxLength(100)]
    [Column("tax_number")]
    public string? TaxNumber { get; set; }

    [Column("credit_limit")]
    public decimal CreditLimit { get; set; } = 0.0000m;

    [Column("current_balance")]
    public decimal CurrentBalance { get; set; } = 0.0000m;

    [Column("loyalty_points_balance", TypeName = "numeric(18, 4)")]
    public decimal LoyaltyPointsBalance { get; set; } = 0.0000m;

    [Column("pending_loyalty_points_balance", TypeName = "numeric(18, 4)")]
    public decimal PendingLoyaltyPointsBalance { get; set; } = 0.0000m;

    [MaxLength(40)]
    [Column("loyalty_member_code")]
    public string? LoyaltyMemberCode { get; set; }

    [MaxLength(128)]
    [Column("loyalty_card_token")]
    public string? LoyaltyCardToken { get; set; }

    [MaxLength(255)]
    [Column("loyalty_pin_hash")]
    public string? LoyaltyPinHash { get; set; }

    [Column("loyalty_failed_pin_attempts")]
    public int LoyaltyFailedPinAttempts { get; set; } = 0;

    [Column("loyalty_pin_locked_until")]
    public DateTimeOffset? LoyaltyPinLockedUntil { get; set; }

    [MaxLength(40)]
    [Column("normalized_phone")]
    public string? NormalizedPhone { get; set; }

    [Column("price_list_id")]
    public Guid? PriceListId { get; set; }
    public PriceList? PriceList { get; set; }

    [Column("is_default_cash_customer")]
    public bool IsDefaultCashCustomer { get; set; } = false;

    [MaxLength(150)]
    [Column("created_by")]
    public string? CreatedBy { get; set; }

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// ============================================================================
// 1. Operational Expenses ("Mahruqat" Overheads, Budgets & Allocations)
// ============================================================================

public static class ExpenseGroupTypes
{
    public const string Fixed = "Fixed";
    public const string Variable = "Variable";
    public const string Marketing = "Marketing";
    public const string HiddenLoss = "HiddenLoss";

    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
    {
        Fixed, Variable, Marketing, HiddenLoss
    };

    public static string Normalize(string? raw)
    {
        var clean = (raw ?? string.Empty).Trim();
        return clean.ToUpperInvariant() switch
        {
            "FIXED" => Fixed,
            "MARKETING" => Marketing,
            "HIDDENLOSS" or "HIDDEN_LOSS" => HiddenLoss,
            _ => Variable
        };
    }
}

public static class ExpensePaymentSources
{
    public const string CashDrawer = "CashDrawer";
    public const string BankAccount = "BankAccount";
    public const string EWallet = "EWallet";
    public const string OwnerLoan = "OwnerLoan";
    public const string External = "External";

    public static bool RequiresCashBox(string? source)
    {
        var norm = Normalize(source);
        return norm is CashDrawer or BankAccount or EWallet;
    }

    public static string Normalize(string? raw)
    {
        var clean = (raw ?? string.Empty).Trim().ToUpperInvariant();
        return clean switch
        {
            "CASHDRAWER" or "CASH_DRAWER" or "CASH" => CashDrawer,
            "BANKACCOUNT" or "BANK_ACCOUNT" or "BANK_TRANSFER" or "BANKTRANSFER" or "CHECK" => BankAccount,
            "EWALLET" or "E_WALLET" or "ZAIN_CASH" or "QI_CARD" => EWallet,
            "OWNERLOAN" or "OWNER_LOAN" => OwnerLoan,
            "EXTERNAL" => External,
            _ => CashDrawer
        };
    }
}

public static class ExpenseVoucherStatuses
{
    public const string Draft = "DRAFT";
    public const string Approved = "APPROVED";
    public const string Posted = "POSTED";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";
    public const string Voided = "VOIDED";
    public const string Reversed = "REVERSED";
    public const string Reversal = "REVERSAL";

    public static bool IsPosted(string? status)
    {
        var s = (status ?? string.Empty).Trim().ToUpperInvariant();
        return s is Approved or Posted;
    }

    public static bool IsReversedOrVoided(string? status)
    {
        var s = (status ?? string.Empty).Trim().ToUpperInvariant();
        return s is Voided or Reversed;
    }
}

public static class ExpenseDefaultCategoryCatalog
{
    public record DefaultCategorySeed(string Code, string GroupType, string NameAr, string NameEn);

    public static readonly IReadOnlyList<DefaultCategorySeed> Items = new List<DefaultCategorySeed>
    {
        // Fixed Monthly Overheads
        new("RENT", ExpenseGroupTypes.Fixed, "إيجار المحل / المستودع", "Shop / Warehouse Rent"),
        new("SALARIES", ExpenseGroupTypes.Fixed, "الرواتب والأجور", "Staff Salaries & Wages"),
        new("UTILITIES_POWER_INTERNET", ExpenseGroupTypes.Fixed, "المولدة / الكهرباء والإنترنت", "Generator / Grid Electricity & Internet"),
        new("SOFTWARE_SUBSCRIPTIONS", ExpenseGroupTypes.Fixed, "اشتراكات البرامج والنظام", "Software / ERP Subscriptions"),
        new("GOVERNMENT_FEES_TAXES", ExpenseGroupTypes.Fixed, "الرسوم الحكومية والإجازات والضرائب", "Government Fees, Licenses & Taxes"),

        // Variable Operating Expenses
        new("PACKAGING_SUPPLIES", ExpenseGroupTypes.Variable, "التغليف والأكياس والكراتين والملصقات", "Packaging, Bags, Boxes & Thermal/Barcode Rolls"),
        new("HOSPITALITY_PETTY_CASH", ExpenseGroupTypes.Variable, "الضيافة والتنظيف والنثريات اليومية", "Hospitality, Cleaning & Minor Daily Petty Cash"),
        new("DELIVERY_FUEL_MAINTENANCE", ExpenseGroupTypes.Variable, "دعم التوصيل والوقود وصيانة الأسطول", "Delivery Subsidies / Fuel / Fleet Maintenance"),
        new("PAYMENT_PROCESSING_FEES", ExpenseGroupTypes.Variable, "عمولات الدفع الإلكتروني والمحافظ", "Payment Gateway / POS / E-Wallet Processing Fees"),

        // Marketing & Growth
        new("PAID_ADS_MARKETING", ExpenseGroupTypes.Marketing, "الإعلانات الممولة والحملات الترويجية", "Paid Social Ads & Promotions"),
        new("PRINT_MEDIA_CREATORS", ExpenseGroupTypes.Marketing, "المطبوعات واللافتات والتصوير والمؤثرين", "Print, Signage, Photography & Creator Commissions"),

        // Hidden Burn & Loss Tracking
        new("EXPIRY_DAMAGE_LOSS", ExpenseGroupTypes.HiddenLoss, "شطب المواد التالفة والمنتهية الصلاحية", "Expired / Spoiled / Damaged Stock Write-Offs"),
        new("SHRINKAGE_VARIANCE", ExpenseGroupTypes.HiddenLoss, "العجز المخزني وفروقات الصندوق", "Inventory Shrinkage / Cash Variance"),
        new("BAD_DEBTS", ExpenseGroupTypes.HiddenLoss, "الديون المعدومة غير القابلة للتحصيل", "Bad Debts / Uncollectible Receivables"),
        new("EQUIPMENT_DEPRECIATION", ExpenseGroupTypes.HiddenLoss, "اندثار واستهلاك المعدات", "Equipment Depreciation")
    };
}

[Table("expense_categories")]
public class ExpenseCategory : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("code")]
    public string Code { get; set; } = string.Empty;

    [Required]
    [MaxLength(150)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(30)]
    [Column("group_type")]
    public string GroupType { get; set; } = ExpenseGroupTypes.Variable;

    [Column("is_default")]
    public bool IsDefault { get; set; } = false;

    [Column("monthly_budget_cap", TypeName = "numeric(18, 4)")]
    public decimal MonthlyBudgetCap { get; set; } = 0.0000m;

    [Column("description")]
    public string? Description { get; set; }

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<ExpenseVoucher> Vouchers { get; set; } = new List<ExpenseVoucher>();
    public ICollection<ExpenseBudget> Budgets { get; set; } = new List<ExpenseBudget>();
}

[Table("expense_vouchers")]
public class ExpenseVoucher : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("voucher_number")]
    public string VoucherNumber { get; set; } = string.Empty;

    [Column("voucher_date")]
    public DateTime VoucherDate { get; set; } = DateTime.UtcNow;

    [Column("expense_category_id")]
    public Guid? ExpenseCategoryId { get; set; }
    public ExpenseCategory? ExpenseCategory { get; set; }

    [Column("cash_box_id")]
    public Guid? CashBoxId { get; set; }
    public CashBox? CashBox { get; set; }

    [Column("amount", TypeName = "numeric(18, 4)")]
    public decimal Amount { get; set; }

    [MaxLength(10)]
    [Column("currency")]
    public string Currency { get; set; } = "IQD";

    [Column("exchange_rate", TypeName = "numeric(18, 4)")]
    public decimal ExchangeRate { get; set; } = 1.0000m;

    [Column("base_currency_amount", TypeName = "numeric(18, 4)")]
    public decimal BaseCurrencyAmount { get; set; }

    [MaxLength(50)]
    [Column("payment_method")]
    public string PaymentMethod { get; set; } = "CASH"; // CASH, BANK_TRANSFER, CHECK, EWALLET, OWNER_LOAN

    [Required]
    [MaxLength(30)]
    [Column("payment_source")]
    public string PaymentSource { get; set; } = ExpensePaymentSources.CashDrawer;

    [MaxLength(100)]
    [Column("shift_id")]
    public string? ShiftId { get; set; }

    [MaxLength(150)]
    [Column("beneficiary_name")]
    public string? BeneficiaryName { get; set; }

    [MaxLength(20)]
    [Column("status")]
    public string Status { get; set; } = "DRAFT"; // DRAFT, APPROVED, POSTED, REJECTED, CANCELLED, VOIDED, REVERSED, REVERSAL

    [Column("reversal_of_expense_id")]
    public Guid? ReversalOfExpenseId { get; set; }
    public ExpenseVoucher? ReversalOfExpense { get; set; }

    [MaxLength(50)]
    [Column("linked_reference_type")]
    public string? LinkedReferenceType { get; set; }

    [Column("linked_reference_id")]
    public Guid? LinkedReferenceId { get; set; }

    [MaxLength(150)]
    [Column("approved_by")]
    public string? ApprovedBy { get; set; }

    [Column("approved_at")]
    public DateTime? ApprovedAt { get; set; }

    [Column("voided_at")]
    public DateTime? VoidedAt { get; set; }

    [MaxLength(150)]
    [Column("voided_by_user_id")]
    public string? VoidedByUserId { get; set; }

    [MaxLength(500)]
    [Column("void_reason")]
    public string? VoidReason { get; set; }

    [Column("recurring_expense_id")]
    public Guid? RecurringExpenseId { get; set; }
    public RecurringExpense? RecurringExpense { get; set; }

    [MaxLength(500)]
    [Column("notes")]
    public string? Notes { get; set; }

    [MaxLength(100)]
    [Column("receipt_reference")]
    public string? ReceiptReference { get; set; }

    [MaxLength(100)]
    [Column("created_by")]
    public string? CreatedBy { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<ExpenseAllocation> Allocations { get; set; } = new List<ExpenseAllocation>();
}

[Table("expense_allocations")]
public class ExpenseAllocation : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("expense_id")]
    public Guid ExpenseId { get; set; }
    public ExpenseVoucher? Expense { get; set; }

    [Column("branch_id")]
    public Guid BranchId { get; set; }

    [Column("allocated_amount", TypeName = "numeric(18, 4)")]
    public decimal AllocatedAmount { get; set; }

    [Column("allocation_percentage", TypeName = "numeric(18, 4)")]
    public decimal AllocationPercentage { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

[Table("expense_budgets")]
public class ExpenseBudget : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Column("category_id")]
    public Guid CategoryId { get; set; }
    public ExpenseCategory? Category { get; set; }

    [Required]
    [MaxLength(20)]
    [Column("period_type")]
    public string PeriodType { get; set; } = "Monthly";

    [Column("limit_amount", TypeName = "numeric(18, 4)")]
    public decimal LimitAmount { get; set; }

    [Column("warning_threshold_percent", TypeName = "numeric(18, 4)")]
    public decimal WarningThresholdPercent { get; set; } = 80.0000m;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// ============================================================================
// 2. Sales Quotations & Line Items
// ============================================================================

[Table("sales_quotations")]
public class SalesQuotation : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("quotation_number")]
    public string QuotationNumber { get; set; } = string.Empty;

    [Column("quotation_date")]
    public DateTime QuotationDate { get; set; } = DateTime.UtcNow;

    [Column("expiry_date")]
    public DateTime ExpiryDate { get; set; } = DateTime.UtcNow.AddDays(15);

    [Column("customer_id")]
    public Guid? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    [MaxLength(150)]
    [Column("customer_name")]
    public string CustomerName { get; set; } = string.Empty;

    [MaxLength(50)]
    [Column("customer_phone")]
    public string? CustomerPhone { get; set; }

    [MaxLength(255)]
    [Column("customer_address")]
    public string? CustomerAddress { get; set; }

    [MaxLength(100)]
    [Column("customer_tax_no")]
    public string? CustomerTaxNo { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("subtotal")]
    public decimal Subtotal { get; set; }

    [Column("discount_amount")]
    public decimal DiscountAmount { get; set; }

    [Column("tax_amount")]
    public decimal TaxAmount { get; set; }

    [Column("total_amount")]
    public decimal TotalAmount { get; set; }

    [MaxLength(10)]
    [Column("currency")]
    public string Currency { get; set; } = "IQD";

    [Column("exchange_rate")]
    public decimal ExchangeRate { get; set; } = 1.0000m;

    [MaxLength(20)]
    [Column("status")]
    public string Status { get; set; } = "Draft"; // Draft, Sent, Accepted, Expired, Converted, Cancelled

    [Column("converted_invoice_id")]
    public Guid? ConvertedInvoiceId { get; set; }
    public SalesInvoice? ConvertedInvoice { get; set; }

    [Column("converted_at")]
    public DateTime? ConvertedAt { get; set; }

    [MaxLength(100)]
    [Column("salesperson_id")]
    public string? SalespersonId { get; set; }

    [MaxLength(150)]
    [Column("salesperson_name")]
    public string? SalespersonName { get; set; }

    [Column("terms_and_conditions")]
    public string? TermsAndConditions { get; set; }

    [Column("notes")]
    public string? Notes { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<SalesQuotationItem> Items { get; set; } = new List<SalesQuotationItem>();
}

[Table("sales_quotation_items")]
public class SalesQuotationItem : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("quotation_id")]
    public Guid QuotationId { get; set; }
    public SalesQuotation? Quotation { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("product_sku")]
    public string ProductSku { get; set; } = string.Empty;

    [Required]
    [MaxLength(255)]
    [Column("product_name")]
    public string ProductName { get; set; } = string.Empty;

    [MaxLength(50)]
    [Column("unit_of_measure")]
    public string UnitOfMeasure { get; set; } = "قطعة";

    [Column("quantity")]
    public decimal Quantity { get; set; }

    [Column("unit_price")]
    public decimal UnitPrice { get; set; }

    [Column("discount_percent")]
    public decimal DiscountPercent { get; set; }

    [Column("discount_amount")]
    public decimal DiscountAmount { get; set; }

    [Column("tax_percent")]
    public decimal TaxPercent { get; set; }

    [Column("tax_amount")]
    public decimal TaxAmount { get; set; }

    [Column("line_total")]
    public decimal LineTotal { get; set; }

    [MaxLength(255)]
    [Column("notes")]
    public string? Notes { get; set; }
}

// ============================================================================
// 3. Price Lists, Tiers & Product Bundles
// ============================================================================

[Table("price_lists")]
public class PriceList : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("code")]
    public string Code { get; set; } = string.Empty;

    [Required]
    [MaxLength(150)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(10)]
    [Column("currency")]
    public string Currency { get; set; } = "IQD";

    [Column("is_default")]
    public bool IsDefault { get; set; } = false;

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("start_date")]
    public DateTime? StartDate { get; set; }

    [Column("end_date")]
    public DateTime? EndDate { get; set; }

    [Column("description")]
    public string? Description { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<PriceListItem> Items { get; set; } = new List<PriceListItem>();
}

[Table("price_list_items")]
public class PriceListItem : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("price_list_id")]
    public Guid PriceListId { get; set; }
    public PriceList? PriceList { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("min_quantity")]
    public decimal MinQuantity { get; set; } = 1.0m;

    [Column("unit_price")]
    public decimal UnitPrice { get; set; }

    [Column("discount_percent")]
    public decimal DiscountPercent { get; set; } = 0.0m;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

[Table("product_bundle_items")]
public class ProductBundleItem : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("parent_product_id")]
    public Guid ParentProductId { get; set; }
    public Product? ParentProduct { get; set; }

    [Column("component_product_id")]
    public Guid ComponentProductId { get; set; }
    public Product? ComponentProduct { get; set; }

    [Column("quantity")]
    public decimal Quantity { get; set; } = 1.0m;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

[Table("product_quantity_tiers")]
public class ProductQuantityTier : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("min_qty")]
    public int MinQty { get; set; } = 2;

    [Column("max_qty")]
    public int? MaxQty { get; set; }

    [Column("unit_price")]
    public decimal UnitPrice { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// ============================================================================
// 4. Purchase Returns & Return Line Items
// ============================================================================

[Table("purchase_returns")]
public class PurchaseReturn : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("return_number")]
    public string ReturnNumber { get; set; } = string.Empty;

    [Column("original_bill_id")]
    public Guid OriginalBillId { get; set; }
    public PurchaseBill? OriginalBill { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("original_bill_number")]
    public string OriginalBillNumber { get; set; } = string.Empty;

    [Column("supplier_id")]
    public Guid SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("return_date")]
    public DateTime ReturnDate { get; set; } = DateTime.UtcNow;

    [MaxLength(20)]
    [Column("status")]
    public string Status { get; set; } = "DRAFT"; // DRAFT, APPROVED, COMPLETED, CANCELLED

    [Column("subtotal")]
    public decimal Subtotal { get; set; }

    [Column("tax_amount")]
    public decimal TaxAmount { get; set; }

    [Column("total_amount")]
    public decimal TotalAmount { get; set; }

    [MaxLength(10)]
    [Column("currency")]
    public string Currency { get; set; } = "IQD";

    [Column("exchange_rate")]
    public decimal ExchangeRate { get; set; } = 1.0000m;

    [MaxLength(50)]
    [Column("refund_method")]
    public string RefundMethod { get; set; } = "SUPPLIER_CREDIT"; // SUPPLIER_CREDIT, CASH_REFUND, BANK_REFUND

    [Column("cash_box_id")]
    public Guid? CashBoxId { get; set; }
    public CashBox? CashBox { get; set; }

    [Column("return_reason")]
    public string? ReturnReason { get; set; }

    [MaxLength(150)]
    [Column("approved_by")]
    public string? ApprovedBy { get; set; }

    [Column("approved_at")]
    public DateTime? ApprovedAt { get; set; }

    [Column("notes")]
    public string? Notes { get; set; }

    [MaxLength(100)]
    [Column("created_by")]
    public string? CreatedBy { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<PurchaseReturnItem> Items { get; set; } = new List<PurchaseReturnItem>();
}

[Table("purchase_return_items")]
public class PurchaseReturnItem : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("return_id")]
    public Guid ReturnId { get; set; }
    public PurchaseReturn? Return { get; set; }

    [Column("purchase_bill_item_id")]
    public Guid PurchaseBillItemId { get; set; }
    public PurchaseBillItem? PurchaseBillItem { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("product_sku")]
    public string ProductSku { get; set; } = string.Empty;

    [Required]
    [MaxLength(255)]
    [Column("product_name")]
    public string ProductName { get; set; } = string.Empty;

    [MaxLength(50)]
    [Column("unit_of_measure")]
    public string UnitOfMeasure { get; set; } = "قطعة";

    [Column("purchased_quantity")]
    public decimal PurchasedQuantity { get; set; }

    [Column("previously_returned_quantity")]
    public decimal PreviouslyReturnedQuantity { get; set; } = 0.0m;

    [Column("return_quantity")]
    public decimal ReturnQuantity { get; set; }

    [Column("unit_cost")]
    public decimal UnitCost { get; set; }

    [Column("line_total")]
    public decimal LineTotal { get; set; }

    [MaxLength(255)]
    [Column("reason")]
    public string? Reason { get; set; }

    [MaxLength(100)]
    [Column("serial_number")]
    public string? SerialNumber { get; set; }

    [Column("batch_id")]
    public Guid? BatchId { get; set; }
    public InventoryBatch? Batch { get; set; }
}

// ============================================================================
// 5. Serial / IMEI & Warranty Tracking
// ============================================================================

[Table("product_serials")]
public class ProductSerial : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("serial_number")]
    public string SerialNumber { get; set; } = string.Empty;

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Required]
    [MaxLength(20)]
    [Column("status")]
    public string Status { get; set; } = "InStock"; // InStock, Sold, Returned, Defective, Transferred

    // Inbound Purchase Attribution
    [Column("purchase_bill_id")]
    public Guid? PurchaseBillId { get; set; }
    public PurchaseBill? PurchaseBill { get; set; }

    [Column("purchase_bill_item_id")]
    public Guid? PurchaseBillItemId { get; set; }

    [Column("supplier_id")]
    public Guid? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    [MaxLength(150)]
    [Column("supplier_name")]
    public string? SupplierName { get; set; }

    [Column("purchase_date")]
    public DateTime? PurchaseDate { get; set; }

    [Column("unit_cost")]
    public decimal? UnitCost { get; set; }

    // Outbound Sales Attribution
    [Column("sales_invoice_id")]
    public Guid? SalesInvoiceId { get; set; }
    public SalesInvoice? SalesInvoice { get; set; }

    [Column("sales_invoice_item_id")]
    public Guid? SalesInvoiceItemId { get; set; }

    [Column("customer_id")]
    public Guid? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    [MaxLength(150)]
    [Column("customer_name")]
    public string? CustomerName { get; set; }

    [MaxLength(50)]
    [Column("customer_phone")]
    public string? CustomerPhone { get; set; }

    [Column("sold_date")]
    public DateTime? SoldDate { get; set; }

    [Column("selling_price")]
    public decimal? SellingPrice { get; set; }

    // Warranty Lifecycle
    [Column("warranty_months")]
    public int WarrantyMonths { get; set; } = 12;

    [Column("warranty_start_date")]
    public DateTime? WarrantyStartDate { get; set; }

    [Column("warranty_end_date")]
    public DateTime? WarrantyEndDate { get; set; }

    [NotMapped]
    public bool IsWarrantyActive =>
        Status == "Sold"
        && WarrantyMonths > 0
        && WarrantyEndDate.HasValue
        && WarrantyEndDate.Value >= DateTime.UtcNow;

    [NotMapped]
    public string WarrantyStatus
    {
        get
        {
            if (Status != "Sold") return "NotStarted";
            if (WarrantyMonths <= 0 || !WarrantyEndDate.HasValue) return "NoWarranty";
            return WarrantyEndDate.Value >= DateTime.UtcNow ? "Active" : "Expired";
        }
    }

    [Column("notes")]
    public string? Notes { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// ============================================================================
// Immutable Audit Log Ledger
// ============================================================================

[Table("audit_logs")]
public class AuditLog : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [MaxLength(100)]
    [Column("user_id")]
    public string UserId { get; set; } = string.Empty;

    [MaxLength(200)]
    [Column("username")]
    public string? Username { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("action")]
    public string Action { get; set; } = string.Empty; // INSERT, UPDATE, DELETE, APPROVE, REJECT, CONVERT, PRICE_CHANGE, POS_DISCOUNT, POS_PRICE_OVERRIDE, POS_INVOICE_DISCOUNT, STOCK_ADJUSTMENT, SHIFT_CLOSE, VOID

    [Required]
    [MaxLength(100)]
    [Column("entity_name")]
    public string EntityName { get; set; } = string.Empty;

    [Required]
    [MaxLength(100)]
    [Column("entity_id")]
    public string EntityId { get; set; } = string.Empty;

    [Column("old_values", TypeName = "jsonb")]
    public string? OldValues { get; set; }

    [Column("new_values", TypeName = "jsonb")]
    public string? NewValues { get; set; }

    [MaxLength(45)]
    [Column("ip_address")]
    public string? IpAddress { get; set; }

    [Column("timestamp")]
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
}

// ============================================================================
// Profit-Based Customer Loyalty & Points System
// ============================================================================

public static class LoyaltyTransactionTypes
{
    public const string Earned = "Earned";
    public const string Redeemed = "Redeemed";
    public const string ReversedOnReturn = "ReversedOnReturn";
    public const string ManualAdjustment = "ManualAdjustment";
    public const string Refunded = "Refunded";
    public const string WelcomeBonus = "WelcomeBonus";
}

public static class LoyaltyRedemptionStatuses
{
    public const string PendingPickup = "PendingPickup";
    public const string Claimed = "Claimed";
    public const string Cancelled = "Cancelled";
}

[Table("loyalty_settings")]
public class LoyaltySettings : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("is_loyalty_enabled")]
    public bool IsLoyaltyEnabled { get; set; } = true;

    [Column("is_rewards_catalog_enabled")]
    public bool IsRewardsCatalogEnabled { get; set; } = true;

    [Column("profit_unit_amount", TypeName = "numeric(18, 4)")]
    public decimal ProfitUnitAmount { get; set; } = 1000.0000m;

    [Column("points_earned_per_unit", TypeName = "numeric(18, 4)")]
    public decimal PointsEarnedPerUnit { get; set; } = 10.0000m;

    [Column("points_redemption_unit", TypeName = "numeric(18, 4)")]
    public decimal PointsRedemptionUnit { get; set; } = 100.0000m;

    [Column("currency_value_per_unit", TypeName = "numeric(18, 4)")]
    public decimal CurrencyValuePerUnit { get; set; } = 1000.0000m;

    [Column("min_redeemable_points", TypeName = "numeric(18, 4)")]
    public decimal MinRedeemablePoints { get; set; } = 500.0000m;

    [MaxLength(80)]
    [Column("public_slug")]
    public string? PublicSlug { get; set; }

    [MaxLength(14)]
    [Column("app_display_name")]
    public string? AppDisplayName { get; set; }

    [Column("logo_url")]
    public string? LogoUrl { get; set; }

    [MaxLength(16)]
    [Column("brand_color_hex")]
    public string BrandColorHex { get; set; } = "#2563EB";

    [Column("welcome_bonus_points")]
    public int WelcomeBonusPoints { get; set; } = 10;

    [Column("require_pin_on_pos_redemption")]
    public bool RequirePinOnPosRedemption { get; set; } = true;

    [MaxLength(32)]
    [Column("installment_points_policy")]
    public string InstallmentPointsPolicy { get; set; } = "FreezeUntilPaid";

    [MaxLength(150)]
    [Column("updated_by")]
    public string? UpdatedBy { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

[Table("loyalty_transactions")]
public class LoyaltyTransaction : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("customer_id")]
    public Guid CustomerId { get; set; }
    public Customer? Customer { get; set; }

    [Column("invoice_id")]
    public Guid? InvoiceId { get; set; }
    public SalesInvoice? Invoice { get; set; }

    [Column("return_id")]
    public Guid? ReturnId { get; set; }
    public RmaReturnRequest? ReturnRequest { get; set; }

    [Required]
    [MaxLength(40)]
    [Column("type")]
    public string Type { get; set; } = LoyaltyTransactionTypes.Earned;

    [Column("points_change", TypeName = "numeric(18, 4)")]
    public decimal PointsChange { get; set; }

    [Column("profit_basis", TypeName = "numeric(18, 4)")]
    public decimal ProfitBasis { get; set; } = 0.0000m;

    [Column("balance_after", TypeName = "numeric(18, 4)")]
    public decimal BalanceAfter { get; set; }

    [MaxLength(32)]
    [Column("status")]
    public string Status { get; set; } = "Active";

    [Column("related_installment_plan_id")]
    public Guid? RelatedInstallmentPlanId { get; set; }

    [MaxLength(500)]
    [Column("notes")]
    public string? Notes { get; set; }

    [Required]
    [MaxLength(150)]
    [Column("created_by")]
    public string CreatedBy { get; set; } = "System";

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}



[Table("loyalty_rewards")]
public class LoyaltyReward : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(200)]
    [Column("title")]
    public string Title { get; set; } = string.Empty;

    [MaxLength(1000)]
    [Column("description")]
    public string? Description { get; set; }

    [Column("image_url")]
    public string? ImageUrl { get; set; }

    [Column("points_cost", TypeName = "numeric(18, 4)")]
    public decimal PointsCost { get; set; }

    [Column("product_id")]
    public Guid? ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("display_order")]
    public int DisplayOrder { get; set; } = 0;

    [Column("is_deleted")]
    public bool IsDeleted { get; set; } = false;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

[Table("loyalty_redemption_vouchers")]
public class LoyaltyRedemptionVoucher : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("customer_id")]
    public Guid CustomerId { get; set; }
    public Customer? Customer { get; set; }

    [Column("reward_id")]
    public Guid RewardId { get; set; }
    public LoyaltyReward? Reward { get; set; }

    [Required]
    [MaxLength(40)]
    [Column("voucher_code")]
    public string VoucherCode { get; set; } = string.Empty;

    [Column("points_spent", TypeName = "numeric(18, 4)")]
    public decimal PointsSpent { get; set; }

    [Required]
    [MaxLength(30)]
    [Column("status")]
    public string Status { get; set; } = LoyaltyRedemptionStatuses.PendingPickup;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("claimed_at")]
    public DateTimeOffset? ClaimedAt { get; set; }

    [Column("claimed_by_shift_id")]
    public Guid? ClaimedByShiftId { get; set; }
}

// ============================================================================
// Multi-Tenant Partners, Equity Shares & Live Profit Distribution
// ============================================================================

public static class PartnerTransactionTypes
{
    public const string Withdrawal = "Withdrawal";
    public const string ProfitPayout = "ProfitPayout";
    public const string CapitalInjection = "CapitalInjection";
}

[Table("partners")]
public class Partner : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(200)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(50)]
    [Column("phone")]
    public string? Phone { get; set; }

    [Column("capital_amount", TypeName = "numeric(18, 4)")]
    public decimal CapitalAmount { get; set; } = 0.0000m;

    [Column("profit_share_percent", TypeName = "numeric(5, 2)")]
    public decimal ProfitSharePercent { get; set; }

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [MaxLength(1000)]
    [Column("notes")]
    public string? Notes { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

[Table("partner_transactions")]
public class PartnerTransaction : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("partner_id")]
    public Guid PartnerId { get; set; }
    public Partner? Partner { get; set; }

    [Required]
    [MaxLength(40)]
    [Column("transaction_type")]
    public string TransactionType { get; set; } = PartnerTransactionTypes.Withdrawal;

    [Column("amount", TypeName = "numeric(18, 4)")]
    public decimal Amount { get; set; }

    [MaxLength(1000)]
    [Column("notes")]
    public string? Notes { get; set; }

    [Column("shift_id")]
    public Guid? ShiftId { get; set; }

    [Column("created_by")]
    public Guid CreatedBy { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public static class RecurringExpenseFrequency
{
    public const string Monthly = "Monthly";
    public const string Weekly = "Weekly";
    public const string Yearly = "Yearly";
    public const string CustomDays = "CustomDays";
}

public static class RecurringExpenseExecutionMode
{
    public const string AutoPost = "AutoPost";
    public const string RemindAndConfirm = "RemindAndConfirm";
}

[Table("recurring_expenses")]
public class RecurringExpense : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Column("category_id")]
    public Guid? CategoryId { get; set; }

    [Column("cash_box_id")]
    public Guid? CashBoxId { get; set; }

    [MaxLength(30)]
    [Column("payment_source")]
    public string PaymentSource { get; set; } = ExpensePaymentSources.CashDrawer;

    [Column("auto_post_enabled")]
    public bool AutoPostEnabled { get; set; } = false;

    [Required]
    [MaxLength(200)]
    [Column("title")]
    public string Title { get; set; } = string.Empty;

    [Required]
    [MaxLength(150)]
    [Column("category")]
    public string Category { get; set; } = string.Empty;

    [Column("amount", TypeName = "numeric(18, 4)")]
    public decimal Amount { get; set; }

    [Required]
    [MaxLength(30)]
    [Column("frequency")]
    public string Frequency { get; set; } = RecurringExpenseFrequency.Monthly;

    [Column("day_of_month")]
    public int? DayOfMonth { get; set; }

    [Column("day_of_week")]
    public int? DayOfWeek { get; set; }

    [Column("interval_days")]
    public int? IntervalDays { get; set; }

    [Column("next_due_date")]
    public DateTimeOffset NextDueDate { get; set; } = DateTimeOffset.UtcNow;

    [Column("last_executed_date")]
    public DateTimeOffset? LastExecutedDate { get; set; }

    [Required]
    [MaxLength(30)]
    [Column("execution_mode")]
    public string ExecutionMode { get; set; } = RecurringExpenseExecutionMode.RemindAndConfirm;

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("is_deleted")]
    public bool IsDeleted { get; set; } = false;

    [MaxLength(1000)]
    [Column("notes")]
    public string? Notes { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public static class ShiftAutomationModes
{
    public const string Manual = "Manual";
    public const string Automatic = "Automatic";
}

public static class ShiftOpeningBalancePolicies
{
    public const string CarryOverExpected = "CarryOverExpected";
    public const string FixedFloat = "FixedFloat";
    public const string Zero = "Zero";
}

public static class ShiftTriggerTypes
{
    public const string Manual = "Manual";
    public const string Automatic = "Automatic";
}

public static class CashierShiftStatuses
{
    public const string Active = "ACTIVE";
    public const string Closed = "CLOSED";
    public const string AutoClosedPendingAudit = "AutoClosedPendingAudit";
}

[Table("shift_configurations")]
public class ShiftConfiguration : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Required]
    [MaxLength(20)]
    [Column("shift_mode")]
    public string ShiftMode { get; set; } = ShiftAutomationModes.Manual;

    [Column("auto_open_time", TypeName = "time")]
    public TimeOnly AutoOpenTime { get; set; } = new TimeOnly(9, 0);

    [Column("auto_close_time", TypeName = "time")]
    public TimeOnly AutoCloseTime { get; set; } = new TimeOnly(23, 30);

    [Required]
    [MaxLength(30)]
    [Column("auto_opening_balance_policy")]
    public string AutoOpeningBalancePolicy { get; set; } = ShiftOpeningBalancePolicies.CarryOverExpected;

    [Column("fixed_opening_amount", TypeName = "numeric(18, 4)")]
    public decimal FixedOpeningAmount { get; set; } = 0m;

    [Column("allow_manual_override")]
    public bool AllowManualOverride { get; set; } = true;

    [Required]
    [MaxLength(64)]
    [Column("timezone")]
    public string Timezone { get; set; } = "Asia/Baghdad";

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

[Table("cashier_shifts")]
public class CashierShift : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Required]
    [MaxLength(64)]
    [Column("shift_code")]
    public string ShiftCode { get; set; } = string.Empty;

    [MaxLength(64)]
    [Column("z_report_number")]
    public string? ZReportNumber { get; set; }

    [MaxLength(100)]
    [Column("cashier_id")]
    public string? CashierId { get; set; }

    [Required]
    [MaxLength(200)]
    [Column("cashier_name")]
    public string CashierName { get; set; } = string.Empty;

    [Required]
    [MaxLength(120)]
    [Column("terminal_id")]
    public string TerminalId { get; set; } = string.Empty;

    [Required]
    [MaxLength(40)]
    [Column("status")]
    public string Status { get; set; } = CashierShiftStatuses.Active;

    [Required]
    [MaxLength(20)]
    [Column("open_trigger")]
    public string OpenTrigger { get; set; } = ShiftTriggerTypes.Manual;

    [MaxLength(20)]
    [Column("close_trigger")]
    public string? CloseTrigger { get; set; }

    [Column("scheduled_open_at")]
    public DateTimeOffset? ScheduledOpenAt { get; set; }

    [Column("scheduled_close_at")]
    public DateTimeOffset? ScheduledCloseAt { get; set; }

    [Column("opening_float", TypeName = "numeric(18, 4)")]
    public decimal OpeningFloat { get; set; } = 0m;

    [Column("cash_sales", TypeName = "numeric(18, 4)")]
    public decimal CashSales { get; set; } = 0m;

    [Column("card_sales", TypeName = "numeric(18, 4)")]
    public decimal CardSales { get; set; } = 0m;

    [Column("zain_cash_sales", TypeName = "numeric(18, 4)")]
    public decimal ZainCashSales { get; set; } = 0m;

    [Column("qi_card_sales", TypeName = "numeric(18, 4)")]
    public decimal QiCardSales { get; set; } = 0m;

    [Column("petty_expenses", TypeName = "numeric(18, 4)")]
    public decimal PettyExpenses { get; set; } = 0m;

    [Column("expected_cash", TypeName = "numeric(18, 4)")]
    public decimal ExpectedCash { get; set; } = 0m;

    [Column("actual_counted_cash", TypeName = "numeric(18, 4)")]
    public decimal? ActualCountedCash { get; set; }

    [Column("variance", TypeName = "numeric(18, 4)")]
    public decimal? Variance { get; set; }

    [MaxLength(200)]
    [Column("reconciled_by")]
    public string? ReconciledBy { get; set; }

    [Column("reconciled_at")]
    public DateTimeOffset? ReconciledAt { get; set; }

    [MaxLength(500)]
    [Column("reconciliation_notes")]
    public string? ReconciliationNotes { get; set; }

    [Column("opened_at")]
    public DateTimeOffset OpenedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("closed_at")]
    public DateTimeOffset? ClosedAt { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

[Table("platform_plan_configs")]
public class PlatformPlanConfig
{
    [Key]
    [MaxLength(30)]
    [Column("plan_key")]
    public string PlanKey { get; set; } = "Starter";

    [Column("monthly_price_iqd", TypeName = "numeric(18, 4)")]
    public decimal MonthlyPriceIqd { get; set; }

    [Column("annual_price_iqd", TypeName = "numeric(18, 4)")]
    public decimal AnnualPriceIqd { get; set; }

    [Column("monthly_price_usd", TypeName = "numeric(18, 4)")]
    public decimal MonthlyPriceUsd { get; set; }

    [Column("annual_price_usd", TypeName = "numeric(18, 4)")]
    public decimal AnnualPriceUsd { get; set; }

    [Column("max_users")]
    public int? MaxUsers { get; set; }

    [Column("max_warehouses")]
    public int? MaxWarehouses { get; set; }

    [Column("max_branches")]
    public int? MaxBranches { get; set; }

    [Column("monthly_ai_requests")]
    public int MonthlyAiRequests { get; set; }

    [Column("included_features_json", TypeName = "jsonb")]
    public List<string>? IncludedFeatures { get; set; }

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

[Table("platform_billing_payments")]
public class PlatformBillingPayment
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid TenantId { get; set; }

    [Required]
    [MaxLength(200)]
    [Column("tenant_name")]
    public string TenantName { get; set; } = string.Empty;

    [Required]
    [MaxLength(30)]
    [Column("plan_tier")]
    public string PlanTier { get; set; } = "Business";

    [Required]
    [MaxLength(20)]
    [Column("billing_cycle")]
    public string BillingCycle { get; set; } = "Monthly";

    [Column("amount", TypeName = "numeric(18, 4)")]
    public decimal Amount { get; set; }

    [Required]
    [MaxLength(10)]
    [Column("currency")]
    public string Currency { get; set; } = "IQD";

    [Required]
    [MaxLength(30)]
    [Column("payment_method")]
    public string PaymentMethod { get; set; } = "Cash";

    [Required]
    [MaxLength(80)]
    [Column("receipt_number")]
    public string ReceiptNumber { get; set; } = string.Empty;

    [MaxLength(500)]
    [Column("notes")]
    public string? Notes { get; set; }

    [Column("paid_at")]
    public DateTime PaidAt { get; set; } = DateTime.UtcNow;

    [MaxLength(150)]
    [Column("recorded_by")]
    public string? RecordedBy { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

[Table("loyalty_push_subscriptions")]
public class LoyaltyPushSubscription : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("customer_id")]
    public Guid? CustomerId { get; set; }

    [Required]
    [MaxLength(80)]
    [Column("public_slug")]
    public string PublicSlug { get; set; } = string.Empty;

    [Required]
    [Column("endpoint")]
    public string Endpoint { get; set; } = string.Empty;

    [Column("p256dh")]
    public string? P256dh { get; set; }

    [Column("auth")]
    public string? Auth { get; set; }

    [MaxLength(300)]
    [Column("user_agent")]
    public string? UserAgent { get; set; }

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

[Table("loyalty_notifications")]
public class LoyaltyNotification : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("customer_id")]
    public Guid? CustomerId { get; set; }

    [Required]
    [MaxLength(80)]
    [Column("public_slug")]
    public string PublicSlug { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    [Column("title")]
    public string Title { get; set; } = string.Empty;

    [Required]
    [MaxLength(1000)]
    [Column("body")]
    public string Body { get; set; } = string.Empty;

    [Column("is_read")]
    public bool IsRead { get; set; } = false;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public static class DefectiveItemSourceTypes
{
    public const string ReturnWarranty = "RETURN_WARRANTY";
    public const string WarehouseDamage = "WAREHOUSE_DAMAGE";
    public const string DirectEntry = "DIRECT_ENTRY";
}

public static class DefectiveItemStatuses
{
    public const string Defective = "DEFECTIVE";
    public const string InMaintenance = "IN_MAINTENANCE";
    public const string Scrapped = "SCRAPPED";
    public const string RepairedRestocked = "REPAIRED_RESTOCKED";
}

[Table("defective_items")]
public class DefectiveItem : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("warehouse_id")]
    public Guid? WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("rma_return_id")]
    public Guid? RmaReturnId { get; set; }
    public RmaReturnRequest? RmaReturn { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("sku")]
    public string Sku { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    [Column("product_name")]
    public string ProductName { get; set; } = string.Empty;

    [MaxLength(120)]
    [Column("serial_number")]
    public string? SerialNumber { get; set; }

    [Column("batch_id")]
    public Guid? BatchId { get; set; }
    public InventoryBatch? Batch { get; set; }

    [Required]
    [MaxLength(32)]
    [Column("source_type")]
    public string SourceType { get; set; } = DefectiveItemSourceTypes.DirectEntry;

    [Column("quantity")]
    public int Quantity { get; set; } = 1;

    [Required]
    [Column("reason")]
    public string Reason { get; set; } = string.Empty;

    [Required]
    [MaxLength(32)]
    [Column("status")]
    public string Status { get; set; } = DefectiveItemStatuses.Defective;

    [Column("notes")]
    public string? Notes { get; set; }

    [Required]
    [MaxLength(150)]
    [Column("created_by")]
    public string CreatedBy { get; set; } = "System";

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}


[Table("tenant_sequences")]
public class TenantSequence
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    [Column("tenant_id")]
    public Guid TenantId { get; set; }

    [Required]
    [MaxLength(64)]
    [Column("entity_key")]
    public string EntityKey { get; set; } = string.Empty;

    [Required]
    [MaxLength(16)]
    [Column("prefix")]
    public string Prefix { get; set; } = string.Empty;

    [Column("last_number")]
    public long LastNumber { get; set; } = 0;

    [Column("padding_length")]
    public int PaddingLength { get; set; } = 4;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

[Table("user_refresh_tokens")]
public class UserRefreshToken : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("user_id")]
    public Guid UserId { get; set; }
    public User? User { get; set; }

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(128)]
    [Column("token_hash")]
    public string TokenHash { get; set; } = string.Empty;

    [Column("family_id")]
    public Guid FamilyId { get; set; }

    [Column("expires_at")]
    public DateTimeOffset ExpiresAt { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("revoked_at")]
    public DateTimeOffset? RevokedAt { get; set; }

    [MaxLength(128)]
    [Column("replaced_by_hash")]
    public string? ReplacedByHash { get; set; }

    [MaxLength(100)]
    [Column("revoked_reason")]
    public string? RevokedReason { get; set; }
}

public enum OtpPurpose
{
    EmailVerification,
    PasswordReset
}

[Table("otp_verifications")]
public class OtpVerification
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    [MaxLength(150)]
    [Column("email")]
    public string Email { get; set; } = string.Empty;

    [Required]
    [MaxLength(32)]
    [Column("purpose")]
    public string Purpose { get; set; } = nameof(OtpPurpose.EmailVerification);

    [Required]
    [MaxLength(128)]
    [Column("code_hash")]
    public string CodeHash { get; set; } = string.Empty;

    [Column("expires_at_utc")]
    public DateTime ExpiresAtUtc { get; set; }

    [Column("attempts_count")]
    public int AttemptsCount { get; set; } = 0;

    [Column("is_used")]
    public bool IsUsed { get; set; } = false;

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("branches")]
public class Branch : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(30)]
    [Column("code")]
    public string Code { get; set; } = string.Empty;

    [Required]
    [MaxLength(150)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(120)]
    [Column("city")]
    public string? City { get; set; }

    [MaxLength(300)]
    [Column("address")]
    public string? Address { get; set; }

    [MaxLength(50)]
    [Column("phone")]
    public string? Phone { get; set; }

    [Column("default_warehouse_id")]
    public Guid? DefaultWarehouseId { get; set; }

    [Column("default_cash_box_id")]
    public Guid? DefaultCashBoxId { get; set; }

    // Treasury accounts that receive non-cash payments in this branch (script 59).
    // Cash uses DefaultCashBoxId. A missing account rejects the sale; nothing is guessed.
    [Column("card_account_id")]
    public Guid? CardAccountId { get; set; }

    [Column("bank_transfer_account_id")]
    public Guid? BankTransferAccountId { get; set; }

    [Column("zain_cash_account_id")]
    public Guid? ZainCashAccountId { get; set; }

    [Column("qi_card_account_id")]
    public Guid? QiCardAccountId { get; set; }

    [Column("is_main_branch")]
    public bool IsMainBranch { get; set; } = false;

    [Column("allow_linked_warehouse_sales")]
    public bool AllowLinkedWarehouseSales { get; set; } = false;

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    [Column("updated_at_utc")]
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<UserBranch> UserAssignments { get; set; } = new List<UserBranch>();
    public ICollection<BranchWarehouseLink> WarehouseLinks { get; set; } = new List<BranchWarehouseLink>();
}

[Table("branch_warehouse_links")]
public class BranchWarehouseLink : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid BranchId { get; set; }
    public Branch? Branch { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("user_branches")]
public class UserBranch : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("user_id")]
    public Guid UserId { get; set; }
    public User? User { get; set; }

    [Column("branch_id")]
    public Guid BranchId { get; set; }
    public Branch? Branch { get; set; }

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("user_warehouses")]
public class UserWarehouse : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("user_id")]
    public Guid UserId { get; set; }
    public User? User { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("branch_daily_prep_sequences")]
public class BranchDailyPrepSequence : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid BranchId { get; set; }
    public Branch? Branch { get; set; }

    [Column("business_date", TypeName = "date")]
    public DateOnly BusinessDate { get; set; }

    [Column("last_number")]
    public int LastNumber { get; set; }

    [Column("updated_at_utc")]
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public static class StockTransferStatuses
{
    public const string InTransit = "InTransit";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
}

[Table("stock_transfers")]
public class StockTransfer : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("transfer_number")]
    public string TransferNumber { get; set; } = string.Empty;

    [Column("from_branch_id")]
    public Guid FromBranchId { get; set; }
    public Branch? FromBranch { get; set; }

    [Column("from_warehouse_id")]
    public Guid FromWarehouseId { get; set; }
    public Warehouse? FromWarehouse { get; set; }

    [Column("to_branch_id")]
    public Guid ToBranchId { get; set; }
    public Branch? ToBranch { get; set; }

    [Column("to_warehouse_id")]
    public Guid ToWarehouseId { get; set; }
    public Warehouse? ToWarehouse { get; set; }

    [Required]
    [MaxLength(24)]
    [Column("status")]
    public string Status { get; set; } = StockTransferStatuses.InTransit;

    [MaxLength(500)]
    [Column("notes")]
    public string? Notes { get; set; }

    [Column("dispatched_by_user_id")]
    public Guid? DispatchedByUserId { get; set; }

    [Required]
    [MaxLength(150)]
    [Column("dispatched_by")]
    public string DispatchedBy { get; set; } = "System";

    [Column("dispatched_at_utc")]
    public DateTime DispatchedAtUtc { get; set; } = DateTime.UtcNow;

    [Column("received_by_user_id")]
    public Guid? ReceivedByUserId { get; set; }

    [MaxLength(150)]
    [Column("received_by")]
    public string? ReceivedBy { get; set; }

    [Column("received_at_utc")]
    public DateTime? ReceivedAtUtc { get; set; }

    [Column("cancelled_by_user_id")]
    public Guid? CancelledByUserId { get; set; }

    [MaxLength(150)]
    [Column("cancelled_by")]
    public string? CancelledBy { get; set; }

    [Column("cancelled_at_utc")]
    public DateTime? CancelledAtUtc { get; set; }

    [MaxLength(500)]
    [Column("cancel_reason")]
    public string? CancelReason { get; set; }

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<StockTransferItem> Items { get; set; } = new List<StockTransferItem>();
}

[Table("stock_transfer_items")]
public class StockTransferItem : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("transfer_id")]
    public Guid TransferId { get; set; }
    public StockTransfer? Transfer { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("quantity")]
    public int Quantity { get; set; }

    [Column("unit_cost", TypeName = "numeric(18, 4)")]
    public decimal UnitCost { get; set; } = 0.0000m;

    [Column("batch_id")]
    public Guid? BatchId { get; set; }
    public InventoryBatch? Batch { get; set; }
}

public static class StockCountStatuses
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
}

[Table("stock_counts")]
public class StockCount : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("count_number")]
    public string CountNumber { get; set; } = string.Empty;

    [Required]
    [MaxLength(30)]
    [Column("status")]
    public string Status { get; set; } = StockCountStatuses.PendingApproval;

    [Column("notes")]
    public string? Notes { get; set; }

    [Column("submitted_by_user_id")]
    public Guid? SubmittedByUserId { get; set; }

    [Required]
    [MaxLength(150)]
    [Column("submitted_by_name")]
    public string SubmittedByName { get; set; } = "System";

    [Column("submitted_at_utc")]
    public DateTime SubmittedAtUtc { get; set; } = DateTime.UtcNow;

    [Column("reviewed_by_user_id")]
    public Guid? ReviewedByUserId { get; set; }

    [MaxLength(150)]
    [Column("reviewed_by_name")]
    public string? ReviewedByName { get; set; }

    [Column("reviewed_at_utc")]
    public DateTime? ReviewedAtUtc { get; set; }

    [Column("rejection_reason")]
    public string? RejectionReason { get; set; }

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    [Column("updated_at_utc")]
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<StockCountItem> Items { get; set; } = new List<StockCountItem>();
}

[Table("stock_count_items")]
public class StockCountItem : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("stock_count_id")]
    public Guid StockCountId { get; set; }
    public StockCount? StockCount { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("book_quantity")]
    public int BookQuantity { get; set; }

    [Column("counted_quantity")]
    public int CountedQuantity { get; set; }

    [Column("variance")]
    public int Variance { get; set; }

    [Column("unit_cost", TypeName = "numeric(18, 4)")]
    public decimal UnitCost { get; set; } = 0.0000m;

    [Column("variance_value", TypeName = "numeric(18, 4)")]
    public decimal VarianceValue { get; set; } = 0.0000m;

    [Column("notes")]
    public string? Notes { get; set; }
}

public static class GoodsReceiptStatuses
{
    public const string PendingReceipt = "PENDING_RECEIPT";
    public const string Received = "RECEIVED";
    public const string Cancelled = "CANCELLED";
}

public static class PurchaseReceivingStatuses
{
    public const string PendingReceipt = "PENDING_RECEIPT";
    public const string Received = "RECEIVED";
    public const string ReceivedWithDiscrepancy = "RECEIVED_WITH_DISCREPANCY";
    public const string Cancelled = "CANCELLED";
}

[Table("goods_receipt_orders")]
public class GoodsReceiptOrder : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("purchase_bill_id")]
    public Guid? PurchaseBillId { get; set; }
    public PurchaseBill? PurchaseBill { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("receipt_number")]
    public string ReceiptNumber { get; set; } = string.Empty;

    [Required]
    [MaxLength(40)]
    [Column("source_type")]
    public string SourceType { get; set; } = "PURCHASE_BILL";

    [Required]
    [MaxLength(100)]
    [Column("source_reference")]
    public string SourceReference { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    [Column("supplier_name")]
    public string SupplierName { get; set; } = string.Empty;

    [Required]
    [MaxLength(35)]
    [Column("status")]
    public string Status { get; set; } = GoodsReceiptStatuses.PendingReceipt;

    [Column("has_discrepancy")]
    public bool HasDiscrepancy { get; set; }

    [Column("notes")]
    public string? Notes { get; set; }

    [MaxLength(150)]
    [Column("created_by_name")]
    public string CreatedByName { get; set; } = "System";

    [Column("received_by_user_id")]
    public Guid? ReceivedByUserId { get; set; }

    [MaxLength(150)]
    [Column("received_by_name")]
    public string? ReceivedByName { get; set; }

    [Column("received_at_utc")]
    public DateTime? ReceivedAtUtc { get; set; }

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    [Column("updated_at_utc")]
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<GoodsReceiptOrderItem> Items { get; set; } = new List<GoodsReceiptOrderItem>();
}

[Table("goods_receipt_order_items")]
public class GoodsReceiptOrderItem : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("goods_receipt_order_id")]
    public Guid GoodsReceiptOrderId { get; set; }
    public GoodsReceiptOrder? GoodsReceiptOrder { get; set; }

    [Column("purchase_bill_item_id")]
    public Guid? PurchaseBillItemId { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("ordered_quantity", TypeName = "numeric(18, 4)")]
    public decimal OrderedQuantity { get; set; }

    [Column("received_quantity", TypeName = "numeric(18, 4)")]
    public decimal? ReceivedQuantity { get; set; }

    [Column("discrepancy_quantity", TypeName = "numeric(18, 4)")]
    public decimal DiscrepancyQuantity { get; set; }

    [Column("unit_cost", TypeName = "numeric(18, 4)")]
    public decimal UnitCost { get; set; }

    [MaxLength(80)]
    [Column("shelf_location")]
    public string? ShelfLocation { get; set; }

    [Column("serial_numbers_json", TypeName = "jsonb")]
    public string? SerialNumbersJson { get; set; }

    [Column("requires_serial_number")]
    public bool RequiresSerialNumber { get; set; }

    [Column("warranty_months")]
    public int WarrantyMonths { get; set; }

    [Column("batch_splits_json", TypeName = "jsonb")]
    public string? BatchSplitsJson { get; set; }

    [Column("notes")]
    public string? Notes { get; set; }
}

public static class OpeningBalanceBatchStatuses
{
    public const string Posted = "POSTED";
    public const string Voided = "VOIDED";
}

public static class OpeningBalanceSourceModes
{
    public const string Manual = "MANUAL";
    public const string ExcelImport = "EXCEL_IMPORT";
}

[Table("opening_balance_batches")]
public class OpeningBalanceBatch : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("reference_number")]
    public string ReferenceNumber { get; set; } = string.Empty;

    [Column("effective_date")]
    public DateTime EffectiveDate { get; set; } = DateTime.UtcNow;

    [Column("notes")]
    public string? Notes { get; set; }

    [Required]
    [MaxLength(30)]
    [Column("status")]
    public string Status { get; set; } = OpeningBalanceBatchStatuses.Posted;

    [Required]
    [MaxLength(30)]
    [Column("source_mode")]
    public string SourceMode { get; set; } = OpeningBalanceSourceModes.Manual;

    [Column("total_items_count")]
    public int TotalItemsCount { get; set; }

    [Column("total_units_count")]
    public int TotalUnitsCount { get; set; }

    [Column("total_valuation", TypeName = "numeric(18, 4)")]
    public decimal TotalValuation { get; set; }

    [Required]
    [MaxLength(80)]
    [Column("equity_account_code")]
    public string EquityAccountCode { get; set; } = "OPENING_BALANCE_EQUITY";

    [Column("created_by_user_id")]
    public Guid? CreatedByUserId { get; set; }

    [Required]
    [MaxLength(150)]
    [Column("created_by_name")]
    public string CreatedByName { get; set; } = "System";

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    [Column("updated_at_utc")]
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<OpeningBalanceBatchItem> Items { get; set; } = new List<OpeningBalanceBatchItem>();
    public ICollection<OpeningBalanceEquityEntry> EquityEntries { get; set; } = new List<OpeningBalanceEquityEntry>();
}

[Table("opening_balance_batch_items")]
public class OpeningBalanceBatchItem : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("batch_id")]
    public Guid BatchId { get; set; }
    public OpeningBalanceBatch? Batch { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("shelf_id")]
    public Guid? ShelfId { get; set; }
    public WarehouseShelf? Shelf { get; set; }

    [MaxLength(80)]
    [Column("shelf_code")]
    public string? ShelfCode { get; set; }

    [Column("is_new_product")]
    public bool IsNewProduct { get; set; }

    [Column("quantity")]
    public int Quantity { get; set; }

    [Column("previous_quantity")]
    public int PreviousQuantity { get; set; }

    [Column("previous_unit_cost", TypeName = "numeric(18, 4)")]
    public decimal PreviousUnitCost { get; set; }

    [Column("unit_cost", TypeName = "numeric(18, 4)")]
    public decimal UnitCost { get; set; }

    [Column("resulting_weighted_cost", TypeName = "numeric(18, 4)")]
    public decimal ResultingWeightedCost { get; set; }

    [Column("selling_price", TypeName = "numeric(18, 4)")]
    public decimal SellingPrice { get; set; }

    [Column("line_total", TypeName = "numeric(18, 4)")]
    public decimal LineTotal { get; set; }

    [Column("inventory_batch_id")]
    public Guid? InventoryBatchId { get; set; }
    public InventoryBatch? InventoryBatch { get; set; }

    [MaxLength(100)]
    [Column("batch_number")]
    public string? BatchNumber { get; set; }

    [Column("production_date")]
    public DateOnly? ProductionDate { get; set; }

    [Column("expiry_date")]
    public DateOnly? ExpiryDate { get; set; }

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("opening_balance_equity_entries")]
public class OpeningBalanceEquityEntry : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("batch_id")]
    public Guid BatchId { get; set; }
    public OpeningBalanceBatch? Batch { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("reference_number")]
    public string ReferenceNumber { get; set; } = string.Empty;

    [Required]
    [MaxLength(80)]
    [Column("account_code")]
    public string AccountCode { get; set; } = "OPENING_BALANCE_EQUITY";

    [Required]
    [MaxLength(150)]
    [Column("account_name")]
    public string AccountName { get; set; } = "Opening Balance Equity";

    [Column("debit_amount", TypeName = "numeric(18, 4)")]
    public decimal DebitAmount { get; set; }

    [Column("credit_amount", TypeName = "numeric(18, 4)")]
    public decimal CreditAmount { get; set; }

    [Column("entry_date")]
    public DateTime EntryDate { get; set; } = DateTime.UtcNow;

    [Column("notes")]
    public string? Notes { get; set; }

    [Column("created_by_user_id")]
    public Guid? CreatedByUserId { get; set; }

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public static class DeliveryStatuses
{
    public const string PendingPreparation = "pending_preparation";
    public const string Dispatched = "dispatched";
    public const string DeliveredCollected = "delivered_collected";
    public const string Postponed = "postponed";
    public const string Returned = "returned";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        PendingPreparation,
        Dispatched,
        DeliveredCollected,
        Postponed,
        Returned
    };
}

public static class DeliveryModes
{
    public const string InternalDriver = "INTERNAL_DRIVER";
    public const string ExternalProvider = "EXTERNAL_PROVIDER";
}

public static class DeliveryFeeBearers
{
    public const string Customer = "CUSTOMER";
    public const string Free = "FREE";
    public const string Merchant = "MERCHANT";
}

public static class DeliveryChannels
{
    public const string Pos = "POS";
    public const string Invoice = "INVOICE";
    public const string OnlineStore = "ONLINE_STORE";
}

public static class DeliveryStatusSources
{
    public const string System = "SYSTEM";
    public const string Staff = "STAFF";
    public const string Driver = "DRIVER";
    public const string Webhook = "WEBHOOK";
    public const string Polling = "POLLING";
}

public static class DeliveryOutboxStatuses
{
    public const string Pending = "PENDING";
    public const string Processing = "PROCESSING";
    public const string Succeeded = "SUCCEEDED";
    public const string FailedPermanent = "FAILED_PERMANENT";
}

public static class DeliveryOutboxOperations
{
    public const string DispatchOrder = "DISPATCH_ORDER";
    public const string CancelOrder = "CANCEL_ORDER";
    public const string SyncStatus = "SYNC_STATUS";
}

[Table("delivery_providers")]
public class DeliveryProvider : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("code")]
    public string Code { get; set; } = string.Empty;

    [Required]
    [MaxLength(150)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(40)]
    [Column("provider_type")]
    public string ProviderType { get; set; } = "EXTERNAL";

    [MaxLength(500)]
    [Column("api_base_url")]
    public string? ApiBaseUrl { get; set; }

    [Column("api_key_encrypted")]
    public string? ApiKeyEncrypted { get; set; }

    [MaxLength(120)]
    [Column("merchant_id")]
    public string? MerchantId { get; set; }

    [MaxLength(128)]
    [Column("webhook_secret_hash")]
    public string? WebhookSecretHash { get; set; }

    [Required]
    [Column("region_mapping_json", TypeName = "jsonb")]
    public string RegionMappingJson { get; set; } = "{}";

    [Column("default_fee", TypeName = "numeric(18, 4)")]
    public decimal DefaultFee { get; set; } = 0.0000m;

    [Column("is_sandbox")]
    public bool IsSandbox { get; set; } = true;

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    [Column("updated_at_utc")]
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("driver_cod_settlements")]
public class DriverCodSettlement : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("settlement_number")]
    public string SettlementNumber { get; set; } = string.Empty;

    [Column("driver_user_id")]
    public Guid? DriverUserId { get; set; }
    public User? DriverUser { get; set; }

    [Column("provider_id")]
    public Guid? ProviderId { get; set; }
    public DeliveryProvider? Provider { get; set; }

    [Column("cash_box_id")]
    public Guid CashBoxId { get; set; }
    public CashBox? CashBox { get; set; }

    [Required]
    [MaxLength(10)]
    [Column("currency")]
    public string Currency { get; set; } = "IQD";

    [Column("shipments_count")]
    public int ShipmentsCount { get; set; }

    [Column("gross_cod_amount", TypeName = "numeric(18, 4)")]
    public decimal GrossCodAmount { get; set; }

    [Column("delivery_fee_deducted", TypeName = "numeric(18, 4)")]
    public decimal DeliveryFeeDeducted { get; set; }

    [Column("net_settled_amount", TypeName = "numeric(18, 4)")]
    public decimal NetSettledAmount { get; set; }

    [Column("treasury_transaction_id")]
    public Guid? TreasuryTransactionId { get; set; }
    public TreasuryTransaction? TreasuryTransaction { get; set; }

    [Column("settled_by_user_id")]
    public Guid? SettledByUserId { get; set; }

    [Required]
    [MaxLength(150)]
    [Column("settled_by_name")]
    public string SettledByName { get; set; } = "System";

    [Column("notes")]
    public string? Notes { get; set; }

    [Column("settled_at_utc")]
    public DateTime SettledAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<DeliveryShipment> Shipments { get; set; } = new List<DeliveryShipment>();
}

[Table("delivery_shipments")]
public class DeliveryShipment : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("return_warehouse_id")]
    public Guid? ReturnWarehouseId { get; set; }
    public Warehouse? ReturnWarehouse { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("shipment_number")]
    public string ShipmentNumber { get; set; } = string.Empty;

    [Column("sales_invoice_id")]
    public Guid? SalesInvoiceId { get; set; }
    public SalesInvoice? SalesInvoice { get; set; }

    [MaxLength(100)]
    [Column("invoice_number")]
    public string? InvoiceNumber { get; set; }

    [Required]
    [MaxLength(30)]
    [Column("source_channel")]
    public string SourceChannel { get; set; } = DeliveryChannels.Invoice;

    [MaxLength(100)]
    [Column("source_order_reference")]
    public string? SourceOrderReference { get; set; }

    [Required]
    [MaxLength(30)]
    [Column("delivery_mode")]
    public string DeliveryMode { get; set; } = DeliveryModes.InternalDriver;

    [Column("driver_user_id")]
    public Guid? DriverUserId { get; set; }
    public User? DriverUser { get; set; }

    [MaxLength(150)]
    [Column("driver_name")]
    public string? DriverName { get; set; }

    [Column("provider_id")]
    public Guid? ProviderId { get; set; }
    public DeliveryProvider? Provider { get; set; }

    [MaxLength(50)]
    [Column("provider_code")]
    public string? ProviderCode { get; set; }

    [MaxLength(120)]
    [Column("external_tracking_number")]
    public string? ExternalTrackingNumber { get; set; }

    [MaxLength(120)]
    [Column("external_order_id")]
    public string? ExternalOrderId { get; set; }

    [Column("customer_id")]
    public Guid? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    [Required]
    [MaxLength(200)]
    [Column("customer_name")]
    public string CustomerName { get; set; } = string.Empty;

    [Required]
    [MaxLength(50)]
    [Column("primary_phone")]
    public string PrimaryPhone { get; set; } = string.Empty;

    [MaxLength(50)]
    [Column("secondary_phone")]
    public string? SecondaryPhone { get; set; }

    [Required]
    [MaxLength(120)]
    [Column("governorate")]
    public string Governorate { get; set; } = string.Empty;

    [MaxLength(120)]
    [Column("district")]
    public string? District { get; set; }

    [Required]
    [Column("address")]
    public string Address { get; set; } = string.Empty;

    [MaxLength(250)]
    [Column("nearest_landmark")]
    public string? NearestLandmark { get; set; }

    [Column("delivery_notes")]
    public string? DeliveryNotes { get; set; }

    [Required]
    [MaxLength(10)]
    [Column("currency")]
    public string Currency { get; set; } = "IQD";

    [Column("items_subtotal", TypeName = "numeric(18, 4)")]
    public decimal ItemsSubtotal { get; set; } = 0.0000m;

    [Column("delivery_fee", TypeName = "numeric(18, 4)")]
    public decimal DeliveryFee { get; set; } = 0.0000m;

    [Required]
    [MaxLength(20)]
    [Column("fee_bearer")]
    public string FeeBearer { get; set; } = DeliveryFeeBearers.Customer;

    [Column("cod_amount", TypeName = "numeric(18, 4)")]
    public decimal CodAmount { get; set; } = 0.0000m;

    [Column("cod_collected_amount", TypeName = "numeric(18, 4)")]
    public decimal CodCollectedAmount { get; set; } = 0.0000m;

    [Required]
    [MaxLength(40)]
    [Column("status")]
    public string Status { get; set; } = DeliveryStatuses.PendingPreparation;

    [Column("postponed_reason")]
    public string? PostponedReason { get; set; }

    [Column("return_reason")]
    public string? ReturnReason { get; set; }

    [Column("stock_returned")]
    public bool StockReturned { get; set; } = false;

    [Column("return_stock_movement_id")]
    public Guid? ReturnStockMovementId { get; set; }
    public StockMovement? ReturnStockMovement { get; set; }

    [Column("stock_returned_at_utc")]
    public DateTime? StockReturnedAtUtc { get; set; }

    [MaxLength(150)]
    [Column("stock_returned_by")]
    public string? StockReturnedBy { get; set; }

    [Column("cod_collected_at_utc")]
    public DateTime? CodCollectedAtUtc { get; set; }

    [Column("cod_collected_by_user_id")]
    public Guid? CodCollectedByUserId { get; set; }

    [Column("cod_settled")]
    public bool CodSettled { get; set; } = false;

    [Column("cod_settlement_id")]
    public Guid? CodSettlementId { get; set; }
    public DriverCodSettlement? CodSettlement { get; set; }

    [Column("cod_settled_at_utc")]
    public DateTime? CodSettledAtUtc { get; set; }

    [Column("dispatched_at_utc")]
    public DateTime? DispatchedAtUtc { get; set; }

    [Column("delivered_at_utc")]
    public DateTime? DeliveredAtUtc { get; set; }

    [Column("returned_at_utc")]
    public DateTime? ReturnedAtUtc { get; set; }

    [Column("created_by_user_id")]
    public Guid? CreatedByUserId { get; set; }

    [Required]
    [MaxLength(150)]
    [Column("created_by_name")]
    public string CreatedByName { get; set; } = "System";

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    [Column("updated_at_utc")]
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<DeliveryShipmentItem> Items { get; set; } = new List<DeliveryShipmentItem>();
    public ICollection<DeliveryStatusLog> StatusLogs { get; set; } = new List<DeliveryStatusLog>();
}

[Table("delivery_shipment_items")]
public class DeliveryShipmentItem : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("shipment_id")]
    public Guid ShipmentId { get; set; }
    public DeliveryShipment? Shipment { get; set; }

    [Column("product_id")]
    public Guid? ProductId { get; set; }
    public Product? Product { get; set; }

    [Required]
    [MaxLength(250)]
    [Column("product_name")]
    public string ProductName { get; set; } = string.Empty;

    [MaxLength(100)]
    [Column("sku")]
    public string? Sku { get; set; }

    [Column("quantity")]
    public int Quantity { get; set; } = 1;

    [Column("unit_price", TypeName = "numeric(18, 4)")]
    public decimal UnitPrice { get; set; } = 0.0000m;

    [Column("line_total", TypeName = "numeric(18, 4)")]
    public decimal LineTotal { get; set; } = 0.0000m;
}

[Table("delivery_status_logs")]
public class DeliveryStatusLog : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("shipment_id")]
    public Guid ShipmentId { get; set; }
    public DeliveryShipment? Shipment { get; set; }

    [MaxLength(40)]
    [Column("previous_status")]
    public string? PreviousStatus { get; set; }

    [Required]
    [MaxLength(40)]
    [Column("new_status")]
    public string NewStatus { get; set; } = DeliveryStatuses.PendingPreparation;

    [Required]
    [MaxLength(40)]
    [Column("source")]
    public string Source { get; set; } = DeliveryStatusSources.System;

    [MaxLength(150)]
    [Column("provider_event_id")]
    public string? ProviderEventId { get; set; }

    [Column("actor_user_id")]
    public Guid? ActorUserId { get; set; }

    [Required]
    [MaxLength(150)]
    [Column("actor_name")]
    public string ActorName { get; set; } = "System";

    [Column("notes")]
    public string? Notes { get; set; }

    [Column("raw_payload_json", TypeName = "jsonb")]
    public string? RawPayloadJson { get; set; }

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("delivery_sync_outbox")]
public class DeliverySyncOutbox : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("shipment_id")]
    public Guid ShipmentId { get; set; }
    public DeliveryShipment? Shipment { get; set; }

    [Column("provider_id")]
    public Guid ProviderId { get; set; }
    public DeliveryProvider? Provider { get; set; }

    [Required]
    [MaxLength(40)]
    [Column("operation_type")]
    public string OperationType { get; set; } = DeliveryOutboxOperations.DispatchOrder;

    [Required]
    [MaxLength(30)]
    [Column("status")]
    public string Status { get; set; } = DeliveryOutboxStatuses.Pending;

    [Column("attempt_count")]
    public int AttemptCount { get; set; } = 0;

    [Column("max_attempts")]
    public int MaxAttempts { get; set; } = 5;

    [Column("next_attempt_at_utc")]
    public DateTime NextAttemptAtUtc { get; set; } = DateTime.UtcNow;

    [Column("last_error")]
    public string? LastError { get; set; }

    [Required]
    [Column("payload_json", TypeName = "jsonb")]
    public string PayloadJson { get; set; } = "{}";

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    [Column("updated_at_utc")]
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

// ============================================================================
// Batch / Lot & Expiry Date Tracking (FEFO, Alerts, Disposal & Clearance)
// ============================================================================

public static class InventoryBatchStatuses
{
    public const string Active = "Active";
    public const string NearExpiry = "NearExpiry";
    public const string Expired = "Expired";
    public const string Quarantined = "Quarantined";
    public const string Depleted = "Depleted";
    public const string WrittenOff = "WrittenOff";
}

public static class ExpiryAlertLevels
{
    public const string Safe = "Safe";
    public const string Warning = "Warning";
    public const string Critical = "Critical";
    public const string Expired = "Expired";
}

public static class BatchAllocationDocumentTypes
{
    public const string PosSale = "POS_SALE";
    public const string SalesInvoice = "SALES_INVOICE";
    public const string DispatchOrder = "DISPATCH_ORDER";
    public const string StockTransfer = "STOCK_TRANSFER";
}

public static class BatchAllocationStatuses
{
    public const string Reserved = "RESERVED";
    public const string Allocated = "ALLOCATED";
    public const string Released = "RELEASED";
    public const string Returned = "RETURNED";
}

[Table("inventory_batches")]
public class InventoryBatch : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid? BranchId { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Required]
    [MaxLength(100)]
    [Column("batch_number")]
    public string BatchNumber { get; set; } = string.Empty;

    [MaxLength(120)]
    [Column("barcode")]
    public string? Barcode { get; set; }

    [Column("production_date")]
    public DateOnly? ProductionDate { get; set; }

    [Column("expiry_date")]
    public DateOnly ExpiryDate { get; set; }

    [Column("initial_quantity", TypeName = "numeric(18, 4)")]
    public decimal InitialQuantity { get; set; }

    [Column("remaining_quantity", TypeName = "numeric(18, 4)")]
    public decimal RemainingQuantity { get; set; }

    [Column("reserved_quantity", TypeName = "numeric(18, 4)")]
    public decimal ReservedQuantity { get; set; } = 0m;

    [NotMapped]
    public decimal AvailableQuantity => Math.Max(0m, RemainingQuantity - ReservedQuantity);

    [Column("unit_cost", TypeName = "numeric(18, 4)")]
    public decimal UnitCost { get; set; } = 0m;

    [Required]
    [MaxLength(32)]
    [Column("status")]
    public string Status { get; set; } = InventoryBatchStatuses.Active;

    [Required]
    [MaxLength(24)]
    [Column("alert_level")]
    public string AlertLevel { get; set; } = ExpiryAlertLevels.Safe;

    [Column("clearance_discount_percent", TypeName = "numeric(5, 2)")]
    public decimal? ClearanceDiscountPercent { get; set; }

    [MaxLength(100)]
    [Column("clearance_bundle_tag")]
    public string? ClearanceBundleTag { get; set; }

    [MaxLength(50)]
    [Column("source_type")]
    public string? SourceType { get; set; }

    [Column("source_id")]
    public Guid? SourceId { get; set; }

    [Column("supplier_id")]
    public Guid? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    [Column("notes")]
    public string? Notes { get; set; }

    [Column("last_scanned_at")]
    public DateTime? LastScannedAt { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

[Table("inventory_batch_allocations")]
public class InventoryBatchAllocation : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("batch_id")]
    public Guid BatchId { get; set; }
    public InventoryBatch? Batch { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("document_type")]
    public string DocumentType { get; set; } = BatchAllocationDocumentTypes.PosSale;

    [Column("document_id")]
    public Guid DocumentId { get; set; }

    [Column("document_line_id")]
    public Guid? DocumentLineId { get; set; }

    [Column("quantity", TypeName = "numeric(18, 4)")]
    public decimal Quantity { get; set; }

    [Column("reserved_quantity", TypeName = "numeric(18, 4)")]
    public decimal ReservedQuantity { get; set; } = 0m;

    [Column("returned_quantity", TypeName = "numeric(18, 4)")]
    public decimal ReturnedQuantity { get; set; } = 0m;

    [Column("unit_cost", TypeName = "numeric(18, 4)")]
    public decimal UnitCost { get; set; } = 0m;

    [Required]
    [MaxLength(32)]
    [Column("status")]
    public string Status { get; set; } = BatchAllocationStatuses.Allocated;

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public static class RepairTicketStatuses
{
    public const string Received = "Received";
    public const string InProgress = "InProgress";
    public const string AwaitingApproval = "AwaitingApproval";
    public const string ReadyForPickup = "ReadyForPickup";
    public const string Delivered = "Delivered";
    public const string Cancelled = "Cancelled";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Received, InProgress, AwaitingApproval, ReadyForPickup, Delivered, Cancelled
    };

    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return raw.Trim().ToUpperInvariant() switch
        {
            "RECEIVED" => Received,
            "INPROGRESS" or "IN_PROGRESS" => InProgress,
            "AWAITINGAPPROVAL" or "AWAITING_APPROVAL" => AwaitingApproval,
            "READYFORPICKUP" or "READY_FOR_PICKUP" => ReadyForPickup,
            "DELIVERED" => Delivered,
            "CANCELLED" or "CANCELED" => Cancelled,
            _ => null
        };
    }
}

public static class RepairPartStatuses
{
    public const string Posted = "POSTED";
    public const string Reversed = "REVERSED";
    public const string Reversal = "REVERSAL";
}

public static class RepairPaymentStatuses
{
    public const string Unpaid = "UNPAID";
    public const string Paid = "PAID";
    public const string Void = "VOID";
}

[Table("repair_tickets")]
public class RepairTicket : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("branch_id")]
    public Guid BranchId { get; set; }
    public Branch? Branch { get; set; }

    [Required]
    [MaxLength(50)]
    [Column("ticket_number")]
    public string TicketNumber { get; set; } = string.Empty;

    [Column("customer_id")]
    public Guid? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    [Required]
    [MaxLength(200)]
    [Column("customer_name")]
    public string CustomerName { get; set; } = string.Empty;

    [MaxLength(50)]
    [Column("customer_phone")]
    public string? CustomerPhone { get; set; }

    [Required]
    [MaxLength(200)]
    [Column("device_name")]
    public string DeviceName { get; set; } = string.Empty;

    [MaxLength(150)]
    [Column("device_model")]
    public string? DeviceModel { get; set; }

    [MaxLength(150)]
    [Column("serial_number")]
    public string? SerialNumber { get; set; }

    [Required]
    [MaxLength(1500)]
    [Column("issue_description")]
    public string IssueDescription { get; set; } = string.Empty;

    [MaxLength(1500)]
    [Column("diagnosis_notes")]
    public string? DiagnosisNotes { get; set; }

    [MaxLength(150)]
    [Column("technician_name")]
    public string? TechnicianName { get; set; }

    [Required]
    [MaxLength(30)]
    [Column("status")]
    public string Status { get; set; } = RepairTicketStatuses.Received;

    [Required]
    [MaxLength(10)]
    [Column("currency")]
    public string Currency { get; set; } = "IQD";

    [Column("estimated_cost", TypeName = "numeric(18, 4)")]
    public decimal EstimatedCost { get; set; }

    [Column("labor_fee", TypeName = "numeric(18, 4)")]
    public decimal LaborFee { get; set; }

    [Column("parts_total_charge", TypeName = "numeric(18, 4)")]
    public decimal PartsTotalCharge { get; set; }

    [Column("parts_total_cost", TypeName = "numeric(18, 4)")]
    public decimal PartsTotalCost { get; set; }

    [Column("discount_amount", TypeName = "numeric(18, 4)")]
    public decimal DiscountAmount { get; set; }

    [Column("total_amount", TypeName = "numeric(18, 4)")]
    public decimal TotalAmount { get; set; }

    [Required]
    [MaxLength(20)]
    [Column("payment_status")]
    public string PaymentStatus { get; set; } = RepairPaymentStatuses.Unpaid;

    [MaxLength(40)]
    [Column("payment_method")]
    public string? PaymentMethod { get; set; }

    [Column("cash_box_id")]
    public Guid? CashBoxId { get; set; }
    public CashBox? CashBox { get; set; }

    [MaxLength(100)]
    [Column("shift_id")]
    public string? ShiftId { get; set; }

    [Column("treasury_transaction_id")]
    public Guid? TreasuryTransactionId { get; set; }
    public TreasuryTransaction? TreasuryTransaction { get; set; }

    [Column("received_at_utc")]
    public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;

    [Column("ready_at_utc")]
    public DateTime? ReadyAtUtc { get; set; }

    [Column("delivered_at_utc")]
    public DateTime? DeliveredAtUtc { get; set; }

    [Column("cancelled_at_utc")]
    public DateTime? CancelledAtUtc { get; set; }

    [MaxLength(500)]
    [Column("cancel_reason")]
    public string? CancelReason { get; set; }

    [MaxLength(1000)]
    [Column("notes")]
    public string? Notes { get; set; }

    [Required]
    [MaxLength(150)]
    [Column("created_by")]
    public string CreatedBy { get; set; } = "System";

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    [Column("updated_at_utc")]
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<RepairTicketPart> Parts { get; set; } = new List<RepairTicketPart>();
}

[Table("repair_ticket_parts")]
public class RepairTicketPart : ITenantEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("tenant_id")]
    public Guid? TenantId { get; set; }

    [Column("ticket_id")]
    public Guid TicketId { get; set; }
    public RepairTicket? Ticket { get; set; }

    [Column("warehouse_id")]
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Column("product_id")]
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }

    [Column("quantity", TypeName = "numeric(18, 4)")]
    public decimal Quantity { get; set; }

    [Column("unit_cost", TypeName = "numeric(18, 4)")]
    public decimal UnitCost { get; set; }

    [Column("unit_price", TypeName = "numeric(18, 4)")]
    public decimal UnitPrice { get; set; }

    [Column("line_cost_total", TypeName = "numeric(18, 4)")]
    public decimal LineCostTotal { get; set; }

    [Column("line_price_total", TypeName = "numeric(18, 4)")]
    public decimal LinePriceTotal { get; set; }

    [Column("stock_movement_id")]
    public Guid? StockMovementId { get; set; }
    public StockMovement? StockMovement { get; set; }

    [Required]
    [MaxLength(20)]
    [Column("status")]
    public string Status { get; set; } = RepairPartStatuses.Posted;

    [Column("reversal_of_part_id")]
    public Guid? ReversalOfPartId { get; set; }
    public RepairTicketPart? ReversalOfPart { get; set; }

    [MaxLength(150)]
    [Column("reversed_by")]
    public string? ReversedBy { get; set; }

    [Column("reversed_at_utc")]
    public DateTime? ReversedAtUtc { get; set; }

    [MaxLength(500)]
    [Column("reversal_reason")]
    public string? ReversalReason { get; set; }

    [MaxLength(500)]
    [Column("notes")]
    public string? Notes { get; set; }

    [Required]
    [MaxLength(150)]
    [Column("created_by")]
    public string CreatedBy { get; set; } = "System";

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
