using ERP.Warehouse.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace ERP.Warehouse.Api.Services;

public class ExpiryScannerBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ExpiryScannerBackgroundService> _logger;

    public ExpiryScannerBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<ExpiryScannerBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(25), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var batchService = scope.ServiceProvider.GetRequiredService<IInventoryBatchService>();

                var tenantIds = await db.InventoryBatches
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(b => b.TenantId.HasValue && b.RemainingQuantity > 0m)
                    .Select(b => b.TenantId!.Value)
                    .Distinct()
                    .ToListAsync(stoppingToken);

                foreach (var tenantId in tenantIds)
                {
                    if (stoppingToken.IsCancellationRequested) break;
                    try
                    {
                        await batchService.ScanTenantBatchesAsync(tenantId, stoppingToken);
                    }
                    catch (Exception tenantEx)
                    {
                        _logger.LogWarning(tenantEx, "ExpiryScanner failed for tenant {TenantId}", tenantId);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "ExpiryScannerBackgroundService tick encountered an error.");
            }

            await Task.Delay(TimeSpan.FromMinutes(30), stoppingToken);
        }
    }
}
