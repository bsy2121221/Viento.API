using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.IRepositories.Commerce;
using Viento.DataAccess.IRepositories.Fulfilment;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Catalog;
using Viento.Models.Common;
using Viento.Models.Fulfilment;
using Viento.Models.Ordering;
using Viento.Models.Sellers;
using Viento.Services.Commerce;
using Viento.Services.Notifications;
using Viento.Services.Infrastructure.Storage;

namespace Viento.Services.Fulfilment;

/// <summary>A shipping label: a stored PDF, or the provider's URL.</summary>
public sealed record LabelResult(FileDownload? File, string? Url);

/// <summary>
/// Order fulfilment for sellers (their own orders) and admins (any order): accept, pack, create the shipment (courier
/// booking through the shipping provider, or self-ship with the seller's courier and AWB), dispatch, delivery updates,
/// RTO and cancellation. Also buyer cancellations, tracking webhooks and the seller SLA auto-cancel.
/// Every change runs in one unit of work across modules (each procedure writes only its own schema); refunds and PDFs
/// are sent/rendered after the commit.
/// </summary>
public interface IFulfilmentService
{
    Task<Result<OrderResponse>> AcceptAsync(long userId, bool admin, string subOrderNumber, CancellationToken cancellationToken = default);
    Task<Result<OrderResponse>> PackAsync(long userId, bool admin, string subOrderNumber, PackRequest request, CancellationToken cancellationToken = default);

    Task<Result<OrderResponse>> CreateShipmentAsync(long userId, bool admin, string subOrderNumber, CreateShipmentRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<OrderResponse>> CancelShipmentAsync(long userId, bool admin, string subOrderNumber, CancellationToken cancellationToken = default);
    Task<Result<OrderResponse>> DispatchAsync(long userId, bool admin, string subOrderNumber, CancellationToken cancellationToken = default);

    Task<Result<OrderResponse>> UpdateDeliveryAsync(long userId, bool admin, string subOrderNumber, DeliveryUpdateRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<CancelResponse>> SellerCancelAsync(long userId, bool admin, string subOrderNumber, SellerCancelRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Buyer (admin = false: own order, before packing) or admin (any order, until shipped).</summary>
    Task<Result<CancelResponse>> CancelOrderAsync(long userId, bool admin, string orderNumber, CancelOrderRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<LabelResult>> GetLabelAsync(long userId, bool admin, string subOrderNumber, CancellationToken cancellationToken = default);
    Task<ShippingSetupResponse> GetSetupAsync(CancellationToken cancellationToken = default);

    Task<Result<string>> HandleTrackingWebhookAsync(string provider, string body, string? token, CancellationToken cancellationToken = default);

    /// <summary>Development: sends a tracking scan for a simulated parcel through the webhook path.</summary>
    Task<Result<string>> SimulateTrackingAsync(string awb, SimulatedTrackingRequest request, CancellationToken cancellationToken = default);

    Task<int> AutoCancelOverdueAsync(CancellationToken cancellationToken = default);
    Task<int> PollTrackingAsync(CancellationToken cancellationToken = default);

    /// <summary>Used by returns: applies a tracking scan to a shipment and its order or return.</summary>
    Task<string> ApplyTrackingAsync(ShipmentRecord shipment, ShipmentStatus? status, string providerStatus, string? location, string? description,
        DateTime at, TrackingSource source, string? dedupKey, long? byUserId, CancellationToken cancellationToken = default);
}

/// <summary>Who may do what, for the action buttons.</summary>
internal static class FulfilmentRules
{
    public const string BuyerCancelFrom = "1,2";
    public const string SellerCancelFrom = "1,2,3,4";

    public static IReadOnlyList<string> Actions(OrderStatus status, ShipmentRecord? forward, bool admin, bool aggregatorAvailable)
    {
        var manualTracking = admin || forward is null || forward.Mode == ShipmentMode.SelfShip;
        return status switch
        {
            OrderStatus.Placed => ["accept", "cancel"],
            OrderStatus.Confirmed => ["pack", "cancel"],
            OrderStatus.Packed => aggregatorAvailable ? ["createShipment", "selfShip", "cancel"] : ["selfShip", "cancel"],
            OrderStatus.ReadyToShip => ["dispatch", "cancelShipment", "cancel"],
            OrderStatus.Shipped when manualTracking => ["outForDelivery", "delivered", "deliveryFailed", "rto"],
            OrderStatus.OutForDelivery when manualTracking => ["delivered", "deliveryFailed", "rto"],
            _ => [],
        };
    }

    public static bool BuyerCanCancel(OrderStatus sellerOrderStatus) => sellerOrderStatus is OrderStatus.Placed or OrderStatus.Confirmed;
}

internal sealed class FulfilmentService(
    IFulfilmentRepository fulfilment,
    IShippingRepository shipping,
    IOrderRepository orderRepository,
    IInventoryRepository inventory,
    IPublicSellerRepository sellerInfo,
    ISellerRepository sellers,
    IOrderService orders,
    IGstDocumentIssuer documents,
    IRefundCreator refundCreator,
    IRefundRepository refundRepository,
    IShippingProvider provider,
    ShipmentBooker booker,
    ISellerPickupService pickupLocations,
    IShippingCostService shippingCosts,
    IFileStorage storage,
    IOutboxRepository outbox,
    IUnitOfWork unitOfWork,
    IOptions<FulfilmentOptions> options,
    ILogger<FulfilmentService> logger) : IFulfilmentService
{
    private readonly FulfilmentOptions _options = options.Value;

    private static readonly Error NotFound = Error.NotFound("Ordering.OrderNotFound", "Order not found.");
    private static readonly Error SellerNotApproved = Error.Forbidden("Ordering.SellerNotApproved", "Your seller account is not approved.");

    // ---------------------------------------------------------------- Seller / admin actions

    public Task<Result<OrderResponse>> AcceptAsync(long userId, bool admin, string subOrderNumber, CancellationToken cancellationToken = default) =>
        ActAsync(userId, admin, subOrderNumber, cancellationToken, async (data, actor) =>
        {
            await MoveAsync(data.SellerOrder, "1", OrderStatus.Confirmed, actor.IsAdmin ? "Accepted by VIENTO" : "Accepted by the seller", actor.UserId,
                tolerant: false, cancellationToken: cancellationToken);
            return null;
        });

    public Task<Result<OrderResponse>> PackAsync(long userId, bool admin, string subOrderNumber, PackRequest request,
        CancellationToken cancellationToken = default) =>
        ActAsync(userId, admin, subOrderNumber, cancellationToken, async (data, actor) =>
        {
            await MoveAsync(data.SellerOrder, "2", OrderStatus.Packed,
                $"Packed: {request.WeightGrams / 1000m:0.###} kg, {request.LengthCm:0.#} x {request.BreadthCm:0.#} x {request.HeightCm:0.#} cm",
                actor.UserId, tolerant: false, parcel: request, cancellationToken: cancellationToken);
            return null;
        });

    public Task<Result<OrderResponse>> CreateShipmentAsync(long userId, bool admin, string subOrderNumber, CreateShipmentRequest request,
        CancellationToken cancellationToken = default) =>
        ActAsync(userId, admin, subOrderNumber, cancellationToken, async (data, actor) =>
        {
            var so = data.SellerOrder;
            if (so.Status != OrderStatus.Packed)
                return Error.Conflict("Ordering.InvalidStatus", "Pack the order (weight and size) before creating the shipment.");
            if (so.WeightGrams is not { } weight || so.LengthCm is not { } length || so.BreadthCm is not { } breadth || so.HeightCm is not { } height)
                return Error.Conflict("Ordering.ParcelRequired", "Enter the packed parcel weight and size first.");

            var profile = await sellerInfo.GetShippingProfileAsync(so.SellerId, cancellationToken);
            var pickup = profile?.Pickup;
            if (profile is null || pickup is null)
                return Error.Conflict("Shipping.NoPickupAddress", "Add a pickup address to the seller profile before shipping.");
            if (data.Address is null) return Error.Conflict("Shipping.NoAddress", "The order has no delivery address.");

            var active = data.Items.Where(i => i.Status != OrderStatus.Cancelled).ToList();
            var isCod = so.PaymentMethod == PaymentMethod.Cod;
            var booking = new ShipmentBooking(
                ShipmentDirection.Forward,
                so.SubOrderNumber,
                so.PlacedAt,
                ShipmentBooker.FromSeller(profile, pickup),
                ShipmentBooker.ToBuyer(data.Address, so.BuyerEmail),
                active.Select(i => new BookingLine(i.ProductName + (i.VariantText is null ? "" : $" ({i.VariantText})"), i.Sku, i.Qty,
                    i.Qty == 0 ? 0 : Math.Round(i.LineTotal / i.Qty, 2), i.HsnCode, i.GstRate)).ToList(),
                isCod,
                isCod ? active.Sum(i => i.LineTotal) + so.ShippingFee + so.CodFeeShare : 0,
                active.Sum(i => i.LineTotal),
                weight, length, breadth, height,
                // The courier collects from the seller's own pickup location (official store: the platform location).
                request.Mode == ShipmentMode.Aggregator ? await pickupLocations.ResolveForBookingAsync(profile, cancellationToken) : null);

            var write = await booker.PrepareShipmentAsync(booking, request.Mode, request.CourierId, request.CourierName, request.Awb, request.TrackingUrl,
                cancellationToken);
            if (write.IsFailure) return write.Error;
            var (values, booked) = write.Value;
            values = values with
            {
                OrderId = so.OrderId,
                SellerOrderId = so.Id,
                SellerId = so.SellerId,
                Items = active.Select(i => (i.Id, i.Qty)).ToList(),
            };

            var labelKey = await booker.SaveLabelAsync(booked?.LabelPdf, so.SellerId, cancellationToken);
            DocumentCreatedRecord invoice;
            await unitOfWork.BeginAsync(cancellationToken);
            try
            {
                var shipment = await shipping.CreateAsync(values, actor.UserId, cancellationToken);
                if (labelKey is not null)
                    await shipping.UpdateAsync(shipment.Shipment.Id, labelFileKey: labelKey, cancellationToken: cancellationToken);
                await fulfilment.SetSellerOrderStatusAsync(so.Id, "3", OrderStatus.ReadyToShip,
                    $"Shipment created: {values.CourierName} AWB {values.Awb}", null, actor.UserId, cancellationToken);
                invoice = await documents.IssueInvoiceAsync(data, profile, cancellationToken);
                await unitOfWork.CommitAsync(cancellationToken);
            }
            catch
            {
                await unitOfWork.RollbackAsync(cancellationToken);
                if (booked is not null) await booker.CancelBookingQuietlyAsync(values, booked);
                if (labelKey is not null) await storage.DeleteAsync(labelKey, FileVisibility.Private, CancellationToken.None);
                throw;
            }

            await documents.RenderSafelyAsync(GstDocumentService.InvoiceType, invoice.Id, cancellationToken);
            // This seller's parcel was booked with a courier: record what VIENTO pays for it (charged to this seller).
            if (booked is not null) await shippingCosts.RecordBookedAsync(so, booking, booked, cancellationToken);
            logger.LogInformation("Shipment for {SubOrder} created ({Mode}, {Courier}, AWB {Awb}).", so.SubOrderNumber, request.Mode, values.CourierName,
                values.Awb);

            if (request.Mode == ShipmentMode.SelfShip && request.DispatchNow)
            {
                var reloaded = await fulfilment.GetSellerOrderAsync(null, so.Id, null, cancellationToken);
                if (reloaded is not null) await DispatchCoreAsync(reloaded, actor, cancellationToken);
            }
            return null;
        });

    public Task<Result<OrderResponse>> CancelShipmentAsync(long userId, bool admin, string subOrderNumber, CancellationToken cancellationToken = default) =>
        ActAsync(userId, admin, subOrderNumber, cancellationToken, async (data, actor) =>
        {
            var so = data.SellerOrder;
            if (so.Status != OrderStatus.ReadyToShip)
                return Error.Conflict("Ordering.InvalidStatus", "Only a shipment that has not been handed to the courier can be cancelled.");
            var shipment = await ActiveForwardShipmentAsync(so, cancellationToken);
            if (shipment is null) return Error.NotFound("Shipping.ShipmentNotFound", "No shipment was found for this order.");

            if (shipment.Mode == ShipmentMode.Aggregator) await provider.CancelAsync(shipment, cancellationToken);

            await unitOfWork.BeginAsync(cancellationToken);
            try
            {
                await shipping.CancelAsync(shipment.Id, actor.IsAdmin ? "Cancelled by VIENTO" : "Cancelled by the seller",
                    actor.IsAdmin ? TrackingSource.Admin : TrackingSource.Seller, cancellationToken);
                await fulfilment.SetSellerOrderStatusAsync(so.Id, "4", OrderStatus.Packed, $"Shipment {shipment.Awb} cancelled", null, actor.UserId,
                    cancellationToken);
                await unitOfWork.CommitAsync(cancellationToken);
            }
            catch
            {
                await unitOfWork.RollbackAsync(cancellationToken);
                throw;
            }
            return null;
        });

    public Task<Result<OrderResponse>> DispatchAsync(long userId, bool admin, string subOrderNumber, CancellationToken cancellationToken = default) =>
        ActAsync(userId, admin, subOrderNumber, cancellationToken, async (data, actor) =>
        {
            if (data.SellerOrder.Status != OrderStatus.ReadyToShip)
                return Error.Conflict("Ordering.InvalidStatus", "Create the shipment before handing the parcel to the courier.");
            return await DispatchCoreAsync(data, actor, cancellationToken);
        });

    private async Task<Error?> DispatchCoreAsync(SellerOrderData data, FulfilmentActor actor, CancellationToken cancellationToken)
    {
        var shipment = await ActiveForwardShipmentAsync(data.SellerOrder, cancellationToken);
        if (shipment is null) return Error.NotFound("Shipping.ShipmentNotFound", "No shipment was found for this order.");
        await ApplyTrackingAsync(shipment, ShipmentStatus.InTransit, "HANDED OVER", null, "Handed over to the courier", DateTime.UtcNow,
            actor.IsAdmin ? TrackingSource.Admin : TrackingSource.Seller, "dispatched", actor.UserId, cancellationToken);
        return null;
    }

    public Task<Result<OrderResponse>> UpdateDeliveryAsync(long userId, bool admin, string subOrderNumber, DeliveryUpdateRequest request,
        CancellationToken cancellationToken = default) =>
        ActAsync(userId, admin, subOrderNumber, cancellationToken, async (data, actor) =>
        {
            if (request.Status is not (ShipmentStatus.OutForDelivery or ShipmentStatus.Delivered or ShipmentStatus.DeliveryFailed
                or ShipmentStatus.RtoInitiated or ShipmentStatus.RtoDelivered))
                return Error.Validation("Shipping.InvalidStatus", "Choose out for delivery, delivered, delivery failed or returned to seller.");
            if (data.SellerOrder.Status is not (OrderStatus.ReadyToShip or OrderStatus.Shipped or OrderStatus.OutForDelivery or OrderStatus.Rto))
                return Error.Conflict("Ordering.InvalidStatus", "This order is not on its way.");

            var shipment = await ActiveForwardShipmentAsync(data.SellerOrder, cancellationToken);
            if (shipment is null) return Error.NotFound("Shipping.ShipmentNotFound", "No shipment was found for this order.");
            if (!actor.IsAdmin && shipment.Mode == ShipmentMode.Aggregator)
                return Error.Forbidden("Shipping.TrackedByCourier", "This parcel is tracked by the courier, so its status updates automatically.");

            await ApplyTrackingAsync(shipment, request.Status, ShiprocketFormat.StatusText(request.Status), request.Location,
                request.Note ?? ShiprocketFormat.Title(ShiprocketFormat.StatusText(request.Status)), DateTime.UtcNow,
                actor.IsAdmin ? TrackingSource.Admin : TrackingSource.Seller, null, actor.UserId, cancellationToken);
            return null;
        });

    public async Task<Result<LabelResult>> GetLabelAsync(long userId, bool admin, string subOrderNumber, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(userId, admin, subOrderNumber, cancellationToken);
        if (loaded.IsFailure) return loaded.Error;
        var shipment = await ActiveForwardShipmentAsync(loaded.Value.Data.SellerOrder, cancellationToken);
        if (shipment is null) return Error.NotFound("Shipping.LabelNotFound", "There is no shipping label for this order yet.");

        if (shipment.LabelFileKey is not null && await storage.OpenReadAsync(shipment.LabelFileKey, FileVisibility.Private, cancellationToken) is { } stream)
            return new LabelResult(new FileDownload(stream, "application/pdf", $"label-{shipment.Awb}.pdf"), null);
        if (shipment.LabelUrl is not null) return new LabelResult(null, shipment.LabelUrl);
        return Error.NotFound("Shipping.LabelNotFound",
            shipment.Mode == ShipmentMode.SelfShip ? "Self-shipped parcels use the courier's own label." : "The label is not ready yet.");
    }

    public async Task<ShippingSetupResponse> GetSetupAsync(CancellationToken cancellationToken = default) => new()
    {
        Provider = provider.Name,
        AggregatorAvailable = provider.IsAvailable,
        AcceptSlaHours = _options.AcceptSlaHours,
        Couriers = (await shipping.ListCouriersAsync(cancellationToken)).Select(c => new CourierResponse { Id = c.Id, Code = c.Code, Name = c.Name }).ToList(),
    };

    // ---------------------------------------------------------------- Cancellation

    public async Task<Result<CancelResponse>> SellerCancelAsync(long userId, bool admin, string subOrderNumber, SellerCancelRequest request,
        CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(userId, admin, subOrderNumber, cancellationToken);
        if (loaded.IsFailure) return loaded.Error;
        var (data, actor) = loaded.Value;
        return await CancelCoreAsync(data.SellerOrder.OrderId, data.SellerOrder.Id, [data.SellerOrder.Id], [], null, FulfilmentRules.SellerCancelFrom,
            actor.IsAdmin ? CancelledBy.Admin : CancelledBy.Seller, request.ReasonCode, request.Reason, userId, cancellationToken);
    }

    public async Task<Result<CancelResponse>> CancelOrderAsync(long userId, bool admin, string orderNumber, CancelOrderRequest request,
        CancellationToken cancellationToken = default)
    {
        var order = await orderRepository.GetAsync((orderNumber ?? string.Empty).Trim().ToUpperInvariant(), admin ? null : userId, null, cancellationToken);
        if (order is null) return NotFound;
        var itemIds = request.ItemIds ?? [];
        var sellerOrderIds = order.SellerOrders
            .Where(so => itemIds.Count == 0 || order.Items.Any(i => i.SellerOrderId == so.Id && itemIds.Contains(i.Id)))
            .Select(so => so.Id).ToList();
        return await CancelCoreAsync(order.Order.Id, null, sellerOrderIds, itemIds, admin ? null : userId,
            admin ? FulfilmentRules.SellerCancelFrom : FulfilmentRules.BuyerCancelFrom, admin ? CancelledBy.Admin : CancelledBy.Customer,
            request.ReasonCode, request.Reason, userId, cancellationToken);
    }

    private async Task<Result<CancelResponse>> CancelCoreAsync(long orderId, long? sellerOrderId, IReadOnlyList<long> candidates,
        IReadOnlyList<long> itemIds, long? buyerUserId,
        string allowedStatuses, CancelledBy by, string reasonCode, string? reason, long byUserId, CancellationToken cancellationToken)
    {
        reasonCode = reasonCode.Trim();
        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

        // Seller orders that will lose lines, read before the change (invoice, shipment, items).
        var affected = new List<SellerOrderData>();
        foreach (var id in candidates)
            if (await fulfilment.GetSellerOrderAsync(null, id, null, cancellationToken) is { } so)
                affected.Add(so);

        // Labelled parcels are cancelled with the courier first (the courier must not pick them up).
        var shipments = new Dictionary<long, ShipmentRecord>();
        foreach (var so in affected.Where(a => a.SellerOrder.Status == OrderStatus.ReadyToShip))
        {
            var cancelsWhole = itemIds.Count == 0 || so.Items.Where(i => i.Status != OrderStatus.Cancelled).All(i => itemIds.Contains(i.Id));
            if (!cancelsWhole)
                return Error.Conflict("Ordering.PartialAfterLabel", "This parcel is already labelled: cancel the whole seller order, or cancel the shipment first.");
            if (await ActiveForwardShipmentAsync(so.SellerOrder, cancellationToken) is { } s)
            {
                if (s.Mode == ShipmentMode.Aggregator) await provider.CancelAsync(s, cancellationToken);
                shipments[so.SellerOrder.Id] = s;
            }
        }

        var contacts = await sellerInfo.GetContactsAsync(affected.Select(a => a.SellerOrder.SellerId).Distinct().ToList(), cancellationToken);
        var requestId = Guid.NewGuid();
        CancelResult result;
        long? refundId = null;
        var creditNotes = new List<long>();

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            result = await fulfilment.CancelAsync(new CancelWrite(orderId, sellerOrderId, itemIds, buyerUserId, allowedStatuses, requestId, by, reasonCode,
                reason, byUserId), cancellationToken);
            var summary = result.Summary;

            foreach (var closed in result.ClosedSellerOrders)
                if (shipments.TryGetValue(closed.SellerOrderId, out var s))
                    await shipping.CancelAsync(s.Id, "Order cancelled", TrackingSource.System, cancellationToken);

            await inventory.RestockAsync(result.Lines.Select(l => new VariantQty(l.VariantId, l.Qty)).ToList(), StockChangeReason.Cancellation, "Order",
                orderId, $"Cancelled: {summary.OrderNumber}", byUserId, cancellationToken);

            if (summary.RefundableAmount > 0)
                refundId = await refundCreator.CreateForOrderAsync(new OrderRefundInput(orderId, summary.OrderNumber, summary.UserId, summary.PaymentMethod,
                    summary.RefundableAmount, "Order cancelled" + (reason is null ? "" : $": {reason}"), "Cancellation", orderId, $"cancel:{requestId}",
                    byUserId, null), cancellationToken);

            // Credit notes for invoiced (labelled) parcels.
            foreach (var so in affected.Where(a => a.Invoice is not null))
            {
                var lines = result.Lines.Where(l => l.SellerOrderId == so.SellerOrder.Id)
                    .Select(l => so.Items.First(i => i.Id == l.OrderItemId))
                    .Select(i => new CreditLine(i, i.Qty, i.LineTotal)).ToList();
                var fee = result.ClosedSellerOrders.FirstOrDefault(c => c.SellerOrderId == so.SellerOrder.Id)?.ShippingFee ?? 0;
                var cn = await documents.IssueCreditNoteAsync(so, "Cancellation", so.SellerOrder.Id, lines, fee, "Order cancelled", cancellationToken);
                if (cn is { IsNew: true }) creditNotes.Add(cn.Id);
            }

            // Notices: the buyer, and the sellers who lost lines (unless the seller did it).
            var first = affected.FirstOrDefault()?.SellerOrder;
            if (first is not null)
            {
                var who = by switch
                {
                    CancelledBy.Customer => "as you requested",
                    CancelledBy.Seller => "by the seller",
                    CancelledBy.System => "because the seller could not confirm it in time",
                    _ => "by VIENTO",
                };
                var money = summary.RefundableAmount > 0
                    ? $"A refund of {Notices.Rupees(summary.RefundableAmount)} has been started to your original payment method."
                    : string.Empty;
                var count = result.Lines.Count;
                await outbox.EnqueueNoticeAsync(Notices.Make(TemplateCodes.OrderCancelled, first.UserId, first.BuyerMobile, first.BuyerEmail,
                    first.BuyerName, Notices.OrderLink(summary.OrderNumber),
                    ("orderNumber", summary.OrderNumber),
                    ("itemsText", Notices.Plural(count, "item")),
                    ("verb", count == 1 ? "has" : "have"),
                    ("cancelledBy", who),
                    ("refundAmount", summary.RefundableAmount > 0 ? Notices.Rupees(summary.RefundableAmount) : null),
                    ("refundText", money)),
                    cancellationToken);
            }
            if (by != CancelledBy.Seller)
                foreach (var group in result.Lines.GroupBy(l => l.SellerOrderId))
                {
                    var so = affected.FirstOrDefault(a => a.SellerOrder.Id == group.Key)?.SellerOrder;
                    var contact = so is null ? null : contacts.FirstOrDefault(c => c.SellerId == so.SellerId);
                    if (so is null || contact is null) continue;
                    var items = string.Join(", ", group.Select(l => l.ProductName));
                    await outbox.EnqueueNoticeAsync(Notices.Make(TemplateCodes.SellerOrderCancelled, null, contact.OwnerMobileE164, contact.Email,
                        contact.OwnerFirstName, Notices.SellerOrderLink(so.SubOrderNumber),
                        ("subOrderNumber", so.SubOrderNumber),
                        ("items", items),
                        ("storeName", contact.StoreName)), cancellationToken);
                }

            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        logger.LogInformation("Order {OrderNumber}: {Count} lines cancelled by {By} ({Reason}). Refund {Amount}.", result.Summary.OrderNumber,
            result.Lines.Count, by, reasonCode, result.Summary.RefundableAmount);

        string? refundNumber = null;
        if (refundId is { } rid)
        {
            await refundCreator.ProcessSafelyAsync(rid, cancellationToken);
            refundNumber = "RF" + rid.ToString("00000000", System.Globalization.CultureInfo.InvariantCulture);
        }
        foreach (var cn in creditNotes) await documents.RenderSafelyAsync(GstDocumentService.CreditNoteType, cn, cancellationToken);

        return new CancelResponse
        {
            OrderNumber = result.Summary.OrderNumber,
            OrderStatus = result.Summary.OrderStatus,
            CancelledItems = result.Lines.Count,
            RefundAmount = result.Summary.RefundableAmount,
            RefundNumber = refundNumber,
        };
    }

    public async Task<int> AutoCancelOverdueAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.AutoCancelEnabled) return 0;
        var overdue = await fulfilment.ListAwaitingAcceptanceAsync(DateTime.UtcNow.AddHours(-_options.AcceptSlaHours), 50, cancellationToken);
        var cancelled = 0;
        foreach (var so in overdue)
        {
            try
            {
                var result = await CancelCoreAsync(so.OrderId, so.SellerOrderId, [so.SellerOrderId], [], null, "1", CancelledBy.System, "notAccepted",
                    $"Not accepted by the seller within {_options.AcceptSlaHours} hours", 0, cancellationToken);
                if (result.IsSuccess) cancelled++;
            }
            catch (BusinessException ex)
            {
                logger.LogInformation("Auto-cancel of {SubOrder} skipped: {Message}", so.SubOrderNumber, ex.Error.Message);
            }
        }
        return cancelled;
    }

    // ---------------------------------------------------------------- Tracking

    public async Task<Result<string>> HandleTrackingWebhookAsync(string providerName, string body, string? token, CancellationToken cancellationToken = default)
    {
        if (!provider.IsAvailable || !string.Equals(providerName, provider.Name, StringComparison.OrdinalIgnoreCase))
            return Error.NotFound("Shipping.UnknownProvider", "Unknown shipping provider.");
        if (!provider.VerifyWebhook(token))
        {
            logger.LogWarning("Rejected {Provider} tracking webhook with an invalid token.", providerName);
            return Error.Unauthorized("Shipping.InvalidToken", "Invalid webhook token.");
        }

        var update = ShiprocketFormat.ParseWebhook(body);
        if (update is null) return Error.Validation("Shipping.InvalidWebhook", "The webhook body could not be read.");

        var shipment = (await shipping.GetAsync(null, provider.Name, update.Awb, cancellationToken))?.Shipment;
        if (shipment is null) return $"ignored: unknown AWB {update.Awb}";

        var results = new List<string>();
        foreach (var e in update.Events)
            results.Add(await ApplyTrackingAsync(shipment, e.Status, e.ProviderStatus, e.Location, e.Description, e.At, TrackingSource.Webhook, e.DedupKey,
                null, cancellationToken));
        return $"{update.Awb}: " + string.Join("; ", results);
    }

    public async Task<Result<string>> SimulateTrackingAsync(string awb, SimulatedTrackingRequest request, CancellationToken cancellationToken = default)
    {
        if (provider is not SimulatedShippingProvider simulated)
            return Error.Validation("Shipping.NotSimulated", "The simulated shipping provider is not enabled (Shipping:Provider).");
        var eventId = string.IsNullOrWhiteSpace(request.EventId) ? "sim_" + Guid.NewGuid().ToString("N")[..12] : request.EventId.Trim();
        var body = ShiprocketFormat.BuildWebhook(awb.Trim().ToUpperInvariant(), request.Status, request.Location ?? "Hub", DateTime.UtcNow, eventId);
        return await HandleTrackingWebhookAsync(simulated.Name, body, simulated.WebhookToken, cancellationToken);
    }

    public async Task<int> PollTrackingAsync(CancellationToken cancellationToken = default)
    {
        if (!provider.IsAvailable || provider is SimulatedShippingProvider) return 0;
        var due = await shipping.ClaimForTrackingAsync(provider.Name, _options.TrackingPollMinutes, 25, cancellationToken);
        var changed = 0;
        foreach (var item in due)
        {
            try
            {
                var shipment = (await shipping.GetAsync(item.Id, null, null, cancellationToken))?.Shipment;
                if (shipment is null) continue;
                foreach (var e in await provider.TrackAsync(item.Awb, cancellationToken))
                    if ((await ApplyTrackingAsync(shipment, e.Status, e.ProviderStatus, e.Location, e.Description, e.At, TrackingSource.Poll, e.DedupKey, null,
                            cancellationToken)).StartsWith("moved", StringComparison.Ordinal))
                        changed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Tracking check for AWB {Awb} failed.", item.Awb);
            }
        }
        return changed;
    }

    public async Task<string> ApplyTrackingAsync(ShipmentRecord shipment, ShipmentStatus? status, string providerStatus, string? location,
        string? description, DateTime at, TrackingSource source, string? dedupKey, long? byUserId, CancellationToken cancellationToken = default)
    {
        var applied = await shipping.AddEventAsync(shipment.Id, status, providerStatus, location, description, at, source, dedupKey, cancellationToken);
        if (!applied.IsNew) return "duplicate";
        if (applied.FromStatus == applied.ToStatus) return "recorded";

        switch (shipment.Direction)
        {
            case ShipmentDirection.Forward:
                await OnForwardStatusAsync(shipment, applied.ToStatus, byUserId, cancellationToken);
                break;
            case ShipmentDirection.ReturnPickup or ShipmentDirection.Replacement when shipment.ReturnRequestId is { } returnId:
                await OnReturnShipmentStatusAsync(shipment, returnId, applied.ToStatus, byUserId, cancellationToken);
                break;
        }
        return $"moved {applied.FromStatus} -> {applied.ToStatus}";
    }

    private async Task OnForwardStatusAsync(ShipmentRecord s, ShipmentStatus status, long? byUserId, CancellationToken cancellationToken)
    {
        var data = await fulfilment.GetSellerOrderAsync(null, s.SellerOrderId, null, cancellationToken);
        if (data is null) return;
        var so = data.SellerOrder;
        var track = s.TrackingUrl is null ? string.Empty : $"Track: {s.TrackingUrl}";
        NotificationRequest Notice(string code, params (string Key, string? Value)[] values) =>
            Notices.Make(code, so.UserId, so.BuyerMobile, so.BuyerEmail, so.BuyerName, Notices.OrderLink(so.OrderNumber),
                [("orderNumber", so.OrderNumber), ("subOrderNumber", so.SubOrderNumber), ("courier", s.CourierName), ("awb", s.Awb),
                 ("trackingUrl", s.TrackingUrl), ("trackText", track), .. values]);

        switch (status)
        {
            case ShipmentStatus.InTransit:
                await MoveAsync(so, "4", OrderStatus.Shipped, $"Shipped with {s.CourierName} (AWB {s.Awb})", byUserId, tolerant: true,
                    notice: Notice(TemplateCodes.OrderShipped),
                    cancellationToken: cancellationToken);
                break;

            case ShipmentStatus.OutForDelivery:
                await MoveAsync(so, "4,5", OrderStatus.OutForDelivery, "Out for delivery", byUserId, tolerant: true,
                    notice: Notice(TemplateCodes.OrderOutForDelivery,
                        ("codAmount", s.IsCod ? Notices.Rupees(s.CodAmount) : null),
                        ("codText", s.IsCod ? $"Please keep {Notices.Rupees(s.CodAmount)} ready (cash on delivery)." : string.Empty)),
                    cancellationToken: cancellationToken);
                break;

            case ShipmentStatus.Delivered:
                await MoveAsync(so, "4,5,6", OrderStatus.Delivered, "Delivered", byUserId, tolerant: true,
                    notice: Notice(TemplateCodes.OrderDelivered,
                        ("returnText", data.Items.Any(i => i.ReturnPolicyDays > 0)
                            ? "You can request a return from My Orders if something is not right."
                            : string.Empty)),
                    extra: async () =>
                    {
                        if (s.IsCod) await refundRepository.RecordCodCollectionAsync(so.Id, so.OrderId, s.CodAmount, DateTime.UtcNow, cancellationToken);
                    },
                    cancellationToken: cancellationToken);
                break;

            case ShipmentStatus.DeliveryFailed:
                await outbox.EnqueueNoticeAsync(Notice(TemplateCodes.OrderDeliveryAttemptFailed), cancellationToken);
                break;

            case ShipmentStatus.RtoInitiated:
                await RtoAsync(data, byUserId, cancellationToken);
                break;

            case ShipmentStatus.RtoDelivered:
                if (so.Status != OrderStatus.Rto) await RtoAsync(data, byUserId, cancellationToken);
                else await shippingCosts.RecordRtoAsync(so, cancellationToken); // no-op when already recorded
                await RtoReceivedAsync(data, byUserId, cancellationToken);
                break;
        }
    }

    /// <summary>The parcel is going back to the seller: the order becomes RTO and a prepaid buyer is refunded.</summary>
    private async Task RtoAsync(SellerOrderData data, long? byUserId, CancellationToken cancellationToken)
    {
        var so = data.SellerOrder;
        var active = data.Items.Where(i => i.Status != OrderStatus.Cancelled).ToList();
        var prepaid = so.PaymentMethod == PaymentMethod.Online && so.PaymentStatus is PaymentStatus.Paid or PaymentStatus.PartiallyRefunded;
        var amount = prepaid ? active.Sum(i => i.LineTotal) + so.ShippingFee : 0;
        long? refundId = null;

        var moved = await MoveAsync(so, "4,5,6", OrderStatus.Rto, "Not delivered: returned to the seller", byUserId, tolerant: true,
            notice: Notices.Make(TemplateCodes.OrderRto, so.UserId, so.BuyerMobile, so.BuyerEmail, so.BuyerName, Notices.OrderLink(so.OrderNumber),
                ("orderNumber", so.OrderNumber),
                ("subOrderNumber", so.SubOrderNumber),
                ("refundAmount", amount > 0 ? Notices.Rupees(amount) : null),
                ("refundText", amount > 0 ? $"A refund of {Notices.Rupees(amount)} has been started to your original payment method." : string.Empty)),
            extra: async () =>
            {
                if (amount > 0)
                    refundId = await refundCreator.CreateForOrderAsync(new OrderRefundInput(so.OrderId, so.OrderNumber, so.UserId, so.PaymentMethod, amount,
                        $"Not delivered ({so.SubOrderNumber} returned to the seller)", "Cancellation", so.OrderId, $"rto:{so.Id}", byUserId, null),
                        cancellationToken);
            },
            cancellationToken: cancellationToken);

        // RTO is per seller order: only this parcel's forward + RTO courier charges go to this seller (0% commission).
        await shippingCosts.RecordRtoAsync(so, cancellationToken);
        if (moved && refundId is { } id) await refundCreator.ProcessSafelyAsync(id, cancellationToken);
    }

    /// <summary>The RTO parcel is back with the seller: stock goes back on hand and the invoice is credited.</summary>
    private async Task RtoReceivedAsync(SellerOrderData data, long? byUserId, CancellationToken cancellationToken)
    {
        var so = data.SellerOrder;
        var active = data.Items.Where(i => i.Status != OrderStatus.Cancelled).ToList();
        DocumentCreatedRecord? cn;
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            await inventory.RestockAsync(active.Select(i => new VariantQty(i.VariantId, i.Qty)).ToList(), StockChangeReason.Return, "Rto", so.Id,
                $"RTO received: {so.SubOrderNumber}", byUserId, cancellationToken);
            cn = await documents.IssueCreditNoteAsync(data, "Rto", so.Id, active.Select(i => new CreditLine(i, i.Qty, i.LineTotal)).ToList(),
                so.ShippingFee, "Not delivered: returned to origin", cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
        if (cn is { IsNew: true }) await documents.RenderSafelyAsync(GstDocumentService.CreditNoteType, cn.Id, cancellationToken);
    }

    private async Task OnReturnShipmentStatusAsync(ShipmentRecord s, long returnId, ShipmentStatus status, long? byUserId, CancellationToken cancellationToken)
    {
        var (allowed, to) = (s.Direction, status) switch
        {
            (ShipmentDirection.ReturnPickup, ShipmentStatus.PickupScheduled) => ("2", ReturnStatus.PickupScheduled),
            (ShipmentDirection.ReturnPickup, ShipmentStatus.InTransit or ShipmentStatus.OutForDelivery or ShipmentStatus.Delivered) =>
                ("2,4", ReturnStatus.PickedUp),
            (ShipmentDirection.Replacement, ShipmentStatus.Delivered) => ("9", ReturnStatus.Completed),
            _ => (null, ReturnStatus.Requested),
        };
        if (allowed is null) return;

        try
        {
            var r = await fulfilment.GetReturnAsync(null, returnId, null, null, cancellationToken);
            await unitOfWork.BeginAsync(cancellationToken);
            try
            {
                var change = await fulfilment.SetReturnStatusAsync(returnId, allowed, to, $"Courier update: {ShiprocketFormat.StatusText(status)}", null,
                    null, byUserId, cancellationToken);
                if (change.Changed && r is not null)
                {
                    var code = to switch
                    {
                        ReturnStatus.PickedUp => TemplateCodes.ReturnPickedUp,
                        ReturnStatus.Completed => TemplateCodes.ExchangeCompleted,
                        _ => TemplateCodes.ReturnUpdate,
                    };
                    await outbox.EnqueueNoticeAsync(Notices.Make(code, r.Return.UserId, r.Return.BuyerMobile, r.Return.BuyerEmail, r.Return.BuyerName,
                        Notices.ReturnLink(r.Return.ReturnNumber),
                        ("returnNumber", r.Return.ReturnNumber),
                        ("update", "The pickup has been scheduled.")), cancellationToken);
                }
                await unitOfWork.CommitAsync(cancellationToken);
            }
            catch
            {
                await unitOfWork.RollbackAsync(cancellationToken);
                throw;
            }
        }
        catch (BusinessException ex)
        {
            logger.LogInformation("Return {ReturnId} not moved to {Status}: {Message}", returnId, to, ex.Error.Message);
        }
    }

    // ---------------------------------------------------------------- Helpers

    private async Task<Result<OrderResponse>> ActAsync(long userId, bool admin, string subOrderNumber, CancellationToken cancellationToken,
        Func<SellerOrderData, FulfilmentActor, Task<Error?>> action)
    {
        var loaded = await LoadAsync(userId, admin, subOrderNumber, cancellationToken);
        if (loaded.IsFailure) return loaded.Error;
        var (data, actor) = loaded.Value;

        var error = await action(data, actor);
        if (error is not null) return error;

        return actor.IsAdmin
            ? await orders.GetAnyAsync(data.SellerOrder.OrderNumber, cancellationToken)
            : await orders.GetForSellerAsync(actor.UserId, data.SellerOrder.SubOrderNumber, cancellationToken);
    }

    private async Task<Result<(SellerOrderData Data, FulfilmentActor Actor)>> LoadAsync(long userId, bool admin, string subOrderNumber,
        CancellationToken cancellationToken)
    {
        long? sellerId = null;
        if (!admin)
        {
            var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
            if (seller is not { Status: SellerStatus.Approved }) return SellerNotApproved;
            sellerId = seller.Id;
        }
        var data = await fulfilment.GetSellerOrderAsync((subOrderNumber ?? string.Empty).Trim().ToUpperInvariant(), null, sellerId, cancellationToken);
        return data is null ? NotFound : (data, new FulfilmentActor(userId, sellerId));
    }

    /// <summary>Moves the seller order in a unit of work, with optional extra writes and a notice (only when it changed).</summary>
    private async Task<bool> MoveAsync(SellerOrderDetailRecord so, string allowedFrom, OrderStatus to, string note, long? byUserId, bool tolerant,
        NotificationRequest? notice = null, Func<Task>? extra = null, PackRequest? parcel = null, CancellationToken cancellationToken = default)
    {
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var change = await fulfilment.SetSellerOrderStatusAsync(so.Id, allowedFrom, to, note, parcel, byUserId, cancellationToken);
            if (change.Changed)
            {
                if (extra is not null) await extra();
                if (notice is not null) await outbox.EnqueueNoticeAsync(notice, cancellationToken);
            }
            await unitOfWork.CommitAsync(cancellationToken);
            return change.Changed;
        }
        catch (BusinessException ex) when (tolerant && ex.Error.Code == "Ordering.InvalidStatus")
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            logger.LogInformation("{SubOrder} not moved to {Status}: {Message}", so.SubOrderNumber, to, ex.Error.Message);
            return false;
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private async Task<ShipmentRecord?> ActiveForwardShipmentAsync(SellerOrderDetailRecord so, CancellationToken cancellationToken) =>
        (await shipping.ListAsync(so.OrderId, so.SellerId, null, cancellationToken)).Shipments
        .LastOrDefault(s => s.SellerOrderId == so.Id && s.Direction == ShipmentDirection.Forward && s.Status != ShipmentStatus.Cancelled);
}

/// <summary>Shared by fulfilment and returns: books a parcel with the provider, or checks a self-shipped courier and AWB.</summary>
internal sealed class ShipmentBooker(IShippingProvider provider, IShippingRepository shipping, IFileStorage storage, ILogger<ShipmentBooker> logger)
{
    /// <summary>Books with the provider (aggregator) or validates the seller's courier and AWB (self-ship).</summary>
    public async Task<Result<(ShipmentWrite Values, BookedShipment? Booked)>> PrepareShipmentAsync(ShipmentBooking booking, ShipmentMode mode,
        int? courierId, string? courierName, string? awb, string? trackingUrl, CancellationToken cancellationToken)
    {
        var values = new ShipmentWrite
        {
            Direction = booking.Direction,
            Mode = mode,
            IsCod = booking.IsCod,
            CodAmount = booking.CodAmount,
            DeclaredValue = booking.DeclaredValue,
            WeightGrams = booking.WeightGrams,
            LengthCm = booking.LengthCm,
            BreadthCm = booking.BreadthCm,
            HeightCm = booking.HeightCm,
            From = booking.From,
            To = booking.To,
        };

        if (mode == ShipmentMode.Aggregator)
        {
            if (!provider.IsAvailable)
                return Error.Validation("Shipping.NotConfigured", "Courier booking is not set up. Choose self-ship and enter your courier and AWB.");
            var booked = await provider.BookAsync(booking, cancellationToken);
            return (values with
            {
                Provider = provider.Name,
                ProviderOrderId = booked.ProviderOrderId,
                ProviderShipmentId = booked.ProviderShipmentId,
                CourierName = booked.CourierName,
                Awb = booked.Awb,
                TrackingUrl = booked.TrackingUrl,
                LabelUrl = booked.LabelUrl,
                PickupScheduledAt = booked.PickupScheduledAt,
                Status = booked.PickupScheduledAt is null ? ShipmentStatus.Created : ShipmentStatus.PickupScheduled,
            }, booked);
        }

        var cleanAwb = (awb ?? string.Empty).Trim().ToUpperInvariant();
        if (cleanAwb.Length < 5 || cleanAwb.Length > 40 || !cleanAwb.All(c => char.IsLetterOrDigit(c) || c == '-'))
            return Error.Validation("Shipping.InvalidAwb", "Enter the courier's AWB / tracking number (letters and digits).");
        var couriers = await shipping.ListCouriersAsync(cancellationToken);
        var courier = courierId is null ? null : couriers.FirstOrDefault(c => c.Id == courierId);
        if (courier is null) return Error.Validation("Shipping.InvalidCourier", "Choose the courier.");
        var name = courier.Code == "other" ? courierName?.Trim() : courier.Name;
        if (string.IsNullOrWhiteSpace(name)) return Error.Validation("Shipping.InvalidCourier", "Enter the courier name.");

        return (values with
        {
            Provider = "self",
            CourierId = courier.Id,
            CourierName = name,
            Awb = cleanAwb,
            TrackingUrl = !string.IsNullOrWhiteSpace(trackingUrl) ? trackingUrl.Trim()
                : courier.TrackingUrlTemplate?.Replace("{awb}", Uri.EscapeDataString(cleanAwb), StringComparison.Ordinal),
        }, null);
    }

    public async Task<string?> SaveLabelAsync(byte[]? pdf, long sellerId, CancellationToken cancellationToken)
    {
        if (pdf is null) return null;
        await using var stream = new MemoryStream(pdf);
        return (await storage.SaveAsync(stream, "label.pdf", "application/pdf", $"labels/s{sellerId}", FileVisibility.Private, cancellationToken)).Key;
    }

    public async Task CancelBookingQuietlyAsync(ShipmentWrite values, BookedShipment booked)
    {
        try
        {
            await provider.CancelAsync(new ShipmentRecord { ProviderOrderId = booked.ProviderOrderId, Awb = booked.Awb, Provider = values.Provider },
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not cancel provider booking {Awb} after a failed save; cancel it in the provider panel.", booked.Awb);
        }
    }

    public static ParcelAddress FromSeller(SellerShippingProfile profile, SellerProfileAddressRecord a) => new()
    {
        Name = profile.Seller.StoreName ?? a.ContactName,
        Mobile = a.ContactMobile,
        Address = string.Join(", ", GstCalculator.AddressLines(a.Line1, a.Line2, a.Landmark)),
        City = a.City,
        State = a.StateName,
        Pincode = a.Pincode,
        Email = profile.Seller.SupportEmail,
    };

    public static ParcelAddress ToBuyer(OrderAddressRecord a, string? email) => new()
    {
        Name = a.ContactName,
        Mobile = a.ContactMobile,
        Address = string.Join(", ", GstCalculator.AddressLines(a.Line1, a.Line2, a.Landmark)),
        City = a.City,
        State = a.StateName,
        Pincode = a.Pincode,
        Email = email,
    };
}
