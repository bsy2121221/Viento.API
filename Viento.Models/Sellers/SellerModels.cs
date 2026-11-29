namespace Viento.Models.Sellers;

/// <summary>Values match sellers.Sellers.Status.</summary>
public enum SellerStatus : byte
{
    Draft = 1,
    Submitted = 2,
    UnderReview = 3,
    ActionRequired = 4,
    Approved = 5,
    Rejected = 6,
    Suspended = 7,
}

/// <summary>Values match sellers.SellerOnboardingSteps.Step.</summary>
public enum OnboardingStep : byte
{
    MobileVerified = 1,
    PersonalDetails = 2,
    BusinessDetails = 3,
    PickupAddress = 4,
    BankAccount = 5,
    StoreProfile = 6,
    Documents = 7,
    Agreement = 8,
}

/// <summary>Values match sellers.SellerBusinessDetails.BusinessType.</summary>
public enum BusinessType : byte
{
    Individual = 1,
    Proprietorship = 2,
    Partnership = 3,
    Llp = 4,
    PrivateLimited = 5,
    PublicLimited = 6,
    Other = 7,
}

/// <summary>Values match sellers.SellerAddresses.Type.</summary>
public enum SellerAddressType : byte
{
    Registered = 1,
    Pickup = 2,
    Return = 3,
}

/// <summary>Values match sellers.SellerDocuments.DocType.</summary>
public enum SellerDocumentType : byte
{
    GstCertificate = 1,
    PanCard = 2,
    CancelledCheque = 3,
    AddressProof = 4,
    Other = 5,
}

/// <summary>Values match sellers.SellerDocuments.Status.</summary>
public enum DocumentStatus : byte
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>Values match sellers.SellerBankAccounts.AccountType.</summary>
public enum BankAccountType : byte
{
    Savings = 1,
    Current = 2,
}

/// <summary>What an admin can do with an application. Each action maps to one target status.</summary>
public enum SellerReviewAction
{
    StartReview,
    RequestChanges,
    Approve,
    Reject,
    Suspend,
    Reinstate,
}

// ---- Rows returned by the sellers procedures (internal; mapped to DTOs before leaving the API) ----

/// <summary>sellers.usp_Seller_Get.</summary>
public sealed class SellerSummaryRecord
{
    public long Id { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public long OwnerUserId { get; init; }
    public string? StoreName { get; init; }
    public string? Slug { get; init; }
    public string? LogoUrl { get; init; }
    public SellerStatus Status { get; init; }
    public bool IsOfficialStore { get; init; }
    public string? ReviewNote { get; init; }
    public DateTime? SubmittedAt { get; init; }
    public DateTime? ApprovedAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
    public int CompletedSteps { get; init; }
}

public sealed class SellerCreateResult
{
    public long SellerId { get; init; }
    public bool IsNew { get; init; }
}

/// <summary>sellers.usp_Seller_GetOnboarding, result set 1.</summary>
public sealed class SellerOnboardingRecord
{
    public long Id { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public long OwnerUserId { get; init; }
    public string? StoreName { get; init; }
    public string? Slug { get; init; }
    public string? LogoUrl { get; init; }
    public string? BannerUrl { get; init; }
    public string? Description { get; init; }
    public string? SupportEmail { get; init; }
    public string? SupportPhone { get; init; }
    public SellerStatus Status { get; init; }
    public bool IsOfficialStore { get; init; }
    public string? ReviewNote { get; init; }
    public DateTime? SubmittedAt { get; init; }
    public DateTime? ApprovedAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
    public string OwnerMobile { get; init; } = string.Empty;
    public long? OwnerPersonId { get; init; }
    public string? OwnerFirstName { get; init; }
    public string? OwnerLastName { get; init; }
    public string? OwnerEmail { get; init; }
}

public sealed class SellerBusinessRecord
{
    public BusinessType BusinessType { get; init; }
    public string LegalName { get; init; } = string.Empty;
    public string? Gstin { get; init; }
    public string Pan { get; init; } = string.Empty;
    public string? EnrolmentId { get; init; }
}

public sealed class SellerAddressRecord
{
    public long Id { get; init; }
    public SellerAddressType Type { get; init; }
    public long AddressId { get; init; }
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

/// <summary>The primary bank account without the encrypted number.</summary>
public sealed class SellerBankRecord
{
    public long Id { get; init; }
    public string HolderName { get; init; } = string.Empty;
    public string AccountNoLast4 { get; init; } = string.Empty;
    public string Ifsc { get; init; } = string.Empty;
    public string? BankName { get; init; }
    public BankAccountType AccountType { get; init; }
    public bool IsVerified { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed class SellerDocumentRecord
{
    public long Id { get; init; }
    public SellerDocumentType DocType { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DocumentStatus Status { get; init; }
    public string? ReviewNote { get; init; }
    public DateTime? ReviewedAt { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>sellers.usp_SellerDocument_Get: includes the private storage key.</summary>
public sealed class SellerDocumentFileRecord
{
    public long Id { get; init; }
    public long SellerId { get; init; }
    public SellerDocumentType DocType { get; init; }
    public string FileKey { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
}

public sealed class SellerStepRecord
{
    public OnboardingStep Step { get; init; }
    public DateTime CompletedAt { get; init; }
}

public sealed class SellerAgreementRecord
{
    public string TermsVersion { get; init; } = string.Empty;
    public DateTime AcceptedAt { get; init; }
}

public sealed class SellerHistoryRecord
{
    public long Id { get; init; }
    public SellerStatus? FromStatus { get; init; }
    public SellerStatus ToStatus { get; init; }
    public string? Reason { get; init; }
    public long? ByUserId { get; init; }
    public DateTime At { get; init; }
    public string? ByName { get; init; }
    public bool BySeller { get; init; }
}

/// <summary>All nine result sets of sellers.usp_Seller_GetOnboarding.</summary>
public sealed record SellerOnboardingData(
    SellerOnboardingRecord Seller,
    SellerBusinessRecord? Business,
    IReadOnlyList<SellerAddressRecord> Addresses,
    SellerBankRecord? Bank,
    IReadOnlyList<SellerDocumentRecord> Documents,
    IReadOnlyList<SellerStepRecord> Steps,
    IReadOnlyList<string> CategorySlugs,
    SellerAgreementRecord? Agreement,
    IReadOnlyList<SellerHistoryRecord> History);

public sealed class SellerStatusChangeRecord
{
    public SellerStatus? FromStatus { get; init; }
    public SellerStatus ToStatus { get; init; }
    public long OwnerUserId { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? StoreName { get; init; }
    public string OwnerMobile { get; init; } = string.Empty;
    public string? OwnerFirstName { get; init; }
    public string? OwnerEmail { get; init; }
}

public sealed class SellerSubmitResult
{
    public SellerStatus? FromStatus { get; init; }
    public SellerStatus ToStatus { get; init; }
}

/// <summary>sellers.usp_Seller_List row.</summary>
public sealed class SellerListRecord
{
    public long Id { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? StoreName { get; init; }
    public string? Slug { get; init; }
    public string? LogoUrl { get; init; }
    public SellerStatus Status { get; init; }
    public bool IsOfficialStore { get; init; }
    public DateTime? SubmittedAt { get; init; }
    public DateTime? ApprovedAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public string OwnerMobile { get; init; } = string.Empty;
    public string? OwnerName { get; init; }
    public string? LegalName { get; init; }
    public string? Gstin { get; init; }
    public string? City { get; init; }
    public string? StateName { get; init; }
    public int CompletedSteps { get; init; }
}

public sealed class SellerStatusCount
{
    public SellerStatus Status { get; init; }
    public int Count { get; init; }
}

// ---- Values written by the save procedures ----

public sealed record SellerBusinessWrite(BusinessType BusinessType, string LegalName, string? Gstin, string Pan, string? EnrolmentId);

public sealed record SellerBankWrite(
    string HolderName, string AccountNoEncrypted, string AccountNoLast4, string AccountNoHash, string Ifsc,
    string? BankName, BankAccountType AccountType);

public sealed record SellerStoreWrite(
    string StoreName, string Slug, string? Description, string? SupportEmail, string? SupportPhoneE164,
    IReadOnlyList<string> CategorySlugs);

public sealed record SellerDocumentWrite(SellerDocumentType DocType, string FileKey, string FileName, string ContentType, long SizeBytes);
