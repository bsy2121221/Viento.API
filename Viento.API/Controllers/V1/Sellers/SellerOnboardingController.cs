using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Sellers;
using Viento.Services.Identity;
using Viento.Services.Sellers;

namespace Viento.API.Controllers.V1.Sellers;

/// <summary>
/// The seller's own onboarding wizard (8 resumable steps). Sign in first with POST auth/otp/send + otp/verify using
/// purpose "sellerSignup". The seller is always the signed-in user; no seller id is ever accepted from the client.
/// Every save returns the whole application so the wizard can refresh in one go.
/// </summary>
[Route(ApiRoutes.V1 + "/seller/onboarding")]
[Authorize(Policy = Policies.Seller)]
public sealed class SellerOnboardingController(ICurrentUser currentUser, ISellerOnboardingService onboarding) : ApiControllerBase
{
    private const long MaxUploadBytes = 6 * 1024 * 1024;

    /// <summary>Upload body for POST seller/onboarding/documents.</summary>
    public sealed class UploadDocumentForm
    {
        /// <summary>gstCertificate, panCard, cancelledCheque, addressProof or other.</summary>
        [Required]
        public SellerDocumentType DocType { get; init; }

        /// <summary>PDF, JPG or PNG, up to 5 MB.</summary>
        [Required]
        public IFormFile File { get; init; } = null!;
    }

    /// <summary>Status, steps and everything saved so far.</summary>
    [HttpGet]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        FromResult(await onboarding.GetAsync(UserId, cancellationToken));

    /// <summary>Step 2: owner name and email.</summary>
    [HttpPut("personal")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SavePersonal([FromBody] SavePersonalDetailsRequest request, CancellationToken cancellationToken) =>
        FromResult(await onboarding.SavePersonalAsync(UserId, request, cancellationToken));

    /// <summary>Step 3: business type, legal name, PAN and GSTIN (or GST enrolment ID).</summary>
    /// <remarks>Test pair: GSTIN <c>08ABCDE1234F1Z0</c> with PAN <c>ABCDE1234F</c>.</remarks>
    [HttpPut("business")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveBusiness([FromBody] SaveBusinessDetailsRequest request, CancellationToken cancellationToken) =>
        FromResult(await onboarding.SaveBusinessAsync(UserId, request, cancellationToken));

    /// <summary>Step 4: pickup address, and a separate return address unless <c>returnSameAsPickup</c> is true.</summary>
    [HttpPut("addresses")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveAddresses([FromBody] SaveSellerAddressesRequest request, CancellationToken cancellationToken) =>
        FromResult(await onboarding.SaveAddressesAsync(UserId, request, cancellationToken));

    /// <summary>Step 5: payout bank account. The number is encrypted before it is stored and never returned.</summary>
    [HttpPut("bank")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveBank([FromBody] SaveBankAccountRequest request, CancellationToken cancellationToken) =>
        FromResult(await onboarding.SaveBankAsync(UserId, request, cancellationToken));

    /// <summary>Step 6: store name, public link, description and the categories you want to sell in.</summary>
    [HttpPut("store")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveStore([FromBody] SaveStoreProfileRequest request, CancellationToken cancellationToken) =>
        FromResult(await onboarding.SaveStoreAsync(UserId, request, cancellationToken));

    /// <summary>Optional store logo (JPG, PNG or WebP, up to 2 MB). Public image.</summary>
    [HttpPost("store/logo")]
    [RequestSizeLimit(MaxUploadBytes)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UploadLogo(IFormFile file, CancellationToken cancellationToken)
    {
        await using var stream = file.OpenReadStream();
        return FromResult(await onboarding.UploadLogoAsync(UserId, new UploadedFile(stream, file.FileName, file.Length), cancellationToken));
    }

    /// <summary>Step 7: upload a KYC document. Uploading the same type again replaces it.</summary>
    /// <remarks>Required: panCard and cancelledCheque, plus gstCertificate when a GSTIN is saved. Files go to private storage.</remarks>
    [HttpPost("documents")]
    [RequestSizeLimit(MaxUploadBytes)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UploadDocument([FromForm] UploadDocumentForm form, CancellationToken cancellationToken)
    {
        await using var stream = form.File.OpenReadStream();
        return FromResult(await onboarding.UploadDocumentAsync(UserId, form.DocType,
            new UploadedFile(stream, form.File.FileName, form.File.Length), cancellationToken));
    }

    /// <summary>Downloads one of your own documents.</summary>
    [HttpGet("documents/{id:long}/file")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> DownloadDocument(long id, CancellationToken cancellationToken) =>
        PrivateFile(await onboarding.GetDocumentFileAsync(UserId, id, cancellationToken));

    [HttpDelete("documents/{id:long}")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteDocument(long id, CancellationToken cancellationToken) =>
        FromResult(await onboarding.DeleteDocumentAsync(UserId, id, cancellationToken));

    /// <summary>Step 8: accept the seller agreement. Send the <c>termsVersion</c> returned by GET.</summary>
    [HttpPut("agreement")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AcceptAgreement([FromBody] AcceptAgreementRequest request, CancellationToken cancellationToken) =>
        FromResult(await onboarding.AcceptAgreementAsync(UserId, request, Client, cancellationToken));

    /// <summary>Sends the application for review. All 8 steps must be complete. Details are locked until the review ends.</summary>
    [HttpPost("submit")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Submit(CancellationToken cancellationToken) =>
        FromResult(await onboarding.SubmitAsync(UserId, cancellationToken));

    /// <summary>Checks whether a store link is free (the value is normalised, e.g. "My Shop" → "my-shop").</summary>
    [HttpGet("slug-availability")]
    [ProducesResponseType<SlugAvailabilityResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SlugAvailability([FromQuery, Required, StringLength(120)] string slug, CancellationToken cancellationToken) =>
        FromResult(await onboarding.CheckSlugAsync(UserId, slug, cancellationToken));

    private long UserId => currentUser.RequiredUserId;

    private ClientContext Client => new(HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString());

    private IActionResult PrivateFile(Viento.Models.Common.Result<FileDownload> result)
    {
        if (result.IsFailure) return Problem(result.Error);
        Response.Headers.CacheControl = "no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(result.Value.Content, result.Value.ContentType, result.Value.FileName);
    }
}

/// <summary>Seller panel. Only sellers whose account is approved right now (checked in the database) get in.</summary>
[Route(ApiRoutes.V1 + "/seller")]
[Authorize(Policy = Policies.ApprovedSeller)]
public sealed class SellerPanelController(ICurrentUser currentUser, ISellerOnboardingService onboarding) : ApiControllerBase
{
    /// <summary>Approved sellers only: 403 for draft, submitted, rejected or suspended sellers.</summary>
    /// <remarks>Product, order and payout endpoints (Phase 3 onwards) use the same ApprovedSeller policy.</remarks>
    [HttpGet("dashboard")]
    [ProducesResponseType<SellerDashboardResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Dashboard(CancellationToken cancellationToken) =>
        FromResult(await onboarding.GetDashboardAsync(currentUser.RequiredUserId, cancellationToken));
}
