using System.Reflection;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Controllers;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Xunit;

namespace ERP.Warehouse.Tests;

public class RepairWorkshopTests
{
    [Fact]
    public void ComputeTicketTotals_ExcludesReversedPartsAndRejectsDiscountOverflow()
    {
        var parts = new[]
        {
            (RepairPartStatuses.Posted, 12000.0000m, 18000.0000m),
            (RepairPartStatuses.Reversed, 5000.0000m, 8000.0000m),
            (RepairPartStatuses.Reversal, 5000.0000m, 8000.0000m),
            (RepairPartStatuses.Posted, 3500.5000m, 5000.2500m)
        };

        var (cost, charge, total, err) = RepairService.ComputeTicketTotals(parts, laborFee: 10000m, discountAmount: 1000.25m);
        Assert.Null(err);
        Assert.Equal(15500.5000m, cost);
        Assert.Equal(23000.2500m, charge);
        Assert.Equal(32000.0000m, total);

        var (_, _, _, discountErr) = RepairService.ComputeTicketTotals(parts, laborFee: 5000m, discountAmount: 50000m);
        Assert.Equal("ERR_REPAIR_DISCOUNT_EXCEEDS_TOTAL", discountErr);

        var (_, _, _, negativeErr) = RepairService.ComputeTicketTotals(parts, laborFee: -1m, discountAmount: 0m);
        Assert.Equal("ERR_REPAIR_INVALID_AMOUNT", negativeErr);
    }

    [Fact]
    public void IsValidStatusTransition_EnforcesWorkflowLifecycle()
    {
        Assert.True(RepairService.IsValidStatusTransition(RepairTicketStatuses.Received, RepairTicketStatuses.InProgress));
        Assert.True(RepairService.IsValidStatusTransition(RepairTicketStatuses.InProgress, RepairTicketStatuses.AwaitingApproval));
        Assert.True(RepairService.IsValidStatusTransition(RepairTicketStatuses.AwaitingApproval, RepairTicketStatuses.ReadyForPickup));
        Assert.True(RepairService.IsValidStatusTransition(RepairTicketStatuses.ReadyForPickup, RepairTicketStatuses.InProgress));

        Assert.False(RepairService.IsValidStatusTransition(RepairTicketStatuses.InProgress, RepairTicketStatuses.Delivered));
        Assert.False(RepairService.IsValidStatusTransition(RepairTicketStatuses.Delivered, RepairTicketStatuses.ReadyForPickup));
        Assert.False(RepairService.IsValidStatusTransition(RepairTicketStatuses.Cancelled, RepairTicketStatuses.InProgress));
    }

    [Fact]
    public void ComputeMetrics_IncludesRepairRevenueAndPartsCostInNetProfit()
    {
        var report = ProfitabilityEngineService.ComputeMetrics(
            periodStartUtc: new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            periodEndExclusiveUtc: new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc),
            branchId: null,
            grossSales: 100000m + 45000m,
            netSalesExclTax: 100000m + 45000m,
            collectedSales: 145000m,
            creditAndInstallmentSales: 0m,
            totalReturnsDeducted: 0m,
            totalCogs: 60000m + 15000m,
            expenseSlices: Array.Empty<ProfitabilityEngineService.ExpenseSliceInput>(),
            quickCashExpensesAmount: 5000m,
            quickByBranch: new Dictionary<Guid, decimal>(),
            unlinkedExpiryLoss: 0m,
            unlinkedShrinkageLoss: 0m,
            unlinkedDamageLoss: 0m,
            totalTreasuryLiquidity: 200000m,
            branchNames: new Dictionary<Guid, string>(),
            budgetStatuses: new List<ExpenseBudgetStatusDto>(),
            repairRevenue: 45000m,
            repairPartsCost: 15000m,
            repairLaborRevenue: 20000m);

        Assert.Equal(45000m, report.RepairRevenue);
        Assert.Equal(15000m, report.RepairPartsCost);
        Assert.Equal(20000m, report.RepairLaborRevenue);
        Assert.Equal(70000m, report.GrossProfit);
        Assert.Equal(65000m, report.TrueNetProfit);
    }

    [Fact]
    public void RepairsController_RequiresAuthorizePlanFeatureAndGranularPermissions()
    {
        var type = typeof(RepairsController);
        Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>());
        var planAttr = type.GetCustomAttribute<RequiresPlanFeatureAttribute>();
        Assert.NotNull(planAttr);
        Assert.Equal(PlanFeatureKeys.MaintenanceWorkshop, planAttr!.FeatureKey);

        Assert.Equal(Permissions.Repairs.View, type.GetMethod(nameof(RepairsController.GetTickets))!.GetCustomAttribute<HasPermissionAttribute>()!.Permission);
        Assert.Equal(Permissions.Repairs.Create, type.GetMethod(nameof(RepairsController.CreateTicket))!.GetCustomAttribute<HasPermissionAttribute>()!.Permission);
        Assert.Equal(Permissions.Repairs.Manage, type.GetMethod(nameof(RepairsController.AddPart))!.GetCustomAttribute<HasPermissionAttribute>()!.Permission);
        Assert.Equal(Permissions.Repairs.Manage, type.GetMethod(nameof(RepairsController.ReversePart))!.GetCustomAttribute<HasPermissionAttribute>()!.Permission);
        Assert.Equal(Permissions.Repairs.Deliver, type.GetMethod(nameof(RepairsController.DeliverAndPay))!.GetCustomAttribute<HasPermissionAttribute>()!.Permission);
        Assert.Equal(Permissions.Repairs.Cancel, type.GetMethod(nameof(RepairsController.CancelTicket))!.GetCustomAttribute<HasPermissionAttribute>()!.Permission);

        Assert.Contains(Permissions.Repairs.Deliver, Permissions.GetAll());
        Assert.Contains(Permissions.Repairs.Deliver, Permissions.GetCashierDefaults());
        Assert.Contains(Permissions.Repairs.Manage, Permissions.GetStorekeeperDefaults());
        Assert.Contains(Permissions.Repairs.View, Permissions.GetAccountantDefaults());
    }
}
