using System.ComponentModel.DataAnnotations;

namespace Viento.Models.Support;

// ---------------------------------------------------------------- Enums (values match the SQL CHECK constraints)

/// <summary>support.Tickets.Status.</summary>
public enum TicketStatus : byte
{
    Open = 1,
    InProgress = 2,
    AwaitingRequester = 3,
    Resolved = 4,
    Closed = 5,
}

/// <summary>support.Tickets.Priority.</summary>
public enum TicketPriority : byte
{
    Low = 1,
    Normal = 2,
    High = 3,
    Urgent = 4,
}

/// <summary>support.Tickets.RequesterType.</summary>
public enum TicketRequesterType : byte
{
    Customer = 1,
    Seller = 2,
}

/// <summary>support.TicketMessages.AuthorRole (and Tickets.LastReplyBy: Requester or Agent).</summary>
public enum TicketAuthorRole : byte
{
    Requester = 1,
    Agent = 2,
    System = 3,
}

/// <summary>Ticket categories (support.Tickets.Category) and which requesters may use them.</summary>
public static class TicketCategories
{
    public const string Order = "order";
    public const string Delivery = "delivery";
    public const string ReturnRefund = "return_refund";
    public const string Payment = "payment";
    public const string Account = "account";
    public const string Product = "product";
    public const string SellerPayout = "seller_payout";
    public const string SellerAccount = "seller_account";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> Customer = [Order, Delivery, ReturnRefund, Payment, Account, Product, Other];
    public static readonly IReadOnlyList<string> Seller = [Order, Delivery, ReturnRefund, SellerPayout, SellerAccount, Product, Other];

    public static string Label(string code) => code switch
    {
        Order => "Order",
        Delivery => "Delivery",
        ReturnRefund => "Return or refund",
        Payment => "Payment",
        Account => "My account",
        Product => "Product",
        SellerPayout => "Payments and payouts",
        SellerAccount => "Seller account",
        _ => "Something else",
    };
}

// ---------------------------------------------------------------- Records (stored procedure rows)

/// <summary>support.usp_Ticket_Get result 1.</summary>
public sealed class TicketRecord
{
    public long Id { get; init; }
    public string TicketNumber { get; init; } = string.Empty;
    public long UserId { get; init; }
    public TicketRequesterType RequesterType { get; init; }
    public string RequesterName { get; init; } = string.Empty;
    public string? RequesterMobile { get; init; }
    public string? RequesterEmail { get; init; }
    public long? SellerId { get; init; }
    public string? SellerName { get; init; }
    public long? OrderId { get; init; }
    public string? OrderNumber { get; init; }
    public string? SubOrderNumber { get; init; }
    public string Category { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public TicketStatus Status { get; init; }
    public TicketPriority Priority { get; init; }
    public long? AssignedToUserId { get; init; }
    public string? AssignedToName { get; init; }
    public int MessageCount { get; init; }
    public DateTime LastMessageAt { get; init; }
    public TicketAuthorRole LastReplyBy { get; init; }
    public DateTime? FirstResponseAt { get; init; }
    public DateTime? ResolvedAt { get; init; }
    public DateTime? ClosedAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
}

/// <summary>support.usp_Ticket_Get result 2.</summary>
public sealed class TicketMessageRecord
{
    public long Id { get; init; }
    public long? AuthorUserId { get; init; }
    public TicketAuthorRole AuthorRole { get; init; }
    public string? AuthorName { get; init; }
    public string Body { get; init; } = string.Empty;
    public bool IsInternal { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>support.usp_Ticket_Get result 3 and support.usp_TicketAttachment_Get.</summary>
public sealed class TicketAttachmentRecord
{
    public long Id { get; init; }
    public long MessageId { get; init; }
    public string FileKey { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
}

public sealed record TicketData(TicketRecord Ticket, IReadOnlyList<TicketMessageRecord> Messages, IReadOnlyList<TicketAttachmentRecord> Attachments);

/// <summary>support.usp_Ticket_List row.</summary>
public sealed class TicketListRecord
{
    public long Id { get; init; }
    public string TicketNumber { get; init; } = string.Empty;
    public TicketRequesterType RequesterType { get; init; }
    public string RequesterName { get; init; } = string.Empty;
    public string? RequesterMobile { get; init; }
    public string? SellerName { get; init; }
    public string? OrderNumber { get; init; }
    public string? SubOrderNumber { get; init; }
    public string Category { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public TicketStatus Status { get; init; }
    public TicketPriority Priority { get; init; }
    public long? AssignedToUserId { get; init; }
    public string? AssignedToName { get; init; }
    public int MessageCount { get; init; }
    public DateTime LastMessageAt { get; init; }
    public TicketAuthorRole LastReplyBy { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? ResolvedAt { get; init; }
    public DateTime? ClosedAt { get; init; }
}

public sealed class TicketCreatedRecord
{
    public long TicketId { get; init; }
    public string TicketNumber { get; init; } = string.Empty;
    public long MessageId { get; init; }
}

/// <summary>support.usp_Ticket_AddMessage / usp_Ticket_Update result.</summary>
public sealed class TicketChangeResult
{
    public long TicketId { get; init; }
    public long? MessageId { get; init; }
    public TicketStatus FromStatus { get; init; }
    public TicketStatus ToStatus { get; init; }
    public bool Changed { get; init; } = true;
}

public sealed class TicketStatusCountRecord
{
    public TicketStatus Status { get; init; }
    public int Count { get; init; }
}

public sealed class TicketQueueCountRecord
{
    public int Unassigned { get; init; }
    public int AssignedToMe { get; init; }
}

public sealed class ClosedTicketRecord
{
    public long Id { get; init; }
    public string TicketNumber { get; init; } = string.Empty;
}

// ---------------------------------------------------------------- Writes

/// <summary>A file already saved to private storage, to attach to a ticket message.</summary>
public sealed record TicketAttachmentWrite(string FileKey, string FileName, string ContentType, long SizeBytes);

public sealed record TicketWrite(
    long UserId,
    TicketRequesterType RequesterType,
    string RequesterName,
    string? RequesterMobile,
    string? RequesterEmail,
    long? SellerId,
    string? SellerName,
    long? OrderId,
    string? OrderNumber,
    string? SubOrderNumber,
    string Category,
    string Subject,
    TicketPriority Priority,
    string Body,
    IReadOnlyList<TicketAttachmentWrite> Attachments,
    int MaxOpen);

public sealed record TicketMessageWrite(
    long TicketId,
    long AuthorUserId,
    TicketAuthorRole AuthorRole,
    string? AuthorName,
    string Body,
    bool IsInternal,
    TicketStatus? NewStatus,
    long? RequesterUserId,
    TicketRequesterType? RequesterType,
    IReadOnlyList<TicketAttachmentWrite> Attachments);

public sealed record TicketUpdateWrite(
    long TicketId,
    long ByUserId,
    string? ByName,
    TicketStatus? Status,
    TicketPriority? Priority,
    long? AssignToUserId,
    string? AssignToName,
    bool Unassign,
    string? Note,
    long? RequesterUserId,
    TicketRequesterType? RequesterType,
    byte[]? RowVer);

public sealed class TicketListFilter
{
    public long? UserId { get; init; }
    public TicketRequesterType? RequesterType { get; init; }
    public string? Statuses { get; init; }
    public string? Category { get; init; }
    public TicketPriority? Priority { get; init; }
    public long? AssignedToUserId { get; init; }
    public bool Unassigned { get; init; }
    public string? Search { get; init; }
}

// ---------------------------------------------------------------- Requests

/// <summary>Raises a ticket (multipart form: these fields plus up to 3 files named "files").</summary>
public sealed class CreateTicketRequest
{
    /// <summary>order, delivery, return_refund, payment, account, product, other (sellers: seller_payout, seller_account too).</summary>
    [Required, MaxLength(20)]
    public string Category { get; init; } = string.Empty;

    [Required, MaxLength(200)]
    public string Subject { get; init; } = string.Empty;

    [Required, MaxLength(4000)]
    public string Message { get; init; } = string.Empty;

    /// <summary>Optional: one of your orders (buyers), e.g. VN2612010001.</summary>
    [MaxLength(16)]
    public string? OrderNumber { get; init; }

    /// <summary>Optional (sellers): one of your seller orders, e.g. VN2612010001-1.</summary>
    [MaxLength(24)]
    public string? SubOrderNumber { get; init; }
}

/// <summary>A reply (multipart form: message plus up to 3 files named "files").</summary>
public sealed class TicketReplyRequest
{
    [Required, MaxLength(4000)]
    public string Message { get; init; } = string.Empty;
}

/// <summary>Support-team reply (multipart form). internal = true adds a note the requester never sees.</summary>
public sealed class AgentReplyRequest
{
    [Required, MaxLength(4000)]
    public string Message { get; init; } = string.Empty;

    public bool Internal { get; init; }

    /// <summary>Status after the reply: inProgress, awaitingRequester (default for replies), resolved or closed.</summary>
    public TicketStatus? Status { get; init; }
}

/// <summary>Admin changes. Send only what changes. assignToMe / unassign change the assignment.</summary>
public sealed class UpdateTicketRequest
{
    public TicketStatus? Status { get; init; }
    public TicketPriority? Priority { get; init; }
    public bool AssignToMe { get; init; }
    public bool Unassign { get; init; }

    [MaxLength(500)]
    public string? Note { get; init; }

    /// <summary>rowVersion from the last GET (optional): the change fails if someone else changed the ticket since.</summary>
    public string? RowVersion { get; init; }
}

public class TicketListQuery : Common.PagedRequest
{
    /// <summary>Comma-separated statuses, e.g. "open,inProgress" or "resolved,closed".</summary>
    public string? Statuses { get; init; }

    public string? Search { get; init; }
}

public sealed class AdminTicketListQuery : TicketListQuery
{
    public string? Category { get; init; }
    public TicketPriority? Priority { get; init; }

    /// <summary>customer or seller.</summary>
    public TicketRequesterType? RequesterType { get; init; }

    /// <summary>"me" = assigned to me, "unassigned" = nobody has picked it up.</summary>
    public string? Assigned { get; init; }
}

// ---------------------------------------------------------------- Responses

public sealed class TicketCategoryResponse
{
    public string Code { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
}

public sealed class TicketAttachmentResponse
{
    public long Id { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long SizeBytes { get; init; }

    /// <summary>API path to download the file (with the access token), relative to /api/v1.</summary>
    public string Url { get; init; } = string.Empty;
}

public sealed class TicketMessageResponse
{
    public long Id { get; init; }
    public TicketAuthorRole AuthorRole { get; init; }

    /// <summary>Requesters see support agents as "VIENTO Support".</summary>
    public string AuthorName { get; init; } = string.Empty;

    public bool IsMine { get; init; }
    public string Body { get; init; } = string.Empty;
    public bool IsInternal { get; init; }
    public DateTime CreatedAt { get; init; }
    public IReadOnlyList<TicketAttachmentResponse> Attachments { get; init; } = [];
}

public sealed class TicketListItemResponse
{
    public string TicketNumber { get; init; } = string.Empty;
    public TicketRequesterType RequesterType { get; init; }
    public string? RequesterName { get; init; }
    public string? RequesterMobile { get; init; }
    public string? SellerName { get; init; }
    public string? OrderNumber { get; init; }
    public string? SubOrderNumber { get; init; }
    public string Category { get; init; } = string.Empty;
    public string CategoryLabel { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public TicketStatus Status { get; init; }
    public TicketPriority Priority { get; init; }
    public string? AssignedToName { get; init; }
    public bool AssignedToMe { get; init; }
    public int MessageCount { get; init; }
    public DateTime LastMessageAt { get; init; }
    public TicketAuthorRole LastReplyBy { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed class TicketResponse
{
    public string TicketNumber { get; init; } = string.Empty;
    public TicketRequesterType RequesterType { get; init; }
    public string RequesterName { get; init; } = string.Empty;

    /// <summary>Admin view only.</summary>
    public string? RequesterMobile { get; init; }

    /// <summary>Admin view only.</summary>
    public string? RequesterEmail { get; init; }

    public string? SellerName { get; init; }
    public string? OrderNumber { get; init; }
    public string? SubOrderNumber { get; init; }
    public string Category { get; init; } = string.Empty;
    public string CategoryLabel { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public TicketStatus Status { get; init; }
    public TicketPriority Priority { get; init; }
    public string? AssignedToName { get; init; }
    public bool AssignedToMe { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime LastMessageAt { get; init; }
    public DateTime? FirstResponseAt { get; init; }
    public DateTime? ResolvedAt { get; init; }
    public DateTime? ClosedAt { get; init; }
    public string RowVersion { get; init; } = string.Empty;
    public IReadOnlyList<TicketMessageResponse> Messages { get; init; } = [];

    /// <summary>What the viewer can do now: reply, close (requester); reply, note, assign, status (admin).</summary>
    public IReadOnlyList<string> Actions { get; init; } = [];
}

public sealed class TicketCountsResponse
{
    public int Open { get; init; }
    public int InProgress { get; init; }
    public int AwaitingRequester { get; init; }
    public int Resolved { get; init; }
    public int Closed { get; init; }
    public int Unassigned { get; init; }
    public int AssignedToMe { get; init; }
}
