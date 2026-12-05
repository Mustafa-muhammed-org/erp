using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Controllers;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using Xunit;

namespace ERP.Warehouse.Tests;

public class DispatchAndGoodsReceiptTests
{
    private static AuthorizationFilterContext CreateAuthFilterContext(ClaimsPrincipal user)
    {
        var httpContext = new DefaultHttpContext { User = user };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        return new AuthorizationFilterContext(actionContext, new List<IFilterMetadata>());
    }

    private static ClaimsPrincipal CreatePrincipal(UserRole role, IEnumerable<string> permissions)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new("tenant_id", Guid.NewGuid().ToString()),
            new(ClaimTypes.Role, role.ToString())
        };
        foreach (var perm in permissions)
        {
            claims.Add(new Claim("permissions", perm));
        }
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }

    [Theory]
    [InlineData("WAREHOUSE_DISPATCH", null, InvoiceSource.StandardInvoice, true)]
    [InlineData("WAREHOUSE_DISPATCH", null, InvoiceSource.POS, true)]
    [InlineData("IN_STORE", "WarehouseDispatch", InvoiceSource.StandardInvoice, true)]
    [InlineData("IN_STORE", "WAREHOUSE_DISPATCH", InvoiceSource.POS, true)]
    [InlineData("IN_STORE", null, InvoiceSource.StandardInvoice, false)]
    public void IsWarehouseDispatchRequest_MatchesBothDispenseModeAndFulfillmentMode_ForPosAndStandardInvoices(
        string dispenseMode,
        string? fulfillmentMode,
        InvoiceSource source,
        bool expected)
    {
        var req = new CreatePosInvoiceRequest
        {
            DispenseMode = dispenseMode,
            FulfillmentMode = fulfillmentMode,
            Source = source,
            WarehouseId = Guid.NewGuid(),
            TargetWarehouseId = Guid.NewGuid()
        };

        Assert.Equal(expected, DiscountEngineService.IsWarehouseDispatchRequest(req));
    }

    [Fact]
    public void WarehouseDispatchController_ExposesQueueAndOrdersRoutes_AndStripsPricesForStorekeeper()
    {
        var routes = typeof(WarehouseDispatchController)
            .GetCustomAttributes<RouteAttribute>(inherit: true)
            .Select(r => r.Template)
            .ToArray();

        Assert.Contains("api/warehouse/dispatches", routes);
        Assert.Contains("api/warehouse/dispatch-orders", routes);

        var rawSnapshot = JsonSerializer.Serialize(new[]
        {
            new
            {
                productId = Guid.NewGuid(),
                productName = "شاشة سامسونج",
                sku = "PRD-1001",
                quantity = 3,
                unitPrice = 250000m,
                totalPrice = 750000m,
                shelfLocation = "A-02"
            }
        });

        var sampleOrder = new WarehouseDispatchOrderDto
        {
            Id = Guid.NewGuid(),
            InvoiceId = Guid.NewGuid(),
            InvoiceNumber = "INV-1005",
            WarehouseId = Guid.NewGuid(),
            WarehouseName = "مخزن بغداد",
            CustomerName = "زبون المنصور",
            CashierName = "کاشیر",
            ItemsSnapshot = rawSnapshot,
            TotalQuantity = 3,
            Status = "PENDING"
        };

        var storekeeper = CreatePrincipal(UserRole.Storekeeper, Permissions.GetStorekeeperDefaults());
        var redactedList = WarehouseDispatchController.RedactDispatchOrdersForPrincipal(new[] { sampleOrder }, storekeeper);

        var keeperSnapshot = redactedList.Single().ItemsSnapshot;
        Assert.DoesNotContain("unitPrice", keeperSnapshot, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("totalPrice", keeperSnapshot, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PRD-1001", keeperSnapshot);
        Assert.Contains("A-02", keeperSnapshot);

        var owner = CreatePrincipal(UserRole.SuperAdmin, Permissions.GetAll());
        var ownerList = WarehouseDispatchController.RedactDispatchOrdersForPrincipal(new[] { sampleOrder }, owner);
        Assert.Contains("unitPrice", ownerList.Single().ItemsSnapshot, StringComparison.Ordinal);
    }

    [Fact]
    public void StorekeeperDefaults_IncludeReceivingManage_AndExcludePriceCostOrApproval()
    {
        var defaults = Permissions.GetStorekeeperDefaults();

        Assert.Contains(Permissions.Inventory.ReceivingManage, defaults);
        Assert.DoesNotContain(Permissions.Inventory.CostPriceView, defaults);
        Assert.DoesNotContain(Permissions.Inventory.PricesView, defaults);
        Assert.DoesNotContain(Permissions.Inventory.ApproveAdjustment, defaults);
    }

    [Fact]
    public void GoodsReceiptsController_AndBlindDtos_HaveAuthorizeAndZeroFinancialFields()
    {
        var classAuth = typeof(GoodsReceiptsController).GetCustomAttribute<AuthorizeAttribute>(inherit: true);
        Assert.NotNull(classAuth);

        var forbiddenPropNames = new[]
        {
            "UnitCost", "CostPrice", "SellingPrice", "NetTotal", "Subtotal", "TaxAmount", "DiscountAmount", "LineTotal"
        };

        var orderProps = typeof(GoodsReceiptOrderDto).GetProperties().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var itemProps = typeof(GoodsReceiptItemDto).GetProperties().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var forbidden in forbiddenPropNames)
        {
            Assert.DoesNotContain(forbidden, orderProps);
            Assert.DoesNotContain(forbidden, itemProps);
        }

        var sampleOrder = new GoodsReceiptOrder
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            WarehouseId = Guid.NewGuid(),
            Warehouse = new ERP.Warehouse.Api.Models.Warehouse { Id = Guid.NewGuid(), Name = "مخزن بغداد" },
            ReceiptNumber = "GRN-1001",
            SourceType = "PURCHASE_BILL",
            SourceReference = "PUR-20261203-1001",
            SupplierName = "شركة النور للتجارة",
            Status = GoodsReceiptStatuses.PendingReceipt,
            Items = new List<GoodsReceiptOrderItem>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    ProductId = Guid.NewGuid(),
                    Product = new Product { Id = Guid.NewGuid(), Sku = "PRD-1002", Name = "كابل شبكة", CostPrice = 5000m, SellingPrice = 9000m },
                    OrderedQuantity = 10m,
                    UnitCost = 5000m,
                    ShelfLocation = "B-03"
                }
            }
        };

        var dto = GoodsReceiptService.MapBlindDto(sampleOrder);
        Assert.Equal("GRN-1001", dto.ReceiptNumber);
        Assert.Equal("PUR-20261203-1001", dto.SourceReference);
        Assert.Single(dto.Items);
        Assert.Equal(10m, dto.Items[0].OrderedQuantity);
    }

    [Theory]
    [InlineData(typeof(GoodsReceiptsController), nameof(GoodsReceiptsController.GetGoodsReceipts), UserRole.Storekeeper, false)]
    [InlineData(typeof(GoodsReceiptsController), nameof(GoodsReceiptsController.ConfirmGoodsReceipt), UserRole.Storekeeper, false)]
    [InlineData(typeof(GoodsReceiptsController), nameof(GoodsReceiptsController.CreateGoodsReceipt), UserRole.Storekeeper, true)]
    [InlineData(typeof(GoodsReceiptsController), nameof(GoodsReceiptsController.GetGoodsReceipts), UserRole.Cashier, true)]
    [InlineData(typeof(GoodsReceiptsController), nameof(GoodsReceiptsController.ConfirmGoodsReceipt), UserRole.Cashier, true)]
    public async Task GoodsReceiptsEndpoints_EnforceStorekeeperReceivingAndBlockCashier(
        Type controllerType,
        string methodName,
        UserRole role,
        bool expectForbidden)
    {
        var method = controllerType.GetMethod(methodName);
        Assert.NotNull(method);
        var attr = method!.GetCustomAttributes<HasPermissionAttribute>(inherit: true).SingleOrDefault();
        Assert.NotNull(attr);

        var perms = role == UserRole.Storekeeper
            ? Permissions.GetStorekeeperDefaults()
            : Permissions.GetCashierDefaults();

        var filter = new PermissionAuthorizationFilter(attr!.Permission);
        var ctx = CreateAuthFilterContext(CreatePrincipal(role, perms));

        await filter.OnAuthorizationAsync(ctx);

        if (expectForbidden)
        {
            var forbidden = Assert.IsType<ObjectResult>(ctx.Result);
            Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
            Assert.Contains("ERR_FORBIDDEN_PERMISSION_DENIED", JsonSerializer.Serialize(forbidden.Value));
        }
        else
        {
            Assert.Null(ctx.Result);
        }
    }

    [Fact]
    public void FreeFormStockAndOpeningBalance_RequireAdminApproveAdjustmentPermission()
    {
        var storekeeper = CreatePrincipal(UserRole.Storekeeper, Permissions.GetStorekeeperDefaults());
        var owner = CreatePrincipal(UserRole.SuperAdmin, Permissions.GetAll());
        var delegatedAdmin = CreatePrincipal(UserRole.BranchManager, new[] { Permissions.Inventory.ApproveAdjustment });

        Assert.False(ProductsController.HasApproveAdjustmentPermission(storekeeper));
        Assert.True(ProductsController.HasApproveAdjustmentPermission(owner));
        Assert.True(ProductsController.HasApproveAdjustmentPermission(delegatedAdmin));
    }

    [Fact]
    public async Task PermissionFilter_SupportsLegacyInventoryManageAliasForReceiving()
    {
        var filter = new PermissionAuthorizationFilter(Permissions.Inventory.ReceivingManage);
        var legacyPrincipal = CreatePrincipal(UserRole.Storekeeper, new[] { "inventory.manage" });
        var ctx = CreateAuthFilterContext(legacyPrincipal);

        await filter.OnAuthorizationAsync(ctx);

        Assert.Null(ctx.Result);
    }

    [Fact]
    public void StorekeeperDefaults_ExcludeProductCatalogCreateEditDeleteAndIncludeReceiving()
    {
        var defaults = Permissions.GetStorekeeperDefaults().ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.DoesNotContain(Permissions.Inventory.ItemsCreate, defaults);
        Assert.DoesNotContain(Permissions.Inventory.ItemsEdit, defaults);
        Assert.DoesNotContain(Permissions.Inventory.ItemsDelete, defaults);
        Assert.DoesNotContain(Permissions.Warehouses.Manage, defaults);
        Assert.Contains(Permissions.Inventory.ReceivingManage, defaults);
        Assert.Contains(Permissions.Inventory.WarehousesManage, defaults);
        Assert.Contains(Permissions.Inventory.ItemsView, defaults);
    }

    [Fact]
    public void WarehouseFloorPlanService_MatchesShelvesAndAvoidsCollisions()
    {
        var shelf = new WarehouseShelf
        {
            Id = Guid.NewGuid(),
            WarehouseId = Guid.NewGuid(),
            Code = "A-01-01",
            Name = "رف الإلكترونيات",
            Zone = "الممر A"
        };

        var matchingEl = new WarehouseFloorElement
        {
            Id = Guid.NewGuid(),
            ElementType = "RACK",
            Code = "a-01-01",
            Label = "رف 1",
            PosX = 0,
            PosY = 0,
            WidthCells = 3,
            HeightCells = 2
        };

        var stockById = new WarehouseStock { ShelfId = shelf.Id, ShelfLocation = null, Quantity = 5 };
        var stockByLoc = new WarehouseStock { ShelfId = null, ShelfLocation = "A-01-01", Quantity = 3 };

        Assert.True(WarehouseFloorPlanService.ElementMatchesShelf(matchingEl, shelf));
        Assert.True(WarehouseFloorPlanService.StockMatchesShelfOrElement(stockById, shelf, matchingEl));
        Assert.True(WarehouseFloorPlanService.StockMatchesShelfOrElement(stockByLoc, shelf, matchingEl));

        var free = WarehouseFloorPlanService.FindFreeGridPosition(3, 2, 24, 16, new[] { matchingEl });
        Assert.NotNull(free);
        Assert.True(free!.Value.PosX >= 3 || free.Value.PosY >= 2);
    }

    [Fact]
    public void GoodsReceiptService_MapBlindDto_ResolvesFullNameAndOmitsCosts()
    {
        var order = new GoodsReceiptOrder
        {
            Id = Guid.NewGuid(),
            ReceiptNumber = "GRN-1001",
            SourceType = "PURCHASE_BILL",
            SourceReference = "PUR-20261203-01",
            SupplierName = "AL-RAFIDAIN WHOLESALE CO.",
            WarehouseId = Guid.NewGuid(),
            Warehouse = new ERP.Warehouse.Api.Models.Warehouse { Id = Guid.NewGuid(), Name = "مخزن بغداد" },
            Status = GoodsReceiptStatuses.Received,
            CreatedByName = "owner@mustafa-store0",
            ReceivedByName = "aloan@mustafa-store0",
            CreatedAtUtc = DateTime.UtcNow,
            ReceivedAtUtc = DateTime.UtcNow
        };

        var dto = GoodsReceiptService.MapBlindDto(order, "مصطفى", "علوان");
        Assert.Equal("علوان", dto.ReceivedByName);
        Assert.Equal("مصطفى", dto.CreatedByName);
        Assert.DoesNotContain("Cost", string.Join(",", typeof(GoodsReceiptOrderDto).GetProperties().Select(p => p.Name)));
        Assert.DoesNotContain("Price", string.Join(",", typeof(GoodsReceiptItemDto).GetProperties().Select(p => p.Name)));
    }

    [Fact]
    public async Task ProductsController_Storekeeper_BlockedFromCreateUpdateDelete()
    {
        var controller = new ProductsController(null!, null!, null!, null!, null!, null!, null!, null!)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = CreatePrincipal(UserRole.Storekeeper, Permissions.GetStorekeeperDefaults())
                }
            }
        };

        var createRes = await controller.CreateProduct(new ProductsController.CreateProductRequestDto { Name = "Test" });
        var createObj = Assert.IsType<ObjectResult>(createRes.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, createObj.StatusCode);

        var updateRes = await controller.UpdateProduct(Guid.NewGuid(), new Product { Name = "Updated" });
        var updateObj = Assert.IsType<ObjectResult>(updateRes.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, updateObj.StatusCode);

        var deleteRes = await controller.DeleteProduct(Guid.NewGuid());
        var deleteObj = Assert.IsType<ObjectResult>(deleteRes);
        Assert.Equal(StatusCodes.Status403Forbidden, deleteObj.StatusCode);
    }
}
