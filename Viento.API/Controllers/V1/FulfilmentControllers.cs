using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Common;
using Viento.Models.Fulfilment;
using Viento.Models.Ordering;
using Viento.Services.Fulfilment;
using Viento.Services.Sellers;

namespace Viento.API.Controllers.V1;

/// <summary>
/// The signed-in customer's cancellations, returns and GST documents. Orders themselves are at me/orders.
/// </summary>
[Route(ApiRoutes.V1 + "/me")]
[Authorize(Policy = Policies.Customer)]
public sealed class MeFulfilmentController(
    ICurrentUser currentUser,
    IFulfilmentService fulfilment,
    IReturnService returns,
    IGstDocumentService documents) : ApiControllerBase
{
    private const long MaxPhotoRequestBytes = 6 * 1024 * 1024;

    /// <summary>
    /// Cancels lines before the seller packs them (all lines that can still be cancelled when itemIds is empty).
    /// Paid online: the refund to the original payment starts at once.
    /// </summary>
    /// <remarks>Example: { "itemIds": [12], "reasonCode": "changedMind", "reason": "Ordered the wrong size" }</remarks>
    [HttpPost("orders/{orderNumber}/cancel")]
    [ProducesResponseType<CancelResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(string orderNumber, [FromBody] CancelOrderRequest request, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.CancelOrderAsync(currentUser.RequiredUserId, false, orderNumber, request, cancellationToken));

    /// <summary>
    /// Requests a return or an exchange for delivered lines of one seller (the sub-order), within the return window.
    /// Upload photos first (POST me/returns/images) and pass their keys. Cash on delivery orders need bank details.
    /// </summary>
    [HttpPost("orders/{orderNumber}/returns")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateReturn(string orderNumber, [FromBody] CreateReturnRequestBody request, CancellationToken cancellationToken) =>
        FromResult(await returns.CreateAsync(currentUser.RequiredUserId, orderNumber, request, cancellationToken));

    /// <summary>Uploads a return photo (JPG, PNG or WebP, up to 5 MB). Returns the key to send with the return request.</summary>
    [HttpPost("returns/images")]
    [RequestSizeLimit(MaxPhotoRequestBytes)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<UploadedImageResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UploadPhoto(IFormFile file, CancellationToken cancellationToken)
    {
        await using var stream = file.OpenReadStream();
        return FromResult(await returns.UploadImageAsync(currentUser.RequiredUserId, new UploadedFile(stream, file.FileName, file.Length), cancellationToken));
    }

    /// <summary>My returns, newest first. statuses: e.g. "requested,approved".</summary>
    [HttpGet("returns")]
    [ProducesResponseType<PagedResult<ReturnListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Returns([FromQuery] ReturnListQuery query, CancellationToken cancellationToken) =>
        Ok(await returns.ListMineAsync(currentUser.RequiredUserId, query, cancellationToken));

    [HttpGet("returns/{returnNumber}")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Return(string returnNumber, CancellationToken cancellationToken) =>
        FromResult(await returns.GetMineAsync(currentUser.RequiredUserId, returnNumber, cancellationToken));

    /// <summary>Withdraws a return request before the items are picked up.</summary>
    [HttpPost("returns/{returnNumber}/cancel")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelReturn(string returnNumber, CancellationToken cancellationToken) =>
        FromResult(await returns.CancelMineAsync(currentUser.RequiredUserId, returnNumber, cancellationToken));

    [HttpGet("returns/{returnNumber}/images/{imageId:long}")]
    [Produces("image/jpeg", "image/png", "image/webp", "application/problem+json")]
    public async Task<IActionResult> ReturnPhoto(string returnNumber, long imageId, CancellationToken cancellationToken)
    {
        var file = await returns.GetImageAsync(currentUser.RequiredUserId, DocumentViewer.Buyer, returnNumber, imageId, cancellationToken);
        return file.IsSuccess ? File(file.Value.Content, file.Value.ContentType) : Problem(file.Error);
    }

    /// <summary>GST invoice or credit note PDF of one of my orders. kind: invoice or credit-note.</summary>
    [HttpGet("documents/{kind}/{id:long}")]
    [Produces("application/pdf", "application/problem+json")]
    public async Task<IActionResult> Document(string kind, long id, CancellationToken cancellationToken)
    {
        var file = await documents.DownloadAsync(kind, id, DocumentViewer.Buyer, currentUser.RequiredUserId, null, cancellationToken);
        return file.IsSuccess ? File(file.Value.Content, file.Value.ContentType, file.Value.FileName) : Problem(file.Error);
    }
}

/// <summary>
/// Shipment tracking webhooks. Shiprocket dashboard (Settings > API > Webhooks): URL
/// https://{api-host}/api/v1/webhooks/shipping/shiprocket with the token in Shipping:Shiprocket:WebhookToken (sent back
/// as x-api-key). Replayed scans are recognised and ignored.
/// </summary>
[Route(ApiRoutes.V1)]
public sealed class ShippingWebhooksController(IFulfilmentService fulfilment, ILogger<ShippingWebhooksController> logger) : ApiControllerBase
{
    private const int MaxWebhookBytes = 256 * 1024;

    [HttpPost("webhooks/shipping/{provider}")]
    [AllowAnonymous]
    [DisableRateLimiting]
    [RequestSizeLimit(MaxWebhookBytes)]
    public async Task<IActionResult> Webhook(string provider, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(cancellationToken);
        var token = Request.Headers["x-api-key"].ToString();
        if (string.IsNullOrWhiteSpace(token)) token = Request.Headers["X-Api-Key"].ToString();

        var result = await fulfilment.HandleTrackingWebhookAsync(provider, body, token, cancellationToken);
        if (result.IsFailure)
        {
            logger.LogWarning("Shipping webhook from {Provider} rejected: {Code}", provider, result.Error.Code);
            return Problem(result.Error);
        }
        return Ok(new { status = "ok", result = result.Value });
    }

    /// <summary>
    /// Development only (simulated provider): sends a courier scan for a simulated AWB through the webhook, as if the
    /// courier reported it. status: pickupScheduled, inTransit, outForDelivery, delivered, deliveryFailed, rtoInitiated,
    /// rtoDelivered. Repeat with the same eventId to see the replay ignored.
    /// </summary>
    [HttpPost("shipping/simulated/{awb}/events")]
    [DevelopmentOnly]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Simulate(string awb, [FromBody] SimulatedTrackingRequest request, CancellationToken cancellationToken)
    {
        var result = await fulfilment.SimulateTrackingAsync(awb, request, cancellationToken);
        return result.IsSuccess ? Ok(new { status = "ok", result = result.Value }) : Problem(result.Error);
    }
}
