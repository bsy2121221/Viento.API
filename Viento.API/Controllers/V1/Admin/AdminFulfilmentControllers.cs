using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Common;
using Viento.Models.Fulfilment;
using Viento.Models.Ordering;
using Viento.Services.Fulfilment;

namespace Viento.API.Controllers.V1.Admin;

/// <summary>
/// Admin fulfilment (needs orders.manage): the same steps as the seller for any seller order (accept, pack, shipment,
/// dispatch, delivery, cancel), cancelling any order, labels and GST documents.
/// </summary>
[Route(ApiRoutes.V1 + "/admin")]
[Authorize(Policy = Policies.OrdersManage)]
public sealed class AdminFulfilmentController(
    ICurrentUser currentUser,
    IFulfilmentService fulfilment,
    IGstDocumentService documents) : ApiControllerBase
{
    private long UserId => currentUser.RequiredUserId;

    [HttpGet("shipping/setup")]
    [ProducesResponseType<ShippingSetupResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Setup(CancellationToken cancellationToken) => Ok(await fulfilment.GetSetupAsync(cancellationToken));

    /// <summary>Cancels lines of any order until they ship (all remaining lines when itemIds is empty). Paid online: refunded.</summary>
    [HttpPost("orders/{orderNumber}/cancel")]
    [ProducesResponseType<CancelResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelOrder(string orderNumber, [FromBody] CancelOrderRequest request, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.CancelOrderAsync(UserId, true, orderNumber, request, cancellationToken));

    [HttpPost("seller-orders/{subOrderNumber}/accept")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Accept(string subOrderNumber, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.AcceptAsync(UserId, true, subOrderNumber, cancellationToken));

    [HttpPost("seller-orders/{subOrderNumber}/pack")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Pack(string subOrderNumber, [FromBody] PackRequest request, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.PackAsync(UserId, true, subOrderNumber, request, cancellationToken));

    [HttpPost("seller-orders/{subOrderNumber}/shipment")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateShipment(string subOrderNumber, [FromBody] CreateShipmentRequest request, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.CreateShipmentAsync(UserId, true, subOrderNumber, request, cancellationToken));

    [HttpDelete("seller-orders/{subOrderNumber}/shipment")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelShipment(string subOrderNumber, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.CancelShipmentAsync(UserId, true, subOrderNumber, cancellationToken));

    [HttpPost("seller-orders/{subOrderNumber}/dispatch")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Dispatch(string subOrderNumber, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.DispatchAsync(UserId, true, subOrderNumber, cancellationToken));

    /// <summary>Delivery status override for any parcel (also courier-tracked ones).</summary>
    [HttpPost("seller-orders/{subOrderNumber}/delivery")]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Delivery(string subOrderNumber, [FromBody] DeliveryUpdateRequest request, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.UpdateDeliveryAsync(UserId, true, subOrderNumber, request, cancellationToken));

    [HttpPost("seller-orders/{subOrderNumber}/cancel")]
    [ProducesResponseType<CancelResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelSellerOrder(string subOrderNumber, [FromBody] SellerCancelRequest request, CancellationToken cancellationToken) =>
        FromResult(await fulfilment.SellerCancelAsync(UserId, true, subOrderNumber, request, cancellationToken));

    [HttpGet("seller-orders/{subOrderNumber}/label")]
    [Produces("application/pdf", "application/problem+json")]
    public async Task<IActionResult> Label(string subOrderNumber, CancellationToken cancellationToken)
    {
        var result = await fulfilment.GetLabelAsync(UserId, true, subOrderNumber, cancellationToken);
        if (result.IsFailure) return Problem(result.Error);
        return result.Value.File is { } f ? File(f.Content, f.ContentType, f.FileName) : Redirect(result.Value.Url!);
    }

    /// <summary>Any GST invoice or credit note PDF. kind: invoice or credit-note.</summary>
    [HttpGet("documents/{kind}/{id:long}")]
    [Produces("application/pdf", "application/problem+json")]
    public async Task<IActionResult> Document(string kind, long id, CancellationToken cancellationToken)
    {
        var file = await documents.DownloadAsync(kind, id, DocumentViewer.Admin, UserId, null, cancellationToken);
        return file.IsSuccess ? File(file.Value.Content, file.Value.ContentType, file.Value.FileName) : Problem(file.Error);
    }
}

/// <summary>Returns and refunds for the admin (needs returns.manage; sign in again after running Phase5_Deploy.sql if missing).</summary>
[Route(ApiRoutes.V1 + "/admin")]
[Authorize(Policy = Policies.ReturnsManage)]
public sealed class AdminReturnsController(ICurrentUser currentUser, IReturnService returns, IRefundService refunds) : ApiControllerBase
{
    private long UserId => currentUser.RequiredUserId;

    /// <summary>All returns. statuses: requested, approved, rejected, pickupScheduled, pickedUp, received, refunded, cancelled, replacementShipped, completed.</summary>
    [HttpGet("returns")]
    [ProducesResponseType<PagedResult<ReturnListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Returns([FromQuery] ReturnListQuery query, CancellationToken cancellationToken) =>
        FromResult(await returns.ListAsync(UserId, true, query, cancellationToken));

    [HttpGet("returns/{returnNumber}")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Return(string returnNumber, CancellationToken cancellationToken) =>
        FromResult(await returns.GetAsync(UserId, true, returnNumber, cancellationToken));

    [HttpPost("returns/{returnNumber}/approve")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Approve(string returnNumber, [FromBody] ReturnDecisionRequest request, CancellationToken cancellationToken) =>
        FromResult(await returns.ApproveAsync(UserId, true, returnNumber, request, cancellationToken));

    [HttpPost("returns/{returnNumber}/reject")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reject(string returnNumber, [FromBody] ReturnDecisionRequest request, CancellationToken cancellationToken) =>
        FromResult(await returns.RejectAsync(UserId, true, returnNumber, request, cancellationToken));

    [HttpPost("returns/{returnNumber}/picked-up")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> PickedUp(string returnNumber, CancellationToken cancellationToken) =>
        FromResult(await returns.MarkPickedUpAsync(UserId, true, returnNumber, cancellationToken));

    [HttpPost("returns/{returnNumber}/received")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Received(string returnNumber, [FromBody] ReturnDecisionRequest request, CancellationToken cancellationToken) =>
        FromResult(await returns.MarkReceivedAsync(UserId, true, returnNumber, request, cancellationToken));

    [HttpPost("returns/{returnNumber}/replacement")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Replacement(string returnNumber, [FromBody] ShipReplacementRequest request, CancellationToken cancellationToken) =>
        FromResult(await returns.ShipReplacementAsync(UserId, true, returnNumber, request, cancellationToken));

    [HttpPost("returns/{returnNumber}/complete")]
    [ProducesResponseType<ReturnResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Complete(string returnNumber, CancellationToken cancellationToken) =>
        FromResult(await returns.CompleteAsync(UserId, true, returnNumber, cancellationToken));

    [HttpGet("returns/{returnNumber}/images/{imageId:long}")]
    [Produces("image/jpeg", "image/png", "image/webp", "application/problem+json")]
    public async Task<IActionResult> ReturnPhoto(string returnNumber, long imageId, CancellationToken cancellationToken)
    {
        var file = await returns.GetImageAsync(UserId, DocumentViewer.Admin, returnNumber, imageId, cancellationToken);
        return file.IsSuccess ? File(file.Value.Content, file.Value.ContentType) : Problem(file.Error);
    }

    // ---------------------------------------------------------------- Refunds

    /// <summary>Refunds. Filters: status (pending, processing, completed, failed), method (source, bankTransfer), search (refund/order number, UTR).</summary>
    [HttpGet("refunds")]
    [ProducesResponseType<PagedResult<RefundResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Refunds([FromQuery] RefundListQuery query, CancellationToken cancellationToken) =>
        Ok(await refunds.ListAsync(query, cancellationToken));

    [HttpGet("refunds/{id:long}")]
    [ProducesResponseType<RefundResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Refund(long id, CancellationToken cancellationToken) => FromResult(await refunds.GetAsync(id, cancellationToken));

    /// <summary>Cash on delivery refunds: the buyer's full bank account, to make the transfer. Every view is logged.</summary>
    [HttpGet("refunds/{id:long}/bank")]
    [ProducesResponseType<RefundBankDetailsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Bank(long id, CancellationToken cancellationToken) =>
        FromResult(await refunds.GetBankDetailsAsync(id, UserId, cancellationToken));

    /// <summary>Cash on delivery refunds: the transfer is done. { "utrNumber": "HDFCN52026120112345" }</summary>
    [HttpPost("refunds/{id:long}/mark-paid")]
    [ProducesResponseType<RefundResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> MarkPaid(long id, [FromBody] MarkRefundPaidRequest request, CancellationToken cancellationToken) =>
        FromResult(await refunds.MarkPaidAsync(id, request, UserId, cancellationToken));

    /// <summary>Gateway refunds: try again now (the background job also retries).</summary>
    [HttpPost("refunds/{id:long}/retry")]
    [ProducesResponseType<RefundResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Retry(long id, CancellationToken cancellationToken) => FromResult(await refunds.RetryAsync(id, UserId, cancellationToken));

    /// <summary>Online payments captured without an order (e.g. stock ran out during payment): refund them from here.</summary>
    [HttpGet("payments/paid-not-placed")]
    [ProducesResponseType<IReadOnlyList<PaidNotPlacedResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> PaidNotPlaced(CancellationToken cancellationToken) => Ok(await refunds.ListPaidNotPlacedAsync(cancellationToken));

    [HttpPost("payments/{intentId:guid}/refund")]
    [ProducesResponseType<RefundResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RefundPayment(Guid intentId, CancellationToken cancellationToken) =>
        FromResult(await refunds.RefundPaidNotPlacedAsync(intentId, UserId, cancellationToken));
}
