using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using ERP.Warehouse.Api.Authorization;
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
    private readonly ILogger<WarehouseDispatchController> _logger;

    public WarehouseDispatchController(
        IDiscountEngineService discountEngine,
        ILogger<WarehouseDispatchController> logger)
    {
        _discountEngine = discountEngine;
        _logger = logger;
    }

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
            TotalQuantity = o.TotalQuantity,
            Status = o.Status,
            Notes = o.Notes,
            CreatedAt = o.CreatedAt,
            FulfilledAt = o.FulfilledAt,
            FulfilledBy = o.FulfilledBy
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
}

