using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.DataAccess.IRepositories;

namespace Viento.Services.Infrastructure.Outbox;

/// <summary>Bound from the "Outbox" section.</summary>
public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    /// <summary>Off until the dbo.OutboxMessages script has been run on the database.</summary>
    public bool Enabled { get; set; }
    public int PollIntervalSeconds { get; set; } = 10;
    public int BatchSize { get; set; } = 20;
    public int LockSeconds { get; set; } = 60;
    public int MaxAttempts { get; set; } = 5;
}

/// <summary>Background worker: claims due outbox messages and passes each one to its handler.</summary>
internal sealed class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    IOptions<OutboxOptions> options,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    private readonly OutboxOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            logger.LogInformation("Outbox dispatcher is disabled (Outbox:Enabled = false).");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.PollIntervalSeconds));
        do
        {
            try
            {
                await DispatchBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Outbox dispatch cycle failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task DispatchBatchAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IOutboxRepository>();
        var handlers = scope.ServiceProvider.GetServices<IOutboxMessageHandler>()
            .ToDictionary(h => h.MessageType, StringComparer.Ordinal);

        var messages = await repository.ClaimPendingAsync(_options.BatchSize, _options.LockSeconds, cancellationToken);
        foreach (var message in messages)
        {
            if (!handlers.TryGetValue(message.Type, out var handler))
            {
                logger.LogWarning("No handler for outbox message type {Type} (id {Id}).", message.Type, message.Id);
                await repository.MarkFailedAsync(message.Id, $"No handler registered for '{message.Type}'.", _options.MaxAttempts, cancellationToken);
                continue;
            }

            try
            {
                await handler.HandleAsync(message, cancellationToken);
                await repository.MarkProcessedAsync(message.Id, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Outbox message {Id} ({Type}) failed on attempt {Attempt}.", message.Id, message.Type, message.Attempts);
                await repository.MarkFailedAsync(message.Id, ex.Message, _options.MaxAttempts, cancellationToken);
            }
        }
    }
}
