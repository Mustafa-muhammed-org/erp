using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using Erp.Application.Sales.Commands;

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[RequiresPlanFeature(PlanFeatureKeys.Installments)]
[ApiController]
[Route("api/installments")]
[Route("api/v1/installments")]
public class InstallmentsController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ILogger<InstallmentsController> _logger;

    public InstallmentsController(AppDbContext context, ILogger<InstallmentsController> logger)
    {
        _context = context;
        _logger = logger;
    }

    /// <summary>
    /// GET /api/installments/stats
    /// Real-time KPI statistics for installments dashboard.
    /// </summary>
    [HttpGet("stats")]
    public async Task<ActionResult<InstallmentKpiStatsDto>> GetStats()
    {
        try
        {
            var now = DateTime.UtcNow;
            var startOfMonth = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var endOfMonth = startOfMonth.AddMonths(1).AddTicks(-1);

            var contracts = await _context.InstallmentContracts
                .Include(c => c.Schedules)
                .AsNoTracking()
                .ToListAsync();

            var allSchedules = contracts.SelectMany(c => c.Schedules).ToList();

            var dueThisMonth = allSchedules
                .Where(s => s.DueDate >= startOfMonth && s.DueDate <= endOfMonth && s.Status != InstallmentScheduleStatus.Paid)
                .ToList();

            var overdue = allSchedules
                .Where(s => s.DueDate < now && s.Status != InstallmentScheduleStatus.Paid)
                .ToList();

            var totalCollected = allSchedules.Sum(s => s.PaidAmount) + contracts.Sum(c => c.DownPayment);
            var totalRemaining = contracts.Where(c => c.Status == InstallmentContractStatus.Active).Sum(c => c.RemainingAmount);

            var stats = new InstallmentKpiStatsDto
            {
                ActiveContractsCount = contracts.Count(c => c.Status == InstallmentContractStatus.Active),
                DueThisMonthAmount = dueThisMonth.Sum(s => s.Amount - s.PaidAmount),
                DueThisMonthCount = dueThisMonth.Count,
                OverdueAmount = overdue.Sum(s => s.Amount - s.PaidAmount),
                OverdueCount = overdue.Count,
                TotalCollectedAmount = totalCollected,
                TotalRemainingAmount = totalRemaining
            };

            return Ok(stats);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve installment stats");
            return StatusCode(500, new { errorCode = "ERR_FETCH_INSTALLMENT_STATS", message = "فشل جلب إحصائيات الأقساط" });
        }
    }

    /// <summary>
    /// GET /api/installments/due-reminders
    /// Returns due (next 7 days) and overdue installment schedule items for WhatsApp reminders.
    /// </summary>
    [HttpGet("due-reminders")]
    public async Task<ActionResult<ApiResponse<List<DueInstallmentReminderDto>>>> GetDueReminders(
        [FromQuery] int daysAhead = 7,
        CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var horizon = now.AddDays(Math.Clamp(daysAhead, 0, 90));

        var contracts = await _context.InstallmentContracts
            .Include(c => c.Schedules)
            .Where(c => c.Status == InstallmentContractStatus.Active)
            .AsNoTracking()
            .ToListAsync(ct);

        var reminders = contracts
            .SelectMany(c => c.Schedules
                .Where(s => s.Status != InstallmentScheduleStatus.Paid && s.DueDate <= horizon)
                .Select(s =>
                {
                    var dueAmt = Math.Round(Math.Max(0m, s.Amount - s.PaidAmount), 4, MidpointRounding.AwayFromZero);
                    var isOverdue = s.DueDate < now;
                    var daysOverdue = isOverdue ? Math.Max(0, (int)(now.Date - s.DueDate.Date).TotalDays) : 0;
                    return new DueInstallmentReminderDto(
                        ScheduleItemId: s.Id,
                        ContractId: c.Id,
                        ContractNumber: c.ContractNumber,
                        InvoiceNumber: c.InvoiceNumber,
                        CustomerId: c.CustomerId,
                        CustomerName: c.CustomerName,
                        CustomerPhone: c.CustomerPhone,
                        InstallmentNumber: s.InstallmentNumber,
                        DueDate: s.DueDate,
                        Amount: s.Amount,
                        PaidAmount: s.PaidAmount,
                        RemainingInstallmentAmount: dueAmt,
                        ContractRemainingAmount: c.RemainingAmount,
                        IsOverdue: isOverdue,
                        DaysOverdue: daysOverdue
                    );
                }))
            .OrderBy(r => r.DueDate)
            .ToList();

        return Ok(ApiResponse<List<DueInstallmentReminderDto>>.Ok(reminders));
    }

    /// <summary>
    /// GET /api/installments/contracts
    /// Lists installment contracts with optional status filter and search.
    /// Also updates overdue status for past-due pending items.
    /// </summary>
    [HttpGet("contracts")]
    public async Task<ActionResult<IEnumerable<InstallmentContract>>> GetContracts(
        [FromQuery] string? status,
        [FromQuery] string? search,
        [FromQuery] int limit = 100)
    {
        try
        {
            var query = _context.InstallmentContracts
                .Include(c => c.Schedules)
                .OrderByDescending(c => c.CreatedAt)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim().ToLower();
                query = query.Where(c => 
                    c.ContractNumber.ToLower().Contains(s) ||
                    c.InvoiceNumber.ToLower().Contains(s) ||
                    c.CustomerName.ToLower().Contains(s) ||
                    c.CustomerPhone.Contains(s) ||
                    c.GuarantorName.ToLower().Contains(s) ||
                    c.GuarantorPhone.Contains(s));
            }

            var contracts = await query.Take(limit).ToListAsync();
            var now = DateTime.UtcNow;

            // Mark overdue items in memory and persist if needed
            bool hasStatusChanges = false;
            foreach (var contract in contracts)
            {
                bool hasOverdueSchedule = false;
                foreach (var schedule in contract.Schedules)
                {
                    if (schedule.DueDate < now && schedule.Status == InstallmentScheduleStatus.Pending)
                    {
                        schedule.Status = InstallmentScheduleStatus.Overdue;
                        hasStatusChanges = true;
                    }
                    if (schedule.Status == InstallmentScheduleStatus.Overdue)
                    {
                        hasOverdueSchedule = true;
                    }
                }

                if (hasOverdueSchedule && contract.Status == InstallmentContractStatus.Active)
                {
                    // Optional defaulted / overdue flag
                }
            }

            if (hasStatusChanges)
            {
                await _context.SaveChangesAsync();
            }

            // Apply status filter
            if (!string.IsNullOrWhiteSpace(status) && status.ToUpperInvariant() != "ALL")
            {
                var upperStatus = status.ToUpperInvariant();
                if (upperStatus == "ACTIVE")
                {
                    contracts = contracts.Where(c => c.Status == InstallmentContractStatus.Active).ToList();
                }
                else if (upperStatus == "COMPLETED")
                {
                    contracts = contracts.Where(c => c.Status == InstallmentContractStatus.Completed).ToList();
                }
                else if (upperStatus == "OVERDUE")
                {
                    contracts = contracts.Where(c => c.Schedules.Any(s => s.Status == InstallmentScheduleStatus.Overdue)).ToList();
                }
            }

            return Ok(contracts);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve installment contracts");
            return StatusCode(500, new { errorCode = "ERR_FETCH_CONTRACTS", message = "فشل تحميل عقود الأقساط" });
        }
    }

    /// <summary>
    /// GET /api/installments/contracts/{id}
    /// Returns single contract with its full ordered installment schedule.
    /// </summary>
    [HttpGet("contracts/{id:guid}")]
    public async Task<ActionResult<InstallmentContract>> GetContractById([FromRoute] Guid id)
    {
        try
        {
            var contract = await _context.InstallmentContracts
                .Include(c => c.Schedules.OrderBy(s => s.InstallmentNumber))
                .FirstOrDefaultAsync(c => c.Id == id);

            if (contract == null)
            {
                return NotFound(new { errorCode = "ERR_CONTRACT_NOT_FOUND", message = "عقد التقسيط المطلوب غير موجود" });
            }

            return Ok(contract);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve contract by id {Id}", id);
            return StatusCode(500, new { errorCode = "ERR_FETCH_CONTRACT", message = "فشل تحميل بيانات العقد" });
        }
    }

    /// <summary>
    /// POST /api/installments/contracts
    /// Creates a new installment contract with auto-calculated schedules.
    /// </summary>
    [HttpPost("contracts")]
    [HasPermission(Permissions.Sales.InvoicesCreate)]
    public async Task<ActionResult<InstallmentContract>> CreateContract(
        [FromBody] CreateInstallmentContractDto dto,
        [FromServices] IAuditLogService? auditLogService = null,
        [FromServices] ITenantSequenceGenerator? sequenceGenerator = null,
        [FromServices] IRealtimeEventPublisher? realtimePublisher = null)
    {
        try
        {
            var handler = new CreateInstallmentContractCommandHandler(_context, auditLogService, sequenceGenerator);
            var cmd = new CreateInstallmentContractCommand(
                dto.InvoiceId,
                dto.InvoiceNumber,
                dto.CustomerId,
                dto.CustomerName,
                dto.CustomerPhone,
                dto.GuarantorName,
                dto.GuarantorPhone,
                dto.GuarantorNationalId,
                dto.TotalCashPrice,
                dto.TotalInstallmentPrice,
                dto.DownPayment,
                dto.InstallmentCount,
                dto.StartDate,
                dto.CashierShiftId,
                dto.Notes
            );

            var result = await handler.Handle(cmd, HttpContext.RequestAborted);
            if (!result.IsSuccess)
            {
                return BadRequest(new
                {
                    errorCode = result.ErrorCode,
                    message = result.Errors?.FirstOrDefault()?.ErrorMessage ?? "فشل إنشاء عقد التقسيط"
                });
            }

            if (realtimePublisher != null && _context.CurrentTenantId.HasValue && _context.CurrentTenantId.Value != Guid.Empty)
            {
                await realtimePublisher.PublishTenantEventAsync(
                    _context.CurrentTenantId.Value,
                    RealtimeEventTypes.InvoiceOrTreasuryUpdated,
                    result.Value!.Id.ToString(),
                    HttpContext.RequestAborted);
            }

            return CreatedAtAction(nameof(GetContractById), new { id = result.Value!.Id }, result.Value);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create installment contract");
            return StatusCode(500, new { errorCode = "ERR_CREATE_CONTRACT", message = "حدث خطأ غير متوقع أثناء إنشاء عقد التقسيط" });
        }
    }

    /// <summary>
    /// POST /api/installments/pay
    /// Processes payment for an installment schedule item and generates a receipt voucher.
    /// </summary>
    [HttpPost("pay")]
    [HasPermission(Permissions.Sales.InvoicesCreate)]
    public async Task<ActionResult<InstallmentScheduleItem>> PayInstallment(
        [FromBody] PayInstallmentItemDto dto,
        [FromServices] IPaymentAccountResolver paymentAccountResolver,
        [FromServices] IBranchContextService branchContext,
        [FromServices] ILoyaltyService? loyaltyService,
        [FromServices] IAuditLogService? auditLogService = null,
        [FromServices] ITenantSequenceGenerator? sequenceGenerator = null,
        [FromServices] IRealtimeEventPublisher? realtimePublisher = null)
    {
        // The money is received in the caller's current branch, so it goes to that branch's account.
        var branchAccess = await branchContext.ResolveBranchContextAsync(requireSingleBranch: true, ct: HttpContext.RequestAborted);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }
        if (!branchAccess.EffectiveBranchId.HasValue || branchAccess.EffectiveBranchId.Value == Guid.Empty)
        {
            return BadRequest(new { success = false, errorCode = "ERR_BRANCH_REQUIRED", domain = "BRANCH" });
        }

        try
        {
            var handler = new PayInstallmentCommandHandler(_context, paymentAccountResolver, loyaltyService, auditLogService, sequenceGenerator);
            var cmd = new PayInstallmentCommand(
                dto.ScheduleItemId,
                dto.PaidAmount,
                dto.CashierShiftId,
                branchAccess.EffectiveBranchId.Value,
                dto.PaymentMethod,
                dto.Notes
            );

            var result = await handler.Handle(cmd, HttpContext.RequestAborted);
            if (!result.IsSuccess)
            {
                return BadRequest(new
                {
                    errorCode = result.ErrorCode,
                    message = result.Errors?.FirstOrDefault()?.ErrorMessage ?? "فشل سداد القسط"
                });
            }

            var rtTenantId = result.Value?.Contract?.TenantId ?? _context.CurrentTenantId;
            if (realtimePublisher != null && rtTenantId.HasValue && rtTenantId.Value != Guid.Empty)
            {
                var itemIdStr = result.Value!.Id.ToString();
                await realtimePublisher.PublishTenantEventAsync(rtTenantId.Value, RealtimeEventTypes.InvoiceOrTreasuryUpdated, itemIdStr, HttpContext.RequestAborted);
                if (result.Value.Contract?.Status == InstallmentContractStatus.Completed && result.Value.Contract.CustomerId != Guid.Empty)
                {
                    await realtimePublisher.PublishTenantEventAsync(rtTenantId.Value, RealtimeEventTypes.LoyaltyUpdated, result.Value.Contract.CustomerId.ToString(), HttpContext.RequestAborted);
                    await realtimePublisher.PublishLoyaltyCustomerEventAsync(rtTenantId.Value, result.Value.Contract.CustomerId, itemIdStr, HttpContext.RequestAborted);
                }
            }

            return Ok(result.Value);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to pay installment schedule item");
            return StatusCode(500, new { errorCode = "ERR_PAY_INSTALLMENT", message = "حدث خطأ غير متوقع أثناء معالجة سداد القسط" });
        }
    }
}

