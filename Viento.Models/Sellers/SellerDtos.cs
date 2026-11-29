using System.ComponentModel.DataAnnotations;
using Viento.Models.Common;

namespace Viento.Models.Sellers;

// =====================================================================================
// Requests (seller onboarding steps)
// =====================================================================================

public sealed class SavePersonalDetailsRequest
{
    [Required, StringLength(100, MinimumLength = 1)]
    public string FirstName { get; init; } = string.Empty;

    [StringLength(100)]
    public string? LastName { get; init; }

    /// <summary>Required for sellers: approval and payout emails are sent here.</summary>
    [Required, EmailAddress, StringLength(256)]
    public string Email { get; init; } = string.Empty;
}

public sealed class SaveBusinessDetailsRequest
{
    public BusinessType BusinessType { get; init; } = BusinessType.Proprietorship;

    /// <summary>Legal name exactly as on the PAN / GST certificate.</summary>
    [Required, StringLength(200, MinimumLength = 2)]
    public string LegalName { get; init; } = string.Empty;

    /// <summary>15-character GSTIN, e.g. 27AAPFU0939F1ZV. Leave empty only if you give an enrolment ID instead.</summary>
    [StringLength(15)]
    public string? Gstin { get; init; }

    /// <summary>10-character PAN, e.g. AAPFU0939F. Must match characters 3-12 of the GSTIN.</summary>
    [Required, StringLength(10, MinimumLength = 10)]
    public string Pan { get; init; } = string.Empty;

    /// <summary>GST enrolment ID for sellers not registered for GST.</summary>
    [StringLength(20)]
    public string? EnrolmentId { get; init; }
}

public sealed class SellerAddressInput
{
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
}

public sealed class SaveSellerAddressesRequest
{
    /// <summary>Where couriers pick up orders.</summary>
    [Required]
    public SellerAddressInput Pickup { get; init; } = new();

    /// <summary>True (default): returns come back to the pickup address and <see cref="Return"/> is ignored.</summary>
    public bool ReturnSameAsPickup { get; init; } = true;

    public SellerAddressInput? Return { get; init; }
}

public sealed class SaveBankAccountRequest
{
    [Required, StringLength(150, MinimumLength = 2)]
    public string HolderName { get; init; } = string.Empty;

    /// <summary>9 to 18 digits.</summary>
    [Required, RegularExpression(@"^\d{9,18}$", ErrorMessage = "Enter a valid account number (9 to 18 digits).")]
    public string AccountNumber { get; init; } = string.Empty;

    [Required]
    public string ConfirmAccountNumber { get; init; } = string.Empty;

    /// <summary>11 characters, e.g. HDFC0001234.</summary>
    [Required, StringLength(11, MinimumLength = 11)]
    public string Ifsc { get; init; } = string.Empty;

    [StringLength(100)]
    public string? BankName { get; init; }

    public BankAccountType AccountType { get; init; } = BankAccountType.Current;
}

public sealed class SaveStoreProfileRequest
{
    [Required, StringLength(100, MinimumLength = 3)]
    public string StoreName { get; init; } = string.Empty;

    /// <summary>Public link, e.g. "jaipur-bandhej-house" → /sellers/jaipur-bandhej-house. Generated from the store name when empty.</summary>
    [StringLength(120)]
    public string? Slug { get; init; }

    [StringLength(2000)]
    public string? Description { get; init; }

    [EmailAddress, StringLength(256)]
    public string? SupportEmail { get; init; }

    [StringLength(20)]
    public string? SupportPhone { get; init; }

    /// <summary>Slugs of the categories you want to sell in (1 to 10).</summary>
    [Required, MinLength(1, ErrorMessage = "Choose at least one category."), MaxLength(10, ErrorMessage = "Choose up to 10 categories.")]
    public string[] CategorySlugs { get; init; } = [];
}

public sealed class AcceptAgreementRequest
{
    /// <summary>Must be the current version (returned as <c>termsVersion</c> by GET seller/onboarding).</summary>
    [Required, StringLength(20)]
    public string TermsVersion { get; init; } = string.Empty;

    /// <summary>Must be true.</summary>
    public bool Accept { get; init; }
}

// =====================================================================================
// Requests (admin)
// =====================================================================================

public sealed class SellerListQuery : PagedRequest
{
    public SellerStatus? Status { get; set; }

    /// <summary>Store name, legal name, seller code, GSTIN, owner name or mobile.</summary>
    [StringLength(100)]
    public string? Search { get; set; }

    public SellerListQuery() => SortDir = "desc";
}

public sealed class SellerReviewRequest
{
    /// <summary>Required for request-changes, reject and suspend. The seller sees it.</summary>
    [StringLength(1000)]
    public string? Reason { get; init; }

    /// <summary>rowVersion from the last GET, so two admins cannot act on the same application at once.</summary>
    public string? RowVersion { get; init; }
}

public sealed class ReviewDocumentRequest
{
    public bool Approve { get; init; }

    /// <summary>Required when rejecting. The seller sees it.</summary>
    [StringLength(500)]
    public string? Note { get; init; }
}

// =====================================================================================
// Responses
// =====================================================================================

public sealed class OnboardingStepResponse
{
    public OnboardingStep Step { get; init; }
    public string Title { get; init; } = string.Empty;
    public bool IsComplete { get; init; }
    public DateTime? CompletedAt { get; init; }
}

public sealed class SellerPersonalResponse
{
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    public string? Email { get; init; }

    /// <summary>The verified login mobile (10 digits). Cannot be changed here.</summary>
    public string Mobile { get; init; } = string.Empty;
}

public sealed class SellerBusinessResponse
{
    public BusinessType BusinessType { get; init; }
    public string LegalName { get; init; } = string.Empty;
    public string? Gstin { get; init; }
    public string Pan { get; init; } = string.Empty;
    public string? EnrolmentId { get; init; }
}

public sealed class SellerAddressResponse
{
    public SellerAddressType Type { get; init; }
    public string ContactName { get; init; } = string.Empty;
    public string ContactMobile { get; init; } = string.Empty;
    public string Line1 { get; init; } = string.Empty;
    public string? Line2 { get; init; }
    public string? Landmark { get; init; }
    public string City { get; init; } = string.Empty;
    public int StateId { get; init; }
    public string StateName { get; init; } = string.Empty;
    public string StateCode { get; init; } = string.Empty;
    public string Pincode { get; init; } = string.Empty;
}

/// <summary>The account number is never returned, only its last 4 digits.</summary>
public sealed class SellerBankResponse
{
    public string HolderName { get; init; } = string.Empty;

    /// <summary>"XXXXXXXX1234"</summary>
    public string AccountNumberMasked { get; init; } = string.Empty;

    public string Ifsc { get; init; } = string.Empty;
    public string? BankName { get; init; }
    public BankAccountType AccountType { get; init; }
    public bool IsVerified { get; init; }
}

public sealed class SellerStoreResponse
{
    public string? StoreName { get; init; }
    public string? Slug { get; init; }
    public string? Description { get; init; }
    public string? SupportEmail { get; init; }
    public string? SupportPhone { get; init; }
    public string? LogoUrl { get; init; }
    public IReadOnlyList<string> CategorySlugs { get; init; } = [];
}

public sealed class SellerDocumentResponse
{
    public long Id { get; init; }
    public SellerDocumentType DocType { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DocumentStatus Status { get; init; }
    public string? ReviewNote { get; init; }
    public DateTime UploadedAt { get; init; }
}

public sealed class SellerAgreementResponse
{
    public string TermsVersion { get; init; } = string.Empty;
    public DateTime AcceptedAt { get; init; }
}

public sealed class SellerHistoryResponse
{
    public SellerStatus? FromStatus { get; init; }
    public SellerStatus ToStatus { get; init; }
    public string? Reason { get; init; }
    public DateTime At { get; init; }

    /// <summary>"You" / "VIENTO team" for the seller; the admin's name in the admin panel.</summary>
    public string By { get; init; } = string.Empty;
}

/// <summary>The whole application: GET seller/onboarding (own) and GET admin/sellers/{id}.</summary>
public sealed class SellerApplicationResponse
{
    public string SellerCode { get; init; } = string.Empty;
    public SellerStatus Status { get; init; }

    /// <summary>The admin's message for the last request-changes / reject / suspend.</summary>
    public string? ReviewNote { get; init; }

    public DateTime CreatedAt { get; init; }
    public DateTime? SubmittedAt { get; init; }
    public DateTime? ApprovedAt { get; init; }

    /// <summary>True while the seller can still change details (Draft or ActionRequired).</summary>
    public bool CanEdit { get; init; }

    /// <summary>True when every step is complete and the seller can submit.</summary>
    public bool CanSubmit { get; init; }

    public int CompletedSteps { get; init; }
    public int TotalSteps { get; init; }
    public IReadOnlyList<OnboardingStepResponse> Steps { get; init; } = [];

    /// <summary>Current seller terms version to accept.</summary>
    public string TermsVersion { get; init; } = string.Empty;

    public SellerPersonalResponse Personal { get; init; } = new();
    public SellerBusinessResponse? Business { get; init; }
    public SellerAddressResponse? PickupAddress { get; init; }
    public SellerAddressResponse? ReturnAddress { get; init; }
    public bool ReturnSameAsPickup { get; init; } = true;
    public SellerBankResponse? Bank { get; init; }
    public SellerStoreResponse Store { get; init; } = new();
    public IReadOnlyList<SellerDocumentResponse> Documents { get; init; } = [];

    /// <summary>Documents still needed for the Documents step, given the business details saved so far.</summary>
    public IReadOnlyList<SellerDocumentType> RequiredDocuments { get; init; } = [];

    public SellerAgreementResponse? Agreement { get; init; }
    public IReadOnlyList<SellerHistoryResponse> History { get; init; } = [];

    // ---- Admin only (null for the seller) ----

    public long? Id { get; init; }
    public bool? IsOfficialStore { get; init; }

    /// <summary>Send back in admin actions (optimistic concurrency).</summary>
    public string? RowVersion { get; init; }
}

public sealed class SellerListItemResponse
{
    public long Id { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? StoreName { get; init; }
    public string? Slug { get; init; }
    public string? LogoUrl { get; init; }
    public SellerStatus Status { get; init; }
    public bool IsOfficialStore { get; init; }
    public string? OwnerName { get; init; }
    public string OwnerMobile { get; init; } = string.Empty;
    public string? LegalName { get; init; }
    public string? Gstin { get; init; }
    public string? City { get; init; }
    public string? StateName { get; init; }
    public int CompletedSteps { get; init; }
    public int TotalSteps { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? SubmittedAt { get; init; }
    public DateTime? ApprovedAt { get; init; }
}

/// <summary>For the seller's own dashboard. Only reachable by approved sellers.</summary>
public sealed class SellerDashboardResponse
{
    public string SellerCode { get; init; } = string.Empty;
    public string? StoreName { get; init; }
    public string? Slug { get; init; }
    public string? LogoUrl { get; init; }
    public SellerStatus Status { get; init; }
    public DateTime? ApprovedAt { get; init; }
}

public sealed record SlugAvailabilityResponse(string Slug, bool IsAvailable);

/// <summary>A private file streamed through an authorised endpoint.</summary>
public sealed record FileDownload(Stream Content, string ContentType, string FileName);
