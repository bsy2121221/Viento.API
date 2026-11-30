using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.IRepositories.Commerce;

namespace Viento.Services.Commerce;

/// <summary>
/// Background job (every <see cref="CheckoutOptions.MaintenanceIntervalSeconds"/>):
/// 1. releases stock reservations of abandoned checkouts (inventory.usp_Reservation_ExpireStale),
/// 2. marks those checkout sessions expired,
/// 3. asks the gateway about online payments still pending after a few minutes (missed webhook fallback).
/// </summary>
internal sealed class CheckoutMaintenanceWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<CheckoutOptions> options,
    ILogger<CheckoutMaintenanceWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the app start (and the database be reachable) before the first run.
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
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
                logger.LogError(ex, "Checkout maintenance run failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var inventory = scope.ServiceProvider.GetRequiredService<IInventoryRepository>();
        var orders = scope.ServiceProvider.GetRequiredService<IOrderRepository>();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        var released = await inventory.ExpireStaleAsync(500, cancellationToken);
        var expired = await orders.ExpireStaleSessionsAsync(500, cancellationToken);
        var placed = await payments.ReconcileAsync(cancellationToken);

        if (released + expired + placed > 0)
            logger.LogInformation("Checkout maintenance: {Released} reservation lines released, {Expired} sessions expired, {Placed} orders placed by reconciliation.",
                released, expired, placed);
    }
}
