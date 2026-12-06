using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Viento.Services.Support;

/// <summary>
/// Background job (every <see cref="SupportOptions.MaintenanceIntervalMinutes"/>): closes tickets that have been
/// resolved for <see cref="SupportOptions.AutoCloseDays"/> days without a reply from the requester.
/// </summary>
internal sealed class SupportMaintenanceWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<SupportOptions> options,
    ILogger<SupportMaintenanceWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.AutoCloseEnabled)
        {
            logger.LogInformation("Support auto-close is disabled (Support:AutoCloseEnabled = false).");
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, options.Value.MaintenanceIntervalMinutes)));
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var closed = await scope.ServiceProvider.GetRequiredService<ITicketService>().AutoCloseResolvedAsync(stoppingToken);
                if (closed > 0) logger.LogInformation("Support maintenance: {Count} resolved tickets closed automatically.", closed);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Support maintenance run failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
