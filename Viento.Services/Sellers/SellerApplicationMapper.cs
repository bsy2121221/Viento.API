using Viento.Models.Common;
using Viento.Models.Sellers;
using Viento.Services.People;

namespace Viento.Services.Sellers;

/// <summary>Builds the application response shared by the seller wizard and the admin review screen.</summary>
internal static class SellerApplicationMapper
{
    public const int TotalSteps = 8;

    private static readonly (OnboardingStep Step, string Title)[] StepTitles =
    [
        (OnboardingStep.MobileVerified, "Mobile verified"),
        (OnboardingStep.PersonalDetails, "Personal details"),
        (OnboardingStep.BusinessDetails, "Business details"),
        (OnboardingStep.PickupAddress, "Pickup address"),
        (OnboardingStep.BankAccount, "Bank account"),
        (OnboardingStep.StoreProfile, "Store profile"),
        (OnboardingStep.Documents, "Documents"),
        (OnboardingStep.Agreement, "Seller agreement"),
    ];

    public static bool IsEditable(SellerStatus status) => status is SellerStatus.Draft or SellerStatus.ActionRequired;

    /// <summary>PAN card and cancelled cheque always; the GST certificate as well when a GSTIN is saved.</summary>
    public static IReadOnlyList<SellerDocumentType> RequiredDocumentTypes(SellerBusinessRecord? business) =>
        business?.Gstin is null
            ? [SellerDocumentType.PanCard, SellerDocumentType.CancelledCheque]
            : [SellerDocumentType.GstCertificate, SellerDocumentType.PanCard, SellerDocumentType.CancelledCheque];

    public static SellerApplicationResponse Map(SellerOnboardingData data, string termsVersion, bool forAdmin)
    {
        var s = data.Seller;
        var done = data.Steps.ToDictionary(x => x.Step, x => x.CompletedAt);
        var pickup = data.Addresses.FirstOrDefault(a => a.Type == SellerAddressType.Pickup);
        var returns = data.Addresses.FirstOrDefault(a => a.Type == SellerAddressType.Return);
        var usable = data.Documents.Where(d => d.Status != DocumentStatus.Rejected).Select(d => d.DocType).ToHashSet();

        return new SellerApplicationResponse
        {
            SellerCode = s.SellerCode,
            Status = s.Status,
            ReviewNote = s.ReviewNote,
            CreatedAt = s.CreatedAt,
            SubmittedAt = s.SubmittedAt,
            ApprovedAt = s.ApprovedAt,
            CanEdit = IsEditable(s.Status),
            CanSubmit = IsEditable(s.Status) && done.Count == TotalSteps,
            CompletedSteps = done.Count,
            TotalSteps = TotalSteps,
            Steps = StepTitles.Select(t => new OnboardingStepResponse
            {
                Step = t.Step,
                Title = t.Title,
                IsComplete = done.ContainsKey(t.Step),
                CompletedAt = done.TryGetValue(t.Step, out var at) ? at : null,
            }).ToList(),
            TermsVersion = termsVersion,
            Personal = new SellerPersonalResponse
            {
                FirstName = s.OwnerFirstName,
                LastName = s.OwnerLastName,
                Email = s.OwnerEmail,
                Mobile = National(s.OwnerMobile),
            },
            Business = data.Business is { } b
                ? new SellerBusinessResponse { BusinessType = b.BusinessType, LegalName = b.LegalName, Gstin = b.Gstin, Pan = b.Pan, EnrolmentId = b.EnrolmentId }
                : null,
            PickupAddress = pickup is null ? null : MapAddress(pickup),
            ReturnAddress = returns is null ? null : MapAddress(returns),
            ReturnSameAsPickup = returns is null,
            Bank = data.Bank is { } bank
                ? new SellerBankResponse
                {
                    HolderName = bank.HolderName,
                    AccountNumberMasked = "XXXXXXXX" + bank.AccountNoLast4,
                    Ifsc = bank.Ifsc,
                    BankName = bank.BankName,
                    AccountType = bank.AccountType,
                    IsVerified = bank.IsVerified,
                }
                : null,
            Store = new SellerStoreResponse
            {
                StoreName = s.StoreName,
                Slug = s.Slug,
                Description = s.Description,
                SupportEmail = s.SupportEmail,
                SupportPhone = s.SupportPhone is null ? null : National(s.SupportPhone),
                LogoUrl = s.LogoUrl,
                CategorySlugs = data.CategorySlugs,
            },
            Documents = data.Documents.Select(d => new SellerDocumentResponse
            {
                Id = d.Id,
                DocType = d.DocType,
                FileName = d.FileName,
                ContentType = d.ContentType,
                SizeBytes = d.SizeBytes,
                Status = d.Status,
                ReviewNote = d.ReviewNote,
                UploadedAt = d.CreatedAt,
            }).ToList(),
            RequiredDocuments = RequiredDocumentTypes(data.Business).Where(t => !usable.Contains(t)).ToList(),
            Agreement = data.Agreement is { } ag ? new SellerAgreementResponse { TermsVersion = ag.TermsVersion, AcceptedAt = ag.AcceptedAt } : null,
            History = data.History.Select(h => new SellerHistoryResponse
            {
                FromStatus = h.FromStatus,
                ToStatus = h.ToStatus,
                Reason = h.Reason,
                At = h.At,
                By = forAdmin
                    ? (h.BySeller ? "Seller" : h.ByName ?? "Admin")
                    : (h.BySeller ? "You" : "VIENTO team"),
            }).ToList(),
            Id = forAdmin ? s.Id : null,
            IsOfficialStore = forAdmin ? s.IsOfficialStore : null,
            RowVersion = forAdmin ? RowVersion.Encode(s.RowVer) : null,
        };
    }

    private static SellerAddressResponse MapAddress(SellerAddressRecord a) => new()
    {
        Type = a.Type,
        ContactName = a.ContactName,
        ContactMobile = National(a.ContactMobile),
        Line1 = a.Line1,
        Line2 = a.Line2,
        Landmark = a.Landmark,
        City = a.City,
        StateId = a.StateId,
        StateName = a.StateName,
        StateCode = a.StateCode,
        Pincode = a.Pincode,
    };

    private static string National(string e164) => PhoneNumber.TryParse(e164, out var p) ? p.National : e164;
}
