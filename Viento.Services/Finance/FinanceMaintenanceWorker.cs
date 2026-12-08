using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Viento.Services.Finance;

/// <summary>
/// Background job (every <see cref="FinanceOptions.PostingIntervalMinutes"/>): posts delivered seller orders whose
/// return window has closed to the seller ledger, and on the weekly settlement day generates the settlements.
/// Both steps are idempotent, so several API servers or restarts never post or settle twice.
/// </summary>
internal sealed class FinanceMaintenanceWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<FinanceOptions> options,
    ILogger<FinanceMaintenanceWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.PostingEnabled && !o.AutoSettlementEnabled)
        {
            logger.LogInformation("Finance job is disabled (Finance:PostingEnabled and Finance:AutoSettlementEnabled are false).");
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(5, o.PostingIntervalMinutes)));
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var finance = scope.ServiceProvider.GetRequiredService<IFinanceService>();
                if (o.PostingEnabled)
                {
                    var run = await finance.RunPostingAsync(null, stoppingToken);
                    if (run.Failed > 0) logger.LogWarning("Finance job: {Failed} of {Checked} seller orders could not be posted.", run.Failed, run.Checked);
                }
                if (o.AutoSettlementEnabled)
                {
                    var created = await finance.RunScheduledSettlementAsync(stoppingToken);
                    if (created > 0) logger.LogInformation("Finance job: weekly run generated {Count} settlements.", created);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Finance job run failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
