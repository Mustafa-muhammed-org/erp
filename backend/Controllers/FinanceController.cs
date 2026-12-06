using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

public class QuickExpenseRequest
{
    [Required(ErrorMessage = "المبلغ مطلوب")]
    [Range(0.01, double.MaxValue, ErrorMessage = "يجب أن يكون مبلغ المصروف أكبر من الصفر")]
    public decimal Amount { get; set; }

    public string Currency { get; set; } = "IQD";

    public string? CurrencyCode { get; set; }

    [Required(ErrorMessage = "تصنيف المصروف مطلوب")]
    public string ExpenseCategoryId { get; set; } = string.Empty;

    public Guid? CashBoxId { get; set; }

    public string? ShiftId { get; set; }

    public string? Notes { get; set; }
}

public class QuickExpenseResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public Guid ExpenseId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "IQD";
    public string ExpenseCategoryId { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public Guid? CashBoxId { get; set; }
    public string? CashBoxName { get; set; }
    public decimal? BalanceAfter { get; set; }
    public string? ShiftId { get; set; }
    public DateTime CreatedAt { get; set; }
}

[Authorize]
[ApiController]
[Route("api/finance")]
public class FinanceController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ILogger<FinanceController> _logger;
    private readonly IAuditLogService? _auditLogService;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IBranchContextService _branchContext;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly IProfitabilityEngineService? _profitabilityEngine;
    private readonly IProfitabilityCacheInvalidator? _profitabilityCache;

    public FinanceController(
        AppDbContext context,
        ILogger<FinanceController> logger,
        ITenantSequenceGenerator sequenceGenerator,
        IBranchContextService branchContext,
        IAuditLogService? auditLogService = null,
        IRealtimeEventPublisher? realtimePublisher = null,
        IProfitabilityEngineService? profitabilityEngine = null,
        IProfitabilityCacheInvalidator? profitabilityCache = null)
    {
        _context = context;
        _logger = logger;
        _sequenceGenerator = sequenceGenerator;
        _branchContext = branchContext;
        _auditLogService = auditLogService;
        _realtimePublisher = realtimePublisher;
        _profitabilityEngine = profitabilityEngine;
        _profitabilityCache = profitabilityCache;
    }

    /// <summary>
    /// POST /api/finance/expenses/quick
    /// Registers an immediate petty/operational cash expense and deducts it atomically from the selected/default treasury box.
    /// </summary>
    [HttpPost("expenses/quick")]
    [HasPermission(Permissions.Treasury.ExpensesCreate)]
    public async Task<ActionResult<QuickExpenseResponse>> QuickExpense([FromBody] QuickExpenseRequest request)
    {
        if (request.Amount <= 0)
        {
            return BadRequest(new
            {
                success = false,
                errorCode = "ERR_INVALID_EXPENSE_AMOUNT",
                message = "يجب أن يكون مبلغ المصروف أكبر من الصفر."
            });
        }

        var categoryName = request.ExpenseCategoryId switch
        {
            "HOSPITALITY" => "نثريات وضيافة",
            "TRANSPORT" => "أجور نقل وتوصيل",
            "MAINTENANCE" => "صيانة ولوازم تشغيلية",
            "ADVANCES" => "سلف ومسحوبات",
            _ => "أخرى"
        };

        var resolvedCurrency = !string.IsNullOrWhiteSpace(request.CurrencyCode)
            ? request.CurrencyCode.Trim().ToUpperInvariant()
            : (!string.IsNullOrWhiteSpace(request.Currency) ? request.Currency.Trim().ToUpperInvariant() : "IQD");

        var roundedAmount = Math.Round(request.Amount, 4, MidpointRounding.AwayFromZero);
        var tenantId = _context.CurrentTenantId;
        var actorName = User.FindFirst("full_name")?.Value
            ?? User.FindFirst(ClaimTypes.Name)?.Value
            ?? User.FindFirst("username")?.Value
            ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? "System";

        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            Guid? activeBranchId = null;
            CashBox? cashBox = null;
            if (request.CashBoxId.HasValue && request.CashBoxId.Value != Guid.Empty)
            {
                cashBox = await _context.CashBoxes
                    .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {request.CashBoxId.Value} AND is_active = true FOR UPDATE")
                    .FirstOrDefaultAsync(cb => !tenantId.HasValue || cb.TenantId == tenantId.Value);

                if (cashBox?.BranchId != null)
                {
                    var branchAccess = await _branchContext.ResolveBranchContextAsync(cashBox.BranchId, requireSingleBranch: false);
                    if (!branchAccess.Success)
                    {
                        await tx.RollbackAsync();
                        return StatusCode(branchAccess.HttpStatusCode, new
                        {
                            success = false,
                            errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                            domain = branchAccess.Domain ?? "BRANCH"
                        });
                    }
                    activeBranchId = branchAccess.EffectiveBranchId ?? cashBox.BranchId;
                }
            }
            else
            {
                var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: true);
                if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
                {
                    await tx.RollbackAsync();
                    return StatusCode(branchAccess.HttpStatusCode, new
                    {
                        success = false,
                        errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED",
                        domain = branchAccess.Domain ?? "BRANCH"
                    });
                }
                activeBranchId = branchAccess.EffectiveBranchId.Value;

                var defaultBoxId = await _context.CashBoxes
                    .Where(cb => cb.IsActive && (!tenantId.HasValue || cb.TenantId == tenantId.Value))
                    .OrderByDescending(cb => cb.BranchId == activeBranchId)
                    .ThenByDescending(cb => cb.Currency.ToUpper() == resolvedCurrency)
                    .ThenByDescending(cb => cb.IsDefaultPos)
                    .ThenByDescending(cb => cb.AccountType == "Cashbox")
                    .ThenBy(cb => cb.Code)
                    .Select(cb => (Guid?)cb.Id)
                    .FirstOrDefaultAsync();

                if (defaultBoxId.HasValue)
                {
                    cashBox = await _context.CashBoxes
                        .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {defaultBoxId.Value} FOR UPDATE")
                        .FirstOrDefaultAsync();
                }
            }

            if (cashBox == null)
            {
                await tx.RollbackAsync();
                return BadRequest(new
                {
                    success = false,
                    errorCode = "ERR_EXPENSE_ACCOUNT_NOT_FOUND",
                    message = "لم يتم العثور على قاصة أو صندوق نشط للخصم منه."
                });
            }

            var boxCurrency = (cashBox.Currency ?? "IQD").Trim().ToUpperInvariant();
            if (boxCurrency != resolvedCurrency)
            {
                await tx.RollbackAsync();
                return BadRequest(new
                {
                    success = false,
                    errorCode = "ERR_CURRENCY_MISMATCH",
                    message = $"عملة الصندوق ({cashBox.Name}: {boxCurrency}) لا تطابق عملة المصروف ({resolvedCurrency}). يرجى اختيار صندوق بنفس العملة."
                });
            }

            if (cashBox.CurrentBalance < roundedAmount)
            {
                await tx.RollbackAsync();
                return BadRequest(new
                {
                    success = false,
                    errorCode = "ERR_INSUFFICIENT_TREASURY_BALANCE",
                    message = $"رصيد الصندوق «{cashBox.Name}» ({cashBox.CurrentBalance:N0} {boxCurrency}) غير كافٍ لتغطية هذا المصروف."
                });
            }

            var previousBalance = cashBox.CurrentBalance;
            cashBox.CurrentBalance = Math.Round(cashBox.CurrentBalance - roundedAmount, 4, MidpointRounding.AwayFromZero);
            cashBox.UpdatedAt = DateTime.UtcNow;

            // A drawer expense names its shift. The server accepts it only while that shift is open
            // (held FOR SHARE until this expense commits) and stores the server's shift code.
            string? normalizedShiftId = null;
            if (!string.IsNullOrWhiteSpace(request.ShiftId))
            {
                var shiftTenantId = cashBox.TenantId ?? tenantId;
                var requestedShift = request.ShiftId.Trim();
                Guid.TryParse(requestedShift, out var requestedShiftGuid);
                var shift = shiftTenantId.HasValue
                    ? await _context.CashierShifts
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .FirstOrDefaultAsync(s => s.TenantId == shiftTenantId.Value
                            && (s.ShiftCode == requestedShift || (requestedShiftGuid != Guid.Empty && s.Id == requestedShiftGuid)))
                    : null;
                var shiftBranchMatches = shift?.BranchId == null || activeBranchId == null || shift.BranchId == activeBranchId;
                if (shift == null
                    || !shiftBranchMatches
                    || !await _context.LockActiveShiftForShareAsync(shiftTenantId!.Value, shift.Id))
                {
                    await tx.RollbackAsync();
                    return Conflict(new
                    {
                        success = false,
                        errorCode = "ERR_SHIFT_NOT_ACTIVE",
                        domain = "POS"
                    });
                }
                normalizedShiftId = shift.ShiftCode;
            }

            var seqTenantId = cashBox.TenantId ?? tenantId
                ?? throw new InvalidOperationException("ERR_TENANT_REQUIRED");
            var refNumber = await _sequenceGenerator.NextCodeAsync(seqTenantId, SequenceEntityType.PaymentVoucher);

            var expense = new CashExpense
            {
                TenantId = cashBox.TenantId ?? tenantId,
                Amount = roundedAmount,
                Currency = resolvedCurrency,
                ExpenseCategoryId = request.ExpenseCategoryId,
                CategoryName = categoryName,
                ShiftId = normalizedShiftId,
                Source = normalizedShiftId != null ? "POS" : "Dashboard",
                TreasuryAccountId = cashBox.Id,
                CashBoxId = cashBox.Id,
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                CreatedBy = actorName,
                CreatedAt = DateTime.UtcNow
            };
            _context.CashExpenses.Add(expense);

            _context.TreasuryTransactions.Add(new TreasuryTransaction
            {
                TenantId = cashBox.TenantId ?? tenantId,
                BranchId = cashBox.BranchId ?? activeBranchId,
                CashBoxId = cashBox.Id,
                TransactionType = "PAYMENT",
                Amount = roundedAmount,
                BalanceAfter = cashBox.CurrentBalance,
                ReferenceNumber = refNumber,
                PartyName = categoryName,
                VoucherDate = DateTimeOffset.UtcNow,
                Notes = string.IsNullOrWhiteSpace(expense.Notes) ? categoryName : $"{categoryName} - {expense.Notes}",
                CreatedBy = actorName,
                CreatedAt = DateTimeOffset.UtcNow
            });

            _auditLogService?.QueueLog(
                action: "QUICK_EXPENSE",
                entityName: "cash_boxes",
                entityId: cashBox.Id.ToString(),
                oldValues: new { cashBoxBalance = previousBalance },
                newValues: new
                {
                    cashBoxName = cashBox.Name,
                    cashBoxBalance = cashBox.CurrentBalance,
                    amount = roundedAmount,
                    currency = resolvedCurrency,
                    categoryName,
                    referenceNumber = refNumber,
                    shiftId = normalizedShiftId,
                    notes = expense.Notes
                },
                tenantIdOverride: cashBox.TenantId ?? tenantId,
                userIdOverride: actorName,
                usernameOverride: actorName);

            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            if (_profitabilityCache != null && seqTenantId != Guid.Empty)
            {
                await _profitabilityCache.InvalidateTenantCacheAsync(seqTenantId);
            }

            if (_realtimePublisher != null && seqTenantId != Guid.Empty)
            {
                await _realtimePublisher.PublishTenantEventAsync(seqTenantId, RealtimeEventTypes.InvoiceOrTreasuryUpdated, expense.Id.ToString());
            }

            _logger.LogInformation("Quick expense registered: {Amount} {Currency} ({Category}) from CashBox {CashBoxName} ({CashBoxId}), Shift: {ShiftId}",
                roundedAmount, resolvedCurrency, categoryName, cashBox.Name, cashBox.Id, normalizedShiftId);

            return Ok(new QuickExpenseResponse
            {
                Success = true,
                Message = $"تم تأكيد وقيد المصروف وخصمه من «{cashBox.Name}» بنجاح.",
                ExpenseId = expense.Id,
                Amount = expense.Amount,
                Currency = expense.Currency,
                ExpenseCategoryId = expense.ExpenseCategoryId,
                CategoryName = categoryName,
                CashBoxId = cashBox.Id,
                CashBoxName = cashBox.Name,
                BalanceAfter = cashBox.CurrentBalance,
                ShiftId = expense.ShiftId,
                CreatedAt = expense.CreatedAt
            });
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            _logger.LogError(ex, "Failed to register quick expense");
            return StatusCode(500, new
            {
                success = false,
                errorCode = "ERR_QUICK_EXPENSE_FAILED",
                message = "تعذر تسجيل المصروف وخصمه من الخزينة."
            });
        }
    }

    /// <summary>
    /// GET /api/finance/expenses/categories
    /// Standard expense categories.
    /// </summary>
    [HttpGet("expenses/categories")]
    public ActionResult GetExpenseCategories()
    {
        var categories = new[]
        {
            new { id = "HOSPITALITY", nameAr = "نثريات وضيافة", nameEn = "Hospitality & Incidentals" },
            new { id = "TRANSPORT", nameAr = "أجور نقل وتوصيل", nameEn = "Transport & Delivery" },
            new { id = "MAINTENANCE", nameAr = "صيانة ولوازم تشغيلية", nameEn = "Maintenance & Supplies" },
            new { id = "ADVANCES", nameAr = "سلف ومسحوبات", nameEn = "Advances & Withdrawals" },
            new { id = "OTHER", nameAr = "أخرى", nameEn = "Other" }
        };
        return Ok(categories);
    }

    /// <summary>
    /// GET /api/finance/treasury-accounts
    /// Lists active Treasury Safes and Bank Accounts for direct routing on Standard Sales Invoices.
    /// </summary>
    [HttpGet("treasury-accounts")]
    [HasPermission(Permissions.Treasury.AccountsView)]
    public async Task<ActionResult<IEnumerable<object>>> GetTreasuryAccounts([FromQuery] Guid? branchId = null)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false, allowAllBranchesMode: false);
        if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        var effBranch = branchAccess.EffectiveBranchId.Value;
        var boxes = await _context.CashBoxes
            .AsNoTracking()
            .Where(cb => cb.IsActive && cb.TenantId == branchAccess.TenantId && cb.BranchId == effBranch)
            .OrderBy(cb => cb.Code)
            .Select(cb => new
            {
                cb.Id,
                cb.BranchId,
                cb.Code,
                cb.Name,
                cb.AccountType,
                cb.Currency,
                cb.CurrentBalance
            })
            .ToListAsync();

        return Ok(boxes);
    }

    /// <summary>
    /// GET /api/finance/treasury-transactions
    /// Lists recent treasury cashbox inflows, outflows, supplier settlements, purchase deductions, and refunds.
    /// </summary>
    [HttpGet("treasury-transactions")]
    [HasPermission(Permissions.Treasury.AccountsView)]
    public async Task<ActionResult<IEnumerable<object>>> GetTreasuryTransactions([FromQuery] Guid? branchId = null)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false, allowAllBranchesMode: false);
        if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        var effBranch = branchAccess.EffectiveBranchId.Value;
        var txs = await _context.TreasuryTransactions
            .AsNoTracking()
            .Where(tt => tt.TenantId == branchAccess.TenantId &&
                         (tt.BranchId == effBranch ||
                          (tt.BranchId == null && tt.CashBox != null && tt.CashBox.BranchId == effBranch)))
            .Include(tt => tt.CashBox)
            .Include(tt => tt.Supplier)
            .OrderByDescending(tt => tt.CreatedAt)
            .Take(200)
            .Select(tt => new
            {
                tt.Id,
                tt.BranchId,
                tt.CashBoxId,
                CashBoxName = tt.CashBox != null ? tt.CashBox.Name : string.Empty,
                CashBoxCode = tt.CashBox != null ? tt.CashBox.Code : string.Empty,
                AccountType = tt.CashBox != null ? tt.CashBox.AccountType : "Cashbox",
                Currency = tt.CashBox != null ? tt.CashBox.Currency : "IQD",
                tt.ExpenseVoucherId,
                tt.PurchaseBillId,
                tt.SupplierId,
                SupplierName = tt.Supplier != null ? tt.Supplier.CompanyName : null,
                tt.PartyName,
                tt.TransactionType,
                tt.Amount,
                tt.BalanceAfter,
                tt.ReferenceNumber,
                tt.TransferGroupId,
                tt.VoucherDate,
                tt.Notes,
                tt.CreatedBy,
                tt.CreatedAt
            })
            .ToListAsync();

        return Ok(txs);
    }

    /// <summary>
    /// GET /api/finance/kpis
    /// Computes true financial KPIs factoring Operational Expenses into Net Profit.
    /// Net Profit = Gross Profit (Total Sales Revenue - COGS) - Operational Expenses.
    /// </summary>
    [HttpGet("kpis")]
    [HasPermission(Permissions.Reports.FinancialReports)]
    public async Task<ActionResult<ApiResponse<object>>> GetFinancialKpis(
        [FromQuery] DateTime? fromDate,
        [FromQuery] DateTime? toDate,
        [FromQuery] Guid? branchId = null)
    {
        if (_profitabilityEngine != null)
        {
            var unified = await _profitabilityEngine.GetProfitabilityReportAsync(fromDate, toDate, branchId);
            if (!unified.Success || unified.Data == null)
            {
                return StatusCode(
                    unified.ErrorCode == "ERR_BRANCH_ACCESS_DENIED" ? StatusCodes.Status403Forbidden : StatusCodes.Status400BadRequest,
                    ApiResponse<object>.Fail(unified.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", unified.Domain ?? "BRANCH"));
            }

            var d = unified.Data;
            return Ok(ApiResponse<object>.Ok(new
            {
                totalRevenue = d.NetSalesExclTax,
                grossSales = d.GrossSales,
                totalCogs = d.TotalCogs,
                grossProfit = d.GrossProfit,
                totalOperationalExpenses = d.TotalOperatingExpenses,
                fixedExpenses = d.FixedExpenses,
                variableExpenses = d.VariableExpenses,
                marketingExpenses = d.MarketingExpenses,
                hiddenLossExpenses = d.HiddenLossExpenses,
                totalUnlinkedLosses = d.TotalUnlinkedLosses,
                approvedVouchersAmount = d.TotalOperatingExpenses - d.QuickCashExpenses,
                quickExpensesAmount = d.QuickCashExpenses,
                netProfit = d.TrueNetProfit,
                profitMargin = d.NetProfitMarginPercent,
                dailyBurnRate = d.DailyBurnRate,
                monthlyBurnRate = d.MonthlyBurnRate,
                breakEvenRevenueTarget = d.BreakEvenRevenueTarget,
                totalTreasuryLiquidity = d.TotalTreasuryLiquidity,
                periodStart = d.PeriodStartUtc,
                periodEnd = d.PeriodEndUtc
            }));
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, ApiResponse<object>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH"));
        }

        var start = fromDate?.ToUniversalTime() ?? new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = toDate?.ToUniversalTime() ?? DateTime.UtcNow;

        // 1. Sales Revenue
        var invQuery = _context.SalesInvoices
            .Include(i => i.Items)
                .ThenInclude(it => it.Product)
                .ThenInclude(p => p!.BundleComponents)
                .ThenInclude(bc => bc.ComponentProduct)
            .Where(i => i.CreatedAt >= start && i.CreatedAt <= end && i.PaymentStatus == "PAID");

        if (branchAccess.EffectiveBranchId.HasValue)
        {
            var eff = branchAccess.EffectiveBranchId.Value;
            invQuery = invQuery.Where(i => i.BranchId == eff);
        }
        else if (!branchAccess.AllBranchesAllowed)
        {
            var allowed = branchAccess.AllowedBranchIds;
            invQuery = invQuery.Where(i => i.BranchId.HasValue && allowed.Contains(i.BranchId.Value));
        }

        var invoices = await invQuery.ToListAsync();

        var totalRevenue = invoices.Sum(i => i.TotalAmount);
        
        // 2. Cost of Goods Sold (COGS) - bundles sum their component costs dynamically
        decimal totalCogs = 0;
        foreach (var inv in invoices)
        {
            foreach (var item in inv.Items)
            {
                decimal unitCost;
                if (item.Product != null && item.Product.IsBundle && item.Product.BundleComponents.Count > 0)
                {
                    unitCost = item.Product.BundleComponents.Sum(bc => (bc.ComponentProduct?.CostPrice ?? 0m) * bc.Quantity);
                }
                else
                {
                    unitCost = item.Product?.CostPrice ?? 0m;
                }
                totalCogs += unitCost * item.Quantity;
            }
        }

        // 3. Gross Profit
        var grossProfit = totalRevenue - totalCogs;

        // 4. Operational Expenses (Vouchers Approved + Quick Cash Expenses)
        var vouchersQuery = _context.ExpenseVouchers
            .Where(ev => ev.Status == "APPROVED" && ev.VoucherDate >= start && ev.VoucherDate <= end);
        var quickQuery = _context.CashExpenses
            .Where(ce => ce.CreatedAt >= start && ce.CreatedAt <= end);
        var boxQuery = _context.CashBoxes
            .Where(cb => cb.IsActive);

        if (branchAccess.EffectiveBranchId.HasValue)
        {
            var eff = branchAccess.EffectiveBranchId.Value;
            var branchBoxIds = await _context.CashBoxes
                .AsNoTracking()
                .Where(cb => cb.BranchId == eff)
                .Select(cb => cb.Id)
                .ToListAsync();

            vouchersQuery = vouchersQuery.Where(ev => ev.BranchId == eff || (ev.BranchId == null && ev.CashBoxId.HasValue && branchBoxIds.Contains(ev.CashBoxId.Value)));
            quickQuery = quickQuery.Where(ce => ce.CashBoxId.HasValue && branchBoxIds.Contains(ce.CashBoxId.Value));
            boxQuery = boxQuery.Where(cb => cb.BranchId == eff);
        }
        else if (!branchAccess.AllBranchesAllowed)
        {
            var allowed = branchAccess.AllowedBranchIds;
            var allowedBoxIds = await _context.CashBoxes
                .AsNoTracking()
                .Where(cb => cb.BranchId.HasValue && allowed.Contains(cb.BranchId.Value))
                .Select(cb => cb.Id)
                .ToListAsync();

            vouchersQuery = vouchersQuery.Where(ev => (ev.BranchId.HasValue && allowed.Contains(ev.BranchId.Value)) || (ev.BranchId == null && ev.CashBoxId.HasValue && allowedBoxIds.Contains(ev.CashBoxId.Value)));
            quickQuery = quickQuery.Where(ce => ce.CashBoxId.HasValue && allowedBoxIds.Contains(ce.CashBoxId.Value));
            boxQuery = boxQuery.Where(cb => cb.BranchId.HasValue && allowed.Contains(cb.BranchId.Value));
        }

        var approvedVouchersAmount = await vouchersQuery.SumAsync(ev => ev.BaseCurrencyAmount);
        var quickExpensesAmount = await quickQuery.SumAsync(ce => ce.Amount);

        var totalOperationalExpenses = approvedVouchersAmount + quickExpensesAmount;

        // 5. True Net Profit
        var netProfit = grossProfit - totalOperationalExpenses;
        var profitMargin = totalRevenue > 0 ? Math.Round((netProfit / totalRevenue) * 100.0m, 2) : 0.0m;

        // 6. Treasury Safes & Bank Balances
        var totalTreasuryLiquidity = await boxQuery.SumAsync(cb => cb.CurrentBalance);

        var kpiResult = new
        {
            totalRevenue,
            totalCogs,
            grossProfit,
            totalOperationalExpenses,
            approvedVouchersAmount,
            quickExpensesAmount,
            netProfit,
            profitMargin,
            totalTreasuryLiquidity,
            periodStart = start,
            periodEnd = end
        };

        return Ok(ApiResponse<object>.Ok(kpiResult));
    }
}

