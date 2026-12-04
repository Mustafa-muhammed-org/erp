using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public interface IQuotationService
{
    Task<List<SalesQuotationDto>> GetQuotationsAsync(Guid? customerId, string? status, DateTime? fromDate, DateTime? toDate);
    Task<SalesQuotationDto?> GetQuotationByIdAsync(Guid id);
    Task<ApiResponse<SalesQuotationDto>> CreateQuotationAsync(CreateSalesQuotationRequest request, string? salespersonName);
    Task<ApiResponse<SalesQuotationDto>> UpdateQuotationStatusAsync(Guid id, string status, string? updatedBy);
    Task<ApiResponse<ConvertQuotationResponseDto>> ConvertToInvoiceAsync(Guid id, ConvertQuotationToInvoiceRequest request, string? cashierId, string? cashierName);
}

public class QuotationService : IQuotationService
{
    private readonly AppDbContext _context;
    private readonly ILogger<QuotationService> _logger;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IPaymentAccountResolver _paymentAccountResolver;
    private readonly IRealtimeEventPublisher? _realtimePublisher;

    public QuotationService(
        AppDbContext context,
        ILogger<QuotationService> logger,
        ITenantSequenceGenerator sequenceGenerator,
        IPaymentAccountResolver paymentAccountResolver,
        IRealtimeEventPublisher? realtimePublisher = null)
    {
        _context = context;
        _logger = logger;
        _sequenceGenerator = sequenceGenerator;
        _paymentAccountResolver = paymentAccountResolver;
        _realtimePublisher = realtimePublisher;
    }

    public async Task<List<SalesQuotationDto>> GetQuotationsAsync(Guid? customerId, string? status, DateTime? fromDate, DateTime? toDate)
    {
        var query = _context.SalesQuotations
            .Include(q => q.Customer)
            .Include(q => q.Warehouse)
            .Include(q => q.ConvertedInvoice)
            .Include(q => q.Items)
            .AsNoTracking()
            .AsQueryable();

        if (customerId.HasValue)
        {
            query = query.Where(q => q.CustomerId == customerId.Value);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var s = status.Trim();
            query = query.Where(q => q.Status.ToLower() == s.ToLower());
        }

        if (fromDate.HasValue)
        {
            var f = fromDate.Value.ToUniversalTime();
            query = query.Where(q => q.QuotationDate >= f);
        }

        if (toDate.HasValue)
        {
            var t = toDate.Value.ToUniversalTime();
            query = query.Where(q => q.QuotationDate <= t);
        }

        var list = await query
            .OrderByDescending(q => q.QuotationDate)
            .ToListAsync();

        return list.Select(MapToDto).ToList();
    }

    public async Task<SalesQuotationDto?> GetQuotationByIdAsync(Guid id)
    {
        var q = await _context.SalesQuotations
            .Include(x => x.Customer)
            .Include(x => x.Warehouse)
            .Include(x => x.ConvertedInvoice)
            .Include(x => x.Items)
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id);

        return q == null ? null : MapToDto(q);
    }

    public async Task<ApiResponse<SalesQuotationDto>> CreateQuotationAsync(CreateSalesQuotationRequest request, string? salespersonName)
    {
        if (request.Items == null || request.Items.Count == 0)
        {
            return ApiResponse<SalesQuotationDto>.Fail("ERR_QUOTATION_EMPTY_ITEMS", "SALES");
        }

        var warehouse = await _context.Warehouses
            .FirstOrDefaultAsync(w => w.Id == request.WarehouseId && w.IsActive);
        if (warehouse == null)
        {
            return ApiResponse<SalesQuotationDto>.Fail("ERR_WAREHOUSE_NOT_FOUND", "INVENTORY");
        }

        var quotationNumber = $"QTN-{DateTime.UtcNow:yyyyMMdd}-{new Random().Next(1000, 9999)}";
        var expiryDate = request.ExpiryDate?.ToUniversalTime() ?? DateTime.UtcNow.AddDays(15);

        decimal subtotal = 0;
        decimal totalDiscount = 0;
        decimal totalTax = 0;

        var items = new List<SalesQuotationItem>();

        foreach (var itemInput in request.Items)
        {
            var product = await _context.Products.FindAsync(itemInput.ProductId);
            if (product == null || !product.IsActive)
            {
                return ApiResponse<SalesQuotationDto>.Fail("ERR_PRODUCT_NOT_FOUND", "SALES", 
                    new Dictionary<string, object> { ["productId"] = itemInput.ProductId });
            }

            var unitPrice = itemInput.UnitPrice > 0 ? itemInput.UnitPrice : product.SellingPrice;
            var rawLine = unitPrice * itemInput.Quantity;
            var lineDiscount = rawLine * (itemInput.DiscountPercent / 100.0m);
            var afterDiscount = rawLine - lineDiscount;
            var lineTax = afterDiscount * (itemInput.TaxPercent / 100.0m);
            var lineTotal = afterDiscount + lineTax;

            subtotal += rawLine;
            totalDiscount += lineDiscount;
            totalTax += lineTax;

            items.Add(new SalesQuotationItem
            {
                ProductId = product.Id,
                ProductSku = product.Sku,
                ProductName = product.Name,
                UnitOfMeasure = itemInput.UnitOfMeasure ?? product.UnitOfMeasure,
                Quantity = itemInput.Quantity,
                UnitPrice = unitPrice,
                DiscountPercent = itemInput.DiscountPercent,
                DiscountAmount = lineDiscount,
                TaxPercent = itemInput.TaxPercent,
                TaxAmount = lineTax,
                LineTotal = lineTotal,
                Notes = itemInput.Notes
            });
        }

        var totalAmount = (subtotal - totalDiscount) + totalTax;
        var exchangeRate = request.ExchangeRate > 0 ? request.ExchangeRate : 1.0000m;

        var quotation = new SalesQuotation
        {
            QuotationNumber = quotationNumber,
            QuotationDate = DateTime.UtcNow,
            ExpiryDate = expiryDate,
            CustomerId = request.CustomerId,
            CustomerName = request.CustomerName.Trim(),
            CustomerPhone = request.CustomerPhone?.Trim(),
            CustomerAddress = request.CustomerAddress?.Trim(),
            CustomerTaxNo = request.CustomerTaxNo?.Trim(),
            WarehouseId = request.WarehouseId,
            Subtotal = subtotal,
            DiscountAmount = totalDiscount,
            TaxAmount = totalTax,
            TotalAmount = totalAmount,
            Currency = string.IsNullOrWhiteSpace(request.Currency) ? "IQD" : request.Currency.Trim().ToUpper(),
            ExchangeRate = exchangeRate,
            Status = "Draft",
            SalespersonName = salespersonName ?? "Sales Agent",
            TermsAndConditions = request.TermsAndConditions?.Trim(),
            Notes = request.Notes?.Trim(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            Items = items
        };

        _context.SalesQuotations.Add(quotation);
        await _context.SaveChangesAsync();

        var created = await GetQuotationByIdAsync(quotation.Id);
        return ApiResponse<SalesQuotationDto>.Ok(created!);
    }

    public async Task<ApiResponse<SalesQuotationDto>> UpdateQuotationStatusAsync(Guid id, string status, string? updatedBy)
    {
        var quotation = await _context.SalesQuotations.FindAsync(id);
        if (quotation == null)
        {
            return ApiResponse<SalesQuotationDto>.Fail("ERR_QUOTATION_NOT_FOUND", "SALES");
        }

        if (quotation.Status == "Converted")
        {
            return ApiResponse<SalesQuotationDto>.Fail("ERR_QUOTATION_ALREADY_CONVERTED", "SALES");
        }

        var validStatuses = new[] { "Draft", "Sent", "Accepted", "Expired", "Cancelled" };
        var normalized = validStatuses.FirstOrDefault(s => s.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (normalized == null)
        {
            return ApiResponse<SalesQuotationDto>.Fail("ERR_INVALID_QUOTATION_STATUS", "SALES");
        }

        quotation.Status = normalized;
        quotation.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        var updated = await GetQuotationByIdAsync(id);
        return ApiResponse<SalesQuotationDto>.Ok(updated!);
    }

    public async Task<ApiResponse<ConvertQuotationResponseDto>> ConvertToInvoiceAsync(
        Guid id, 
        ConvertQuotationToInvoiceRequest request, 
        string? cashierId, 
        string? cashierName)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var quotation = await _context.SalesQuotations
                .Include(q => q.Items)
                    .ThenInclude(i => i.Product)
                    .ThenInclude(p => p!.BundleComponents)
                    .ThenInclude(bc => bc.ComponentProduct)
                .FirstOrDefaultAsync(q => q.Id == id);

            if (quotation == null)
            {
                return ApiResponse<ConvertQuotationResponseDto>.Fail("ERR_QUOTATION_NOT_FOUND", "SALES");
            }

            if (quotation.Status == "Converted")
            {
                return ApiResponse<ConvertQuotationResponseDto>.Fail("ERR_QUOTATION_ALREADY_CONVERTED", "SALES");
            }

            if (quotation.ExpiryDate < DateTime.UtcNow)
            {
                return ApiResponse<ConvertQuotationResponseDto>.Fail("ERR_QUOTATION_EXPIRED", "SALES");
            }

            var targetWarehouseId = request.TargetWarehouseId != Guid.Empty ? request.TargetWarehouseId : quotation.WarehouseId;
            var targetWarehouse = await _context.Warehouses
                .FirstOrDefaultAsync(w => w.Id == targetWarehouseId && w.IsActive);
            if (targetWarehouse == null)
            {
                return ApiResponse<ConvertQuotationResponseDto>.Fail("ERR_WAREHOUSE_NOT_FOUND", "INVENTORY");
            }

            // Payment method and the branch account that receives it are checked before any write.
            // Conversion has no installment plan and no delivery, so only cash-like methods and credit apply.
            var tenantId = quotation.TenantId ?? _context.CurrentTenantId;
            if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
            {
                await transaction.RollbackAsync();
                return ApiResponse<ConvertQuotationResponseDto>.Fail("ERR_TENANT_REQUIRED", "AUTH");
            }
            var invoiceBranchId = targetWarehouse.OwnerBranchId ?? targetWarehouse.BranchId;
            if (!invoiceBranchId.HasValue || invoiceBranchId.Value == Guid.Empty)
            {
                await transaction.RollbackAsync();
                return ApiResponse<ConvertQuotationResponseDto>.Fail("ERR_BRANCH_REQUIRED", "BRANCH");
            }
            var methodNorm = await _paymentAccountResolver.NormalizeAndAuthorizeAsync(request.PaymentMethod, tenantId.Value, allowCod: false);
            bool isCreditSale = methodNorm == SalePaymentMethods.Credit;
            if (!isCreditSale && !SalePaymentMethods.TreasuryMethods.Contains(methodNorm))
            {
                await transaction.RollbackAsync();
                return ApiResponse<ConvertQuotationResponseDto>.Fail("ERR_PAYMENT_METHOD_NOT_SUPPORTED", "PAYMENT");
            }
            if (!isCreditSale)
            {
                await _paymentAccountResolver.EnsureConfiguredAsync(tenantId.Value, invoiceBranchId.Value, methodNorm);
            }

            // 1. Stock ATP Verification (handles Product Bundles via components)
            foreach (var item in quotation.Items)
            {
                var requestedQty = (int)Math.Ceiling(item.Quantity);

                if (item.Product != null && item.Product.IsBundle)
                {
                    if (item.Product.BundleComponents.Count == 0)
                    {
                        await transaction.RollbackAsync();
                        return ApiResponse<ConvertQuotationResponseDto>.Fail("ERR_BUNDLE_COMPONENTS_REQUIRED", "PRICING");
                    }

                    foreach (var comp in item.Product.BundleComponents)
                    {
                        var compStock = await _context.WarehouseStocks
                            .FirstOrDefaultAsync(ws => ws.WarehouseId == targetWarehouseId && ws.ProductId == comp.ComponentProductId);
                        var compAvail = compStock?.AvailableToPromise ?? 0;
                        var reqCompQty = (int)Math.Ceiling(comp.Quantity * requestedQty);

                        if (compAvail < reqCompQty)
                        {
                            await transaction.RollbackAsync();
                            return ApiResponse<ConvertQuotationResponseDto>.Fail("ERR_INSUFFICIENT_STOCK", "INVENTORY",
                                new Dictionary<string, object>
                                {
                                    ["sku"] = comp.ComponentProduct?.Sku ?? item.ProductSku,
                                    ["productName"] = comp.ComponentProduct?.Name ?? item.ProductName,
                                    ["requestedQty"] = reqCompQty,
                                    ["availableQty"] = compAvail
                                });
                        }
                    }
                }
                else
                {
                    var stock = await _context.WarehouseStocks
                        .FirstOrDefaultAsync(ws => ws.WarehouseId == targetWarehouseId && ws.ProductId == item.ProductId);

                    var availableStock = stock?.AvailableToPromise ?? 0;

                    if (availableStock < requestedQty)
                    {
                        await transaction.RollbackAsync();
                        return ApiResponse<ConvertQuotationResponseDto>.Fail("ERR_INSUFFICIENT_STOCK", "INVENTORY",
                            new Dictionary<string, object>
                            {
                                ["sku"] = item.ProductSku,
                                ["productName"] = item.ProductName,
                                ["requestedQty"] = requestedQty,
                                ["availableQty"] = availableStock
                            });
                    }
                }
            }

            // 2. Create Sales Invoice
            var invoiceNumber = await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.Invoice);
            var dispenseMode = string.IsNullOrWhiteSpace(request.DispenseMode) ? "IN_STORE" : request.DispenseMode.ToUpper();
            var isWarehouseDispatch = dispenseMode == "WAREHOUSE_DISPATCH";

            var invoice = new SalesInvoice
            {
                InvoiceNumber = invoiceNumber,
                BranchId = invoiceBranchId,
                WarehouseId = targetWarehouseId,
                DispenseMode = dispenseMode,
                FulfillmentStatus = isWarehouseDispatch ? "PENDING_DISPATCH" : "FULFILLED",
                CustomerId = quotation.CustomerId,
                CustomerName = quotation.CustomerName,
                CashierId = cashierId ?? "System",
                CashierName = cashierName ?? quotation.SalespersonName ?? "Cashier",
                Subtotal = quotation.Subtotal,
                TaxAmount = quotation.TaxAmount,
                DiscountAmount = quotation.DiscountAmount,
                TotalAmount = quotation.TotalAmount,
                PaymentStatus = isCreditSale ? "UNPAID" : "PAID",
                PaymentMethod = methodNorm,
                CreatedAt = DateTime.UtcNow
            };

            _context.SalesInvoices.Add(invoice);
            await _context.SaveChangesAsync(); // Commit invoice ID

            if (isCreditSale)
            {
                if (!quotation.CustomerId.HasValue || quotation.CustomerId.Value == Guid.Empty)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<ConvertQuotationResponseDto>.Fail("ERR_CUSTOMER_REQUIRED_FOR_CREDIT", "SALES");
                }
                var customer = await _context.Customers
                    .FromSqlInterpolated($@"SELECT * FROM customers WHERE id = {quotation.CustomerId.Value} FOR UPDATE")
                    .FirstOrDefaultAsync();
                if (customer == null)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<ConvertQuotationResponseDto>.Fail("ERR_CUSTOMER_NOT_FOUND", "SALES");
                }
                if (customer.CreditLimit > 0m && customer.CurrentBalance + invoice.TotalAmount > customer.CreditLimit)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<ConvertQuotationResponseDto>.Fail("ERR_CREDIT_LIMIT_EXCEEDED", "SALES");
                }
                customer.CurrentBalance = Math.Round(customer.CurrentBalance + invoice.TotalAmount, 4, MidpointRounding.AwayFromZero);
                customer.UpdatedAt = DateTime.UtcNow;

                _context.CustomerLedgers.Add(new CustomerLedger
                {
                    TenantId = quotation.TenantId,
                    CustomerId = customer.Id,
                    TransactionType = CustomerLedgerTransactionTypes.CreditSale,
                    ReferenceId = invoice.Id,
                    ReferenceNumber = invoice.InvoiceNumber,
                    Debit = invoice.TotalAmount,
                    Credit = 0m,
                    RunningBalance = customer.CurrentBalance,
                    Notes = $"تحويل عرض سعر {quotation.QuotationNumber} إلى فاتورة آجلة {invoice.InvoiceNumber}",
                    CreatedAt = DateTime.UtcNow
                });
            }
            else if (invoice.TotalAmount > 0m)
            {
                // The account comes only from the branch configuration; a missing one rolls back the conversion.
                var cashBox = await _paymentAccountResolver.ResolveAndLockAsync(tenantId.Value, invoiceBranchId.Value, methodNorm);
                cashBox.CurrentBalance = Math.Round(cashBox.CurrentBalance + invoice.TotalAmount, 4, MidpointRounding.AwayFromZero);
                cashBox.UpdatedAt = DateTime.UtcNow;
                invoice.TreasuryAccountId = cashBox.Id;

                _context.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    TenantId = quotation.TenantId,
                    BranchId = invoiceBranchId,
                    CashBoxId = cashBox.Id,
                    CustomerId = quotation.CustomerId,
                    TransactionType = "RECEIPT",
                    Amount = invoice.TotalAmount,
                    BalanceAfter = cashBox.CurrentBalance,
                    ReferenceNumber = invoice.InvoiceNumber,
                    PartyName = quotation.CustomerName,
                    VoucherDate = DateTimeOffset.UtcNow,
                    Notes = $"تحويل عرض سعر {quotation.QuotationNumber} ({methodNorm})",
                    CreatedBy = invoice.CashierName,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }

            // 3. Process Stock & Line Items
            var invoiceItems = new List<SalesInvoiceItem>();
            foreach (var qItem in quotation.Items)
            {
                var line = new SalesInvoiceItem
                {
                    InvoiceId = invoice.Id,
                    SourceWarehouseId = targetWarehouseId,
                    ProductId = qItem.ProductId,
                    Quantity = (int)Math.Ceiling(qItem.Quantity),
                    OriginalPrice = qItem.UnitPrice,
                    DiscountType = qItem.DiscountPercent > 0 ? "PERCENT" : "NONE",
                    DiscountValue = qItem.DiscountPercent,
                    DiscountAmount = qItem.DiscountAmount,
                    UnitPrice = qItem.UnitPrice,
                    TotalPrice = qItem.LineTotal
                };
                invoiceItems.Add(line);

                if (qItem.Product != null && qItem.Product.IsBundle && qItem.Product.BundleComponents.Count > 0)
                {
                    foreach (var comp in qItem.Product.BundleComponents)
                    {
                        var compStock = await _context.WarehouseStocks
                            .FirstAsync(ws => ws.WarehouseId == targetWarehouseId && ws.ProductId == comp.ComponentProductId);
                        var reqCompQty = (int)Math.Ceiling(comp.Quantity * line.Quantity);

                        if (isWarehouseDispatch)
                        {
                            compStock.ReservedQuantity += reqCompQty;
                        }
                        else
                        {
                            compStock.Quantity -= reqCompQty;
                            compStock.LastCountedAt = DateTime.UtcNow;

                            _context.InventoryTransactions.Add(new InventoryTransaction
                            {
                                ProductId = comp.ComponentProductId,
                                WarehouseId = targetWarehouseId,
                                QuantityChange = -reqCompQty,
                                TransactionType = "SALE",
                                Reason = $"تحويل عرض سعر {quotation.QuotationNumber} إلى فاتورة {invoiceNumber} (مكون حزمة {qItem.ProductName})",
                                ReferenceUserId = cashierId ?? "System",
                                CreatedAt = DateTime.UtcNow
                            });
                        }
                    }
                }
                else
                {
                    var stock = await _context.WarehouseStocks
                        .FirstAsync(ws => ws.WarehouseId == targetWarehouseId && ws.ProductId == qItem.ProductId);

                    if (isWarehouseDispatch)
                    {
                        stock.ReservedQuantity += line.Quantity;
                    }
                    else
                    {
                        stock.Quantity -= line.Quantity;
                        stock.LastCountedAt = DateTime.UtcNow;

                        _context.InventoryTransactions.Add(new InventoryTransaction
                        {
                            ProductId = qItem.ProductId,
                            WarehouseId = targetWarehouseId,
                            QuantityChange = -line.Quantity,
                            TransactionType = "SALE",
                            Reason = $"تحويل عرض سعر {quotation.QuotationNumber} إلى فاتورة {invoiceNumber}",
                            ReferenceUserId = cashierId ?? "System",
                            CreatedAt = DateTime.UtcNow
                        });
                    }
                }
            }

            _context.SalesInvoiceItems.AddRange(invoiceItems);

            // 4. If Warehouse Dispatch, Stage in Warehouse Queue (expand bundles into physical component picks)
            if (isWarehouseDispatch)
            {
                var expandedDispatchItems = new List<object>();
                foreach (var qi in quotation.Items)
                {
                    var lineQty = (int)Math.Ceiling(qi.Quantity);
                    if (qi.Product != null && qi.Product.IsBundle && qi.Product.BundleComponents.Count > 0)
                    {
                        foreach (var comp in qi.Product.BundleComponents)
                        {
                            expandedDispatchItems.Add(new
                            {
                                productId = comp.ComponentProductId,
                                productSku = comp.ComponentProduct?.Sku ?? "",
                                productName = $"{comp.ComponentProduct?.Name ?? ""} ({qi.ProductName})",
                                Quantity = (int)Math.Ceiling(comp.Quantity * lineQty),
                                unitPrice = comp.ComponentProduct?.SellingPrice ?? 0m,
                                lineTotal = (comp.ComponentProduct?.SellingPrice ?? 0m) * (int)Math.Ceiling(comp.Quantity * lineQty)
                            });
                        }
                    }
                    else
                    {
                        expandedDispatchItems.Add(new
                        {
                            productId = qi.ProductId,
                            productSku = qi.ProductSku,
                            productName = qi.ProductName,
                            Quantity = lineQty,
                            unitPrice = qi.UnitPrice,
                            lineTotal = qi.LineTotal
                        });
                    }
                }

                var dispatchOrder = new WarehouseDispatchOrder
                {
                    InvoiceId = invoice.Id,
                    InvoiceNumber = invoice.InvoiceNumber,
                    WarehouseId = targetWarehouseId,
                    CustomerName = quotation.CustomerName,
                    CashierName = invoice.CashierName,
                    ItemsSnapshot = System.Text.Json.JsonSerializer.Serialize(expandedDispatchItems),
                    TotalQuantity = (int)quotation.Items.Sum(i => i.Quantity),
                    Status = "PENDING",
                    Notes = $"من عرض السعر {quotation.QuotationNumber}",
                    CreatedAt = DateTime.UtcNow
                };
                _context.WarehouseDispatchOrders.Add(dispatchOrder);
            }

            // 5. Update Quotation Status
            quotation.Status = "Converted";
            quotation.ConvertedInvoiceId = invoice.Id;
            quotation.ConvertedAt = DateTime.UtcNow;
            quotation.UpdatedAt = DateTime.UtcNow;

            // Audit Trail
            _context.AuditLogs.Add(new AuditLog
            {
                UserId = cashierId ?? "System",
                Username = cashierName ?? "System",
                Action = "CONVERT",
                EntityName = "sales_quotations",
                EntityId = quotation.Id.ToString(),
                NewValues = System.Text.Json.JsonSerializer.Serialize(new
                {
                    ConvertedInvoiceId = invoice.Id,
                    InvoiceNumber = invoice.InvoiceNumber,
                    TotalAmount = invoice.TotalAmount
                }),
                Timestamp = DateTimeOffset.UtcNow
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            if (_realtimePublisher != null && tenantId.HasValue && tenantId.Value != Guid.Empty)
            {
                var invIdStr = invoice.Id.ToString();
                await _realtimePublisher.PublishTenantEventAsync(tenantId.Value, RealtimeEventTypes.InventoryUpdated, invIdStr);
                await _realtimePublisher.PublishTenantEventAsync(tenantId.Value, RealtimeEventTypes.InvoiceOrTreasuryUpdated, invIdStr);
            }

            var response = new ConvertQuotationResponseDto(
                InvoiceId: invoice.Id,
                InvoiceNumber: invoice.InvoiceNumber,
                TotalAmount: invoice.TotalAmount,
                FulfillmentStatus: invoice.FulfillmentStatus,
                ConvertedAt: quotation.ConvertedAt.Value
            );

            return ApiResponse<ConvertQuotationResponseDto>.Ok(response);
        }
        catch (PaymentAccountException ex)
        {
            await transaction.RollbackAsync();
            return ApiResponse<ConvertQuotationResponseDto>.Fail(ex.ErrorCode, "PAYMENT");
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Failed to convert quotation {QuotationId} to sales invoice", id);
            return ApiResponse<ConvertQuotationResponseDto>.Fail("ERR_CONVERT_QUOTATION_FAILED", "SALES");
        }
    }

    private static SalesQuotationDto MapToDto(SalesQuotation q)
    {
        return new SalesQuotationDto(
            q.Id,
            q.QuotationNumber,
            q.QuotationDate,
            q.ExpiryDate,
            q.CustomerId,
            q.CustomerName,
            q.CustomerPhone,
            q.CustomerAddress,
            q.CustomerTaxNo,
            q.WarehouseId,
            q.Warehouse?.Name ?? "",
            q.Subtotal,
            q.DiscountAmount,
            q.TaxAmount,
            q.TotalAmount,
            q.Currency,
            q.ExchangeRate,
            q.Status,
            q.ConvertedInvoiceId,
            q.ConvertedInvoice?.InvoiceNumber,
            q.ConvertedAt,
            q.SalespersonName,
            q.TermsAndConditions,
            q.Notes,
            q.CreatedAt,
            q.Items.Select(i => new SalesQuotationItemDto(
                i.Id,
                i.ProductId,
                i.ProductSku,
                i.ProductName,
                i.UnitOfMeasure,
                i.Quantity,
                i.UnitPrice,
                i.DiscountPercent,
                i.DiscountAmount,
                i.TaxPercent,
                i.TaxAmount,
                i.LineTotal,
                i.Notes
            )).ToList()
        );
    }
}
