using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Viento.Services.Fulfilment;

/// <summary>
/// Background job (every <see cref="FulfilmentOptions.MaintenanceIntervalSeconds"/>):
/// 1. cancels and refunds seller orders not accepted within the SLA (<see cref="FulfilmentOptions.AcceptSlaHours"/>),
/// 2. sends new gateway refunds, retries failed ones and checks pending ones,
/// 3. checks tracking with the provider for parcels without a recent webhook (missed webhook fallback).
/// 4. quotes missing shipping estimates and registers seller pickup locations that are pending or due for a retry.
/// </summary>
internal sealed class FulfilmentMaintenanceWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<FulfilmentOptions> options,
    ILogger<FulfilmentMaintenanceWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(15, options.Value.MaintenanceIntervalSeconds)));
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Fulfilment maintenance run failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        // Each step gets its own scope (and so its own unit of work).
        int cancelled, refunded, tracked, estimated;
        await using (var scope = scopeFactory.CreateAsyncScope())
            cancelled = await scope.ServiceProvider.GetRequiredService<IFulfilmentService>().AutoCancelOverdueAsync(cancellationToken);
        await using (var scope = scopeFactory.CreateAsyncScope())
            refunded = await scope.ServiceProvider.GetRequiredService<IRefundService>().ProcessDueAsync(cancellationToken);
        await using (var scope = scopeFactory.CreateAsyncScope())
            tracked = await scope.ServiceProvider.GetRequiredService<IFulfilmentService>().PollTrackingAsync(cancellationToken);
        // Seller parcels whose courier rate could not be quoted when the order was placed.
        await using (var scope = scopeFactory.CreateAsyncScope())
            estimated = await scope.ServiceProvider.GetRequiredService<IShippingCostService>().EstimatePendingAsync(null, cancellationToken);
        // Seller pickup locations not registered yet / due for a retry (never throws).
        int pickups;
        await using (var scope = scopeFactory.CreateAsyncScope())
            pickups = await scope.ServiceProvider.GetRequiredService<ISellerPickupService>().SyncDueAsync(cancellationToken);

        if (cancelled + refunded + tracked + estimated + pickups > 0)
            logger.LogInformation("Fulfilment maintenance: {Cancelled} orders auto-cancelled, {Refunded} refunds completed, {Tracked} tracking updates, {Estimated} shipping estimates, {Pickups} seller pickup locations registered.",
                cancelled, refunded, tracked, estimated, pickups);
    }
}
