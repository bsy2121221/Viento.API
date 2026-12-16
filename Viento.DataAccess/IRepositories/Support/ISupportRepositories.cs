using Viento.Models.Common;
using Viento.Models.Support;

namespace Viento.DataAccess.IRepositories.Support;

/// <summary>support schema: tickets, their messages and attachments.</summary>
public interface ITicketRepository
{
    Task<TicketCreatedRecord> CreateAsync(TicketWrite values, CancellationToken cancellationToken = default);

    /// <param name="userId">Requester view: the requester's user id (with <paramref name="requesterType"/>). Admin: null.</param>
    Task<TicketData?> GetAsync(string ticketNumber, long? userId, TicketRequesterType? requesterType, bool includeInternal,
        CancellationToken cancellationToken = default);

    Task<PagedResult<TicketListRecord>> ListAsync(TicketListFilter filter, PagedRequest paging, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<TicketStatusCountRecord> Statuses, TicketQueueCountRecord Queue)> CountsAsync(long? assignedToUserId,
        CancellationToken cancellationToken = default);

    Task<TicketChangeResult> AddMessageAsync(TicketMessageWrite values, CancellationToken cancellationToken = default);

    Task<TicketChangeResult> UpdateAsync(TicketUpdateWrite values, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ClosedTicketRecord>> CloseResolvedAsync(DateTime resolvedBefore, int top, CancellationToken cancellationToken = default);

    Task<TicketAttachmentRecord?> GetAttachmentAsync(string ticketNumber, long attachmentId, long? userId, TicketRequesterType? requesterType,
        bool includeInternal, CancellationToken cancellationToken = default);
}

/// <summary>support.ContactMessages: the storefront Contact us form.</summary>
public interface IContactMessageRepository
{
    Task<long> CreateAsync(ContactMessageWrite values, CancellationToken cancellationToken = default);

    Task<ContactMessageListResponse> ListAsync(ContactMessageListQuery query, CancellationToken cancellationToken = default);

    Task SetStatusAsync(long id, ContactMessageStatus status, long by, CancellationToken cancellationToken = default);
}
