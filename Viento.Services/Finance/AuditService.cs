using Microsoft.Extensions.Options;
using Viento.DataAccess.IRepositories.Finance;
using Viento.Models.Audit;
using Viento.Models.Common;

namespace Viento.Services.Finance;

/// <summary>Reads the admin audit log (SuperAdmin) and writes entries for the API's audit filter.</summary>
public interface IAuditService
{
    Task WriteAsync(AuditWrite entry, CancellationToken cancellationToken = default);
    Task<PagedResult<AuditEntryRecord>> ListAsync(AuditListQuery query, CancellationToken cancellationToken = default);
}

internal sealed class AuditService(IAuditRepository audit, IOptions<FinanceOptions> options) : IAuditService
{
    public Task WriteAsync(AuditWrite entry, CancellationToken cancellationToken = default) => audit.WriteAsync(entry, cancellationToken);

    public Task<PagedResult<AuditEntryRecord>> ListAsync(AuditListQuery q, CancellationToken cancellationToken = default)
    {
        var offset = options.Value.UtcOffsetMinutes;
        return audit.ListAsync(new AuditListFilter
        {
            UserId = q.UserId,
            EntityType = Trim(q.EntityType)?.ToLowerInvariant(),
            EntityId = Trim(q.EntityId),
            Action = Trim(q.Action),
            From = ReportPeriods.FromUtc(q.From, offset),
            To = ReportPeriods.ToUtcExclusive(q.To, offset),
            FailedOnly = q.FailedOnly,
            Search = Trim(q.Search),
        }, q, cancellationToken);
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
