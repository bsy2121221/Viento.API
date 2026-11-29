using System.ComponentModel.DataAnnotations;

namespace Viento.Models.People;

public sealed class ProfileResponse
{
    public long UserId { get; init; }
    public string Mobile { get; init; } = string.Empty;
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    public Gender? Gender { get; init; }
    public DateOnly? DateOfBirth { get; init; }
    public string? Email { get; init; }
    public string? AlternateMobile { get; init; }
    public string? ProfileImageUrl { get; init; }
    public bool IsProfileComplete { get; init; }
    public DateTime MemberSince { get; init; }

    /// <summary>Send back unchanged in PUT /me/profile so a change made in another tab is not overwritten.</summary>
    public string? RowVersion { get; init; }
}

public sealed class UpdateProfileRequest
{
    [Required, StringLength(100, MinimumLength = 1)]
    public string FirstName { get; init; } = string.Empty;

    [StringLength(100)]
    public string? LastName { get; init; }

    public Gender? Gender { get; init; }

    public DateOnly? DateOfBirth { get; init; }

    [EmailAddress, StringLength(256)]
    public string? Email { get; init; }

    [StringLength(20)]
    public string? AlternateMobile { get; init; }

    public string? RowVersion { get; init; }
}

public sealed class AddressResponse
{
    public long Id { get; init; }
    public AddressLabel Label { get; init; }
    public string ContactName { get; init; } = string.Empty;

    /// <summary>10-digit mobile for display/editing.</summary>
    public string ContactMobile { get; init; } = string.Empty;

    public string Line1 { get; init; } = string.Empty;
    public string? Line2 { get; init; }
    public string? Landmark { get; init; }
    public string City { get; init; } = string.Empty;
    public int StateId { get; init; }
    public string StateName { get; init; } = string.Empty;
    public string StateCode { get; init; } = string.Empty;
    public string Pincode { get; init; } = string.Empty;
    public string CountryCode { get; init; } = string.Empty;
    public bool IsDefault { get; init; }
    public string RowVersion { get; init; } = string.Empty;
}

public sealed class SaveAddressRequest
{
    public AddressLabel Label { get; init; } = AddressLabel.Home;

    [Required, StringLength(150, MinimumLength = 2)]
    public string ContactName { get; init; } = string.Empty;

    [Required, StringLength(20)]
    public string ContactMobile { get; init; } = string.Empty;

    [Required, StringLength(200, MinimumLength = 3)]
    public string Line1 { get; init; } = string.Empty;

    [StringLength(200)]
    public string? Line2 { get; init; }

    [StringLength(100)]
    public string? Landmark { get; init; }

    [Required, StringLength(100, MinimumLength = 2)]
    public string City { get; init; } = string.Empty;

    [Range(1, int.MaxValue, ErrorMessage = "Select a state.")]
    public int StateId { get; init; }

    [Required, RegularExpression(@"^[1-9]\d{5}$", ErrorMessage = "Enter a valid 6-digit PIN code.")]
    public string Pincode { get; init; } = string.Empty;

    public bool IsDefault { get; init; }

    /// <summary>Only for updates: the rowVersion from the last GET.</summary>
    public string? RowVersion { get; init; }
}
