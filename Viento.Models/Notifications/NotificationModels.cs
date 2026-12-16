using System.ComponentModel.DataAnnotations;

namespace Viento.Models.Notifications;

/// <summary>notifications.NotificationTemplates.Channel.</summary>
public enum NotificationChannel : byte
{
    Sms = 1,
    Email = 2,
    InApp = 3,

    /// <summary>Meta template message; the DB body is a preview, the template name and variables come from WhatsApp:Meta:NotificationTemplates.</summary>
    WhatsApp = 4,
}

/// <summary>notifications.NotificationTemplates.Audience.</summary>
public enum NotificationAudience : byte
{
    Buyer = 1,
    Seller = 2,
    Admin = 3,
}

/// <summary>notifications.SmsLogs / EmailLogs / WhatsAppLogs.Status.</summary>
public enum DeliveryStatus : byte
{
    Sending = 0,
    Sent = 1,
    Failed = 2,
    Skipped = 3,
}

/// <summary>Preference groups (NotificationTemplates.Category / UserNotificationPreferences.Category).</summary>
public static class NotificationCategories
{
    public const string Orders = "orders";
    public const string Returns = "returns";
    public const string Reviews = "reviews";
    public const string Support = "support";
    public const string Account = "account";
    public const string Offers = "offers";

    public static readonly IReadOnlyList<(string Code, string Label, string Description)> All =
    [
        (Orders, "Orders and delivery", "Order confirmation, shipping, delivery and cancellation updates."),
        (Returns, "Returns and refunds", "Return, exchange and refund updates."),
        (Reviews, "Reviews and questions", "When your review is published or your question is answered."),
        (Support, "Help and support", "Replies to your support tickets."),
        (Account, "Account", "Seller account and product approval updates."),
        (Offers, "Offers", "Sales, coupons and new arrivals."),
    ];

    public static bool IsValid(string? code) => All.Any(c => c.Code == code);
}

// ---------------------------------------------------------------- Records (stored procedure results)

public sealed class TemplateRecord
{
    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public NotificationChannel Channel { get; init; }
    public NotificationAudience Audience { get; init; }
    public string Category { get; init; } = string.Empty;
    public bool IsTransactional { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Subject { get; init; }
    public string Body { get; init; } = string.Empty;
    public string? DltTemplateId { get; init; }
    public bool IsActive { get; init; } = true;
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
}

public sealed class NotificationRecord
{
    public long Id { get; init; }
    public string TemplateCode { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public string? Link { get; init; }
    public DateTime? ReadAt { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed class UnreadCountRecord
{
    public int UnreadCount { get; init; }
    public long? LatestId { get; init; }
}

public sealed class PreferenceRecord
{
    public string Category { get; init; } = string.Empty;
    public bool SmsEnabled { get; init; }
    public bool EmailEnabled { get; init; }
    public bool WhatsAppEnabled { get; init; } = true;
}

public sealed class DeliveryLogBeginResult
{
    public long LogId { get; init; }
    public bool Proceed { get; init; }
}

public sealed class DeliveryLogRecord
{
    public long Id { get; init; }
    public NotificationChannel Channel { get; init; }
    public long? UserId { get; init; }
    public string TemplateCode { get; init; } = string.Empty;
    public string Recipient { get; init; } = string.Empty;
    public string? Subject { get; init; }
    public string? Body { get; init; }
    public string? DltTemplateId { get; init; }

    /// <summary>WhatsApp only: the approved Meta template that was used.</summary>
    public string? MetaTemplateName { get; init; }
    public DeliveryStatus Status { get; init; }
    public string? Error { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? CompletedAt { get; init; }
}

/// <summary>Values for notifications.usp_DeliveryLog_Begin.</summary>
public sealed record DeliveryLogWrite(
    NotificationChannel Channel,
    long? UserId,
    string TemplateCode,
    string Recipient,
    string? Subject,
    string? Body,
    string? DltTemplateId,
    string? DedupKey,
    DeliveryStatus Status,
    string? MetaTemplateName = null);

// ---------------------------------------------------------------- API shapes

public sealed class NotificationResponse
{
    public long Id { get; init; }
    public string Type { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public string? Link { get; init; }
    public bool IsRead { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed class NotificationListResponse
{
    public IReadOnlyList<NotificationResponse> Items { get; init; } = [];
    public int PageNumber { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
    public bool HasNextPage { get; init; }
    public int UnreadCount { get; init; }
}

public sealed class NotificationListQuery : Common.PagedRequest
{
    public bool UnreadOnly { get; set; }
    public string? Category { get; set; }
}

public sealed record UnreadCountResponse(int UnreadCount, long? LatestId);

public sealed class PreferenceResponse
{
    public string Category { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool Sms { get; init; }
    public bool Email { get; init; }
    public bool WhatsApp { get; init; }

    /// <summary>In-app (the bell) is always on.</summary>
    public bool InApp { get; init; } = true;
}

public sealed class SavePreferenceItem
{
    [Required]
    public string Category { get; init; } = string.Empty;
    public bool Sms { get; init; }
    public bool Email { get; init; }

    /// <summary>Null (not sent by an older client) keeps the saved WhatsApp switch.</summary>
    public bool? WhatsApp { get; init; }
}

public sealed class SavePreferencesRequest
{
    [Required]
    public IReadOnlyList<SavePreferenceItem> Items { get; init; } = [];
}

public sealed class TemplateResponse
{
    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public NotificationChannel Channel { get; init; }
    public NotificationAudience Audience { get; init; }
    public string Category { get; init; } = string.Empty;
    public bool IsTransactional { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Subject { get; init; }
    public string Body { get; init; } = string.Empty;
    public string? DltTemplateId { get; init; }
    public bool IsActive { get; init; }

    /// <summary>WhatsApp only, from appsettings WhatsApp:Meta:NotificationTemplates (the source of truth): the Meta template that is sent.
    /// Null = not configured, so this message is not sent on WhatsApp.</summary>
    public WhatsAppTemplateInfo? WhatsApp { get; init; }

    /// <summary>The {{placeholders}} used in the subject and body.</summary>
    public IReadOnlyList<string> Placeholders { get; init; } = [];
    public DateTime? UpdatedAt { get; init; }
    public string RowVersion { get; init; } = string.Empty;
}

public sealed class TemplateListQuery
{
    public NotificationChannel? Channel { get; set; }
    public NotificationAudience? Audience { get; set; }
    public string? Category { get; set; }
    public string? Search { get; set; }
}

public sealed class UpdateTemplateRequest
{
    [MaxLength(200)]
    public string? Subject { get; init; }

    [Required, MaxLength(4000)]
    public string Body { get; init; } = string.Empty;

    [MaxLength(30)]
    public string? DltTemplateId { get; init; }

    public bool IsActive { get; init; } = true;

    [Required]
    public string RowVersion { get; init; } = string.Empty;
}

/// <summary>Renders a template with sample values (admin preview).</summary>
public sealed class PreviewTemplateRequest
{
    [MaxLength(200)]
    public string? Subject { get; init; }

    [Required, MaxLength(4000)]
    public string Body { get; init; } = string.Empty;

    public Dictionary<string, string?>? Data { get; init; }
}

public sealed record PreviewTemplateResponse(string? Subject, string Body, IReadOnlyList<string> MissingPlaceholders);

public sealed class DeliveryLogQuery : Common.PagedRequest
{
    public NotificationChannel Channel { get; set; } = NotificationChannel.Sms;
    public DeliveryStatus? Status { get; set; }
    public string? TemplateCode { get; set; }
    public long? UserId { get; set; }
    public string? Search { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
}

/// <summary>The configured Meta template behind a WhatsApp notification template (read-only, from appsettings).</summary>
public sealed record WhatsAppTemplateInfo(string Name, string Language, IReadOnlyList<string> BodyParameters, string? ButtonUrlParameter);
