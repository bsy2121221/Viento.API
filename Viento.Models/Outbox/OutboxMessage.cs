namespace Viento.Models.Outbox;

/// <summary>A row in dbo.OutboxMessages: an event saved in the same transaction as the business change, processed later.</summary>
public sealed class OutboxMessage
{
    public long Id { get; init; }
    public Guid MessageId { get; init; }
    public string Type { get; init; } = string.Empty;
    public string Payload { get; init; } = string.Empty;
    public DateTime OccurredAt { get; init; }
    public int Attempts { get; init; }
}
