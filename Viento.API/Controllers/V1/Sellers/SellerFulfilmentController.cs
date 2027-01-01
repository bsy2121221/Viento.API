using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Common;
using Viento.Models.Fulfilment;
using Viento.Models.Ordering;
using Viento.Models.Sellers;
using Viento.Services.Fulfilment;

namespace Viento.API.Controllers.V1.Sellers;

/// <summary>
/// Order processing for the approved seller: accept -> pack (weight and size) -> shipment (courier booking with AWB and
/// label, or self-ship with your courier and AWB) -> dispatch. Self-shipped parcels: update delivery yourself.
/// Not accepted within the SLA (GET seller/shipping/setup) = cancelled automatically and refunded.
/// </summary>
[Route(ApiRoutes.V1 + "/seller")]
[Authorize(Policy = Policies.ApprovedSeller)]
public sealed class SellerFulfilmentController(
    ICurrentUser currentUser,
    IFulfilmentService fulfilment,
    IReturnService returns,
    IGstDocumentService documents) : ApiControllerBase
{
    private long UserId => currentUser.RequiredUserId;

    /// <summary>Shipping provider in use, the acceptance SLA and the couriers for self-ship.</summary>
    [HttpGet("shipping/setup")]
    [ProducesResponseType<ShippingSetupResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Setup(CancellationToken cancellationToken) => Ok(await fulfilment.GetSetupAsync(cancellationToken));

    /// <summary>Your courier pickup location (where couriers collect your parcels) and its registration status.</summary>
    [HttpGet("shipping/pickup-location")]
    [ProducesResponseType<SellerPickupLocationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> PickupLocation([FromServices] ISellerPickupService pickups, CancellationToken cancellationToken) =>
        FromResult(await pickups.GetForOwnerAsync(UserId, cancellationToken));

    [HttpPost("orders/{subOrderNumber}/accept")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Accept(string subOrderNumber, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.AcceptAsync(UserId, false, subOrderNumber, cancellationToken));

    /// <summary>Example: { "weightGrams": 750, "lengthCm": 30, "breadthCm": 20, "heightCm": 10 }</summary>
    [HttpPost("orders/{subOrderNumber}/pack")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Pack(string subOrderNumber, [FromBody] PackRequest request, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.PackAsync(UserId, false, subOrderNumber, request, cancellationToken));

    /// <summary>
    /// Creates the shipment and issues the GST invoice. { "mode": "aggregator" } books the courier (AWB + label + pickup);
    /// { "mode": "selfShip", "courierId": 1, "awb": "1234567890", "dispatchNow": true } records your own courier.
    /// </summary>
    [HttpPost("orders/{subOrderNumber}/shipment")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateShipment(string subOrderNumber, [FromBody] CreateShipmentRequest request, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.CreateShipmentAsync(UserId, false, subOrderNumber, request, cancellationToken));

    /// <summary>Cancels the shipment before the courier picks it up (the order goes back to Packed).</summary>
    [HttpDelete("orders/{subOrderNumber}/shipment")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelShipment(string subOrderNumber, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.CancelShipmentAsync(UserId, false, subOrderNumber, cancellationToken));

    /// <summary>The parcel has been handed to the courier (the order becomes Shipped).</summary>
    [HttpPost("orders/{subOrderNumber}/dispatch")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Dispatch(string subOrderNumber, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.DispatchAsync(UserId, false, subOrderNumber, cancellationToken));

    /// <summary>Self-shipped parcels: { "status": "outForDelivery" | "delivered" | "deliveryFailed" | "rtoInitiated" | "rtoDelivered" }.</summary>
    [HttpPost("orders/{subOrderNumber}/delivery")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Delivery(string subOrderNumber, [FromBody] DeliveryUpdateRequest request, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.UpdateDeliveryAsync(UserId, false, subOrderNumber, request, cancellationToken));

    /// <summary>Cancels your part of the order before it ships (e.g. out of stock). The buyer is refunded.</summary>
    [HttpPost("orders/{subOrderNumber}/cancel")]
    [ProducesResponseType<CancelResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(string subOrderNumber, [FromBody] SellerCancelRequest request, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.SellerCancelAsync(UserId, false, subOrderNumber, request, cancellationToken));

    /// <summary>Shipping label PDF (or a redirect to the courier's label).</summary>
    [HttpGet("orders/{subOrderNumber}/label")]
    [Produces("application/pdf", "application/problem+json")]
    public async Task<IActionResult> Label(string subOrderNumber, CancellationToken cancellationToken) =>
        LabelResponse(await fulfilment.GetLabelAsync(UserId, false, subOrderNumber, cancellationToken));

    /// <summary>Your GST invoice or credit note PDF. kind: invoice or credit-note.</summary>
    [HttpGet("documents/{kind}/{id:long}")]
    [Produces("application/pdf", "application/problem+json")]
    public async Task<IActionResult> Document(string kind, long id, CancellationToken cancellationToken)
    {
        var file = await documents.DownloadForSellerAsync(kind, id, UserId, cancellationToken);
        return file.IsSuccess ? File(file.Value.Content, file.Value.ContentType, file.Value.FileName) : Problem(file.Error);
    }

    // ---------------------------------------------------------------- Returns

    /// <summary>Returns of your orders. statuses: e.g. "requested" (to review), "approved,pickupScheduled,pickedUp" (on the way).</summary>
    [HttpGet("returns")]
    [ProducesResponseType<PagedResult<ReturnListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Returns([FromQuery] ReturnListQuery query, CancellationToken cancellationToken) =>
        FromResult(await returns.ListAsync(UserId, false, query, cancellationToken));

    [HttpGet("returns/{returnNumber}")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Return(string returnNumber, CancellationToken cancellationToken) =>
        FromResult(await returns.GetAsync(UserId, false, returnNumber, cancellationToken));

    /// <summary>Approves the request. A return pickup is booked with the courier when courier booking is set up.</summary>
    [HttpPost("returns/{returnNumber}/approve")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Approve(string returnNumber, [FromBody] ReturnDecisionRequest request, CancellationToken cancellationToken) =>
        FromResult(await returns.ApproveAsync(UserId, false, returnNumber, request, cancellationToken));

    /// <summary>Rejects the request; the note (required) is sent to the buyer.</summary>
    [HttpPost("returns/{returnNumber}/reject")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reject(string returnNumber, [FromBody] ReturnDecisionRequest request, CancellationToken cancellationToken) =>
        FromResult(await returns.RejectAsync(UserId, false, returnNumber, request, cancellationToken));

    [HttpPost("returns/{returnNumber}/picked-up")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> PickedUp(string returnNumber, CancellationToken cancellationToken) =>
        FromResult(await returns.MarkPickedUpAsync(UserId, false, returnNumber, cancellationToken));

    /// <summary>The items are back and checked: stock goes back on hand, the refund is issued and the invoice credited.</summary>
    [HttpPost("returns/{returnNumber}/received")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Received(string returnNumber, [FromBody] ReturnDecisionRequest request, CancellationToken cancellationToken) =>
        FromResult(await returns.MarkReceivedAsync(UserId, false, returnNumber, request, cancellationToken));

    /// <summary>Exchanges: ships the replacement ({ "mode": "aggregator" } or self-ship with courier and AWB).</summary>
    [HttpPost("returns/{returnNumber}/replacement")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Replacement(string returnNumber, [FromBody] ShipReplacementRequest request, CancellationToken cancellationToken) =>
        FromResult(await returns.ShipReplacementAsync(UserId, false, returnNumber, request, cancellationToken));

    /// <summary>Exchanges: the replacement was delivered.</summary>
    [HttpPost("returns/{returnNumber}/complete")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Complete(string returnNumber, CancellationToken cancellationToken) =>
        FromResult(await returns.CompleteAsync(UserId, false, returnNumber, cancellationToken));

    [HttpGet("returns/{returnNumber}/images/{imageId:long}")]
    [Produces("image/jpeg", "image/png", "image/webp", "application/problem+json")]
    public async Task<IActionResult> ReturnPhoto(string returnNumber, long imageId, CancellationToken cancellationToken)
    {
        var file = await returns.GetImageAsync(UserId, DocumentViewer.Seller, returnNumber, imageId, cancellationToken);
        return file.IsSuccess ? File(file.Value.Content, file.Value.ContentType) : Problem(file.Error);
    }

    private IActionResult LabelResponse(Result<LabelResult> result)
    {
        if (result.IsFailure) return Problem(result.Error);
        return result.Value.File is { } f ? File(f.Content, f.ContentType, f.FileName) : Redirect(result.Value.Url!);
    }
}
