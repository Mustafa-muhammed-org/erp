using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/dashboard")]
[Route("api/v1/dashboard")]
public class DashboardController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly IPartnersService _partnersService;
    private readonly IRecurringExpenseService _recurringExpenseService;
    private readonly IBranchContextService _branchContext;
    private readonly ILogger<DashboardController> _logger;

    public DashboardController(
        AppDbContext context,
        IPartnersService partnersService,
        IRecurringExpenseService recurringExpenseService,
        IBranchContextService branchContext,
        ILogger<DashboardController> logger)
    {
        _context = context;
        _partnersService = partnersService;
        _recurringExpenseService = recurringExpenseService;
        _branchContext = branchContext;
        _logger = logger;
    }

    [HttpGet("summary")]
    public async Task<ActionResult<ApiResponse<DashboardSummaryDto>>> GetSummary(
        [FromQuery] string? period = "today",
        [FromQuery] Guid? warehouseId = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null,
        CancellationToken ct = default)
    {
        if (User.IsInRole(nameof(UserRole.Driver)))
        {
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<DashboardSummaryDto>.Fail("ERR_FORBIDDEN", "DELIVERY"));
        }

        try
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false, ct, allowAllBranchesMode: true);
            if (!branchAccess.Success)
            {
                return StatusCode(branchAccess.HttpStatusCode, ApiResponse<DashboardSummaryDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH"));
            }

            var canViewProfitsOrPartners = HasProfitOrPartnerPermission();
            PartnersSummaryResponseDto? partnersSummary = null;

            decimal totalRevenue;
            decimal totalExpenses;
            decimal netProfit;

            var (normPeriod, periodStart, periodEndExclusive) =
                PartnersService.ResolveBaghdadPeriodBounds(period, fromDate, toDate);

            var invQuery = _context.SalesInvoices
                .AsNoTracking()
                .Where(i => i.PaymentStatus == "PAID" && i.CreatedAt >= periodStart && i.CreatedAt < periodEndExclusive);
            if (warehouseId.HasValue && warehouseId.Value != Guid.Empty)
            {
                invQuery = invQuery.Where(i => i.WarehouseId == warehouseId.Value);
            }
            if (branchAccess.EffectiveBranchId.HasValue)
            {
                var filterBranchId = branchAccess.EffectiveBranchId.Value;
                invQuery = invQuery.Where(i => i.BranchId == filterBranchId);
            }
            else if (!branchAccess.AllBranchesAllowed)
            {
                var allowedIds = branchAccess.AllowedBranchIds;
                invQuery = invQuery.Where(i => i.BranchId.HasValue && allowedIds.Contains(i.BranchId.Value));
            }
            var invoicesCount = await invQuery.CountAsync(ct);

            IReadOnlyList<Guid>? allowedBranchFilter = branchAccess.AllBranchesAllowed ? null : branchAccess.AllowedBranchIds;
            if (canViewProfitsOrPartners)
            {
                partnersSummary = await _partnersService.GetSummaryAsync(
                    normPeriod,
                    ct,
                    warehouseId,
                    fromDate,
                    toDate,
                    branchAccess.EffectiveBranchId,
                    allowedBranchFilter);
                totalRevenue = partnersSummary.TotalRevenue;
                totalExpenses = partnersSummary.TotalExpenses;
                netProfit = partnersSummary.TotalNetProfit;
            }
            else
            {
                // Standard cashiers receive non-sensitive counts/totals only; profit & partnersSummary are strictly null
                totalRevenue = await invQuery.SumAsync(i => (decimal?)i.TotalAmount, ct) ?? 0m;
                totalExpenses = 0m;
                netProfit = 0m;
                partnersSummary = null;
            }

            // Live Treasury Liquidity (Cashboxes vs Bank/Digital accounts)
            decimal treasuryCashBalance = 0m;
            decimal treasuryBankBalance = 0m;
            try
            {
                var boxQuery = _context.CashBoxes
                    .AsNoTracking()
                    .Where(cb => cb.IsActive);

                if (branchAccess.EffectiveBranchId.HasValue)
                {
                    var filterBranchId = branchAccess.EffectiveBranchId.Value;
                    boxQuery = boxQuery.Where(cb => cb.BranchId == filterBranchId);
                }
                else if (!branchAccess.AllBranchesAllowed)
                {
                    var allowedIds = branchAccess.AllowedBranchIds;
                    boxQuery = boxQuery.Where(cb => cb.BranchId.HasValue && allowedIds.Contains(cb.BranchId.Value));
                }

                var activeBoxes = await boxQuery
                    .Select(cb => new { cb.AccountType, cb.CurrentBalance })
                    .ToListAsync(ct);

                foreach (var cb in activeBoxes)
                {
                    var type = (cb.AccountType ?? "Cashbox").Trim();
                    if (string.Equals(type, "BankAccount", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(type, "DigitalWallet", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(type, "BANK", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(type, "WALLET", StringComparison.OrdinalIgnoreCase))
                    {
                        treasuryBankBalance += cb.CurrentBalance;
                    }
                    else
                    {
                        treasuryCashBalance += cb.CurrentBalance;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Dashboard summary treasury query warning.");
            }

            // Inventory Valuation & Low Stock Alert Count
            decimal inventoryValuation = 0m;
            int lowStockCount = 0;
            try
            {
                HashSet<Guid>? branchWarehouseIds = null;
                if (!warehouseId.HasValue || warehouseId.Value == Guid.Empty)
                {
                    if (branchAccess.EffectiveBranchId.HasValue)
                    {
                        var scope = await _branchContext.ResolveAccessibleWarehousesAsync(
                            branchAccess.TenantId,
                            branchAccess.EffectiveBranchId.Value,
                            ct);
                        branchWarehouseIds = scope.AccessibleWarehouseIds;
                    }
                    else if (!branchAccess.AllBranchesAllowed)
                    {
                        branchWarehouseIds = new HashSet<Guid>();
                    }
                }

                var physicalProducts = await _context.Products
                    .AsNoTracking()
                    .Include(p => p.WarehouseStocks)
                    .Where(p => p.IsActive && !p.IsBundle)
                    .ToListAsync(ct);

                foreach (var p in physicalProducts)
                {
                    var qty = warehouseId.HasValue && warehouseId.Value != Guid.Empty
                        ? p.WarehouseStocks.Where(ws => ws.WarehouseId == warehouseId.Value).Sum(ws => Math.Max(0, ws.Quantity))
                        : branchWarehouseIds != null
                        ? p.WarehouseStocks.Where(ws => branchWarehouseIds.Contains(ws.WarehouseId)).Sum(ws => Math.Max(0, ws.Quantity))
                        : p.WarehouseStocks.Sum(ws => Math.Max(0, ws.Quantity));

                    if (qty <= p.MinStockLevel)
                    {
                        lowStockCount++;
                    }
                    if (canViewProfitsOrPartners)
                    {
                        inventoryValuation += p.CostPrice * qty;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Dashboard summary inventory query warning.");
            }

            // Customer Receivables & Overdue Installments Summary
            decimal receivablesTotalBalance = 0m;
            int receivablesCustomersCount = 0;
            int overdueInstallmentsCount = 0;
            decimal overdueInstallmentsAmount = 0m;
            decimal totalInstallmentsRemaining = 0m;
            try
            {
                var creditCustomers = await _context.Customers
                    .AsNoTracking()
                    .Where(c => !c.IsDefaultCashCustomer && c.CurrentBalance > 0m)
                    .Select(c => c.CurrentBalance)
                    .ToListAsync(ct);

                receivablesCustomersCount = creditCustomers.Count;
                receivablesTotalBalance = creditCustomers.Sum();

                var nowUtc = DateTime.UtcNow;
                var overdueSchedules = await _context.InstallmentScheduleItems
                    .AsNoTracking()
                    .Where(s => s.DueDate < nowUtc && s.Status != InstallmentScheduleStatus.Paid)
                    .Select(s => new { s.Amount, s.PaidAmount })
                    .ToListAsync(ct);

                overdueInstallmentsCount = overdueSchedules.Count;
                overdueInstallmentsAmount = overdueSchedules.Sum(s => Math.Max(0m, s.Amount - s.PaidAmount));

                totalInstallmentsRemaining = await _context.InstallmentContracts
                    .AsNoTracking()
                    .Where(c => c.Status == InstallmentContractStatus.Active)
                    .SumAsync(c => (decimal?)c.RemainingAmount, ct) ?? 0m;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Dashboard summary receivables/installments query warning.");
            }

            var dueRecurringExpenses = canViewProfitsOrPartners
                ? await _recurringExpenseService.GetDueForDashboardAsync(ct)
                : new List<RecurringExpenseDto>();

            return Ok(ApiResponse<DashboardSummaryDto>.Ok(new DashboardSummaryDto
            {
                Period = normPeriod,
                CanViewProfits = canViewProfitsOrPartners,
                TotalRevenue = Math.Round(totalRevenue, 4),
                TotalExpenses = Math.Round(totalExpenses, 4),
                NetProfit = Math.Round(netProfit, 4),
                InvoicesCount = invoicesCount,
                TreasuryCashBalance = Math.Round(treasuryCashBalance, 4),
                TreasuryBankBalance = Math.Round(treasuryBankBalance, 4),
                TreasuryTotalBalance = Math.Round(treasuryCashBalance + treasuryBankBalance, 4),
                InventoryValuation = Math.Round(inventoryValuation, 4),
                LowStockCount = lowStockCount,
                ReceivablesTotalBalance = Math.Round(receivablesTotalBalance, 4),
                ReceivablesCustomersCount = receivablesCustomersCount,
                OverdueInstallmentsCount = overdueInstallmentsCount,
                OverdueInstallmentsAmount = Math.Round(overdueInstallmentsAmount, 4),
                TotalInstallmentsRemaining = Math.Round(totalInstallmentsRemaining, 4),
                PartnersSummary = partnersSummary,
                DueRecurringExpensesCount = dueRecurringExpenses.Count,
                DueRecurringExpenses = dueRecurringExpenses
            }));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error computing dashboard summary");
            return StatusCode(500, ApiResponse<DashboardSummaryDto>.Fail("ERR_DASHBOARD_SUMMARY_FAILED", "DASHBOARD"));
        }
    }

    [HttpGet("branches-comparison")]
    public async Task<ActionResult<ApiResponse<BranchesComparisonResponseDto>>> GetBranchesComparison(
        [FromQuery] string? period = "month",
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null,
        CancellationToken ct = default)
    {
        if (User.IsInRole(nameof(UserRole.Driver)))
        {
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<BranchesComparisonResponseDto>.Fail("ERR_FORBIDDEN", "DELIVERY"));
        }

        try
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(
                requestedBranchId: null,
                requireSingleBranch: false,
                ct: ct,
                allowAllBranchesMode: true);
            if (!branchAccess.Success)
            {
                return StatusCode(branchAccess.HttpStatusCode, ApiResponse<BranchesComparisonResponseDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH"));
            }

            var canViewProfits = HasProfitOrPartnerPermission();
            var (normPeriod, periodStart, periodEndExclusive) =
                PartnersService.ResolveBaghdadPeriodBounds(period, fromDate, toDate);

            var branchQuery = _context.Branches
                .AsNoTracking()
                .Where(b => b.IsActive);

            if (!branchAccess.AllBranchesAllowed)
            {
                var allowedIds = branchAccess.AllowedBranchIds;
                branchQuery = branchQuery.Where(b => allowedIds.Contains(b.Id));
            }

            var branches = await branchQuery
                .OrderByDescending(b => b.IsMainBranch)
                .ThenBy(b => b.Code)
                .ToListAsync(ct);

            var branchIds = branches.Select(b => b.Id).ToList();

            var invoiceAgg = await _context.SalesInvoices
                .AsNoTracking()
                .Where(i => i.PaymentStatus == "PAID"
                            && i.BranchId.HasValue && branchIds.Contains(i.BranchId.Value)
                            && i.CreatedAt >= periodStart && i.CreatedAt < periodEndExclusive)
                .GroupBy(i => i.BranchId!.Value)
                .Select(g => new
                {
                    BranchId = g.Key,
                    Count = g.Count(),
                    Revenue = g.Sum(x => x.TotalAmount),
                    Profit = g.Sum(x => x.RealizedProfit)
                })
                .ToDictionaryAsync(x => x.BranchId, ct);

            var cashBoxes = await _context.CashBoxes
                .AsNoTracking()
                .Where(cb => cb.IsActive && cb.BranchId.HasValue && branchIds.Contains(cb.BranchId.Value))
                .Select(cb => new { cb.BranchId, cb.AccountType, cb.CurrentBalance })
                .ToListAsync(ct);

            var openShiftsByBranch = await _context.CashierShifts
                .AsNoTracking()
                .Where(s => s.BranchId.HasValue
                            && branchIds.Contains(s.BranchId.Value)
                            && (s.Status == CashierShiftStatuses.Active || s.Status == "OPEN" || s.Status == "Active"))
                .GroupBy(s => s.BranchId!.Value)
                .Select(g => new { BranchId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.BranchId, x => x.Count, ct);

            var internalWarehouses = await _context.Warehouses
                .AsNoTracking()
                .Where(w => w.IsActive &&
                            ((w.OwnerBranchId.HasValue && branchIds.Contains(w.OwnerBranchId.Value)) ||
                             (w.BranchId.HasValue && branchIds.Contains(w.BranchId.Value))))
                .Select(w => new { w.Id, BranchId = w.OwnerBranchId ?? w.BranchId ?? Guid.Empty })
                .ToListAsync(ct);

            var linkedWarehouseRows = await _context.BranchWarehouseLinks
                .AsNoTracking()
                .Where(l => branchIds.Contains(l.BranchId) && l.Warehouse != null && l.Warehouse.IsActive)
                .Select(l => new { l.BranchId, l.WarehouseId })
                .ToListAsync(ct);

            var warehousesByBranch = branchIds.ToDictionary(
                bid => bid,
                bid => internalWarehouses.Where(w => w.BranchId == bid).Select(w => w.Id)
                    .Concat(linkedWarehouseRows.Where(l => l.BranchId == bid).Select(l => l.WarehouseId))
                    .Distinct()
                    .Count());

            var rows = new List<BranchComparisonRowDto>();
            foreach (var b in branches)
            {
                invoiceAgg.TryGetValue(b.Id, out var inv);
                var bBoxes = cashBoxes.Where(cb => cb.BranchId == b.Id).ToList();
                decimal bCash = 0m;
                decimal bBank = 0m;
                foreach (var cb in bBoxes)
                {
                    var t = (cb.AccountType ?? "Cashbox").Trim();
                    if (string.Equals(t, "BankAccount", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(t, "DigitalWallet", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(t, "BANK", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(t, "WALLET", StringComparison.OrdinalIgnoreCase))
                    {
                        bBank += cb.CurrentBalance;
                    }
                    else
                    {
                        bCash += cb.CurrentBalance;
                    }
                }

                rows.Add(new BranchComparisonRowDto
                {
                    BranchId = b.Id,
                    Code = b.Code,
                    Name = b.Name,
                    City = b.City,
                    IsMainBranch = b.IsMainBranch,
                    InvoicesCount = inv?.Count ?? 0,
                    TotalRevenue = Math.Round(inv?.Revenue ?? 0m, 4),
                    NetProfit = canViewProfits ? Math.Round(inv?.Profit ?? 0m, 4) : 0m,
                    TreasuryCashBalance = Math.Round(bCash, 4),
                    TreasuryBankBalance = Math.Round(bBank, 4),
                    TreasuryTotalBalance = Math.Round(bCash + bBank, 4),
                    OpenShiftsCount = openShiftsByBranch.GetValueOrDefault(b.Id, 0),
                    WarehousesCount = warehousesByBranch.GetValueOrDefault(b.Id, 0)
                });
            }

            return Ok(ApiResponse<BranchesComparisonResponseDto>.Ok(new BranchesComparisonResponseDto
            {
                Period = normPeriod,
                CanViewProfits = canViewProfits,
                ConsolidatedRevenue = Math.Round(rows.Sum(r => r.TotalRevenue), 4),
                ConsolidatedNetProfit = canViewProfits ? Math.Round(rows.Sum(r => r.NetProfit), 4) : 0m,
                ConsolidatedInvoicesCount = rows.Sum(r => r.InvoicesCount),
                ConsolidatedTreasuryBalance = Math.Round(rows.Sum(r => r.TreasuryTotalBalance), 4),
                Branches = rows
            }));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error computing branch comparison");
            return StatusCode(500, ApiResponse<BranchesComparisonResponseDto>.Fail("ERR_BRANCH_COMPARISON_FAILED", "DASHBOARD"));
        }
    }

    private bool HasProfitOrPartnerPermission()
    {
        var role = User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value;
        if (string.Equals(role, "SuperAdmin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(role, "PlatformSuperAdmin", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(role, "Cashier", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(role, "Storekeeper", StringComparison.OrdinalIgnoreCase))
        {
            // Unless explicitly granted ManagePartners / ViewProfits claims
        }

        var perms = User.FindAll("permissions")
            .Select(c => c.Value)
            .Concat(User.FindAll("permission").Select(c => c.Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return perms.Contains(Permissions.Treasury.PartnersManage)
               || perms.Contains("finance.partners.manage")
               || perms.Contains("ViewProfits")
               || perms.Contains("ManagePartners")
               || perms.Contains(Permissions.Reports.FinancialReports)
               || perms.Contains(Permissions.Reports.ExecutiveView)
               || perms.Contains(Permissions.Inventory.CostPriceView)
               || perms.Contains("*")
               || perms.Contains("all");
    }
}
