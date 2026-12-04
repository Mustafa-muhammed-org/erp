using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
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

namespace ERP.Warehouse.Api.Controllers;

[Authorize]
[HasPermission(Permissions.Inventory.TransfersManage)]
[RequiresPlanFeature(PlanFeatureKeys.DispatchOrders)]
[ApiController]
[Route("api/warehouse/dispatches")]
[Route("api/warehouse/dispatch-orders")]
[Route("api/v1/warehouse/dispatches")]
public class WarehouseDispatchController : ControllerBase
{
    private readonly IDiscountEngineService _discountEngine;
    private readonly ISalesReturnService _salesReturnService;
    private readonly AppDbContext _context;
    private readonly ILogger<WarehouseDispatchController> _logger;

    public WarehouseDispatchController(
        IDiscountEngineService discountEngine,
        ISalesReturnService salesReturnService,
        AppDbContext context,
        ILogger<WarehouseDispatchController> logger)
    {
        _discountEngine = discountEngine;
        _salesReturnService = salesReturnService;
        _context = context;
        _logger = logger;
    }

    private string CurrentActorName =>
        User.FindFirst(ClaimTypes.Name)?.Value
        ?? User.FindFirst("username")?.Value
        ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
        ?? "أمين المستودع";

    public static IReadOnlyList<WarehouseDispatchOrderDto> RedactDispatchOrdersForPrincipal(
        IEnumerable<WarehouseDispatchOrderDto> orders,
        ClaimsPrincipal user)
    {
        if (ProductsController.HasPriceViewPermission(user))
        {
            return orders.ToList();
        }

        return orders.Select(o => new WarehouseDispatchOrderDto
        {
            Id = o.Id,
            InvoiceId = o.InvoiceId,
            InvoiceNumber = o.InvoiceNumber,
            WarehouseId = o.WarehouseId,
            WarehouseName = o.WarehouseName,
            CustomerName = o.CustomerName,
            CashierName = o.CashierName,
            ItemsSnapshot = StripPricesFromSnapshot(o.ItemsSnapshot),
            PreviousItemsSnapshot = o.PreviousItemsSnapshot != null ? StripPricesFromSnapshot(o.PreviousItemsSnapshot) : null,
            RevisionNumber = o.RevisionNumber,
            LastEditedAt = o.LastEditedAt,
            TotalQuantity = o.TotalQuantity,
            Status = o.Status,
            Notes = o.Notes,
            CreatedAt = o.CreatedAt,
            PreparedAt = o.PreparedAt,
            PreparedBy = o.PreparedBy,
            FulfilledAt = o.FulfilledAt,
            FulfilledBy = o.FulfilledBy,
            HandedOverAt = o.HandedOverAt,
            HandedOverBy = o.HandedOverBy,
            HandoverDriverId = o.HandoverDriverId,
            HandoverDriverName = o.HandoverDriverName,
            HandoverReference = o.HandoverReference,
            HandoverNotes = o.HandoverNotes,
            CancelledAt = o.CancelledAt,
            CancelledBy = o.CancelledBy,
            CancelReason = o.CancelReason
        }).ToList();
    }

    private static string StripPricesFromSnapshot(string snapshotJson)
    {
        if (string.IsNullOrWhiteSpace(snapshotJson)) return "[]";
        try
        {
            using var doc = JsonDocument.Parse(snapshotJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return "[]";
            var cleaned = new List<Dictionary<string, object?>>();
            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                if (elem.ValueKind != JsonValueKind.Object) continue;
                var row = new Dictionary<string, object?>();
                foreach (var prop in elem.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "unitPrice", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(prop.Name, "totalPrice", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(prop.Name, "lineTotal", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(prop.Name, "unitCost", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    row[prop.Name] = prop.Value.ValueKind switch
                    {
                        JsonValueKind.Number => prop.Value.TryGetDecimal(out var d) ? d : (object?)prop.Value.GetRawText(),
                        JsonValueKind.String => prop.Value.GetString(),
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        JsonValueKind.Null => null,
                        _ => prop.Value.GetRawText()
                    };
                }
                cleaned.Add(row);
            }
            return JsonSerializer.Serialize(cleaned);
        }
        catch
        {
            return snapshotJson;
        }
    }

    /// <summary>
    /// GET /api/warehouse/dispatches/queue or /api/warehouse/dispatch-orders
    /// Retrieves dispatch orders awaiting warehouse keeper approval or completed history.
    /// </summary>
    [HttpGet]
    [HttpGet("queue")]
    public async Task<ActionResult<IEnumerable<WarehouseDispatchOrderDto>>> GetDispatchQueue(
        [FromQuery] Guid? warehouseId,
        [FromQuery] string? status = null)
    {
        try
        {
            var queue = await _discountEngine.GetPendingDispatchOrdersAsync(warehouseId, status);
            return Ok(RedactDispatchOrdersForPrincipal(queue, User));
        }
        catch (ApplicationException ex)
        {
            var errorCode = ex.Message.Contains("ERR_WAREHOUSE_ACCESS_DENIED")
                ? "ERR_WAREHOUSE_ACCESS_DENIED"
                : ex.Message.Contains("ERR_BRANCH_ACCESS_DENIED")
                ? "ERR_BRANCH_ACCESS_DENIED"
                : "ERR_DISPATCH_QUEUE_FORBIDDEN";
            return StatusCode(403, new
            {
                errorCode,
                message = ex.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch warehouse dispatch queue");
            return StatusCode(500, new
            {
                errorCode = "ERR_INTERNAL_DISPATCH_QUEUE",
                message = "حدث خطأ أثناء تحميل طابور أوامر التجهيز بالمستودع"
            });
        }
    }

    /// <summary>
    /// POST /api/warehouse/dispatches/{id}/approve
    /// Confirms and releases warehouse dispatch order, deducting reserved stock and marking invoice fulfilled.
    /// </summary>
    [HttpPost("{id}/approve")]
    [HttpPost("approve/{id}")]
    public async Task<ActionResult<ApproveDispatchOrderResponse>> ApproveDispatchOrder(
        [FromRoute] Guid id,
        [FromBody] ApproveDispatchOrderRequest? request)
    {
        try
        {
            var req = request ?? new ApproveDispatchOrderRequest();
            var response = await _discountEngine.ApproveDispatchOrderAsync(id, req);
            return Ok(response);
        }
        catch (ApplicationException ex)
        {
            if (ex.Message.Contains("ERR_WAREHOUSE_ACCESS_DENIED") || ex.Message.Contains("ERR_BRANCH_ACCESS_DENIED"))
            {
                return StatusCode(403, new
                {
                    errorCode = ex.Message.Contains("ERR_WAREHOUSE_ACCESS_DENIED") ? "ERR_WAREHOUSE_ACCESS_DENIED" : "ERR_BRANCH_ACCESS_DENIED",
                    message = ex.Message
                });
            }
            return BadRequest(new
            {
                errorCode = "ERR_DISPATCH_APPROVAL_FAILED",
                message = ex.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to approve warehouse dispatch order {OrderId}", id);
            return StatusCode(500, new
            {
                errorCode = "ERR_INTERNAL_DISPATCH_APPROVAL",
                message = "حدث خطأ أثناء اعتماد وتجهيز أمر الصرف المستودعي"
            });
        }
    }

    /// <summary>
    /// POST /api/warehouse/dispatches/{id}/prepare
    /// Marks a pending dispatch order as PREPARED (picking complete; locks pre-dispatch cancel/edit).
    /// </summary>
    [HttpPost("{id}/prepare")]
    [HttpPost("prepare/{id}")]
    public async Task<ActionResult<WarehouseDispatchOrderDto>> MarkPrepared(
        [FromRoute] Guid id,
        [FromBody] MarkDispatchPreparedRequest? request)
    {
        try
        {
            var req = request ?? new MarkDispatchPreparedRequest();
            if (string.IsNullOrWhiteSpace(req.PreparedBy))
            {
                req.PreparedBy = CurrentActorName;
            }
            var dto = await _discountEngine.MarkDispatchPreparedAsync(id, req);
            return Ok(RedactDispatchOrdersForPrincipal(new[] { dto }, User)[0]);
        }
        catch (ApplicationException ex)
        {
            if (ex.Message.Contains("ERR_WAREHOUSE_ACCESS_DENIED") || ex.Message.Contains("ERR_BRANCH_ACCESS_DENIED"))
            {
                return StatusCode(403, new
                {
                    errorCode = ex.Message.Contains("ERR_WAREHOUSE_ACCESS_DENIED") ? "ERR_WAREHOUSE_ACCESS_DENIED" : "ERR_BRANCH_ACCESS_DENIED",
                    message = ex.Message
                });
            }
            var errorCode = ex.Message.Contains("ERR_DISPATCH_ORDER_CANCELLED")
                ? "ERR_DISPATCH_ORDER_CANCELLED"
                : ex.Message.Contains("ERR_ALREADY_PREPARED")
                ? "ERR_ALREADY_PREPARED"
                : ex.Message.Contains("ERR_ALREADY_APPROVED")
                ? "ERR_ALREADY_APPROVED"
                : "ERR_DISPATCH_PREP_FAILED";
            return BadRequest(new { errorCode, message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to mark warehouse dispatch order {OrderId} prepared", id);
            return StatusCode(500, new
            {
                errorCode = "ERR_INTERNAL_DISPATCH_PREP",
                message = "حدث خطأ أثناء تحديث حالة تجهيز الطلب"
            });
        }
    }

    /// <summary>
    /// GET /api/warehouse/dispatches/drivers
    /// Active delivery drivers in current tenant for handover selection.
    /// </summary>
    [HttpGet("drivers")]
    public async Task<ActionResult<IEnumerable<object>>> GetHandoverDrivers()
    {
        var list = await _context.Users
            .AsNoTracking()
            .Where(u => u.IsActive && u.Role == UserRole.Driver)
            .OrderBy(u => u.FullName)
            .Select(u => new { id = u.Id, fullName = u.FullName, phone = u.Phone })
            .ToListAsync();
        return Ok(list);
    }

    /// <summary>
    /// GET /api/warehouse/dispatches/returns
    /// Lists pending and inspected return receipt requests for the warehouse keeper.
    /// </summary>
    [HttpGet("returns")]
    public async Task<ActionResult<IEnumerable<RmaReturnResponseDto>>> GetWarehouseReturns(
        [FromQuery] string? decision = null,
        [FromQuery] Guid? warehouseId = null)
    {
        var items = await _salesReturnService.GetReturnsAsync(decision, warehouseId);
        return Ok(items);
    }

    /// <summary>
    /// POST /api/warehouse/dispatches/returns/{rmaId}/receive
    /// Confirms physical return receipt in warehouse with condition grading (SELLABLE / DAMAGED / PARTIAL).
    /// </summary>
    [HttpPost("returns/{rmaId:guid}/receive")]
    public async Task<ActionResult<RmaReturnResponseDto>> ReceiveWarehouseReturn(
        [FromRoute] Guid rmaId,
        [FromBody] ApproveSalesReturnRequestDto? request = null)
    {
        var result = await _salesReturnService.ApproveAndRestockReturnAsync(rmaId, request, CurrentActorName);
        if (!result.Success)
        {
            return StatusCode(result.StatusCode, new
            {
                errorCode = result.ErrorCode ?? "ERR_APPROVE_RMA_FAILED",
                message = result.Message ?? "حدث خطأ أثناء استلام وتصنيف المرتجع."
            });
        }
        return Ok(result.Data);
    }
}

