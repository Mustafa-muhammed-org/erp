using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services.Delivery;

public sealed class DeliverySyncBackgroundWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DeliverySyncBackgroundWorker> _logger;

    public DeliverySyncBackgroundWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<DeliverySyncBackgroundWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessPendingOutboxAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "DeliverySyncBackgroundWorker iteration error.");
            }

            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }

    private async Task ProcessPendingOutboxAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var deliveryService = scope.ServiceProvider.GetRequiredService<IDeliveryService>();

        var now = DateTime.UtcNow;
        var dueJobs = await context.DeliverySyncOutboxes
            .IgnoreQueryFilters()
            .Where(o => o.Status == DeliveryOutboxStatuses.Pending && o.NextAttemptAtUtc <= now)
            .OrderBy(o => o.NextAttemptAtUtc)
            .Take(25)
            .Select(o => new { o.Id, o.ShipmentId, o.OperationType })
            .ToListAsync(ct);

        foreach (var job in dueJobs)
        {
            if (ct.IsCancellationRequested) break;
            if (job.OperationType == DeliveryOutboxOperations.DispatchOrder)
            {
                await deliveryService.DispatchExternalShipmentPostCommitAsync(job.ShipmentId, ct);
            }
        }
    }
}
