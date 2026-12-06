using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Common;
using Viento.Models.Support;
using Viento.Services.Sellers;
using Viento.Services.Support;

namespace Viento.API.Controllers.V1.Support;

/// <summary>Turns the uploaded form files into service uploads and disposes their streams afterwards.</summary>
internal static class TicketFiles
{
    /// <summary>3 files of 5 MB plus the form fields.</summary>
    public const long MaxRequestBytes = 16 * 1024 * 1024;

    public static async Task<T> WithFilesAsync<T>(IReadOnlyList<IFormFile>? files, Func<IReadOnlyList<UploadedFile>, Task<T>> action)
    {
        var streams = new List<Stream>();
        try
        {
            var uploads = new List<UploadedFile>();
            foreach (var file in files ?? [])
            {
                var stream = file.OpenReadStream();
                streams.Add(stream);
                uploads.Add(new UploadedFile(stream, file.FileName, file.Length));
            }
            return await action(uploads);
        }
        finally
        {
            foreach (var s in streams) await s.DisposeAsync();
        }
    }
}

/// <summary>
/// The signed-in customer's support tickets (help with an order, delivery, return, payment or the account).
/// Create and reply are multipart forms: the fields plus up to 3 files named "files" (JPG, PNG, WebP or PDF, 5 MB each).
/// </summary>
[Route(ApiRoutes.V1 + "/me/tickets")]
[Authorize(Policy = Policies.Customer)]
public sealed class MeTicketsController(ICurrentUser currentUser, ITicketService tickets) : ApiControllerBase
{
    private const TicketRequesterType Type = TicketRequesterType.Customer;

    /// <summary>The topics a customer can raise a ticket about.</summary>
    [HttpGet("categories")]
    [ProducesResponseType<IReadOnlyList<TicketCategoryResponse>>(StatusCodes.Status200OK)]
    public IActionResult Categories() => Ok(tickets.Categories(Type));

    /// <summary>My tickets, latest activity first. statuses: e.g. "open,inProgress,awaitingRequester" or "resolved,closed".</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<TicketListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] TicketListQuery query, CancellationToken cancellationToken) =>
        Ok(await tickets.ListMineAsync(currentUser.RequiredUserId, Type, query, cancellationToken));

    /// <summary>Raises a ticket. orderNumber (optional) links it to one of your orders.</summary>
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(TicketFiles.MaxRequestBytes)]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Create([FromForm] CreateTicketRequest request, [FromForm] List<IFormFile>? files, CancellationToken cancellationToken) =>
        TicketFiles.WithFilesAsync(files, async uploads =>
            FromResult(await tickets.CreateAsync(currentUser.RequiredUserId, Type, request, uploads, cancellationToken)));

    [HttpGet("{ticketNumber}")]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(string ticketNumber, CancellationToken cancellationToken) =>
        FromResult(await tickets.GetMineAsync(currentUser.RequiredUserId, Type, ticketNumber, cancellationToken));

    /// <summary>Adds a reply. A ticket waiting for you or resolved opens again.</summary>
    [HttpPost("{ticketNumber}/replies")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(TicketFiles.MaxRequestBytes)]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Reply(string ticketNumber, [FromForm] TicketReplyRequest request, [FromForm] List<IFormFile>? files,
        CancellationToken cancellationToken) =>
        TicketFiles.WithFilesAsync(files, async uploads =>
            FromResult(await tickets.ReplyMineAsync(currentUser.RequiredUserId, Type, ticketNumber, request, uploads, cancellationToken)));

    /// <summary>Closes the ticket (the problem is solved). A closed ticket cannot be reopened.</summary>
    [HttpPost("{ticketNumber}/close")]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Close(string ticketNumber, CancellationToken cancellationToken) =>
        FromResult(await tickets.CloseMineAsync(currentUser.RequiredUserId, Type, ticketNumber, cancellationToken));

    [HttpGet("{ticketNumber}/attachments/{attachmentId:long}")]
    [Produces("image/jpeg", "image/png", "image/webp", "application/pdf", "application/problem+json")]
    public async Task<IActionResult> Attachment(string ticketNumber, long attachmentId, CancellationToken cancellationToken)
    {
        var file = await tickets.GetAttachmentAsync(currentUser.RequiredUserId, Type, ticketNumber, attachmentId, cancellationToken);
        return file.IsSuccess ? File(file.Value.Content, file.Value.ContentType, file.Value.FileName) : Problem(file.Error);
    }
}

/// <summary>
/// Seller support: the signed-in seller's tickets with the VIENTO seller support team (payouts, account, orders).
/// Works before approval too. subOrderNumber (optional) links a ticket to one of your seller orders.
/// </summary>
[Route(ApiRoutes.V1 + "/seller/tickets")]
[Authorize(Policy = Policies.Seller)]
public sealed class SellerTicketsController(ICurrentUser currentUser, ITicketService tickets) : ApiControllerBase
{
    private const TicketRequesterType Type = TicketRequesterType.Seller;

    [HttpGet("categories")]
    [ProducesResponseType<IReadOnlyList<TicketCategoryResponse>>(StatusCodes.Status200OK)]
    public IActionResult Categories() => Ok(tickets.Categories(Type));

    [HttpGet]
    [ProducesResponseType<PagedResult<TicketListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] TicketListQuery query, CancellationToken cancellationToken) =>
        Ok(await tickets.ListMineAsync(currentUser.RequiredUserId, Type, query, cancellationToken));

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(TicketFiles.MaxRequestBytes)]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Create([FromForm] CreateTicketRequest request, [FromForm] List<IFormFile>? files, CancellationToken cancellationToken) =>
        TicketFiles.WithFilesAsync(files, async uploads =>
            FromResult(await tickets.CreateAsync(currentUser.RequiredUserId, Type, request, uploads, cancellationToken)));

    [HttpGet("{ticketNumber}")]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(string ticketNumber, CancellationToken cancellationToken) =>
        FromResult(await tickets.GetMineAsync(currentUser.RequiredUserId, Type, ticketNumber, cancellationToken));

    [HttpPost("{ticketNumber}/replies")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(TicketFiles.MaxRequestBytes)]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Reply(string ticketNumber, [FromForm] TicketReplyRequest request, [FromForm] List<IFormFile>? files,
        CancellationToken cancellationToken) =>
        TicketFiles.WithFilesAsync(files, async uploads =>
            FromResult(await tickets.ReplyMineAsync(currentUser.RequiredUserId, Type, ticketNumber, request, uploads, cancellationToken)));

    [HttpPost("{ticketNumber}/close")]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Close(string ticketNumber, CancellationToken cancellationToken) =>
        FromResult(await tickets.CloseMineAsync(currentUser.RequiredUserId, Type, ticketNumber, cancellationToken));

    [HttpGet("{ticketNumber}/attachments/{attachmentId:long}")]
    [Produces("image/jpeg", "image/png", "image/webp", "application/pdf", "application/problem+json")]
    public async Task<IActionResult> Attachment(string ticketNumber, long attachmentId, CancellationToken cancellationToken)
    {
        var file = await tickets.GetAttachmentAsync(currentUser.RequiredUserId, Type, ticketNumber, attachmentId, cancellationToken);
        return file.IsSuccess ? File(file.Value.Content, file.Value.ContentType, file.Value.FileName) : Problem(file.Error);
    }
}

/// <summary>
/// The support queue (needs support.manage): every customer and seller ticket, replies, internal notes, assignment,
/// priority and status. Sign in again after deploying Phase 6 if your token does not carry support.manage.
/// </summary>
[Route(ApiRoutes.V1 + "/admin/tickets")]
[Authorize(Policy = Policies.SupportManage)]
public sealed class AdminTicketsController(ICurrentUser currentUser, ITicketService tickets) : ApiControllerBase
{
    private long UserId => currentUser.RequiredUserId;

    /// <summary>
    /// Filters: statuses ("open,inProgress"), category, priority (low, normal, high, urgent), requesterType (customer,
    /// seller), assigned ("me" or "unassigned"), search (ticket/order number, subject, name, mobile, store).
    /// sortBy: lastMessageAt (default), createdAt, priority.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<TicketListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] AdminTicketListQuery query, CancellationToken cancellationToken) =>
        Ok(await tickets.ListAsync(UserId, query, cancellationToken));

    /// <summary>Tickets per status, plus open tickets nobody has picked up and those assigned to me.</summary>
    [HttpGet("counts")]
    [ProducesResponseType<TicketCountsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Counts(CancellationToken cancellationToken) => Ok(await tickets.CountsAsync(UserId, cancellationToken));

    /// <summary>The ticket with the whole conversation, including internal notes.</summary>
    [HttpGet("{ticketNumber}")]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(string ticketNumber, CancellationToken cancellationToken) =>
        FromResult(await tickets.GetAsync(UserId, ticketNumber, cancellationToken));

    /// <summary>
    /// Replies to the requester (multipart: message, optional status and up to 3 files). The ticket then waits for the
    /// requester unless status says otherwise (inProgress, resolved, closed). internal = true adds a private note instead.
    /// </summary>
    [HttpPost("{ticketNumber}/replies")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(TicketFiles.MaxRequestBytes)]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Reply(string ticketNumber, [FromForm] AgentReplyRequest request, [FromForm] List<IFormFile>? files,
        CancellationToken cancellationToken) =>
        TicketFiles.WithFilesAsync(files, async uploads =>
            FromResult(await tickets.ReplyAsync(UserId, ticketNumber, request, uploads, cancellationToken)));

    /// <summary>Adds an internal note (never shown to the requester). Same form as replies.</summary>
    [HttpPost("{ticketNumber}/notes")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(TicketFiles.MaxRequestBytes)]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Note(string ticketNumber, [FromForm] AgentReplyRequest request, [FromForm] List<IFormFile>? files,
        CancellationToken cancellationToken) =>
        TicketFiles.WithFilesAsync(files, async uploads =>
            FromResult(await tickets.ReplyAsync(UserId, ticketNumber,
                new AgentReplyRequest { Message = request.Message, Internal = true, Status = request.Status }, uploads, cancellationToken)));

    /// <summary>Example: { "assignToMe": true, "priority": "high" } or { "status": "resolved", "note": "Refund issued." }</summary>
    [HttpPatch("{ticketNumber}")]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(string ticketNumber, [FromBody] UpdateTicketRequest request, CancellationToken cancellationToken) =>
        FromResult(await tickets.UpdateAsync(UserId, ticketNumber, request, cancellationToken));

    [HttpGet("{ticketNumber}/attachments/{attachmentId:long}")]
    [Produces("image/jpeg", "image/png", "image/webp", "application/pdf", "application/problem+json")]
    public async Task<IActionResult> Attachment(string ticketNumber, long attachmentId, CancellationToken cancellationToken)
    {
        var file = await tickets.GetAttachmentAsync(UserId, null, ticketNumber, attachmentId, cancellationToken);
        return file.IsSuccess ? File(file.Value.Content, file.Value.ContentType, file.Value.FileName) : Problem(file.Error);
    }
}
