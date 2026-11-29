using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories;
using Viento.DataAccess.IRepositories.People;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Common;
using Viento.Models.People;
using Viento.Models.Sellers;
using Viento.Services.Identity;
using Viento.Services.Infrastructure.Storage;
using Viento.Services.People;

namespace Viento.Services.Sellers;

/// <summary>An uploaded file as the service sees it (the API layer adapts IFormFile to this).</summary>
public sealed record UploadedFile(Stream Content, string? FileName, long Length);

/// <summary>
/// The seller's own onboarding. Every method takes the signed-in user's id; the seller is always looked up from it,
/// so one seller can never read or change another seller's application.
/// </summary>
public interface ISellerOnboardingService
{
    Task<Result<SellerApplicationResponse>> GetAsync(long userId, CancellationToken cancellationToken = default);
    Task<Result<SellerApplicationResponse>> SavePersonalAsync(long userId, SavePersonalDetailsRequest request, CancellationToken cancellationToken = default);
    Task<Result<SellerApplicationResponse>> SaveBusinessAsync(long userId, SaveBusinessDetailsRequest request, CancellationToken cancellationToken = default);
    Task<Result<SellerApplicationResponse>> SaveAddressesAsync(long userId, SaveSellerAddressesRequest request, CancellationToken cancellationToken = default);
    Task<Result<SellerApplicationResponse>> SaveBankAsync(long userId, SaveBankAccountRequest request, CancellationToken cancellationToken = default);
    Task<Result<SellerApplicationResponse>> SaveStoreAsync(long userId, SaveStoreProfileRequest request, CancellationToken cancellationToken = default);
    Task<Result<SellerApplicationResponse>> UploadLogoAsync(long userId, UploadedFile file, CancellationToken cancellationToken = default);
    Task<Result<SellerApplicationResponse>> UploadDocumentAsync(long userId, SellerDocumentType docType, UploadedFile file, CancellationToken cancellationToken = default);
    Task<Result<SellerApplicationResponse>> DeleteDocumentAsync(long userId, long documentId, CancellationToken cancellationToken = default);
    Task<Result<FileDownload>> GetDocumentFileAsync(long userId, long documentId, CancellationToken cancellationToken = default);
    Task<Result<SellerApplicationResponse>> AcceptAgreementAsync(long userId, AcceptAgreementRequest request, ClientContext client, CancellationToken cancellationToken = default);
    Task<Result<SellerApplicationResponse>> SubmitAsync(long userId, CancellationToken cancellationToken = default);
    Task<Result<SlugAvailabilityResponse>> CheckSlugAsync(long userId, string slug, CancellationToken cancellationToken = default);
    Task<Result<SellerDashboardResponse>> GetDashboardAsync(long userId, CancellationToken cancellationToken = default);
}

internal sealed class SellerOnboardingService(
    ISellerRepository sellers,
    IPersonRepository persons,
    IAddressRepository addresses,
    IOutboxRepository outbox,
    IUnitOfWork unitOfWork,
    IProfileService profiles,
    IBankAccountProtector bankProtector,
    IFileStorage storage,
    IOtpService otp,
    IOptions<SellerOptions> options,
    ILogger<SellerOnboardingService> logger) : ISellerOnboardingService
{
    private readonly SellerOptions _options = options.Value;

    private static readonly Error NotRegistered =
        Error.NotFound("Sellers.NotRegistered", "No seller account is linked to this login. Verify your mobile on the Sell page to start.");

    public async Task<Result<SellerApplicationResponse>> GetAsync(long userId, CancellationToken cancellationToken = default)
    {
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        return seller is null ? NotRegistered : await LoadAsync(seller.Id, cancellationToken);
    }

    public Task<Result<SellerApplicationResponse>> SavePersonalAsync(long userId, SavePersonalDetailsRequest request,
        CancellationToken cancellationToken = default) =>
        EditAsync(userId, cancellationToken, async seller =>
        {
            var personId = await profiles.EnsurePersonIdAsync(userId, cancellationToken);
            if (personId.IsFailure) return personId.Error;

            await InTransactionAsync(async () =>
            {
                await persons.UpdateBasicAsync(personId.Value, request.FirstName.Trim(), request.LastName?.Trim(),
                    request.Email.Trim().ToLowerInvariant(), userId, cancellationToken);
                await sellers.CompletePersonalAsync(seller.Id, userId, cancellationToken);
            }, cancellationToken);
            return null;
        });

    public Task<Result<SellerApplicationResponse>> SaveBusinessAsync(long userId, SaveBusinessDetailsRequest request,
        CancellationToken cancellationToken = default) =>
        EditAsync(userId, cancellationToken, async seller =>
        {
            if (!Enum.IsDefined(request.BusinessType))
                return Error.Validation("Sellers.InvalidBusinessType", "Select your business type.");

            var pan = SellerFormats.Clean(request.Pan) ?? string.Empty;
            var gstin = SellerFormats.Clean(request.Gstin);
            var enrolment = SellerFormats.Clean(request.EnrolmentId);

            if (!SellerFormats.IsPan(pan))
                return Error.Validation("Sellers.InvalidPan", "Enter a valid 10-character PAN, e.g. ABCDE1234F.");
            if (gstin is null && enrolment is null)
                return Error.Validation("Sellers.TaxIdRequired", "Enter your GSTIN, or your GST enrolment ID if you are not registered for GST.");
            if (gstin is not null && !SellerFormats.IsGstin(gstin))
                return Error.Validation("Sellers.InvalidGstin", "This GSTIN is not valid. Check all 15 characters, e.g. 27AAPFU0939F1ZV.");
            if (gstin is not null && gstin[2..12] != pan)
                return Error.Validation("Sellers.GstinPanMismatch", "The PAN inside your GSTIN (characters 3 to 12) does not match the PAN you entered.");
            if (enrolment is not null && !SellerFormats.IsEnrolmentId(enrolment))
                return Error.Validation("Sellers.InvalidEnrolmentId", "Enter a valid enrolment ID (6 to 20 letters and digits).");

            await sellers.SaveBusinessAsync(seller.Id,
                new SellerBusinessWrite(request.BusinessType, request.LegalName.Trim(), gstin, pan, gstin is null ? enrolment : null),
                userId, cancellationToken);
            return null;
        });

    public Task<Result<SellerApplicationResponse>> SaveAddressesAsync(long userId, SaveSellerAddressesRequest request,
        CancellationToken cancellationToken = default) =>
        EditAsync(userId, cancellationToken, async seller =>
        {
            var pickupMobile = PhoneNumber.Create(request.Pickup.ContactMobile);
            if (pickupMobile.IsFailure) return Error.Validation("Sellers.InvalidContactMobile", "Enter a valid 10-digit mobile for the pickup contact.");

            PhoneNumber? returnMobile = null;
            if (!request.ReturnSameAsPickup)
            {
                if (request.Return is null)
                    return Error.Validation("Sellers.ReturnAddressRequired", "Enter the return address, or choose \"same as pickup\".");
                var parsed = PhoneNumber.Create(request.Return.ContactMobile);
                if (parsed.IsFailure) return Error.Validation("Sellers.InvalidContactMobile", "Enter a valid 10-digit mobile for the return contact.");
                returnMobile = parsed.Value;
            }

            // Address ids come only from this seller's own links, never from the request.
            var current = await sellers.GetOnboardingAsync(seller.Id, cancellationToken);
            var pickupId = current?.Addresses.FirstOrDefault(a => a.Type == SellerAddressType.Pickup)?.AddressId;
            var returnId = current?.Addresses.FirstOrDefault(a => a.Type == SellerAddressType.Return)?.AddressId;

            await InTransactionAsync(async () =>
            {
                var savedPickup = await addresses.SaveAsync(pickupId, Location(request.Pickup), userId, cancellationToken);
                await sellers.SetAddressAsync(seller.Id, SellerAddressType.Pickup, savedPickup, request.Pickup.ContactName.Trim(),
                    pickupMobile.Value.E164, userId, cancellationToken);

                if (request.ReturnSameAsPickup)
                {
                    if (returnId is not null) await sellers.RemoveAddressAsync(seller.Id, SellerAddressType.Return, userId, cancellationToken);
                }
                else
                {
                    var savedReturn = await addresses.SaveAsync(returnId, Location(request.Return!), userId, cancellationToken);
                    await sellers.SetAddressAsync(seller.Id, SellerAddressType.Return, savedReturn, request.Return!.ContactName.Trim(),
                        returnMobile!.E164, userId, cancellationToken);
                }
            }, cancellationToken);
            return null;
        });

    public Task<Result<SellerApplicationResponse>> SaveBankAsync(long userId, SaveBankAccountRequest request,
        CancellationToken cancellationToken = default) =>
        EditAsync(userId, cancellationToken, async seller =>
        {
            var account = request.AccountNumber.Trim();
            var ifsc = SellerFormats.Clean(request.Ifsc) ?? string.Empty;

            if (account != request.ConfirmAccountNumber.Trim())
                return Error.Validation("Sellers.AccountNumberMismatch", "The account numbers do not match.");
            if (account.Length is < 9 or > 18 || !account.All(char.IsAsciiDigit))
                return Error.Validation("Sellers.InvalidAccountNumber", "Enter a valid account number (9 to 18 digits).");
            if (!SellerFormats.IsIfsc(ifsc))
                return Error.Validation("Sellers.InvalidIfsc", "Enter a valid 11-character IFSC, e.g. HDFC0001234.");
            if (!Enum.IsDefined(request.AccountType))
                return Error.Validation("Sellers.InvalidAccountType", "Select savings or current account.");

            await sellers.SaveBankAsync(seller.Id, new SellerBankWrite(
                request.HolderName.Trim(),
                bankProtector.Protect(account),
                account[^4..],
                bankProtector.Hash(account),
                ifsc,
                request.BankName?.Trim(),
                request.AccountType), userId, cancellationToken);
            return null;
        });

    public Task<Result<SellerApplicationResponse>> SaveStoreAsync(long userId, SaveStoreProfileRequest request,
        CancellationToken cancellationToken = default) =>
        EditAsync(userId, cancellationToken, async seller =>
        {
            var slug = string.IsNullOrWhiteSpace(request.Slug) ? SellerFormats.Slugify(request.StoreName) : request.Slug.Trim().ToLowerInvariant();
            if (!SellerFormats.IsSlug(slug))
                return Error.Validation("Sellers.InvalidSlug", "The store link can use lower-case letters, numbers and hyphens (3 to 120 characters).");

            var categories = request.CategorySlugs
                .Select(c => c.Trim().ToLowerInvariant())
                .Where(c => c.Length > 0)
                .Distinct()
                .ToList();
            if (categories.Count == 0) return Error.Validation("Sellers.CategoriesRequired", "Choose at least one category you want to sell in.");
            if (categories.Count > 10) return Error.Validation("Sellers.TooManyCategories", "Choose up to 10 categories.");
            if (categories.Any(c => c.Length > 120 || !c.All(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')))
                return Error.Validation("Sellers.InvalidCategory", "One of the selected categories is not valid.");

            string? supportPhone = null;
            if (!string.IsNullOrWhiteSpace(request.SupportPhone))
            {
                var phone = PhoneNumber.Create(request.SupportPhone);
                if (phone.IsFailure) return Error.Validation("Sellers.InvalidSupportPhone", "Enter a valid 10-digit support number or leave it empty.");
                supportPhone = phone.Value.E164;
            }

            await sellers.SaveStoreAsync(seller.Id, new SellerStoreWrite(
                request.StoreName.Trim(),
                slug,
                request.Description?.Trim(),
                request.SupportEmail?.Trim().ToLowerInvariant(),
                supportPhone,
                categories), userId, cancellationToken);
            return null;
        });

    public Task<Result<SellerApplicationResponse>> UploadLogoAsync(long userId, UploadedFile file, CancellationToken cancellationToken = default) =>
        EditAsync(userId, cancellationToken, async seller =>
        {
            var read = await ReadUploadAsync(file, _options.MaxLogoBytes, cancellationToken);
            if (read.IsFailure) return read.Error;
            var (bytes, contentType) = read.Value;
            if (contentType == UploadInspector.Pdf)
                return Error.Validation("Sellers.InvalidLogo", "The logo must be a JPG, PNG or WebP image.");

            await using var stream = new MemoryStream(bytes);
            var stored = await storage.SaveAsync(stream, "logo" + UploadInspector.Extension(contentType), contentType,
                "sellers/logos", FileVisibility.Public, cancellationToken);
            try
            {
                await sellers.SetLogoAsync(seller.Id, stored.PublicUrl, userId, cancellationToken);
            }
            catch
            {
                await storage.DeleteAsync(stored.Key, FileVisibility.Public, CancellationToken.None);
                throw;
            }
            return null;
        });

    public Task<Result<SellerApplicationResponse>> UploadDocumentAsync(long userId, SellerDocumentType docType, UploadedFile file,
        CancellationToken cancellationToken = default) =>
        EditAsync(userId, cancellationToken, async seller =>
        {
            if (!Enum.IsDefined(docType)) return Error.Validation("Sellers.InvalidDocumentType", "Choose the document type.");

            var read = await ReadUploadAsync(file, _options.MaxDocumentBytes, cancellationToken);
            if (read.IsFailure) return read.Error;
            var (bytes, contentType) = read.Value;
            if (contentType == UploadInspector.Webp)
                return Error.Validation("Sellers.InvalidFileType", "Upload a PDF, JPG or PNG file.");

            await using var stream = new MemoryStream(bytes);
            var stored = await storage.SaveAsync(stream, "doc" + UploadInspector.Extension(contentType), contentType,
                $"kyc/{seller.SellerCode.ToLowerInvariant()}", FileVisibility.Private, cancellationToken);
            try
            {
                await sellers.AddDocumentAsync(seller.Id, new SellerDocumentWrite(
                    docType, stored.Key, UploadInspector.SafeFileName(file.FileName, contentType), contentType, stored.SizeBytes),
                    userId, cancellationToken);
            }
            catch
            {
                // The record was not saved (e.g. the application was submitted meanwhile): do not leave an orphan file.
                await storage.DeleteAsync(stored.Key, FileVisibility.Private, CancellationToken.None);
                throw;
            }

            logger.LogInformation("Seller {SellerCode} uploaded a {DocType} ({Size} bytes).", seller.SellerCode, docType, stored.SizeBytes);
            return null;
        });

    public Task<Result<SellerApplicationResponse>> DeleteDocumentAsync(long userId, long documentId, CancellationToken cancellationToken = default) =>
        EditAsync(userId, cancellationToken, async seller =>
        {
            // The file is kept in private storage for audit; only the record is marked deleted.
            await sellers.DeleteDocumentAsync(seller.Id, documentId, userId, cancellationToken);
            return null;
        });

    public async Task<Result<FileDownload>> GetDocumentFileAsync(long userId, long documentId, CancellationToken cancellationToken = default)
    {
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        if (seller is null) return NotRegistered;
        return await SellerFiles.OpenAsync(sellers, storage, seller.Id, documentId, cancellationToken);
    }

    public Task<Result<SellerApplicationResponse>> AcceptAgreementAsync(long userId, AcceptAgreementRequest request, ClientContext client,
        CancellationToken cancellationToken = default) =>
        EditAsync(userId, cancellationToken, async seller =>
        {
            if (!request.Accept) return Error.Validation("Sellers.AgreementNotAccepted", "Please accept the seller agreement to continue.");
            if (!string.Equals(request.TermsVersion, _options.TermsVersion, StringComparison.Ordinal))
                return Error.Validation("Sellers.TermsOutdated", "The seller terms have been updated. Please reload and read the latest version.");

            await sellers.AcceptAgreementAsync(seller.Id, _options.TermsVersion, userId, otp.HashIp(client.IpAddress),
                client.UserAgent, cancellationToken);
            return null;
        });

    public Task<Result<SellerApplicationResponse>> SubmitAsync(long userId, CancellationToken cancellationToken = default) =>
        EditAsync(userId, cancellationToken, async seller =>
        {
            var data = await sellers.GetOnboardingAsync(seller.Id, cancellationToken);
            if (data is null) return NotRegistered;

            await InTransactionAsync(async () =>
            {
                var change = await sellers.SubmitAsync(seller.Id, userId, cancellationToken);
                await outbox.EnqueueStatusChangedAsync(new SellerStatusChangedEvent(
                    seller.Id, seller.SellerCode, data.Seller.StoreName, change.FromStatus, change.ToStatus, null,
                    data.Seller.OwnerMobile, data.Seller.OwnerFirstName, data.Seller.OwnerEmail), cancellationToken);
            }, cancellationToken);

            logger.LogInformation("Seller {SellerCode} submitted the application.", seller.SellerCode);
            return null;
        });

    public async Task<Result<SlugAvailabilityResponse>> CheckSlugAsync(long userId, string slug, CancellationToken cancellationToken = default)
    {
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        if (seller is null) return NotRegistered;

        var clean = SellerFormats.Slugify(slug ?? string.Empty);
        if (!SellerFormats.IsSlug(clean)) return new SlugAvailabilityResponse(clean, false);
        return new SlugAvailabilityResponse(clean, await sellers.IsSlugAvailableAsync(clean, seller.Id, cancellationToken));
    }

    public async Task<Result<SellerDashboardResponse>> GetDashboardAsync(long userId, CancellationToken cancellationToken = default)
    {
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        if (seller is null) return NotRegistered;
        return new SellerDashboardResponse
        {
            SellerCode = seller.SellerCode,
            StoreName = seller.StoreName,
            Slug = seller.Slug,
            LogoUrl = seller.LogoUrl,
            Status = seller.Status,
            ApprovedAt = seller.ApprovedAt,
        };
    }

    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Shared shape of every step: find the caller's seller, refuse early when it can no longer be edited (the
    /// procedures check again), run the step, then return the whole application so the wizard can refresh.
    /// </summary>
    private async Task<Result<SellerApplicationResponse>> EditAsync(long userId, CancellationToken cancellationToken,
        Func<SellerSummaryRecord, Task<Error?>> step)
    {
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        if (seller is null) return NotRegistered;
        if (!SellerApplicationMapper.IsEditable(seller.Status))
            return Error.Conflict("Sellers.NotEditable", seller.Status switch
            {
                SellerStatus.Submitted or SellerStatus.UnderReview => "Your application is with our team for review, so it cannot be changed right now.",
                SellerStatus.Approved => "Your seller account is approved. These details can no longer be changed from onboarding.",
                _ => "This seller account is closed for changes. Please contact seller support.",
            });

        var error = await step(seller);
        return error is not null ? error : await LoadAsync(seller.Id, cancellationToken);
    }

    private async Task<Result<SellerApplicationResponse>> LoadAsync(long sellerId, CancellationToken cancellationToken)
    {
        var data = await sellers.GetOnboardingAsync(sellerId, cancellationToken);
        return data is null ? NotRegistered : SellerApplicationMapper.Map(data, _options.TermsVersion, forAdmin: false);
    }

    private async Task InTransactionAsync(Func<Task> work, CancellationToken cancellationToken)
    {
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            await work();
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private static AddressLocation Location(SellerAddressInput a) =>
        new(a.Line1.Trim(), a.Line2?.Trim(), a.Landmark?.Trim(), a.City.Trim(), a.StateId, a.Pincode.Trim());

    /// <summary>Reads the upload into memory (it is size-limited) and identifies it by content.</summary>
    private static async Task<Result<(byte[] Bytes, string ContentType)>> ReadUploadAsync(UploadedFile file, long maxBytes,
        CancellationToken cancellationToken)
    {
        var maxMb = maxBytes / (1024 * 1024);
        if (file.Length <= 0) return Error.Validation("Sellers.EmptyFile", "The file is empty.");
        if (file.Length > maxBytes) return Error.Validation("Sellers.FileTooLarge", $"The file is too large. The limit is {maxMb} MB.");

        using var buffer = new MemoryStream((int)file.Length);
        await file.Content.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length > maxBytes) return Error.Validation("Sellers.FileTooLarge", $"The file is too large. The limit is {maxMb} MB.");

        var bytes = buffer.ToArray();
        var contentType = UploadInspector.Sniff(bytes.AsSpan(0, Math.Min(bytes.Length, 16)));
        return contentType is null
            ? Error.Validation("Sellers.InvalidFileType", "Upload a PDF, JPG or PNG file.")
            : (bytes, contentType);
    }
}

/// <summary>Opens a private KYC file after the caller's access to that seller has been established.</summary>
internal static class SellerFiles
{
    public static async Task<Result<FileDownload>> OpenAsync(ISellerRepository sellers, IFileStorage storage, long sellerId, long documentId,
        CancellationToken cancellationToken)
    {
        var doc = await sellers.GetDocumentAsync(sellerId, documentId, cancellationToken);
        if (doc is null) return Error.NotFound("Sellers.DocumentNotFound", "Document not found.");

        var stream = await storage.OpenReadAsync(doc.FileKey, FileVisibility.Private, cancellationToken);
        if (stream is null) return Error.NotFound("Sellers.FileMissing", "The file for this document could not be found.");

        return new FileDownload(stream, doc.ContentType, doc.FileName);
    }
}
