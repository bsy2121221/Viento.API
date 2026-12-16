using Dapper;
using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories.Support;
using Viento.Models.Common;
using Viento.Models.Support;

namespace Viento.DataAccess.Repositories.Support;

internal sealed class TicketRepository(IStoredProcedureExecutor sp) : ITicketRepository
{
    public async Task<TicketCreatedRecord> CreateAsync(TicketWrite v, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<TicketCreatedRecord>("[support].[usp_Ticket_Create]", new
        {
            v.UserId,
            RequesterType = (byte)v.RequesterType,
            v.RequesterName,
            v.RequesterMobile,
            v.RequesterEmail,
            v.SellerId,
            v.SellerName,
            v.OrderId,
            v.OrderNumber,
            v.SubOrderNumber,
            v.Category,
            v.Subject,
            Priority = (byte)v.Priority,
            v.Body,
            Attachments = Attachments(v.Attachments),
            v.MaxOpen,
        }, cancellationToken))!;

    public Task<TicketData?> GetAsync(string ticketNumber, long? userId, TicketRequesterType? requesterType, bool includeInternal,
        CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[support].[usp_Ticket_Get]", new
        {
            TicketNumber = ticketNumber,
            UserId = userId,
            RequesterType = (byte?)requesterType,
            IncludeInternal = includeInternal,
        }, async grid =>
        {
            var ticket = await grid.ReadSingleOrDefaultAsync<TicketRecord>();
            var messages = (await grid.ReadAsync<TicketMessageRecord>()).AsList();
            var attachments = (await grid.ReadAsync<TicketAttachmentRecord>()).AsList();
            return ticket is null ? null : new TicketData(ticket, messages, attachments);
        }, cancellationToken);

    public Task<PagedResult<TicketListRecord>> ListAsync(TicketListFilter f, PagedRequest paging, CancellationToken cancellationToken = default) =>
        sp.QueryPagedAsync<TicketListRecord>("[support].[usp_Ticket_List]", new
        {
            f.UserId,
            RequesterType = (byte?)f.RequesterType,
            f.Statuses,
            f.Category,
            Priority = (byte?)f.Priority,
            f.AssignedToUserId,
            f.Unassigned,
            f.Search,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, paging, cancellationToken);

    public Task<(IReadOnlyList<TicketStatusCountRecord> Statuses, TicketQueueCountRecord Queue)> CountsAsync(long? assignedToUserId,
        CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[support].[usp_Ticket_StatusCounts]", new { AssignedToUserId = assignedToUserId }, async grid =>
        {
            IReadOnlyList<TicketStatusCountRecord> statuses = (await grid.ReadAsync<TicketStatusCountRecord>()).AsList();
            var queue = await grid.ReadSingleOrDefaultAsync<TicketQueueCountRecord>() ?? new TicketQueueCountRecord();
            return (statuses, queue);
        }, cancellationToken);

    public async Task<TicketChangeResult> AddMessageAsync(TicketMessageWrite v, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<TicketChangeResult>("[support].[usp_Ticket_AddMessage]", new
        {
            v.TicketId,
            v.AuthorUserId,
            AuthorRole = (byte)v.AuthorRole,
            v.AuthorName,
            v.Body,
            v.IsInternal,
            NewStatus = (byte?)v.NewStatus,
            UserId = v.RequesterUserId,
            RequesterType = (byte?)v.RequesterType,
            Attachments = Attachments(v.Attachments),
        }, cancellationToken))!;

    public async Task<TicketChangeResult> UpdateAsync(TicketUpdateWrite v, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<TicketChangeResult>("[support].[usp_Ticket_Update]", new
        {
            v.TicketId,
            v.ByUserId,
            v.ByName,
            Status = (byte?)v.Status,
            Priority = (byte?)v.Priority,
            v.AssignToUserId,
            v.AssignToName,
            v.Unassign,
            v.Note,
            UserId = v.RequesterUserId,
            RequesterType = (byte?)v.RequesterType,
            RowVer = v.RowVer,
        }, cancellationToken))!;

    public Task<IReadOnlyList<ClosedTicketRecord>> CloseResolvedAsync(DateTime resolvedBefore, int top, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<ClosedTicketRecord>("[support].[usp_Ticket_CloseResolved]", new { ResolvedBefore = resolvedBefore, Top = top }, cancellationToken);

    public Task<TicketAttachmentRecord?> GetAttachmentAsync(string ticketNumber, long attachmentId, long? userId, TicketRequesterType? requesterType,
        bool includeInternal, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<TicketAttachmentRecord>("[support].[usp_TicketAttachment_Get]", new
        {
            TicketNumber = ticketNumber,
            AttachmentId = attachmentId,
            UserId = userId,
            RequesterType = (byte?)requesterType,
            IncludeInternal = includeInternal,
        }, cancellationToken);

    private static SqlMapper.ICustomQueryParameter Attachments(IReadOnlyList<TicketAttachmentWrite> files) =>
        Tvp.Create("[support].[TicketAttachmentTvp]", t =>
        {
            t.Columns.Add("FileKey", typeof(string));
            t.Columns.Add("FileName", typeof(string));
            t.Columns.Add("ContentType", typeof(string));
            t.Columns.Add("SizeBytes", typeof(long));
            t.Columns.Add("SortOrder", typeof(int));
        }, files.Select((f, i) => new object?[] { f.FileKey, f.FileName, f.ContentType, f.SizeBytes, i + 1 }));
}

internal sealed class ContactMessageRepository(IStoredProcedureExecutor sp) : IContactMessageRepository
{
    public async Task<long> CreateAsync(ContactMessageWrite v, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<long>("[support].[usp_ContactMessage_Create]", new
        {
            v.Name,
            v.Email,
            v.Phone,
            v.Subject,
            v.Message,
            v.UserId,
            v.IpHash,
        }, cancellationToken);

    public Task<ContactMessageListResponse> ListAsync(ContactMessageListQuery q, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[support].[usp_ContactMessage_List]", new
        {
            Status = (byte?)q.Status,
            q.Search,
            q.PageNumber,
            q.PageSize,
        }, async grid =>
        {
            var items = (await grid.ReadAsync<ContactMessageRecord>()).AsList();
            var total = await grid.ReadSingleAsync<int>();
            var newCount = await grid.ReadSingleAsync<int>();
            return new ContactMessageListResponse
            {
                Page = new PagedResult<ContactMessageRecord>(items, total, q.PageNumber, q.PageSize),
                NewCount = newCount,
            };
        }, cancellationToken);

    public Task SetStatusAsync(long id, ContactMessageStatus status, long by, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[support].[usp_ContactMessage_SetStatus]", new { Id = id, Status = (byte)status, By = by }, cancellationToken);
}
