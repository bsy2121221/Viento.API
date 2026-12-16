using System.ComponentModel.DataAnnotations;
using Viento.Models.Common;

namespace Viento.Models.Support;

/// <summary>support.ContactMessages.Status.</summary>
public enum ContactMessageStatus : byte
{
    New = 1,
    Handled = 2,
}

/// <summary>The storefront "Contact us" form.</summary>
public sealed class ContactMessageRequest
{
    [Required, StringLength(150, MinimumLength = 2)]
    public string Name { get; init; } = string.Empty;

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; init; } = string.Empty;

    [StringLength(20)]
    public string? Phone { get; init; }

    [StringLength(200)]
    public string? Subject { get; init; }

    [Required, StringLength(4000, MinimumLength = 10)]
    public string Message { get; init; } = string.Empty;

    /// <summary>Spam trap: a hidden field people never fill in. Messages with a value are dropped silently.</summary>
    [StringLength(200)]
    public string? Website { get; init; }
}

public sealed record ContactMessageWrite(string Name, string Email, string? Phone, string Subject, string Message, long? UserId, string? IpHash);

public sealed class ContactMessageRecord
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string? Phone { get; init; }
    public string Subject { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public long? UserId { get; init; }
    public ContactMessageStatus Status { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? HandledAt { get; init; }
    public long? HandledBy { get; init; }
}

public sealed class ContactMessageListQuery : PagedRequest
{
    /// <summary>new or handled; empty = all.</summary>
    public ContactMessageStatus? Status { get; init; }

    [StringLength(100)]
    public string? Search { get; init; }
}

public sealed class ContactMessageListResponse
{
    public PagedResult<ContactMessageRecord> Page { get; init; } = PagedResult<ContactMessageRecord>.Empty(1, 20);
    public int NewCount { get; init; }
}

public sealed class SetContactMessageStatusRequest
{
    public ContactMessageStatus Status { get; init; } = ContactMessageStatus.Handled;
}
