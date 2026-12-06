using System.Globalization;
using System.Text.Json;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using StackExchange.Redis;

namespace ERP.Warehouse.Api.Services;

public interface IRepairService
{
    Task<ApiResponse<RepairTicketListResponse>> GetTicketsAsync(
        string? status = null,
        Guid? branchId = null,
        string? search = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default);

    Task<ApiResponse<RepairTicketDto>> GetTicketByIdAsync(Guid id, CancellationToken ct = default);

    Task<ApiResponse<RepairWorkshopSummaryDto>> GetSummaryAsync(
        Guid? branchId = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        CancellationToken ct = default);

    Task<ApiResponse<RepairTicketDto>> CreateTicketAsync(
        CreateRepairTicketRequest request,
        string createdBy,
        CancellationToken ct = default);

    Task<ApiResponse<RepairTicketDto>> UpdateTicketAsync(
        Guid id,
        UpdateRepairTicketRequest request,
        string updatedBy,
        CancellationToken ct = default);

    Task<ApiResponse<RepairTicketDto>> UpdateStatusAsync(
        Guid id,
        UpdateRepairStatusRequest request,
        string updatedBy,
        CancellationToken ct = default);

    Task<ApiResponse<RepairTicketDto>> AddPartAsync(
        Guid id,
        AddRepairPartRequest request,
        string actor,
        CancellationToken ct = default);

    Task<ApiResponse<RepairTicketDto>> ReversePartAsync(
        Guid id,
        Guid partId,
        ReverseRepairPartRequest request,
        string actor,
        CancellationToken ct = default);

    Task<ApiResponse<RepairTicketDto>> DeliverAndPayAsync(
        Guid id,
        DeliverRepairTicketRequest request,
        string actor,
        CancellationToken ct = default);

    Task<ApiResponse<RepairTicketDto>> CancelTicketAsync(
        Guid id,
        CancelRepairTicketRequest request,
        string actor,
        CancellationToken ct = default);
}

public sealed class RepairService : IRepairService
{
    private const string Domain = "REPAIRS";
    private static readonly TimeSpan RedisLockExpiry = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan SummaryCacheTtl = TimeSpan.FromMinutes(3);

    private static readonly IReadOnlyDictionary<string, HashSet<string>> AllowedStatusTransitions =
        new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
        {
            [RepairTicketStatuses.Received] = new(StringComparer.Ordinal)
            {
                RepairTicketStatuses.InProgress,
                RepairTicketStatuses.AwaitingApproval,
                RepairTicketStatuses.ReadyForPickup
            },
            [RepairTicketStatuses.InProgress] = new(StringComparer.Ordinal)
            {
                RepairTicketStatuses.AwaitingApproval,
                RepairTicketStatuses.ReadyForPickup
            },
            [RepairTicketStatuses.AwaitingApproval] = new(StringComparer.Ordinal)
            {
                RepairTicketStatuses.InProgress,
                RepairTicketStatuses.ReadyForPickup
            },
            [RepairTicketStatuses.ReadyForPickup] = new(StringComparer.Ordinal)
            {
                RepairTicketStatuses.InProgress,
                RepairTicketStatuses.AwaitingApproval
            }
        };

    private readonly AppDbContext _context;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IBranchContextService _branchContext;
    private readonly IPaymentAccountResolver _paymentAccountResolver;
    private readonly IAuditLogService? _auditLogService;
    private readonly IProfitabilityCacheInvalidator? _profitabilityCache;
    private readonly IConnectionMultiplexer? _redis;
    private readonly ILogger<RepairService> _logger;

    public RepairService(
        AppDbContext context,
        ITenantSequenceGenerator sequenceGenerator,
        IBranchContextService branchContext,
        IPaymentAccountResolver paymentAccountResolver,
        ILogger<RepairService> logger,
        IAuditLogService? auditLogService = null,
        IProfitabilityCacheInvalidator? profitabilityCache = null,
        IConnectionMultiplexer? redis = null)
    {
        _context = context;
        _sequenceGenerator = sequenceGenerator;
        _branchContext = branchContext;
        _paymentAccountResolver = paymentAccountResolver;
        _logger = logger;
        _auditLogService = auditLogService;
        _profitabilityCache = profitabilityCache;
        _redis = redis;
    }

    public static bool IsValidStatusTransition(string currentStatus, string targetStatus)
    {
        if (string.Equals(currentStatus, targetStatus, StringComparison.Ordinal))
        {
            return true;
        }
        return AllowedStatusTransitions.TryGetValue(currentStatus, out var next) && next.Contains(targetStatus);
    }

    public static (decimal PartsCost, decimal PartsCharge, decimal TotalAmount, string? ErrorCode) ComputeTicketTotals(
        IEnumerable<(string Status, decimal LineCostTotal, decimal LinePriceTotal)> parts,
        decimal laborFee,
        decimal discountAmount)
    {
        if (laborFee < 0m || discountAmount < 0m)
        {
            return (0m, 0m, 0m, "ERR_REPAIR_INVALID_AMOUNT");
        }

        decimal partsCost = 0m;
        decimal partsCharge = 0m;
        foreach (var part in parts)
        {
            if (part.Status == RepairPartStatuses.Posted)
            {
                partsCost += part.LineCostTotal;
                partsCharge += part.LinePriceTotal;
            }
        }

        partsCost = RoundMoney(partsCost);
        partsCharge = RoundMoney(partsCharge);
        var subtotal = RoundMoney(partsCharge + laborFee);
        if (discountAmount > subtotal)
        {
            return (partsCost, partsCharge, subtotal, "ERR_REPAIR_DISCOUNT_EXCEEDS_TOTAL");
        }

        var total = RoundMoney(subtotal - discountAmount);
        return (partsCost, partsCharge, total, null);
    }

    public async Task<ApiResponse<RepairTicketListResponse>> GetTicketsAsync(
        string? status = null,
        Guid? branchId = null,
        string? search = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<RepairTicketListResponse>.Fail("ERR_TENANT_REQUIRED", Domain);
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return ApiResponse<RepairTicketListResponse>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH");
        }

        page = Math.Clamp(page, 1, 10000);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _context.RepairTickets
            .Include(t => t.Branch)
            .Include(t => t.CashBox)
            .Include(t => t.Parts).ThenInclude(p => p.Product)
            .Include(t => t.Parts).ThenInclude(p => p.Warehouse)
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId.Value);

        if (branchAccess.EffectiveBranchId.HasValue)
        {
            query = query.Where(t => t.BranchId == branchAccess.EffectiveBranchId.Value);
        }
        else if (branchAccess.AllowedBranchIds != null)
        {
            query = query.Where(t => branchAccess.AllowedBranchIds.Contains(t.BranchId));
        }

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var normStatus = RepairTicketStatuses.Normalize(status);
            if (normStatus == null)
            {
                return ApiResponse<RepairTicketListResponse>.Fail("ERR_REPAIR_INVALID_STATUS", Domain);
            }
            query = query.Where(t => t.Status == normStatus);
        }

        if (fromDate.HasValue)
        {
            var f = NormalizeUtc(fromDate.Value);
            query = query.Where(t => t.ReceivedAtUtc >= f);
        }

        if (toDate.HasValue)
        {
            var t = NormalizeUtc(toDate.Value);
            query = query.Where(tkt => tkt.ReceivedAtUtc <= t);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(t =>
                t.TicketNumber.ToLower().Contains(term) ||
                t.CustomerName.ToLower().Contains(term) ||
                (t.CustomerPhone != null && t.CustomerPhone.ToLower().Contains(term)) ||
                t.DeviceName.ToLower().Contains(term) ||
                (t.SerialNumber != null && t.SerialNumber.ToLower().Contains(term)));
        }

        var totalCount = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(t => t.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return ApiResponse<RepairTicketListResponse>.Ok(new RepairTicketListResponse(
            items.Select(MapDto).ToList(),
            totalCount,
            page,
            pageSize));
    }

    public async Task<ApiResponse<RepairTicketDto>> GetTicketByIdAsync(Guid id, CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_TENANT_REQUIRED", Domain);
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return ApiResponse<RepairTicketDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH");
        }

        var ticket = await LoadTicketGraphAsync(tenantId.Value, id, asNoTracking: true, ct);
        if (ticket == null || !IsTicketInAllowedBranches(ticket, branchAccess))
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_NOT_FOUND", Domain);
        }

        return ApiResponse<RepairTicketDto>.Ok(MapDto(ticket));
    }

    public async Task<ApiResponse<RepairWorkshopSummaryDto>> GetSummaryAsync(
        Guid? branchId = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<RepairWorkshopSummaryDto>.Fail("ERR_TENANT_REQUIRED", Domain);
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return ApiResponse<RepairWorkshopSummaryDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH");
        }

        var fromUtc = fromDate.HasValue ? NormalizeUtc(fromDate.Value) : DateTime.UtcNow.AddDays(-30);
        var toUtc = toDate.HasValue ? NormalizeUtc(toDate.Value) : DateTime.UtcNow.AddDays(1);

        var cacheKey = await BuildTenantSummaryCacheKeyAsync(
            tenantId.Value,
            branchAccess.EffectiveBranchId,
            branchAccess.AllowedBranchIds,
            fromUtc,
            toUtc);

        if (cacheKey != null)
        {
            var cached = await TryGetCachedAsync<RepairWorkshopSummaryDto>(cacheKey);
            if (cached != null)
            {
                return ApiResponse<RepairWorkshopSummaryDto>.Ok(cached);
            }
        }

        var query = _context.RepairTickets
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId.Value);

        if (branchAccess.EffectiveBranchId.HasValue)
        {
            query = query.Where(t => t.BranchId == branchAccess.EffectiveBranchId.Value);
        }
        else if (branchAccess.AllowedBranchIds != null)
        {
            query = query.Where(t => branchAccess.AllowedBranchIds.Contains(t.BranchId));
        }

        var statusCounts = await query
            .GroupBy(t => t.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        int CountFor(string s) => statusCounts.FirstOrDefault(x => x.Status == s)?.Count ?? 0;

        var receivedCount = CountFor(RepairTicketStatuses.Received);
        var inProgressCount = CountFor(RepairTicketStatuses.InProgress);
        var awaitingApprovalCount = CountFor(RepairTicketStatuses.AwaitingApproval);
        var readyCount = CountFor(RepairTicketStatuses.ReadyForPickup);
        var deliveredCount = CountFor(RepairTicketStatuses.Delivered);
        var cancelledCount = CountFor(RepairTicketStatuses.Cancelled);

        var periodMetrics = await query
            .Where(t => t.Status == RepairTicketStatuses.Delivered
                        && t.DeliveredAtUtc.HasValue
                        && t.DeliveredAtUtc.Value >= fromUtc
                        && t.DeliveredAtUtc.Value <= toUtc)
            .Select(t => new { t.TotalAmount, t.PartsTotalCost, t.LaborFee })
            .ToListAsync(ct);

        var totalRev = RoundMoney(periodMetrics.Sum(m => m.TotalAmount));
        var totalPartsCost = RoundMoney(periodMetrics.Sum(m => m.PartsTotalCost));
        var totalLabor = RoundMoney(periodMetrics.Sum(m => m.LaborFee));
        var netMargin = RoundMoney(totalRev - totalPartsCost);

        var dto = new RepairWorkshopSummaryDto(
            receivedCount + inProgressCount + awaitingApprovalCount + readyCount,
            receivedCount,
            inProgressCount,
            awaitingApprovalCount,
            readyCount,
            deliveredCount,
            cancelledCount,
            totalRev,
            totalPartsCost,
            totalLabor,
            netMargin);

        if (cacheKey != null)
        {
            await TrySetCachedAsync(cacheKey, dto);
        }

        return ApiResponse<RepairWorkshopSummaryDto>.Ok(dto);
    }

    public async Task<ApiResponse<RepairTicketDto>> CreateTicketAsync(
        CreateRepairTicketRequest request,
        string createdBy,
        CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_TENANT_REQUIRED", Domain);
        }

        if (string.IsNullOrWhiteSpace(request.DeviceName) || string.IsNullOrWhiteSpace(request.IssueDescription))
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_INVALID_INPUT", Domain);
        }

        if (request.EstimatedCost < 0m || request.LaborFee < 0m)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_INVALID_AMOUNT", Domain);
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(request.BranchId, requireSingleBranch: true, ct);
        if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
        {
            return ApiResponse<RepairTicketDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED", branchAccess.Domain ?? "BRANCH");
        }
        var branchId = branchAccess.EffectiveBranchId.Value;

        string customerName = request.CustomerName?.Trim() ?? string.Empty;
        string? customerPhone = string.IsNullOrWhiteSpace(request.CustomerPhone) ? null : request.CustomerPhone.Trim();
        Guid? customerId = null;

        if (request.CustomerId.HasValue && request.CustomerId.Value != Guid.Empty)
        {
            var customer = await _context.Customers
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == request.CustomerId.Value && c.TenantId == tenantId.Value, ct);
            if (customer == null)
            {
                return ApiResponse<RepairTicketDto>.Fail("ERR_CUSTOMER_NOT_FOUND", Domain);
            }
            customerId = customer.Id;
            if (string.IsNullOrWhiteSpace(customerName)) customerName = customer.Name;
            customerPhone ??= customer.Phone;
        }

        if (string.IsNullOrWhiteSpace(customerName))
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_CUSTOMER_REQUIRED", Domain);
        }

        var tenantCurrency = await _context.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Id == tenantId.Value)
            .Select(t => t.Currency)
            .FirstOrDefaultAsync(ct);

        var currency = !string.IsNullOrWhiteSpace(request.Currency)
            ? request.Currency.Trim().ToUpperInvariant()
            : (!string.IsNullOrWhiteSpace(tenantCurrency) ? tenantCurrency.Trim().ToUpperInvariant() : "IQD");

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        var ticketNumber = await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.RepairTicket, ct);
        var nowUtc = DateTime.UtcNow;
        var laborFee = RoundMoney(request.LaborFee);

        var ticket = new RepairTicket
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId.Value,
            BranchId = branchId,
            TicketNumber = ticketNumber,
            CustomerId = customerId,
            CustomerName = customerName,
            CustomerPhone = customerPhone,
            DeviceName = request.DeviceName.Trim(),
            DeviceModel = string.IsNullOrWhiteSpace(request.DeviceModel) ? null : request.DeviceModel.Trim(),
            SerialNumber = string.IsNullOrWhiteSpace(request.SerialNumber) ? null : request.SerialNumber.Trim(),
            IssueDescription = request.IssueDescription.Trim(),
            DiagnosisNotes = string.IsNullOrWhiteSpace(request.DiagnosisNotes) ? null : request.DiagnosisNotes.Trim(),
            TechnicianName = string.IsNullOrWhiteSpace(request.TechnicianName) ? null : request.TechnicianName.Trim(),
            Status = RepairTicketStatuses.Received,
            Currency = currency,
            EstimatedCost = RoundMoney(request.EstimatedCost),
            LaborFee = laborFee,
            PartsTotalCharge = 0m,
            PartsTotalCost = 0m,
            DiscountAmount = 0m,
            TotalAmount = laborFee,
            PaymentStatus = RepairPaymentStatuses.Unpaid,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "System" : createdBy.Trim(),
            ReceivedAtUtc = nowUtc,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        _context.RepairTickets.Add(ticket);
        _auditLogService?.QueueLog(
            action: "REPAIR_TICKET_CREATED",
            entityName: "repair_tickets",
            entityId: ticket.Id.ToString(),
            oldValues: null,
            newValues: new
            {
                ticket.TicketNumber,
                ticket.BranchId,
                ticket.CustomerName,
                ticket.DeviceName,
                ticket.Status,
                ticket.EstimatedCost,
                ticket.LaborFee
            },
            tenantIdOverride: tenantId.Value,
            userIdOverride: ticket.CreatedBy,
            usernameOverride: ticket.CreatedBy);

        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await InvalidateCachesAsync(tenantId.Value, ct);
        var loaded = await LoadTicketGraphAsync(tenantId.Value, ticket.Id, asNoTracking: true, ct);
        return ApiResponse<RepairTicketDto>.Ok(MapDto(loaded ?? ticket));
    }

    public async Task<ApiResponse<RepairTicketDto>> UpdateTicketAsync(
        Guid id,
        UpdateRepairTicketRequest request,
        string updatedBy,
        CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_TENANT_REQUIRED", Domain);
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return ApiResponse<RepairTicketDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH");
        }

        var (locked, releaseTicketLock) = await AcquireRedisLockAsync($"lock:repair:{tenantId.Value:N}:{id:N}");
        if (!locked)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_CONCURRENCY_LOCK_TIMEOUT", Domain);
        }

        try
        {
            await using var tx = await _context.Database.BeginTransactionAsync(ct);
            var ticket = await LockTicketAsync(tenantId.Value, id, ct);
            if (ticket == null || !IsTicketInAllowedBranches(ticket, branchAccess))
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_NOT_FOUND", Domain);
            }

            if (ticket.Status is RepairTicketStatuses.Delivered or RepairTicketStatuses.Cancelled)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_FINALIZED", Domain);
            }

            var oldSnapshot = new
            {
                ticket.DiagnosisNotes,
                ticket.TechnicianName,
                ticket.EstimatedCost,
                ticket.LaborFee,
                ticket.DiscountAmount,
                ticket.TotalAmount
            };

            if (request.DiagnosisNotes != null)
            {
                ticket.DiagnosisNotes = string.IsNullOrWhiteSpace(request.DiagnosisNotes) ? null : request.DiagnosisNotes.Trim();
            }
            if (request.TechnicianName != null)
            {
                ticket.TechnicianName = string.IsNullOrWhiteSpace(request.TechnicianName) ? null : request.TechnicianName.Trim();
            }
            if (request.Notes != null)
            {
                ticket.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
            }
            if (request.EstimatedCost.HasValue)
            {
                if (request.EstimatedCost.Value < 0m)
                {
                    await tx.RollbackAsync(ct);
                    return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_INVALID_AMOUNT", Domain);
                }
                ticket.EstimatedCost = RoundMoney(request.EstimatedCost.Value);
            }

            var nextLabor = request.LaborFee.HasValue ? RoundMoney(request.LaborFee.Value) : ticket.LaborFee;
            var nextDiscount = request.DiscountAmount.HasValue ? RoundMoney(request.DiscountAmount.Value) : ticket.DiscountAmount;

            var parts = await _context.RepairTicketParts
                .AsNoTracking()
                .Where(p => p.TenantId == tenantId.Value && p.TicketId == ticket.Id)
                .Select(p => new ValueTuple<string, decimal, decimal>(p.Status, p.LineCostTotal, p.LinePriceTotal))
                .ToListAsync(ct);

            var (_, _, nextTotal, calcErr) = ComputeTicketTotals(parts, nextLabor, nextDiscount);
            if (calcErr != null)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail(calcErr, Domain);
            }

            ticket.LaborFee = nextLabor;
            ticket.DiscountAmount = nextDiscount;
            ticket.TotalAmount = nextTotal;
            ticket.UpdatedAtUtc = DateTime.UtcNow;

            _auditLogService?.QueueLog(
                action: "REPAIR_TICKET_UPDATED",
                entityName: "repair_tickets",
                entityId: ticket.Id.ToString(),
                oldValues: oldSnapshot,
                newValues: new
                {
                    ticket.DiagnosisNotes,
                    ticket.TechnicianName,
                    ticket.EstimatedCost,
                    ticket.LaborFee,
                    ticket.DiscountAmount,
                    ticket.TotalAmount
                },
                tenantIdOverride: tenantId.Value,
                userIdOverride: updatedBy,
                usernameOverride: updatedBy);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            await InvalidateCachesAsync(tenantId.Value, ct);
            var loaded = await LoadTicketGraphAsync(tenantId.Value, ticket.Id, asNoTracking: true, ct);
            return ApiResponse<RepairTicketDto>.Ok(MapDto(loaded ?? ticket));
        }
        finally
        {
            await releaseTicketLock();
        }
    }

    public async Task<ApiResponse<RepairTicketDto>> UpdateStatusAsync(
        Guid id,
        UpdateRepairStatusRequest request,
        string updatedBy,
        CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_TENANT_REQUIRED", Domain);
        }

        var nextStatus = RepairTicketStatuses.Normalize(request.Status);
        if (nextStatus == null)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_INVALID_STATUS", Domain);
        }

        if (nextStatus == RepairTicketStatuses.Delivered)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_USE_DELIVER_ENDPOINT", Domain);
        }
        if (nextStatus == RepairTicketStatuses.Cancelled)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_USE_CANCEL_ENDPOINT", Domain);
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return ApiResponse<RepairTicketDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH");
        }

        var (locked, releaseTicketLock) = await AcquireRedisLockAsync($"lock:repair:{tenantId.Value:N}:{id:N}");
        if (!locked)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_CONCURRENCY_LOCK_TIMEOUT", Domain);
        }

        try
        {
            await using var tx = await _context.Database.BeginTransactionAsync(ct);
            var ticket = await LockTicketAsync(tenantId.Value, id, ct);
            if (ticket == null || !IsTicketInAllowedBranches(ticket, branchAccess))
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_NOT_FOUND", Domain);
            }

            if (ticket.Status is RepairTicketStatuses.Delivered or RepairTicketStatuses.Cancelled)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_FINALIZED", Domain);
            }

            if (!IsValidStatusTransition(ticket.Status, nextStatus))
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_INVALID_TRANSITION", Domain);
            }

            var prevStatus = ticket.Status;
            var nowUtc = DateTime.UtcNow;
            ticket.Status = nextStatus;
            if (request.DiagnosisNotes != null)
            {
                ticket.DiagnosisNotes = string.IsNullOrWhiteSpace(request.DiagnosisNotes) ? null : request.DiagnosisNotes.Trim();
            }
            if (request.TechnicianName != null)
            {
                ticket.TechnicianName = string.IsNullOrWhiteSpace(request.TechnicianName) ? null : request.TechnicianName.Trim();
            }
            if (nextStatus == RepairTicketStatuses.ReadyForPickup && !ticket.ReadyAtUtc.HasValue)
            {
                ticket.ReadyAtUtc = nowUtc;
            }
            ticket.UpdatedAtUtc = nowUtc;

            _auditLogService?.QueueLog(
                action: "REPAIR_STATUS_CHANGED",
                entityName: "repair_tickets",
                entityId: ticket.Id.ToString(),
                oldValues: new { Status = prevStatus },
                newValues: new { Status = nextStatus, ticket.TechnicianName, ticket.DiagnosisNotes },
                tenantIdOverride: tenantId.Value,
                userIdOverride: updatedBy,
                usernameOverride: updatedBy);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            await InvalidateCachesAsync(tenantId.Value, ct);
            var loaded = await LoadTicketGraphAsync(tenantId.Value, ticket.Id, asNoTracking: true, ct);
            return ApiResponse<RepairTicketDto>.Ok(MapDto(loaded ?? ticket));
        }
        finally
        {
            await releaseTicketLock();
        }
    }

    public async Task<ApiResponse<RepairTicketDto>> AddPartAsync(
        Guid id,
        AddRepairPartRequest request,
        string actor,
        CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_TENANT_REQUIRED", Domain);
        }

        if (request.Quantity <= 0)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_INVALID_QUANTITY", Domain);
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return ApiResponse<RepairTicketDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH");
        }

        var (ticketLocked, releaseTicketLock) = await AcquireRedisLockAsync($"lock:repair:{tenantId.Value:N}:{id:N}");
        if (!ticketLocked)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_CONCURRENCY_LOCK_TIMEOUT", Domain);
        }

        var (stockLocked, releaseStockLock) = await AcquireRedisLockAsync(
            $"lock:stock:{tenantId.Value:N}:{request.WarehouseId:N}:{request.ProductId:N}");
        if (!stockLocked)
        {
            await releaseTicketLock();
            return ApiResponse<RepairTicketDto>.Fail("ERR_CONCURRENCY_LOCK_TIMEOUT", Domain);
        }

        try
        {
            await using var tx = await _context.Database.BeginTransactionAsync(ct);
            var ticket = await LockTicketAsync(tenantId.Value, id, ct);
            if (ticket == null || !IsTicketInAllowedBranches(ticket, branchAccess))
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_NOT_FOUND", Domain);
            }

            if (ticket.Status is RepairTicketStatuses.Delivered or RepairTicketStatuses.Cancelled)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_FINALIZED", Domain);
            }

            var warehouseScope = await _branchContext.ResolveAccessibleWarehousesAsync(
                tenantId.Value,
                ticket.BranchId,
                applyUserWarehouseRestriction: true,
                includeUnlinkedRealWarehouses: true,
                ct);

            if (!warehouseScope.AccessibleWarehouseIds.Contains(request.WarehouseId))
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_WAREHOUSE_ACCESS_DENIED", Domain);
            }

            var product = await _context.Products
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == request.ProductId && p.TenantId == tenantId.Value && p.IsActive, ct);
            if (product == null)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_PRODUCT_NOT_FOUND", Domain);
            }

            var stock = await _context.WarehouseStocks
                .FromSqlInterpolated($@"SELECT * FROM warehouse_stock
                    WHERE tenant_id = {tenantId.Value}
                      AND warehouse_id = {request.WarehouseId}
                      AND product_id = {request.ProductId}
                    FOR UPDATE")
                .SingleOrDefaultAsync(ct);

            var availableQty = stock != null ? (stock.Quantity - stock.ReservedQuantity) : 0;
            if (stock == null || availableQty < request.Quantity)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_INSUFFICIENT_STOCK", "INVENTORY", new Dictionary<string, object>
                {
                    ["productId"] = request.ProductId,
                    ["warehouseId"] = request.WarehouseId,
                    ["requested"] = request.Quantity,
                    ["available"] = availableQty
                });
            }

            stock.Quantity -= request.Quantity;
            var nowUtc = DateTime.UtcNow;
            stock.LastCountedAt = nowUtc;

            var unitCost = RoundMoney(product.CostPrice);
            var unitPrice = RoundMoney(product.SellingPrice);
            var lineCostTotal = RoundMoney(unitCost * request.Quantity);
            var linePriceTotal = RoundMoney(unitPrice * request.Quantity);
            var movNumber = await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.StockTransfer, ct);

            var movement = new StockMovement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId.Value,
                BranchId = ticket.BranchId,
                MovementNumber = $"{movNumber}-REP",
                MovementType = "OUT",
                FromWarehouseId = request.WarehouseId,
                ReferenceNumber = ticket.TicketNumber,
                ReferenceType = "REPAIR_PART",
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? ticket.DeviceName : request.Notes.Trim(),
                CreatedBy = actor,
                MovementDate = nowUtc,
                Items = new List<StockMovementItem>
                {
                    new StockMovementItem
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId.Value,
                        ProductId = request.ProductId,
                        Quantity = request.Quantity,
                        UnitCost = unitCost
                    }
                }
            };
            _context.StockMovements.Add(movement);

            var part = new RepairTicketPart
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId.Value,
                TicketId = ticket.Id,
                WarehouseId = request.WarehouseId,
                ProductId = request.ProductId,
                Quantity = request.Quantity,
                UnitCost = unitCost,
                UnitPrice = unitPrice,
                LineCostTotal = lineCostTotal,
                LinePriceTotal = linePriceTotal,
                StockMovementId = movement.Id,
                Status = RepairPartStatuses.Posted,
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                CreatedBy = actor,
                CreatedAtUtc = nowUtc
            };
            _context.RepairTicketParts.Add(part);

            var existingParts = await _context.RepairTicketParts
                .AsNoTracking()
                .Where(p => p.TenantId == tenantId.Value && p.TicketId == ticket.Id)
                .Select(p => new ValueTuple<string, decimal, decimal>(p.Status, p.LineCostTotal, p.LinePriceTotal))
                .ToListAsync(ct);
            existingParts.Add((part.Status, part.LineCostTotal, part.LinePriceTotal));

            var (partsCost, partsCharge, totalAmount, calcErr) = ComputeTicketTotals(existingParts, ticket.LaborFee, ticket.DiscountAmount);
            if (calcErr != null)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail(calcErr, Domain);
            }

            ticket.PartsTotalCost = partsCost;
            ticket.PartsTotalCharge = partsCharge;
            ticket.TotalAmount = totalAmount;
            if (ticket.Status == RepairTicketStatuses.Received)
            {
                ticket.Status = RepairTicketStatuses.InProgress;
            }
            ticket.UpdatedAtUtc = nowUtc;

            _auditLogService?.QueueLog(
                action: "REPAIR_PART_ADDED",
                entityName: "repair_ticket_parts",
                entityId: part.Id.ToString(),
                oldValues: null,
                newValues: new
                {
                    ticket.TicketNumber,
                    part.ProductId,
                    part.WarehouseId,
                    part.Quantity,
                    part.UnitCost,
                    part.UnitPrice,
                    part.LinePriceTotal,
                    StockMovementId = movement.Id
                },
                tenantIdOverride: tenantId.Value,
                userIdOverride: actor,
                usernameOverride: actor);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            await InvalidateCachesAsync(tenantId.Value, ct);
            var loaded = await LoadTicketGraphAsync(tenantId.Value, ticket.Id, asNoTracking: true, ct);
            return ApiResponse<RepairTicketDto>.Ok(MapDto(loaded ?? ticket));
        }
        finally
        {
            await releaseStockLock();
            await releaseTicketLock();
        }
    }

    public async Task<ApiResponse<RepairTicketDto>> ReversePartAsync(
        Guid id,
        Guid partId,
        ReverseRepairPartRequest request,
        string actor,
        CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_TENANT_REQUIRED", Domain);
        }

        var trimmedReason = request.Reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length < 3)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_REASON_REQUIRED", Domain);
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return ApiResponse<RepairTicketDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH");
        }

        var (ticketLocked, releaseTicketLock) = await AcquireRedisLockAsync($"lock:repair:{tenantId.Value:N}:{id:N}");
        if (!ticketLocked)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_CONCURRENCY_LOCK_TIMEOUT", Domain);
        }

        Func<Task> releaseStockLock = () => Task.CompletedTask;
        try
        {
            var partPreload = await _context.RepairTicketParts
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == partId && p.TicketId == id && p.TenantId == tenantId.Value, ct);
            if (partPreload == null)
            {
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_PART_NOT_FOUND", Domain);
            }

            var (stockLocked, relStock) = await AcquireRedisLockAsync(
                $"lock:stock:{tenantId.Value:N}:{partPreload.WarehouseId:N}:{partPreload.ProductId:N}");
            if (!stockLocked)
            {
                return ApiResponse<RepairTicketDto>.Fail("ERR_CONCURRENCY_LOCK_TIMEOUT", Domain);
            }
            releaseStockLock = relStock;

            await using var tx = await _context.Database.BeginTransactionAsync(ct);
            var ticket = await LockTicketAsync(tenantId.Value, id, ct);
            if (ticket == null || !IsTicketInAllowedBranches(ticket, branchAccess))
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_NOT_FOUND", Domain);
            }

            if (ticket.Status is RepairTicketStatuses.Delivered or RepairTicketStatuses.Cancelled)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_FINALIZED", Domain);
            }

            var part = await _context.RepairTicketParts
                .FromSqlInterpolated($@"SELECT * FROM repair_ticket_parts WHERE id = {partId} AND ticket_id = {id} AND tenant_id = {tenantId.Value} FOR UPDATE")
                .SingleOrDefaultAsync(ct);
            if (part == null)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_PART_NOT_FOUND", Domain);
            }

            if (part.Status != RepairPartStatuses.Posted)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_PART_ALREADY_REVERSED", Domain);
            }

            await ReverseSinglePartInTransactionAsync(tenantId.Value, ticket, part, trimmedReason, actor, ct);

            var remainingParts = await _context.RepairTicketParts
                .AsNoTracking()
                .Where(p => p.TenantId == tenantId.Value && p.TicketId == ticket.Id && p.Id != part.Id)
                .Select(p => new ValueTuple<string, decimal, decimal>(p.Status, p.LineCostTotal, p.LinePriceTotal))
                .ToListAsync(ct);

            var (partsCost, partsCharge, totalAmount, _) = ComputeTicketTotals(remainingParts, ticket.LaborFee, ticket.DiscountAmount);
            if (ticket.DiscountAmount > RoundMoney(partsCharge + ticket.LaborFee))
            {
                ticket.DiscountAmount = RoundMoney(partsCharge + ticket.LaborFee);
                totalAmount = 0m;
            }

            ticket.PartsTotalCost = partsCost;
            ticket.PartsTotalCharge = partsCharge;
            ticket.TotalAmount = totalAmount;
            ticket.UpdatedAtUtc = DateTime.UtcNow;

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            await InvalidateCachesAsync(tenantId.Value, ct);
            var loaded = await LoadTicketGraphAsync(tenantId.Value, ticket.Id, asNoTracking: true, ct);
            return ApiResponse<RepairTicketDto>.Ok(MapDto(loaded ?? ticket));
        }
        finally
        {
            await releaseStockLock();
            await releaseTicketLock();
        }
    }

    public async Task<ApiResponse<RepairTicketDto>> DeliverAndPayAsync(
        Guid id,
        DeliverRepairTicketRequest request,
        string actor,
        CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_TENANT_REQUIRED", Domain);
        }

        var canonicalMethod = await _paymentAccountResolver.NormalizeAndAuthorizeAsync(
            request.PaymentMethod,
            tenantId.Value,
            allowCod: false,
            ct);

        var branchAccess = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return ApiResponse<RepairTicketDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH");
        }

        var (ticketLocked, releaseTicketLock) = await AcquireRedisLockAsync($"lock:repair:{tenantId.Value:N}:{id:N}");
        if (!ticketLocked)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_CONCURRENCY_LOCK_TIMEOUT", Domain);
        }

        Func<Task> releaseCashLock = () => Task.CompletedTask;
        try
        {
            if (request.CashBoxId.HasValue && request.CashBoxId.Value != Guid.Empty)
            {
                var (cLocked, relCash) = await AcquireRedisLockAsync($"lock:treasury:{tenantId.Value:N}:{request.CashBoxId.Value:N}");
                if (!cLocked)
                {
                    return ApiResponse<RepairTicketDto>.Fail("ERR_CONCURRENCY_LOCK_TIMEOUT", Domain);
                }
                releaseCashLock = relCash;
            }

            await using var tx = await _context.Database.BeginTransactionAsync(ct);
            var ticket = await LockTicketAsync(tenantId.Value, id, ct);
            if (ticket == null || !IsTicketInAllowedBranches(ticket, branchAccess))
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_NOT_FOUND", Domain);
            }

            if (ticket.Status == RepairTicketStatuses.Delivered)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_ALREADY_DELIVERED", Domain);
            }

            if (ticket.Status == RepairTicketStatuses.Cancelled)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_CANCELLED", Domain);
            }

            var nextLabor = request.LaborFee.HasValue ? RoundMoney(request.LaborFee.Value) : ticket.LaborFee;
            var nextDiscount = request.DiscountAmount.HasValue ? RoundMoney(request.DiscountAmount.Value) : ticket.DiscountAmount;

            var parts = await _context.RepairTicketParts
                .AsNoTracking()
                .Where(p => p.TenantId == tenantId.Value && p.TicketId == ticket.Id)
                .Select(p => new ValueTuple<string, decimal, decimal>(p.Status, p.LineCostTotal, p.LinePriceTotal))
                .ToListAsync(ct);

            var (partsCost, partsCharge, finalTotal, calcErr) = ComputeTicketTotals(parts, nextLabor, nextDiscount);
            if (calcErr != null)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail(calcErr, Domain);
            }

            var nowUtc = DateTime.UtcNow;
            string? resolvedShiftCode = null;

            if (SalePaymentMethods.TreasuryMethods.Contains(canonicalMethod) && finalTotal > 0m)
            {
                CashBox cashBox;
                if (request.CashBoxId.HasValue && request.CashBoxId.Value != Guid.Empty)
                {
                    var lockedBox = await _context.CashBoxes
                        .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {request.CashBoxId.Value} AND tenant_id = {tenantId.Value} AND is_active = true FOR UPDATE")
                        .SingleOrDefaultAsync(ct);

                    if (lockedBox == null)
                    {
                        await tx.RollbackAsync(ct);
                        return ApiResponse<RepairTicketDto>.Fail("ERR_PAYMENT_ACCOUNT_NOT_CONFIGURED", Domain);
                    }
                    if (lockedBox.BranchId.HasValue && lockedBox.BranchId.Value != ticket.BranchId)
                    {
                        await tx.RollbackAsync(ct);
                        return ApiResponse<RepairTicketDto>.Fail("ERR_BRANCH_ACCESS_DENIED", "BRANCH");
                    }
                    if (!SalePaymentMethods.AccountAcceptsMethod(lockedBox, canonicalMethod))
                    {
                        await tx.RollbackAsync(ct);
                        return ApiResponse<RepairTicketDto>.Fail("ERR_PAYMENT_ACCOUNT_WRONG_TYPE", Domain);
                    }
                    cashBox = lockedBox;
                }
                else
                {
                    cashBox = await _paymentAccountResolver.ResolveAndLockAsync(tenantId.Value, ticket.BranchId, canonicalMethod, ct);
                }

                if (!string.IsNullOrWhiteSpace(request.ShiftId))
                {
                    var cleanShift = request.ShiftId.Trim();
                    Guid.TryParse(cleanShift, out var shiftGuid);
                    var activeShift = await _context.CashierShifts
                        .AsNoTracking()
                        .FirstOrDefaultAsync(s => s.TenantId == tenantId.Value &&
                                                  (s.ShiftCode == cleanShift || (shiftGuid != Guid.Empty && s.Id == shiftGuid)), ct);
                    if (activeShift == null || !string.Equals(activeShift.Status, CashierShiftStatuses.Active, StringComparison.OrdinalIgnoreCase))
                    {
                        await tx.RollbackAsync(ct);
                        return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_DRAWER_CLOSED", Domain);
                    }
                    resolvedShiftCode = activeShift.ShiftCode;
                }
                else if (canonicalMethod == SalePaymentMethods.Cash)
                {
                    resolvedShiftCode = await _context.CashierShifts
                        .AsNoTracking()
                        .Where(s => s.TenantId == tenantId.Value
                                    && s.Status == CashierShiftStatuses.Active
                                    && (s.BranchId == ticket.BranchId || s.BranchId == null))
                        .OrderByDescending(s => s.OpenedAt)
                        .Select(s => s.ShiftCode)
                        .FirstOrDefaultAsync(ct);
                }

                var balanceBefore = cashBox.CurrentBalance;
                cashBox.CurrentBalance = RoundMoney(cashBox.CurrentBalance + finalTotal);
                cashBox.UpdatedAt = nowUtc;

                var treasuryTx = new TreasuryTransaction
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId.Value,
                    BranchId = ticket.BranchId,
                    CashBoxId = cashBox.Id,
                    CustomerId = ticket.CustomerId,
                    TransactionType = "RECEIPT",
                    Amount = finalTotal,
                    BalanceAfter = cashBox.CurrentBalance,
                    ReferenceNumber = ticket.TicketNumber,
                    PartyName = ticket.CustomerName,
                    Notes = $"{ticket.TicketNumber} - {ticket.DeviceName}",
                    CreatedBy = actor,
                    CreatedAt = new DateTimeOffset(nowUtc, TimeSpan.Zero)
                };
                _context.TreasuryTransactions.Add(treasuryTx);

                ticket.CashBoxId = cashBox.Id;
                ticket.TreasuryTransactionId = treasuryTx.Id;
                ticket.ShiftId = resolvedShiftCode;
                ticket.PaymentStatus = RepairPaymentStatuses.Paid;
            }
            else if (canonicalMethod == SalePaymentMethods.Credit && finalTotal > 0m)
            {
                if (!ticket.CustomerId.HasValue)
                {
                    await tx.RollbackAsync(ct);
                    return ApiResponse<RepairTicketDto>.Fail("ERR_CUSTOMER_REQUIRED_FOR_CREDIT", Domain);
                }

                var customer = await _context.Customers
                    .FromSqlInterpolated($@"SELECT * FROM customers WHERE id = {ticket.CustomerId.Value} AND tenant_id = {tenantId.Value} FOR UPDATE")
                    .SingleOrDefaultAsync(ct);
                if (customer == null || customer.IsDefaultCashCustomer)
                {
                    await tx.RollbackAsync(ct);
                    return ApiResponse<RepairTicketDto>.Fail("ERR_CUSTOMER_REQUIRED_FOR_CREDIT", Domain);
                }
                if (customer.CreditLimit > 0m && customer.CurrentBalance + finalTotal > customer.CreditLimit)
                {
                    await tx.RollbackAsync(ct);
                    return ApiResponse<RepairTicketDto>.Fail("ERR_CREDIT_LIMIT_EXCEEDED", Domain);
                }

                customer.CurrentBalance = RoundMoney(customer.CurrentBalance + finalTotal);
                customer.UpdatedAt = nowUtc;
                _context.CustomerLedgers.Add(new CustomerLedger
                {
                    TenantId = tenantId.Value,
                    CustomerId = customer.Id,
                    TransactionType = CustomerLedgerTransactionTypes.CreditSale,
                    ReferenceId = ticket.Id,
                    ReferenceNumber = ticket.TicketNumber,
                    Debit = finalTotal,
                    Credit = 0m,
                    RunningBalance = customer.CurrentBalance,
                    Notes = $"{ticket.TicketNumber} - {ticket.DeviceName}",
                    CreatedAt = nowUtc
                });

                ticket.PaymentStatus = RepairPaymentStatuses.Unpaid;
            }
            else
            {
                ticket.PaymentStatus = finalTotal == 0m ? RepairPaymentStatuses.Paid : RepairPaymentStatuses.Unpaid;
            }

            ticket.LaborFee = nextLabor;
            ticket.PartsTotalCost = partsCost;
            ticket.PartsTotalCharge = partsCharge;
            ticket.DiscountAmount = nextDiscount;
            ticket.TotalAmount = finalTotal;
            ticket.PaymentMethod = canonicalMethod;
            ticket.Status = RepairTicketStatuses.Delivered;
            ticket.ReadyAtUtc ??= nowUtc;
            ticket.DeliveredAtUtc = nowUtc;
            ticket.UpdatedAtUtc = nowUtc;
            if (request.Notes != null && !string.IsNullOrWhiteSpace(request.Notes))
            {
                ticket.Notes = request.Notes.Trim();
            }

            _auditLogService?.QueueLog(
                action: "REPAIR_TICKET_DELIVERED",
                entityName: "repair_tickets",
                entityId: ticket.Id.ToString(),
                oldValues: null,
                newValues: new
                {
                    ticket.TicketNumber,
                    ticket.Status,
                    ticket.PaymentStatus,
                    ticket.PaymentMethod,
                    ticket.TotalAmount,
                    ticket.PartsTotalCost,
                    ticket.LaborFee,
                    ticket.CashBoxId,
                    ticket.TreasuryTransactionId,
                    ticket.ShiftId
                },
                tenantIdOverride: tenantId.Value,
                userIdOverride: actor,
                usernameOverride: actor);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            await InvalidateCachesAsync(tenantId.Value, ct);
            var loaded = await LoadTicketGraphAsync(tenantId.Value, ticket.Id, asNoTracking: true, ct);
            return ApiResponse<RepairTicketDto>.Ok(MapDto(loaded ?? ticket));
        }
        catch (PaymentAccountException paEx)
        {
            return ApiResponse<RepairTicketDto>.Fail(paEx.ErrorCode, Domain);
        }
        finally
        {
            await releaseCashLock();
            await releaseTicketLock();
        }
    }

    public async Task<ApiResponse<RepairTicketDto>> CancelTicketAsync(
        Guid id,
        CancelRepairTicketRequest request,
        string actor,
        CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_TENANT_REQUIRED", Domain);
        }

        var trimmedReason = request.Reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length < 3)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_REASON_REQUIRED", Domain);
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return ApiResponse<RepairTicketDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH");
        }

        var (ticketLocked, releaseTicketLock) = await AcquireRedisLockAsync($"lock:repair:{tenantId.Value:N}:{id:N}");
        if (!ticketLocked)
        {
            return ApiResponse<RepairTicketDto>.Fail("ERR_CONCURRENCY_LOCK_TIMEOUT", Domain);
        }

        try
        {
            await using var tx = await _context.Database.BeginTransactionAsync(ct);
            var ticket = await LockTicketAsync(tenantId.Value, id, ct);
            if (ticket == null || !IsTicketInAllowedBranches(ticket, branchAccess))
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_NOT_FOUND", Domain);
            }

            if (ticket.Status == RepairTicketStatuses.Delivered)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_ALREADY_DELIVERED", Domain);
            }

            if (ticket.Status == RepairTicketStatuses.Cancelled)
            {
                await tx.RollbackAsync(ct);
                return ApiResponse<RepairTicketDto>.Fail("ERR_REPAIR_CANCELLED", Domain);
            }

            var postedParts = await _context.RepairTicketParts
                .FromSqlInterpolated($@"SELECT * FROM repair_ticket_parts
                    WHERE tenant_id = {tenantId.Value} AND ticket_id = {ticket.Id} AND status = 'POSTED'
                    ORDER BY warehouse_id, product_id
                    FOR UPDATE")
                .ToListAsync(ct);

            foreach (var part in postedParts)
            {
                await ReverseSinglePartInTransactionAsync(tenantId.Value, ticket, part, trimmedReason, actor, ct);
            }

            var nowUtc = DateTime.UtcNow;
            ticket.Status = RepairTicketStatuses.Cancelled;
            ticket.PaymentStatus = RepairPaymentStatuses.Void;
            ticket.PartsTotalCost = 0m;
            ticket.PartsTotalCharge = 0m;
            ticket.TotalAmount = 0m;
            ticket.CancelledAtUtc = nowUtc;
            ticket.CancelReason = trimmedReason.Length > 500 ? trimmedReason[..500] : trimmedReason;
            ticket.UpdatedAtUtc = nowUtc;

            _auditLogService?.QueueLog(
                action: "REPAIR_TICKET_CANCELLED",
                entityName: "repair_tickets",
                entityId: ticket.Id.ToString(),
                oldValues: null,
                newValues: new
                {
                    ticket.TicketNumber,
                    ticket.Status,
                    ticket.CancelReason,
                    ReversedPartsCount = postedParts.Count
                },
                tenantIdOverride: tenantId.Value,
                userIdOverride: actor,
                usernameOverride: actor);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            await InvalidateCachesAsync(tenantId.Value, ct);
            var loaded = await LoadTicketGraphAsync(tenantId.Value, ticket.Id, asNoTracking: true, ct);
            return ApiResponse<RepairTicketDto>.Ok(MapDto(loaded ?? ticket));
        }
        finally
        {
            await releaseTicketLock();
        }
    }

    private async Task ReverseSinglePartInTransactionAsync(
        Guid tenantId,
        RepairTicket ticket,
        RepairTicketPart originalPart,
        string reason,
        string actor,
        CancellationToken ct)
    {
        var nowUtc = DateTime.UtcNow;
        var qtyInt = (int)Math.Round(originalPart.Quantity, 0, MidpointRounding.AwayFromZero);

        var stock = await _context.WarehouseStocks
            .FromSqlInterpolated($@"SELECT * FROM warehouse_stock
                WHERE tenant_id = {tenantId}
                  AND warehouse_id = {originalPart.WarehouseId}
                  AND product_id = {originalPart.ProductId}
                FOR UPDATE")
            .SingleOrDefaultAsync(ct);

        if (stock != null)
        {
            stock.Quantity += qtyInt;
            stock.LastCountedAt = nowUtc;
        }
        else
        {
            _context.WarehouseStocks.Add(new WarehouseStock
            {
                TenantId = tenantId,
                WarehouseId = originalPart.WarehouseId,
                ProductId = originalPart.ProductId,
                Quantity = qtyInt,
                ReservedQuantity = 0,
                LastCountedAt = nowUtc
            });
        }

        var movNumber = await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.StockTransfer, ct);
        var reversalMovement = new StockMovement
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = ticket.BranchId,
            MovementNumber = $"{movNumber}-REV",
            MovementType = "IN",
            ToWarehouseId = originalPart.WarehouseId,
            ReferenceNumber = ticket.TicketNumber,
            ReferenceType = "REPAIR_PART_REVERSAL",
            Notes = reason,
            CreatedBy = actor,
            MovementDate = nowUtc,
            Items = new List<StockMovementItem>
            {
                new StockMovementItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    ProductId = originalPart.ProductId,
                    Quantity = qtyInt,
                    UnitCost = originalPart.UnitCost
                }
            }
        };
        _context.StockMovements.Add(reversalMovement);

        originalPart.Status = RepairPartStatuses.Reversed;
        originalPart.ReversedBy = actor;
        originalPart.ReversedAtUtc = nowUtc;
        originalPart.ReversalReason = reason.Length > 500 ? reason[..500] : reason;

        var reversalEntry = new RepairTicketPart
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            TicketId = ticket.Id,
            WarehouseId = originalPart.WarehouseId,
            ProductId = originalPart.ProductId,
            Quantity = originalPart.Quantity,
            UnitCost = originalPart.UnitCost,
            UnitPrice = originalPart.UnitPrice,
            LineCostTotal = originalPart.LineCostTotal,
            LinePriceTotal = originalPart.LinePriceTotal,
            StockMovementId = reversalMovement.Id,
            Status = RepairPartStatuses.Reversal,
            ReversalOfPartId = originalPart.Id,
            ReversalReason = originalPart.ReversalReason,
            Notes = originalPart.ReversalReason,
            CreatedBy = actor,
            CreatedAtUtc = nowUtc
        };
        _context.RepairTicketParts.Add(reversalEntry);

        _auditLogService?.QueueLog(
            action: "REPAIR_PART_REVERSED",
            entityName: "repair_ticket_parts",
            entityId: originalPart.Id.ToString(),
            oldValues: new { Status = RepairPartStatuses.Posted, originalPart.Quantity, originalPart.LinePriceTotal },
            newValues: new { Status = RepairPartStatuses.Reversed, ReversalEntryId = reversalEntry.Id, reversalEntry.ReversalReason },
            tenantIdOverride: tenantId,
            userIdOverride: actor,
            usernameOverride: actor);
    }

    private async Task<RepairTicket?> LockTicketAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        await _context.RepairTickets
            .FromSqlInterpolated($@"SELECT * FROM repair_tickets WHERE id = {id} AND tenant_id = {tenantId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);

    private async Task<RepairTicket?> LoadTicketGraphAsync(Guid tenantId, Guid id, bool asNoTracking, CancellationToken ct)
    {
        IQueryable<RepairTicket> q = _context.RepairTickets
            .Include(t => t.Branch)
            .Include(t => t.CashBox)
            .Include(t => t.Parts).ThenInclude(p => p.Product)
            .Include(t => t.Parts).ThenInclude(p => p.Warehouse)
            .Where(t => t.TenantId == tenantId && t.Id == id);
        if (asNoTracking) q = q.AsNoTracking();
        return await q.FirstOrDefaultAsync(ct);
    }

    private static bool IsTicketInAllowedBranches(RepairTicket ticket, BranchAccessResolution branchAccess)
    {
        if (branchAccess.EffectiveBranchId.HasValue)
        {
            return ticket.BranchId == branchAccess.EffectiveBranchId.Value;
        }
        return branchAccess.AllowedBranchIds == null || branchAccess.AllowedBranchIds.Contains(ticket.BranchId);
    }

    private static DateTime NormalizeUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private static decimal RoundMoney(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);

    private async Task<(bool Acquired, Func<Task> Release)> AcquireRedisLockAsync(string lockKey)
    {
        if (_redis == null || !_redis.IsConnected)
        {
            return (true, () => Task.CompletedTask);
        }

        try
        {
            var db = _redis.GetDatabase();
            var token = Guid.NewGuid().ToString("N");
            var acquired = await db.LockTakeAsync(lockKey, token, RedisLockExpiry);
            if (!acquired)
            {
                return (false, () => Task.CompletedTask);
            }

            return (true, async () =>
            {
                try
                {
                    await db.LockReleaseAsync(lockKey, token);
                }
                catch
                {
                    // TTL guarantees lock expiration if release encounters transient Redis disconnect
                }
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Non-fatal Redis lock acquisition failure for {LockKey}", lockKey);
            return (true, () => Task.CompletedTask);
        }
    }

    private async Task<string?> BuildTenantSummaryCacheKeyAsync(
        Guid tenantId,
        Guid? effectiveBranchId,
        IReadOnlyList<Guid>? allowedBranches,
        DateTime fromUtc,
        DateTime toUtc)
    {
        if (_redis == null || !_redis.IsConnected) return null;
        try
        {
            var db = _redis.GetDatabase();
            var verVal = await db.StringGetAsync($"repair:ver:{tenantId:N}");
            var ver = verVal.HasValue ? verVal.ToString() : "0";
            var branchScope = effectiveBranchId.HasValue
                ? effectiveBranchId.Value.ToString("N")
                : (allowedBranches != null ? string.Join("-", allowedBranches.OrderBy(x => x).Select(x => x.ToString("N")[..6])) : "all");
            return $"repair:summary:{tenantId:N}:v{ver}:{branchScope}:{fromUtc:yyyyMMdd}:{toUtc:yyyyMMdd}";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Non-fatal Redis cache key read failure for tenant {TenantId}", tenantId);
            return null;
        }
    }

    private async Task<T?> TryGetCachedAsync<T>(string key) where T : class
    {
        if (_redis == null || !_redis.IsConnected) return null;
        try
        {
            var val = await _redis.GetDatabase().StringGetAsync(key);
            return val.HasValue ? JsonSerializer.Deserialize<T>(val!) : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Non-fatal Redis cache read failure for {CacheKey}", key);
            return null;
        }
    }

    private async Task TrySetCachedAsync<T>(string key, T value)
    {
        if (_redis == null || !_redis.IsConnected) return;
        try
        {
            await _redis.GetDatabase().StringSetAsync(key, JsonSerializer.Serialize(value), SummaryCacheTtl);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Non-fatal Redis cache write failure for {CacheKey}", key);
        }
    }

    private async Task InvalidateCachesAsync(Guid tenantId, CancellationToken ct)
    {
        if (_profitabilityCache != null)
        {
            await _profitabilityCache.InvalidateTenantCacheAsync(tenantId, ct);
        }
        if (_redis != null && _redis.IsConnected)
        {
            try
            {
                await _redis.GetDatabase().StringIncrementAsync($"repair:ver:{tenantId:N}");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Non-fatal Redis cache invalidation failure for tenant {TenantId}", tenantId);
            }
        }
    }

    private static RepairTicketDto MapDto(RepairTicket t) => new(
        t.Id,
        t.BranchId,
        t.Branch?.Name ?? string.Empty,
        t.TicketNumber,
        t.CustomerId,
        t.CustomerName,
        t.CustomerPhone,
        t.DeviceName,
        t.DeviceModel,
        t.SerialNumber,
        t.IssueDescription,
        t.DiagnosisNotes,
        t.TechnicianName,
        t.Status,
        t.Currency,
        t.EstimatedCost,
        t.LaborFee,
        t.PartsTotalCharge,
        t.PartsTotalCost,
        t.DiscountAmount,
        t.TotalAmount,
        t.PaymentStatus,
        t.PaymentMethod,
        t.CashBoxId,
        t.CashBox?.Name,
        t.ShiftId,
        t.TreasuryTransactionId,
        t.ReceivedAtUtc,
        t.ReadyAtUtc,
        t.DeliveredAtUtc,
        t.CancelledAtUtc,
        t.CancelReason,
        t.Notes,
        t.CreatedBy,
        t.CreatedAtUtc,
        t.UpdatedAtUtc,
        t.Parts.OrderBy(p => p.CreatedAtUtc).Select(p => new RepairTicketPartDto(
            p.Id,
            p.TicketId,
            p.WarehouseId,
            p.Warehouse?.Name ?? string.Empty,
            p.ProductId,
            p.Product?.Name ?? string.Empty,
            p.Product?.Sku ?? string.Empty,
            p.Quantity,
            p.UnitCost,
            p.UnitPrice,
            p.LineCostTotal,
            p.LinePriceTotal,
            p.StockMovementId,
            p.Status,
            p.ReversalOfPartId,
            p.ReversedBy,
            p.ReversedAtUtc,
            p.ReversalReason,
            p.Notes,
            p.CreatedBy,
            p.CreatedAtUtc)).ToList());
}
