using Viento.Models.Common;

namespace Viento.Models.Audit;

/// <summary>One audit entry to write (audit.usp_Audit_Write). Never put secrets in OldValues / NewValues.</summary>
public sealed record AuditWrite(
    long? UserId,
    string? UserName,
    string Action,
    string? EntityType,
    string? EntityId,
    string? OldValues = null,
    string? NewValues = null,
    int? StatusCode = null,
    string? CorrelationId = null,
    string? IpHash = null);

/// <summary>audit.usp_Audit_List row.</summary>
public sealed class AuditEntryRecord
{
    public long Id { get; init; }
    public long? UserId { get; init; }
    public string? UserName { get; init; }
    public string Action { get; init; } = string.Empty;
    public string? EntityType { get; init; }
    public string? EntityId { get; init; }
    public string? OldValues { get; init; }
    public string? NewValues { get; init; }
    public short? StatusCode { get; init; }
    public string? CorrelationId { get; init; }
    public DateTime At { get; init; }
}

public sealed class AuditListFilter
{
    public long? UserId { get; init; }
    public string? EntityType { get; init; }
    public string? EntityId { get; init; }
    public string? Action { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public bool FailedOnly { get; init; }
    public string? Search { get; init; }
}

/// <summary>
/// Audit log. userId, entityType (e.g. settlements, sellers, products), entityId, action (contains, e.g. "mark-paid"),
/// from / to (dates, India time, "to" inclusive), failedOnly (requests that were refused), search.
/// </summary>
public sealed class AuditListQuery : PagedRequest
{
    public long? UserId { get; init; }
    public string? EntityType { get; init; }
    public string? EntityId { get; init; }
    public string? Action { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public bool FailedOnly { get; init; }
    public string? Search { get; init; }

    public AuditListQuery()
    {
        SortDir = "desc";
        PageSize = 50;
    }
}
