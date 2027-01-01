using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Common;
using Viento.Models.Sellers;
using Viento.Services.Fulfilment;
using Viento.Services.Sellers;

namespace Viento.API.Controllers.V1.Admin;

/// <summary>
/// Seller review queue. Requires an admin with the <c>sellers.review</c> permission.
/// Flow: submitted → start-review → approve / request-changes / reject; approved ↔ suspend / reinstate.
/// Each action is recorded in the status history and notifies the seller (SMS + email through the outbox).
/// </summary>
[Route(ApiRoutes.V1 + "/admin/sellers")]
[Authorize(Policy = Policies.SellersReview)]
public sealed class AdminSellersController(ISellerReviewService reviews, ICurrentUser currentUser) : ApiControllerBase
{
    /// <summary>Paged list. Filter by <c>status</c> and <c>search</c>; <c>sortBy</c> = submittedAt (default), createdAt, storeName, status.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<SellerListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] SellerListQuery query, CancellationToken cancellationToken) =>
        Ok(await reviews.ListAsync(query, cancellationToken));

    /// <summary>Number of sellers in each status, for the filter tabs.</summary>
    [HttpGet("counts")]
    [ProducesResponseType<IReadOnlyDictionary<SellerStatus, int>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Counts(CancellationToken cancellationToken) =>
        Ok(await reviews.GetStatusCountsAsync(cancellationToken));

    /// <summary>The full application with documents and history. Bank account numbers are masked.</summary>
    [HttpGet("{id:long}")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(long id, CancellationToken cancellationToken) =>
        FromResult(await reviews.GetAsync(id, cancellationToken));

    /// <summary>Streams a KYC document from private storage.</summary>
    [HttpGet("{id:long}/documents/{documentId:long}/file")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> DownloadDocument(long id, long documentId, CancellationToken cancellationToken)
    {
        var result = await reviews.GetDocumentFileAsync(id, documentId, cancellationToken);
        if (result.IsFailure) return Problem(result.Error);
        Response.Headers.CacheControl = "no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(result.Value.Content, result.Value.ContentType, result.Value.FileName);
    }

    /// <summary>Approve or reject one document (a note is required to reject). Only while submitted or under review.</summary>
    [HttpPost("{id:long}/documents/{documentId:long}/review")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ReviewDocument(long id, long documentId, [FromBody] ReviewDocumentRequest request, CancellationToken cancellationToken) =>
        FromResult(await reviews.ReviewDocumentAsync(id, documentId, request, AdminId, cancellationToken));

    /// <summary>Submitted → under review.</summary>
    [HttpPost("{id:long}/start-review")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> StartReview(long id, [FromBody] SellerReviewRequest? request, CancellationToken cancellationToken) =>
        Apply(id, SellerReviewAction.StartReview, request, cancellationToken);

    /// <summary>Sends the application back to the seller. <c>reason</c> is required and shown to the seller.</summary>
    [HttpPost("{id:long}/request-changes")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> RequestChanges(long id, [FromBody] SellerReviewRequest request, CancellationToken cancellationToken) =>
        Apply(id, SellerReviewAction.RequestChanges, request, cancellationToken);

    /// <summary>Approves the seller (pending documents are approved too). Product listing unlocks.</summary>
    [HttpPost("{id:long}/approve")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Approve(long id, [FromBody] SellerReviewRequest? request, CancellationToken cancellationToken) =>
        Apply(id, SellerReviewAction.Approve, request, cancellationToken);

    /// <summary>Rejects the application (final). <c>reason</c> is required.</summary>
    [HttpPost("{id:long}/reject")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Reject(long id, [FromBody] SellerReviewRequest request, CancellationToken cancellationToken) =>
        Apply(id, SellerReviewAction.Reject, request, cancellationToken);

    /// <summary>Suspends an approved seller. <c>reason</c> is required. The seller loses access to the seller panel at once.</summary>
    [HttpPost("{id:long}/suspend")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Suspend(long id, [FromBody] SellerReviewRequest request, CancellationToken cancellationToken) =>
        Apply(id, SellerReviewAction.Suspend, request, cancellationToken);

    /// <summary>Suspended → approved.</summary>
    [HttpPost("{id:long}/reinstate")]
    [ProducesResponseType<SellerApplicationResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Reinstate(long id, [FromBody] SellerReviewRequest? request, CancellationToken cancellationToken) =>
        Apply(id, SellerReviewAction.Reinstate, request, cancellationToken);

    /// <summary>
    /// The seller's own courier pickup location (Shiprocket nickname "VTO-{SellerCode}"), its sync status and last error,
    /// and the nickname bookings use right now (the platform location until the seller's is registered).
    /// </summary>
    [HttpGet("{id:long}/pickup-location")]
    [ProducesResponseType<SellerPickupLocationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPickupLocation(long id, [FromServices] ISellerPickupService pickups, CancellationToken cancellationToken) =>
        FromResult(await pickups.GetAsync(id, cancellationToken));

    /// <summary>
    /// Registers (or re-registers) the seller's pickup location with the shipping provider now, resetting the retry
    /// count. A provider failure is returned in <c>status</c> / <c>lastError</c> (pendingRetry), not as an error.
    /// </summary>
    [HttpPost("{id:long}/pickup-location/sync")]
    [ProducesResponseType<SellerPickupLocationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SyncPickupLocation(long id, [FromServices] ISellerPickupService pickups, CancellationToken cancellationToken) =>
        FromResult(await pickups.SyncAsync(id, AdminId, force: true, cancellationToken));

    private long AdminId => currentUser.RequiredUserId;

    private async Task<IActionResult> Apply(long id, SellerReviewAction action, SellerReviewRequest? request, CancellationToken cancellationToken) =>
        FromResult(await reviews.ApplyAsync(id, action, request ?? new SellerReviewRequest(), AdminId, cancellationToken));
}
