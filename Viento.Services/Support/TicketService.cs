using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories;
using Viento.DataAccess.IRepositories.Commerce;
using Viento.DataAccess.IRepositories.Fulfilment;
using Viento.DataAccess.IRepositories.Identity;
using Viento.DataAccess.IRepositories.People;
using Viento.DataAccess.IRepositories.Support;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Common;
using Viento.Models.Sellers;
using Viento.Models.Support;
using Viento.Services.Infrastructure.Storage;
using Viento.Services.Notifications;
using Viento.Services.People;
using Viento.Services.Sellers;

namespace Viento.Services.Support;

/// <summary>Bound from the "Support" section.</summary>
public sealed class SupportOptions
{
    public const string SectionName = "Support";

    /// <summary>Resolved tickets without a reply from the requester are closed after this many days.</summary>
    public int AutoCloseDays { get; set; } = 7;

    public bool AutoCloseEnabled { get; set; } = true;

    /// <summary>How often the background job looks for resolved tickets to close.</summary>
    public int MaintenanceIntervalMinutes { get; set; } = 60;

    /// <summary>Files per message (photos or PDFs).</summary>
    public int MaxAttachments { get; set; } = 3;

    public long MaxAttachmentBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>Tickets a requester may have open (not resolved or closed) at the same time.</summary>
    public int MaxOpenTickets { get; set; } = 10;
}

/// <summary>
/// Support tickets: buyers and sellers raise a ticket (optionally about one of their orders) and talk to the VIENTO
/// support team (admins with support.manage). Agents reply, add internal notes, assign tickets to themselves and set
/// the priority and status. A requester's reply re-opens a ticket waiting for them or resolved; resolved tickets close
/// automatically after <see cref="SupportOptions.AutoCloseDays"/>. Attachments are private files checked by content.
/// </summary>
public interface ITicketService
{
    IReadOnlyList<TicketCategoryResponse> Categories(TicketRequesterType requesterType);

    Task<Result<TicketResponse>> CreateAsync(long userId, TicketRequesterType requesterType, CreateTicketRequest request,
        IReadOnlyList<UploadedFile> files, CancellationToken cancellationToken = default);

    Task<PagedResult<TicketListItemResponse>> ListMineAsync(long userId, TicketRequesterType requesterType, TicketListQuery query,
        CancellationToken cancellationToken = default);

    Task<Result<TicketResponse>> GetMineAsync(long userId, TicketRequesterType requesterType, string ticketNumber, CancellationToken cancellationToken = default);

    Task<Result<TicketResponse>> ReplyMineAsync(long userId, TicketRequesterType requesterType, string ticketNumber, TicketReplyRequest request,
        IReadOnlyList<UploadedFile> files, CancellationToken cancellationToken = default);

    Task<Result<TicketResponse>> CloseMineAsync(long userId, TicketRequesterType requesterType, string ticketNumber, CancellationToken cancellationToken = default);

    /// <param name="requesterType">The requester's own file (with <paramref name="userId"/>), or null for an admin.</param>
    Task<Result<FileDownload>> GetAttachmentAsync(long userId, TicketRequesterType? requesterType, string ticketNumber, long attachmentId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<TicketListItemResponse>> ListAsync(long adminUserId, AdminTicketListQuery query, CancellationToken cancellationToken = default);
    Task<TicketCountsResponse> CountsAsync(long adminUserId, CancellationToken cancellationToken = default);
    Task<Result<TicketResponse>> GetAsync(long adminUserId, string ticketNumber, CancellationToken cancellationToken = default);

    Task<Result<TicketResponse>> ReplyAsync(long adminUserId, string ticketNumber, AgentReplyRequest request, IReadOnlyList<UploadedFile> files,
        CancellationToken cancellationToken = default);

    Task<Result<TicketResponse>> UpdateAsync(long adminUserId, string ticketNumber, UpdateTicketRequest request, CancellationToken cancellationToken = default);

    /// <summary>Background job: closes tickets resolved more than AutoCloseDays ago. Returns how many were closed.</summary>
    Task<int> AutoCloseResolvedAsync(CancellationToken cancellationToken = default);
}

internal sealed class TicketService(
    ITicketRepository tickets,
    IOrderRepository orders,
    IFulfilmentRepository fulfilment,
    ISellerRepository sellers,
    IUserRepository users,
    IPersonRepository persons,
    IFileStorage storage,
    IOutboxRepository outbox,
    IUnitOfWork unitOfWork,
    IOptions<SupportOptions> options,
    ILogger<TicketService> logger) : ITicketService
{
    private const string SupportName = "VIENTO Support";

    private readonly SupportOptions _options = options.Value;

    private static readonly Error NotFound = Error.NotFound("Support.TicketNotFound", "Ticket not found.");
    private static readonly Error NotASeller = Error.Forbidden("Support.NotASeller", "Sign in with your seller account to contact seller support.");

    // ---------------------------------------------------------------- Requester (buyer or seller)

    public IReadOnlyList<TicketCategoryResponse> Categories(TicketRequesterType requesterType) =>
        (requesterType == TicketRequesterType.Seller ? TicketCategories.Seller : TicketCategories.Customer)
            .Select(c => new TicketCategoryResponse { Code = c, Label = TicketCategories.Label(c) })
            .ToList();

    public async Task<Result<TicketResponse>> CreateAsync(long userId, TicketRequesterType requesterType, CreateTicketRequest request,
        IReadOnlyList<UploadedFile> files, CancellationToken cancellationToken = default)
    {
        var category = (request.Category ?? string.Empty).Trim().ToLowerInvariant();
        var allowed = requesterType == TicketRequesterType.Seller ? TicketCategories.Seller : TicketCategories.Customer;
        if (!allowed.Contains(category)) return Error.Validation("Support.InvalidCategory", "Choose what your question is about.");
        var subject = (request.Subject ?? string.Empty).Trim();
        var message = (request.Message ?? string.Empty).Trim();
        if (subject.Length < 3) return Error.Validation("Support.SubjectRequired", "Enter a short subject.");
        if (message.Length < 5) return Error.Validation("Support.MessageRequired", "Describe the problem in a few words.");

        // Who is asking (snapshot for the support team and the notifications).
        var contact = await ContactAsync(userId, cancellationToken);
        long? sellerId = null;
        string? sellerName = null;
        if (requesterType == TicketRequesterType.Seller)
        {
            var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
            if (seller is null) return NotASeller;
            sellerId = seller.Id;
            sellerName = string.IsNullOrWhiteSpace(seller.StoreName) ? seller.SellerCode : seller.StoreName;
        }

        // The order must be the requester's own (buyers: the order; sellers: their part of it).
        long? orderId = null;
        string? orderNumber = null, subOrderNumber = null;
        if (requesterType == TicketRequesterType.Customer && !string.IsNullOrWhiteSpace(request.OrderNumber))
        {
            var order = await orders.GetAsync(Normalise(request.OrderNumber), userId, null, cancellationToken);
            if (order is null) return Error.Validation("Support.OrderNotFound", "We could not find that order in your account.");
            orderId = order.Order.Id;
            orderNumber = order.Order.OrderNumber;
        }
        else if (requesterType == TicketRequesterType.Seller)
        {
            if (!string.IsNullOrWhiteSpace(request.SubOrderNumber))
            {
                var so = await fulfilment.GetSellerOrderAsync(Normalise(request.SubOrderNumber), null, sellerId, cancellationToken);
                if (so is null) return Error.Validation("Support.OrderNotFound", "We could not find that order in your seller account.");
                orderId = so.SellerOrder.OrderId;
                orderNumber = so.SellerOrder.OrderNumber;
                subOrderNumber = so.SellerOrder.SubOrderNumber;
            }
            else if (!string.IsNullOrWhiteSpace(request.OrderNumber))
            {
                var order = await orders.GetAsync(Normalise(request.OrderNumber), null, sellerId, cancellationToken);
                if (order is null) return Error.Validation("Support.OrderNotFound", "We could not find that order in your seller account.");
                orderId = order.Order.Id;
                orderNumber = order.Order.OrderNumber;
                subOrderNumber = order.SellerOrders.FirstOrDefault()?.SubOrderNumber;
            }
        }

        var saved = await SaveFilesAsync(userId, files, cancellationToken);
        if (saved.IsFailure) return saved.Error;

        TicketCreatedRecord created;
        try
        {
            created = await WithUnitOfWorkAsync(async () =>
            {
                var r = await tickets.CreateAsync(new TicketWrite(userId, requesterType,
                    requesterType == TicketRequesterType.Seller ? sellerName ?? contact.Name : contact.Name, contact.Mobile, contact.Email, sellerId, sellerName,
                    orderId, orderNumber, subOrderNumber, category, Cap(subject, 200), TicketPriority.Normal, Cap(message, 4000), saved.Value,
                    _options.MaxOpenTickets), cancellationToken);
                await outbox.NotifyAsync(TemplateCodes.TicketCreated, Recipient(userId, contact), Link(requesterType, r.TicketNumber), cancellationToken,
                    ("ticketNumber", r.TicketNumber), ("subject", subject));
                // The VIENTO team: email to the admin inbox and a bell notification for every admin.
                await outbox.EnqueueAdminAlertAsync(TemplateCodes.AdminTicketNew, $"/admin/tickets/{r.TicketNumber}", cancellationToken,
                    ("ticketNumber", r.TicketNumber), ("subject", subject), ("category", TicketCategories.Label(category)),
                    ("requester", requesterType == TicketRequesterType.Seller ? sellerName ?? contact.Name : contact.Name),
                    ("requesterType", requesterType == TicketRequesterType.Seller ? "Seller" : "Customer"),
                    ("contact", string.Join(" / ", new[] { contact.Mobile, contact.Email }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } c ? c : "-"),
                    ("message", Cap(message, 1500)));
                return r;
            }, cancellationToken);
        }
        catch
        {
            await DeleteFilesAsync(saved.Value, cancellationToken);
            throw;
        }

        logger.LogInformation("Ticket {TicketNumber} ({Category}) raised by user {UserId} ({Type}).", created.TicketNumber, category, userId, requesterType);
        return await GetMineAsync(userId, requesterType, created.TicketNumber, cancellationToken);
    }

    public async Task<PagedResult<TicketListItemResponse>> ListMineAsync(long userId, TicketRequesterType requesterType, TicketListQuery query,
        CancellationToken cancellationToken = default)
    {
        var page = await tickets.ListAsync(new TicketListFilter
        {
            UserId = userId,
            RequesterType = requesterType,
            Statuses = StatusList(query.Statuses),
            Search = query.Search,
        }, query, cancellationToken);
        return MapList(page, null, admin: false);
    }

    public async Task<Result<TicketResponse>> GetMineAsync(long userId, TicketRequesterType requesterType, string ticketNumber,
        CancellationToken cancellationToken = default)
    {
        var data = await tickets.GetAsync(Normalise(ticketNumber), userId, requesterType, false, cancellationToken);
        return data is null ? NotFound : Map(data, userId, admin: false);
    }

    public async Task<Result<TicketResponse>> ReplyMineAsync(long userId, TicketRequesterType requesterType, string ticketNumber,
        TicketReplyRequest request, IReadOnlyList<UploadedFile> files, CancellationToken cancellationToken = default)
    {
        var message = (request.Message ?? string.Empty).Trim();
        if (message.Length == 0) return Error.Validation("Support.MessageRequired", "Write a message.");
        var data = await tickets.GetAsync(Normalise(ticketNumber), userId, requesterType, false, cancellationToken);
        if (data is null) return NotFound;
        if (data.Ticket.Status == TicketStatus.Closed)
            return Error.Conflict("Support.TicketClosed", "This ticket is closed. Please raise a new ticket if you still need help.");

        var saved = await SaveFilesAsync(userId, files, cancellationToken);
        if (saved.IsFailure) return saved.Error;
        try
        {
            await tickets.AddMessageAsync(new TicketMessageWrite(data.Ticket.Id, userId, TicketAuthorRole.Requester, data.Ticket.RequesterName,
                Cap(message, 4000), false, null, userId, requesterType, saved.Value), cancellationToken);
        }
        catch
        {
            await DeleteFilesAsync(saved.Value, cancellationToken);
            throw;
        }
        return await GetMineAsync(userId, requesterType, data.Ticket.TicketNumber, cancellationToken);
    }

    public async Task<Result<TicketResponse>> CloseMineAsync(long userId, TicketRequesterType requesterType, string ticketNumber,
        CancellationToken cancellationToken = default)
    {
        var data = await tickets.GetAsync(Normalise(ticketNumber), userId, requesterType, false, cancellationToken);
        if (data is null) return NotFound;
        if (data.Ticket.Status != TicketStatus.Closed)
            await tickets.UpdateAsync(new TicketUpdateWrite(data.Ticket.Id, userId, data.Ticket.RequesterName, TicketStatus.Closed, null, null, null,
                false, "Closed by the requester.", userId, requesterType, null), cancellationToken);
        return await GetMineAsync(userId, requesterType, data.Ticket.TicketNumber, cancellationToken);
    }

    public async Task<Result<FileDownload>> GetAttachmentAsync(long userId, TicketRequesterType? requesterType, string ticketNumber, long attachmentId,
        CancellationToken cancellationToken = default)
    {
        var admin = requesterType is null;
        var file = await tickets.GetAttachmentAsync(Normalise(ticketNumber), attachmentId, admin ? null : userId, requesterType, admin, cancellationToken);
        if (file is null) return Error.NotFound("Support.AttachmentNotFound", "File not found.");
        var stream = await storage.OpenReadAsync(file.FileKey, FileVisibility.Private, cancellationToken);
        return stream is null
            ? Error.NotFound("Support.AttachmentNotFound", "File not found.")
            : new FileDownload(stream, file.ContentType, file.FileName);
    }

    // ---------------------------------------------------------------- Support team (admin)

    public async Task<PagedResult<TicketListItemResponse>> ListAsync(long adminUserId, AdminTicketListQuery query, CancellationToken cancellationToken = default)
    {
        var assigned = query.Assigned?.Trim().ToLowerInvariant();
        var page = await tickets.ListAsync(new TicketListFilter
        {
            RequesterType = query.RequesterType,
            Statuses = StatusList(query.Statuses),
            Category = string.IsNullOrWhiteSpace(query.Category) ? null : query.Category.Trim().ToLowerInvariant(),
            Priority = query.Priority,
            AssignedToUserId = assigned == "me" ? adminUserId : null,
            Unassigned = assigned == "unassigned",
            Search = query.Search,
        }, query, cancellationToken);
        return MapList(page, adminUserId, admin: true);
    }

    public async Task<TicketCountsResponse> CountsAsync(long adminUserId, CancellationToken cancellationToken = default)
    {
        var (statuses, queue) = await tickets.CountsAsync(adminUserId, cancellationToken);
        int Count(TicketStatus s) => statuses.FirstOrDefault(x => x.Status == s)?.Count ?? 0;
        return new TicketCountsResponse
        {
            Open = Count(TicketStatus.Open),
            InProgress = Count(TicketStatus.InProgress),
            AwaitingRequester = Count(TicketStatus.AwaitingRequester),
            Resolved = Count(TicketStatus.Resolved),
            Closed = Count(TicketStatus.Closed),
            Unassigned = queue.Unassigned,
            AssignedToMe = queue.AssignedToMe,
        };
    }

    public async Task<Result<TicketResponse>> GetAsync(long adminUserId, string ticketNumber, CancellationToken cancellationToken = default)
    {
        var data = await tickets.GetAsync(Normalise(ticketNumber), null, null, true, cancellationToken);
        return data is null ? NotFound : Map(data, adminUserId, admin: true);
    }

    public async Task<Result<TicketResponse>> ReplyAsync(long adminUserId, string ticketNumber, AgentReplyRequest request,
        IReadOnlyList<UploadedFile> files, CancellationToken cancellationToken = default)
    {
        var message = (request.Message ?? string.Empty).Trim();
        if (message.Length == 0) return Error.Validation("Support.MessageRequired", "Write a message.");
        if (request.Status is TicketStatus.Open)
            return Error.Validation("Support.InvalidStatus", "Choose In progress, Waiting for reply, Resolved or Closed.");
        var data = await tickets.GetAsync(Normalise(ticketNumber), null, null, true, cancellationToken);
        if (data is null) return NotFound;
        var t = data.Ticket;
        if (t.Status == TicketStatus.Closed) return Error.Conflict("Support.TicketClosed", "This ticket is closed.");

        var agent = await ContactAsync(adminUserId, cancellationToken, SupportName);
        var saved = await SaveFilesAsync(adminUserId, files, cancellationToken);
        if (saved.IsFailure) return saved.Error;
        try
        {
            await WithUnitOfWorkAsync(async () =>
            {
                var change = await tickets.AddMessageAsync(new TicketMessageWrite(t.Id, adminUserId, TicketAuthorRole.Agent, agent.Name, Cap(message, 4000),
                    request.Internal, request.Status, null, null, saved.Value), cancellationToken);
                await NotifyRequesterAsync(t, change, request.Internal ? null : message, cancellationToken);
                return change;
            }, cancellationToken);
        }
        catch
        {
            await DeleteFilesAsync(saved.Value, cancellationToken);
            throw;
        }
        return await GetAsync(adminUserId, t.TicketNumber, cancellationToken);
    }

    public async Task<Result<TicketResponse>> UpdateAsync(long adminUserId, string ticketNumber, UpdateTicketRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.AssignToMe && request.Unassign) return Error.Validation("Support.InvalidAssignment", "Choose either assign to me or unassign.");
        var data = await tickets.GetAsync(Normalise(ticketNumber), null, null, true, cancellationToken);
        if (data is null) return NotFound;
        var t = data.Ticket;
        var agent = await ContactAsync(adminUserId, cancellationToken, SupportName);

        await WithUnitOfWorkAsync(async () =>
        {
            var change = await tickets.UpdateAsync(new TicketUpdateWrite(t.Id, adminUserId, agent.Name, request.Status, request.Priority,
                request.AssignToMe ? adminUserId : null, request.AssignToMe ? agent.Name : null, request.Unassign, request.Note?.Trim(), null, null,
                RowVersion.Decode(request.RowVersion)), cancellationToken);
            if (change.Changed && change.ToStatus == TicketStatus.Resolved && change.FromStatus != TicketStatus.Resolved)
                await NotifyRequesterAsync(t, change, request.Note?.Trim(), cancellationToken);
            return change;
        }, cancellationToken);
        return await GetAsync(adminUserId, t.TicketNumber, cancellationToken);
    }

    public async Task<int> AutoCloseResolvedAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.AutoCloseEnabled) return 0;
        var closed = await tickets.CloseResolvedAsync(DateTime.UtcNow.AddDays(-Math.Max(1, _options.AutoCloseDays)), 200, cancellationToken);
        return closed.Count;
    }

    // ---------------------------------------------------------------- Helpers

    /// <summary>An agent reply tells the requester; resolving sends the "resolved" message instead.</summary>
    private Task NotifyRequesterAsync(TicketRecord t, TicketChangeResult change, string? message, CancellationToken cancellationToken)
    {
        var contact = new Contact(t.RequesterName, t.RequesterMobile, t.RequesterEmail);
        var link = Link(t.RequesterType, t.TicketNumber);
        var snippet = Snippet(message);
        if (change.ToStatus == TicketStatus.Resolved && change.FromStatus != TicketStatus.Resolved)
            return outbox.NotifyAsync(TemplateCodes.TicketResolved, Recipient(t.UserId, contact), link, cancellationToken,
                ("ticketNumber", t.TicketNumber), ("subject", t.Subject), ("message", snippet));
        if (message is null) return Task.CompletedTask;
        return outbox.NotifyAsync(TemplateCodes.TicketReplied, Recipient(t.UserId, contact), link, cancellationToken,
            ("ticketNumber", t.TicketNumber), ("subject", t.Subject), ("message", snippet));
    }

    private sealed record Contact(string Name, string? Mobile, string? Email);

    private async Task<Contact> ContactAsync(long userId, CancellationToken cancellationToken, string fallbackName = "Customer")
    {
        var user = await users.GetAuthByIdAsync(userId, cancellationToken);
        PersonRecordView? person = null;
        if (user?.User.PersonId is long personId)
        {
            var p = await persons.GetByIdAsync(personId, cancellationToken);
            if (p is not null) person = new PersonRecordView(p.FirstName, p.LastName, p.Email);
        }
        var name = string.Join(' ', new[] { person?.FirstName, person?.LastName }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
        return new Contact(name.Length == 0 ? fallbackName : Cap(name, 150), user?.User.MobileE164, user?.User.Email ?? person?.Email);
    }

    private sealed record PersonRecordView(string? FirstName, string? LastName, string? Email);

    private static NotificationRecipient Recipient(long userId, Contact c) => new(userId, c.Mobile, c.Email, c.Name);

    private static string Link(TicketRequesterType type, string ticketNumber) =>
        type == TicketRequesterType.Seller ? $"/seller/tickets/{ticketNumber}" : $"/account/tickets/{ticketNumber}";

    private async Task<Result<IReadOnlyList<TicketAttachmentWrite>>> SaveFilesAsync(long userId, IReadOnlyList<UploadedFile> files,
        CancellationToken cancellationToken)
    {
        if (files.Count == 0) return Result.Success<IReadOnlyList<TicketAttachmentWrite>>([]);
        if (files.Count > _options.MaxAttachments)
            return Error.Validation("Support.TooManyFiles", $"Attach up to {_options.MaxAttachments} files.");
        var maxMb = _options.MaxAttachmentBytes / (1024 * 1024);

        // Check every file before saving any of them.
        var checkedFiles = new List<(byte[] Bytes, string ContentType, string FileName)>();
        foreach (var file in files)
        {
            if (file.Length <= 0) return Error.Validation("Support.EmptyFile", "One of the files is empty.");
            if (file.Length > _options.MaxAttachmentBytes)
                return Error.Validation("Support.FileTooLarge", $"Each file must be {maxMb} MB or smaller.");
            using var buffer = new MemoryStream((int)file.Length);
            await file.Content.CopyToAsync(buffer, cancellationToken);
            if (buffer.Length > _options.MaxAttachmentBytes)
                return Error.Validation("Support.FileTooLarge", $"Each file must be {maxMb} MB or smaller.");
            var bytes = buffer.ToArray();
            var contentType = UploadInspector.Sniff(bytes.AsSpan(0, Math.Min(bytes.Length, 16)));
            if (contentType is null) return Error.Validation("Support.InvalidFileType", "Attach JPG, PNG or WebP photos or PDF files only.");
            checkedFiles.Add((bytes, contentType, UploadInspector.SafeFileName(file.FileName, contentType)));
        }

        var saved = new List<TicketAttachmentWrite>();
        try
        {
            foreach (var (bytes, contentType, fileName) in checkedFiles)
            {
                await using var stream = new MemoryStream(bytes);
                var stored = await storage.SaveAsync(stream, "file" + UploadInspector.Extension(contentType), contentType, $"tickets/u{userId}",
                    FileVisibility.Private, cancellationToken);
                saved.Add(new TicketAttachmentWrite(stored.Key, fileName, contentType, stored.SizeBytes));
            }
        }
        catch
        {
            await DeleteFilesAsync(saved, cancellationToken);
            throw;
        }
        return Result.Success<IReadOnlyList<TicketAttachmentWrite>>(saved);
    }

    private async Task DeleteFilesAsync(IReadOnlyList<TicketAttachmentWrite> files, CancellationToken cancellationToken)
    {
        foreach (var f in files)
        {
            try
            {
                await storage.DeleteAsync(f.FileKey, FileVisibility.Private, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not delete the unused ticket attachment {Key}.", f.FileKey);
            }
        }
    }

    private static PagedResult<TicketListItemResponse> MapList(PagedResult<TicketListRecord> page, long? adminUserId, bool admin) =>
        new(page.Items.Select(t => new TicketListItemResponse
        {
            TicketNumber = t.TicketNumber,
            RequesterType = t.RequesterType,
            RequesterName = admin ? t.RequesterName : null,
            RequesterMobile = admin ? t.RequesterMobile : null,
            SellerName = t.SellerName,
            OrderNumber = t.OrderNumber,
            SubOrderNumber = t.SubOrderNumber,
            Category = t.Category,
            CategoryLabel = TicketCategories.Label(t.Category),
            Subject = t.Subject,
            Status = t.Status,
            Priority = t.Priority,
            AssignedToName = admin ? t.AssignedToName : null,
            AssignedToMe = admin && t.AssignedToUserId == adminUserId,
            MessageCount = t.MessageCount,
            LastMessageAt = t.LastMessageAt,
            LastReplyBy = t.LastReplyBy,
            CreatedAt = t.CreatedAt,
        }).ToList(), page.TotalCount, page.PageNumber, page.PageSize);

    private static TicketResponse Map(TicketData data, long viewerUserId, bool admin)
    {
        var t = data.Ticket;
        var basePath = admin ? "/admin/tickets" : t.RequesterType == TicketRequesterType.Seller ? "/seller/tickets" : "/me/tickets";
        var files = data.Attachments.ToLookup(a => a.MessageId);
        var closed = t.Status == TicketStatus.Closed;

        return new TicketResponse
        {
            TicketNumber = t.TicketNumber,
            RequesterType = t.RequesterType,
            RequesterName = t.RequesterName,
            RequesterMobile = admin ? t.RequesterMobile : null,
            RequesterEmail = admin ? t.RequesterEmail : null,
            SellerName = t.SellerName,
            OrderNumber = t.OrderNumber,
            SubOrderNumber = t.SubOrderNumber,
            Category = t.Category,
            CategoryLabel = TicketCategories.Label(t.Category),
            Subject = t.Subject,
            Status = t.Status,
            Priority = t.Priority,
            AssignedToName = admin ? t.AssignedToName : null,
            AssignedToMe = admin && t.AssignedToUserId == viewerUserId,
            CreatedAt = t.CreatedAt,
            LastMessageAt = t.LastMessageAt,
            FirstResponseAt = t.FirstResponseAt,
            ResolvedAt = t.ResolvedAt,
            ClosedAt = t.ClosedAt,
            RowVersion = RowVersion.Encode(t.RowVer),
            Messages = data.Messages.Select(m => new TicketMessageResponse
            {
                Id = m.Id,
                AuthorRole = m.AuthorRole,
                AuthorName = m.AuthorRole == TicketAuthorRole.Requester
                    ? m.AuthorName ?? t.RequesterName
                    : admin ? m.AuthorName ?? SupportName : SupportName,
                IsMine = m.AuthorUserId == viewerUserId && m.AuthorRole == (admin ? TicketAuthorRole.Agent : TicketAuthorRole.Requester),
                Body = m.Body,
                IsInternal = m.IsInternal,
                CreatedAt = m.CreatedAt,
                Attachments = files[m.Id].Select(a => new TicketAttachmentResponse
                {
                    Id = a.Id,
                    FileName = a.FileName,
                    ContentType = a.ContentType,
                    SizeBytes = a.SizeBytes,
                    Url = $"{basePath}/{t.TicketNumber}/attachments/{a.Id}",
                }).ToList(),
            }).ToList(),
            Actions = closed ? [] : admin ? ["reply", "note", "assign", "priority", "status"] : ["reply", "close"],
        };
    }

    /// <summary>"open,inProgress" or "1,2" -> "1,2" for the procedure; unknown values are ignored.</summary>
    private static string? StatusList(string? statuses)
    {
        if (string.IsNullOrWhiteSpace(statuses)) return null;
        var values = statuses.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => Enum.TryParse<TicketStatus>(s, true, out var v) && Enum.IsDefined(v) ? (byte?)v : null)
            .Where(v => v is not null)
            .Distinct()
            .ToList();
        return values.Count == 0 ? null : string.Join(',', values);
    }

    private static string Snippet(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return string.Empty;
        var text = message.Trim();
        return text.Length <= 300 ? text : text[..297].TrimEnd() + "...";
    }

    private static string Cap(string value, int max) => value.Length <= max ? value : value[..max];

    private static string Normalise(string value) => (value ?? string.Empty).Trim().ToUpperInvariant();

    private async Task<T> WithUnitOfWorkAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var result = await work();
            await unitOfWork.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }
}
