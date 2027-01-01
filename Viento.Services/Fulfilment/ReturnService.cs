using System.Text.RegularExpressions;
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
using Viento.Services.Finance;
using Viento.Services.Infrastructure.Storage;
using Viento.Services.Notifications;
using Viento.Services.Sellers;

namespace Viento.Services.Fulfilment;

/// <summary>
/// Returns and exchanges. The buyer asks within the return window (photos optional, bank details for cash on delivery
/// orders). The seller (or admin) approves or rejects; on approval a return pickup is booked with the shipping
/// provider when one is set up (otherwise the seller marks the pickup by hand) and an exchange reserves the
/// replacement from stock. When the seller receives the items they go back on hand, the refund is issued (original
/// payment, or bank transfer for COD) and the invoice is credited. Exchanges ship the replacement instead.
/// </summary>
public interface IReturnService
{
    Task<Result<UploadedImageResponse>> UploadImageAsync(long userId, UploadedFile file, CancellationToken cancellationToken = default);
    Task<Result<ReturnResponse>> CreateAsync(long userId, string orderNumber, CreateReturnRequestBody request, CancellationToken cancellationToken = default);
    Task<PagedResult<ReturnListItemResponse>> ListMineAsync(long userId, ReturnListQuery query, CancellationToken cancellationToken = default);
    Task<Result<ReturnResponse>> GetMineAsync(long userId, string returnNumber, CancellationToken cancellationToken = default);
    Task<Result<ReturnResponse>> CancelMineAsync(long userId, string returnNumber, CancellationToken cancellationToken = default);

    Task<Result<PagedResult<ReturnListItemResponse>>> ListAsync(long userId, bool admin, ReturnListQuery query, CancellationToken cancellationToken = default);
    Task<Result<ReturnResponse>> GetAsync(long userId, bool admin, string returnNumber, CancellationToken cancellationToken = default);

    Task<Result<ReturnResponse>> ApproveAsync(long userId, bool admin, string returnNumber, ReturnDecisionRequest request, CancellationToken cancellationToken = default);
    Task<Result<ReturnResponse>> RejectAsync(long userId, bool admin, string returnNumber, ReturnDecisionRequest request, CancellationToken cancellationToken = default);
    Task<Result<ReturnResponse>> MarkPickedUpAsync(long userId, bool admin, string returnNumber, CancellationToken cancellationToken = default);
    Task<Result<ReturnResponse>> MarkReceivedAsync(long userId, bool admin, string returnNumber, ReturnDecisionRequest request, CancellationToken cancellationToken = default);
    Task<Result<ReturnResponse>> ShipReplacementAsync(long userId, bool admin, string returnNumber, ShipReplacementRequest request, CancellationToken cancellationToken = default);
    Task<Result<ReturnResponse>> CompleteAsync(long userId, bool admin, string returnNumber, CancellationToken cancellationToken = default);

    /// <summary>A return photo, for the buyer who uploaded it, the seller of the order, or an admin.</summary>
    Task<Result<FileDownload>> GetImageAsync(long userId, DocumentViewer viewer, string returnNumber, long imageId, CancellationToken cancellationToken = default);
}

internal sealed partial class ReturnService(
    IFulfilmentRepository fulfilment,
    IShippingRepository shipping,
    IOrderRepository orders,
    IRefundRepository refundRepository,
    IInventoryRepository inventory,
    IProductRepository products,
    IPublicSellerRepository sellerInfo,
    ISellerRepository sellers,
    IShippingProvider provider,
    ShipmentBooker booker,
    ISellerPickupService pickupLocations,
    IShippingCostService shippingCosts,
    IMarketplaceSettingsService marketplace,
    IRefundCreator refundCreator,
    IGstDocumentIssuer documents,
    IBankAccountProtector protector,
    IFileStorage storage,
    IOutboxRepository outbox,
    IUnitOfWork unitOfWork,
    IOptions<FulfilmentOptions> options,
    ILogger<ReturnService> logger) : IReturnService
{
    private readonly FulfilmentOptions _options = options.Value;

    private static readonly Error NotFound = Error.NotFound("Ordering.ReturnNotFound", "Return request not found.");
    private static readonly Error SellerNotApproved = Error.Forbidden("Ordering.SellerNotApproved", "Your seller account is not approved.");

    private static readonly HashSet<string> Reasons =
        ["damaged", "defective", "wrongItem", "notAsDescribed", "sizeIssue", "qualityIssue", "missingParts", "changedMind", "other"];

    // ---------------------------------------------------------------- Buyer

    public async Task<Result<UploadedImageResponse>> UploadImageAsync(long userId, UploadedFile file, CancellationToken cancellationToken = default)
    {
        var maxMb = _options.MaxReturnImageBytes / (1024 * 1024);
        if (file.Length <= 0) return Error.Validation("Ordering.EmptyFile", "The photo is empty.");
        if (file.Length > _options.MaxReturnImageBytes) return Error.Validation("Ordering.FileTooLarge", $"The photo is too large. The limit is {maxMb} MB.");

        using var buffer = new MemoryStream((int)file.Length);
        await file.Content.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length > _options.MaxReturnImageBytes) return Error.Validation("Ordering.FileTooLarge", $"The photo is too large. The limit is {maxMb} MB.");
        var bytes = buffer.ToArray();
        var contentType = UploadInspector.Sniff(bytes.AsSpan(0, Math.Min(bytes.Length, 16)));
        if (contentType is not (UploadInspector.Jpeg or UploadInspector.Png or UploadInspector.Webp))
            return Error.Validation("Ordering.InvalidFileType", "Upload a JPG, PNG or WebP photo.");

        await using var stream = new MemoryStream(bytes);
        var stored = await storage.SaveAsync(stream, "photo" + UploadInspector.Extension(contentType), contentType, ImageFolder(userId),
            FileVisibility.Private, cancellationToken);
        return new UploadedImageResponse { Key = stored.Key, ContentType = contentType, SizeBytes = stored.SizeBytes };
    }

    private static string ImageFolder(long userId) => $"returns/u{userId}";

    public async Task<Result<ReturnResponse>> CreateAsync(long userId, string orderNumber, CreateReturnRequestBody request,
        CancellationToken cancellationToken = default)
    {
        var order = await orders.GetAsync(Normalise(orderNumber), userId, null, cancellationToken);
        if (order is null) return Error.NotFound("Ordering.OrderNotFound", "Order not found.");
        var so = order.SellerOrders.FirstOrDefault(s => s.SubOrderNumber == Normalise(request.SubOrderNumber));
        if (so is null) return Error.Validation("Ordering.InvalidReturn", "Choose items from one seller of this order.");

        var reason = request.ReasonCode.Trim();
        if (!Reasons.Contains(reason)) return Error.Validation("Ordering.InvalidReason", "Choose why you are returning the items.");
        if (request.Items.Count == 0 || request.Items.Select(i => i.OrderItemId).Distinct().Count() != request.Items.Count)
            return Error.Validation("Ordering.InvalidReturn", "Choose each item once.");

        // Photos must be this buyer's own uploads.
        var keys = (request.ImageKeys ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).Distinct().ToList();
        if (keys.Count > _options.MaxReturnImages) return Error.Validation("Ordering.TooManyPhotos", $"Attach up to {_options.MaxReturnImages} photos.");
        if (reason is "damaged" or "defective" or "wrongItem" && keys.Count == 0)
            return Error.Validation("Ordering.PhotoRequired", "Attach at least one photo of the item.");
        var prefix = ImageFolder(userId) + "/";
        if (keys.Any(k => !k.StartsWith(prefix, StringComparison.Ordinal) || k.Contains("..", StringComparison.Ordinal)))
            return Error.Validation("Ordering.InvalidPhoto", "One of the photos was not found. Please upload it again.");
        var images = new List<ReturnImageWrite>();
        foreach (var (key, i) in keys.Select((k, i) => (k, i)))
        {
            await using var file = await storage.OpenReadAsync(key, FileVisibility.Private, cancellationToken);
            if (file is null) return Error.Validation("Ordering.InvalidPhoto", "One of the photos was not found. Please upload it again.");
            var head = new byte[16];
            var read = await file.ReadAsync(head, cancellationToken);
            var type = UploadInspector.Sniff(head.AsSpan(0, read));
            if (type is null) return Error.Validation("Ordering.InvalidPhoto", "One of the photos could not be read.");
            images.Add(new ReturnImageWrite(key, type, i + 1));
        }

        // Exchange: the replacement must be the same product at the same price.
        var lines = new List<ReturnLineWrite>();
        foreach (var line in request.Items)
        {
            var item = order.Items.FirstOrDefault(i => i.Id == line.OrderItemId && i.SellerOrderId == so.Id);
            if (item is null) return Error.Validation("Ordering.InvalidReturn", "One of the items is not part of this seller's order.");
            if (request.Type == ReturnType.Exchange)
            {
                var variantId = line.ExchangeVariantId ?? item.VariantId;
                var variant = (await products.GetVariantsAsync([variantId], cancellationToken)).FirstOrDefault();
                if (variant is null || variant.ProductId != item.ProductId)
                    return Error.Validation("Ordering.InvalidExchange", "The replacement must be another size or colour of the same product.");
                if (variant.SellingPrice != item.UnitPrice)
                    return Error.Validation("Ordering.InvalidExchange", "The replacement must have the same price. Please return the item and order the other one.");
                if (variant.Available < line.Quantity)
                    return Error.Conflict("Ordering.ExchangeOutOfStock", "The replacement is out of stock. You can return the item for a refund instead.");
                lines.Add(new ReturnLineWrite(item.Id, line.Quantity, variantId, variant.VariantText));
            }
            else lines.Add(new ReturnLineWrite(item.Id, line.Quantity, null, null));
        }

        // Refund method: back to the online payment, or a bank transfer for cash on delivery.
        RefundMethod? method = null;
        string? holder = null, encrypted = null, last4 = null, ifsc = null;
        if (request.Type == ReturnType.Return)
        {
            method = order.Order.PaymentMethod == PaymentMethod.Online ? RefundMethod.Source : RefundMethod.BankTransfer;
            if (method == RefundMethod.BankTransfer)
            {
                if (request.Bank is null) return Error.Validation("Ordering.BankDetailsRequired", "Enter the bank account for your refund.");
                var account = new string(request.Bank.AccountNumber.Where(char.IsDigit).ToArray());
                ifsc = request.Bank.Ifsc.Trim().ToUpperInvariant();
                if (account.Length is < 9 or > 18) return Error.Validation("Ordering.InvalidAccount", "Enter a valid bank account number.");
                if (!IfscRegex().IsMatch(ifsc)) return Error.Validation("Ordering.InvalidIfsc", "Enter a valid IFSC code (e.g. HDFC0001234).");
                holder = request.Bank.HolderName.Trim();
                encrypted = protector.Protect(account);
                last4 = account[^4..];
            }
        }

        var created = await WithUnitOfWorkAsync(async () =>
        {
            var r = await fulfilment.CreateReturnAsync(new ReturnWrite(so.Id, userId, request.Type, reason, request.Comment?.Trim(), method, holder, encrypted,
                last4, ifsc, lines, images), cancellationToken);
            var contact = (await sellerInfo.GetContactsAsync([so.SellerId], cancellationToken)).FirstOrDefault();
            if (contact is not null)
                await outbox.EnqueueNoticeAsync(Notices.Make(TemplateCodes.SellerReturnRequested, null, contact.OwnerMobileE164, contact.Email,
                    contact.OwnerFirstName, Notices.SellerReturnLink(r.ReturnNumber),
                    ("returnNumber", r.ReturnNumber),
                    ("subOrderNumber", so.SubOrderNumber),
                    ("requestType", request.Type == ReturnType.Exchange ? "exchange" : "return"),
                    ("reason", reason)),
                    cancellationToken);
            await outbox.EnqueueNoticeAsync(Notices.Make(TemplateCodes.ReturnRequested, order.Order.UserId, order.Order.BuyerMobile, order.Order.BuyerEmail,
                order.Order.BuyerName, Notices.ReturnLink(r.ReturnNumber),
                ("returnNumber", r.ReturnNumber),
                ("orderNumber", order.Order.OrderNumber),
                ("requestType", request.Type == ReturnType.Exchange ? "exchange" : "return")),
                cancellationToken);
            return r;
        }, cancellationToken);

        logger.LogInformation("Return {ReturnNumber} ({Type}) requested for {SubOrder}: {Amount}.", created.ReturnNumber, request.Type, so.SubOrderNumber,
            created.RefundAmount);
        return await GetMineAsync(userId, created.ReturnNumber, cancellationToken);
    }

    public async Task<PagedResult<ReturnListItemResponse>> ListMineAsync(long userId, ReturnListQuery query, CancellationToken cancellationToken = default)
    {
        var page = await fulfilment.ListReturnsAsync(userId, null, StatusList(query.Statuses), query.Search, query, cancellationToken);
        return MapList(page, buyer: true);
    }

    public async Task<Result<ReturnResponse>> GetMineAsync(long userId, string returnNumber, CancellationToken cancellationToken = default)
    {
        var data = await fulfilment.GetReturnAsync(Normalise(returnNumber), null, userId, null, cancellationToken);
        return data is null ? NotFound : await MapAsync(data, DocumentViewer.Buyer, cancellationToken);
    }

    public async Task<Result<ReturnResponse>> CancelMineAsync(long userId, string returnNumber, CancellationToken cancellationToken = default)
    {
        var data = await fulfilment.GetReturnAsync(Normalise(returnNumber), null, userId, null, cancellationToken);
        if (data is null) return NotFound;
        var r = data.Return;
        if (r.Status is not (ReturnStatus.Requested or ReturnStatus.Approved or ReturnStatus.PickupScheduled))
            return Error.Conflict("Ordering.InvalidReturnStatus", "This return can no longer be cancelled.");

        var pickup = await ActiveShipmentAsync(r, ShipmentDirection.ReturnPickup, cancellationToken);
        if (pickup is { Mode: ShipmentMode.Aggregator }) await provider.CancelAsync(pickup, cancellationToken);

        await WithUnitOfWorkAsync(async () =>
        {
            await fulfilment.SetReturnStatusAsync(r.Id, "1,2,4", ReturnStatus.Cancelled, null, userId, null, userId, cancellationToken);
            if (pickup is not null) await shipping.CancelAsync(pickup.Id, "Return cancelled by the buyer", TrackingSource.System, cancellationToken);
            // An approved exchange had taken the replacement out of stock: put it back.
            if (r.Type == ReturnType.Exchange && r.Status != ReturnStatus.Requested)
                await inventory.RestockAsync(ExchangeUnits(data), StockChangeReason.Cancellation, "Exchange", r.Id, $"Exchange {r.ReturnNumber} cancelled",
                    userId, cancellationToken);
            return 0;
        }, cancellationToken);
        return await GetMineAsync(userId, r.ReturnNumber, cancellationToken);
    }

    // ---------------------------------------------------------------- Seller / admin

    public async Task<Result<PagedResult<ReturnListItemResponse>>> ListAsync(long userId, bool admin, ReturnListQuery query,
        CancellationToken cancellationToken = default)
    {
        var sellerId = await SellerIdAsync(userId, admin, cancellationToken);
        if (sellerId.IsFailure) return sellerId.Error;
        var page = await fulfilment.ListReturnsAsync(null, sellerId.Value, StatusList(query.Statuses), query.Search, query, cancellationToken);
        return MapList(page, buyer: false);
    }

    public async Task<Result<ReturnResponse>> GetAsync(long userId, bool admin, string returnNumber, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(userId, admin, returnNumber, cancellationToken);
        return loaded.IsFailure ? loaded.Error : await MapAsync(loaded.Value.Data, admin ? DocumentViewer.Admin : DocumentViewer.Seller, cancellationToken);
    }

    public Task<Result<ReturnResponse>> ApproveAsync(long userId, bool admin, string returnNumber, ReturnDecisionRequest request,
        CancellationToken cancellationToken = default) =>
        ActAsync(userId, admin, returnNumber, cancellationToken, async (data, sellerId) =>
        {
            var r = data.Return;
            if (r.Status != ReturnStatus.Requested) return Error.Conflict("Ordering.InvalidReturnStatus", "Only new return requests can be approved.");

            await WithUnitOfWorkAsync(async () =>
            {
                await fulfilment.SetReturnStatusAsync(r.Id, "1", ReturnStatus.Approved, request.Note, null, sellerId, userId, cancellationToken);
                if (r.Type == ReturnType.Exchange)
                    await inventory.DeductAsync(ExchangeUnits(data), "Exchange", r.Id, $"Replacement for {r.ReturnNumber}", userId, cancellationToken);
                await outbox.EnqueueNoticeAsync(BuyerNotice(r, TemplateCodes.ReturnApproved,
                    ("pickupText", provider.IsAvailable ? "A courier will pick up the items; please keep them packed with the tags." : "The seller will arrange the pickup.")),
                    cancellationToken);
                return 0;
            }, cancellationToken);

            // Book the return pickup with the provider (best effort: the seller can still mark the pickup by hand).
            if (provider.IsAvailable) await BookPickupQuietlyAsync(data, userId, cancellationToken);
            return null;
        });

    public Task<Result<ReturnResponse>> RejectAsync(long userId, bool admin, string returnNumber, ReturnDecisionRequest request,
        CancellationToken cancellationToken = default) =>
        ActAsync(userId, admin, returnNumber, cancellationToken, async (data, sellerId) =>
        {
            var r = data.Return;
            if (string.IsNullOrWhiteSpace(request.Note)) return Error.Validation("Ordering.ReasonRequired", "Tell the buyer why the return is rejected.");
            await WithUnitOfWorkAsync(async () =>
            {
                await fulfilment.SetReturnStatusAsync(r.Id, "1", ReturnStatus.Rejected, request.Note.Trim(), null, sellerId, userId, cancellationToken);
                await outbox.EnqueueNoticeAsync(BuyerNotice(r, TemplateCodes.ReturnRejected, ("reason", request.Note.Trim().TrimEnd('.'))), cancellationToken);
                return 0;
            }, cancellationToken);
            return null;
        });

    public Task<Result<ReturnResponse>> MarkPickedUpAsync(long userId, bool admin, string returnNumber, CancellationToken cancellationToken = default) =>
        ActAsync(userId, admin, returnNumber, cancellationToken, async (data, sellerId) =>
        {
            var r = data.Return;
            await WithUnitOfWorkAsync(async () =>
            {
                await fulfilment.SetReturnStatusAsync(r.Id, "2,4", ReturnStatus.PickedUp, null, null, sellerId, userId, cancellationToken);
                await outbox.EnqueueNoticeAsync(BuyerNotice(r, TemplateCodes.ReturnPickedUp), cancellationToken);
                return 0;
            }, cancellationToken);
            return null;
        });

    public Task<Result<ReturnResponse>> MarkReceivedAsync(long userId, bool admin, string returnNumber, ReturnDecisionRequest request,
        CancellationToken cancellationToken = default) =>
        ActAsync(userId, admin, returnNumber, cancellationToken, async (data, sellerId) =>
        {
            var r = data.Return;
            if (r.Status is not (ReturnStatus.Approved or ReturnStatus.PickupScheduled or ReturnStatus.PickedUp))
                return Error.Conflict("Ordering.InvalidReturnStatus", "Approve the return before marking the items received.");

            var so = await fulfilment.GetSellerOrderAsync(null, r.SellerOrderId, null, cancellationToken);
            if (so is null) return Error.NotFound("Ordering.OrderNotFound", "Order not found.");
            long? refundId = null;
            DocumentCreatedRecord? creditNote = null;

            await WithUnitOfWorkAsync(async () =>
            {
                await fulfilment.SetReturnStatusAsync(r.Id, "2,4,5", ReturnStatus.Received, request.Note, null, sellerId, userId, cancellationToken);
                await inventory.RestockAsync(data.Items.Select(i => new VariantQty(i.VariantId, i.Qty)).ToList(), StockChangeReason.Return, "Return", r.Id,
                    $"Return {r.ReturnNumber} received", userId, cancellationToken);

                // The pickup parcel (if any) is done.
                var pickup = await ActiveShipmentAsync(r, ShipmentDirection.ReturnPickup, cancellationToken);
                if (pickup is not null && pickup.Status != ShipmentStatus.Delivered)
                    await shipping.AddEventAsync(pickup.Id, ShipmentStatus.Delivered, "RECEIVED", null, "Received by the seller", DateTime.UtcNow,
                        admin ? TrackingSource.Admin : TrackingSource.Seller, "received", cancellationToken);

                if (r.Type == ReturnType.Return)
                {
                    RefundBank? bank = r.RefundMethod == RefundMethod.BankTransfer && r.BankAccountEncrypted is not null
                        ? new RefundBank(r.BankHolderName ?? r.BuyerName, r.BankAccountEncrypted, r.BankAccountLast4 ?? "", r.BankIfsc ?? "")
                        : null;
                    // The buyer pays their share (CustomerReturnShippingSharePercent) of this seller's return pickup charge:
                    // refund = items paid - share. The seller's share is charged to the seller ledger when the order is posted.
                    var deduction = Math.Min(r.RefundAmount, r.CustomerReturnShippingDeduction);
                    refundId = await refundCreator.CreateForOrderAsync(new OrderRefundInput(r.OrderId, r.OrderNumber, r.UserId, r.PaymentMethod,
                        r.RefundAmount - deduction, $"Return {r.ReturnNumber}", "Return", r.Id, $"return:{r.Id}", userId, bank,
                        r.ReverseShippingCost ?? 0m, deduction), cancellationToken);
                    await fulfilment.SetReturnStatusAsync(r.Id, "6", ReturnStatus.Refunded, null, null, sellerId, userId, cancellationToken);

                    var lines = data.Items.Select(i => new CreditLine(so.Items.First(x => x.Id == i.OrderItemId), i.Qty, i.RefundAmount)).ToList();
                    creditNote = await documents.IssueCreditNoteAsync(so, "Return", r.Id, lines, 0, $"Goods returned ({r.ReturnNumber})", cancellationToken);

                    var how = r.RefundMethod == RefundMethod.Source
                        ? "to your original payment method"
                        : $"to your bank account ending {r.BankAccountLast4} within 3 working days";
                    await outbox.EnqueueNoticeAsync(BuyerNotice(r, TemplateCodes.ReturnRefundStarted,
                        ("amount", Notices.Rupees(r.RefundAmount - Math.Min(r.RefundAmount, r.CustomerReturnShippingDeduction))), ("refundHow", how)),
                        cancellationToken);
                }
                else
                    await outbox.EnqueueNoticeAsync(BuyerNotice(r, TemplateCodes.ExchangeReceived), cancellationToken);
                return 0;
            }, cancellationToken);

            if (refundId is { } id) await refundCreator.ProcessSafelyAsync(id, cancellationToken);
            if (creditNote is { IsNew: true } cn) await documents.RenderSafelyAsync(GstDocumentService.CreditNoteType, cn.Id, cancellationToken);
            return null;
        });

    public Task<Result<ReturnResponse>> ShipReplacementAsync(long userId, bool admin, string returnNumber, ShipReplacementRequest request,
        CancellationToken cancellationToken = default) =>
        ActAsync(userId, admin, returnNumber, cancellationToken, async (data, sellerId) =>
        {
            var r = data.Return;
            if (r.Type != ReturnType.Exchange || r.Status != ReturnStatus.Received)
                return Error.Conflict("Ordering.InvalidReturnStatus", "Ship the replacement after the returned items are received.");

            var so = await fulfilment.GetSellerOrderAsync(null, r.SellerOrderId, null, cancellationToken);
            var profile = await sellerInfo.GetShippingProfileAsync(r.SellerId, cancellationToken);
            if (so is null || profile?.Pickup is null)
                return Error.Conflict("Shipping.NoPickupAddress", "Add a pickup address to the seller profile before shipping.");

            var booking = Booking(data, ShipmentDirection.Replacement, ShipmentBooker.FromSeller(profile, profile.Pickup), ToBuyer(r), so.SellerOrder);
            // The replacement leaves from the seller's own pickup location (a forward order at Shiprocket).
            if (request.Mode == ShipmentMode.Aggregator)
                booking = booking with { PickupLocation = await pickupLocations.ResolveForBookingAsync(profile, cancellationToken) };
            var prepared = await booker.PrepareShipmentAsync(booking, request.Mode, request.CourierId, request.CourierName,
                request.Awb, request.TrackingUrl, cancellationToken);
            if (prepared.IsFailure) return prepared.Error;
            var (values, booked) = prepared.Value;
            var labelKey = await booker.SaveLabelAsync(booked?.LabelPdf, r.SellerId, cancellationToken);

            try
            {
                await WithUnitOfWorkAsync(async () =>
                {
                    var created = await shipping.CreateAsync(values with
                    {
                        OrderId = r.OrderId,
                        SellerOrderId = r.SellerOrderId,
                        SellerId = r.SellerId,
                        ReturnRequestId = r.Id,
                        Items = data.Items.Select(i => (i.OrderItemId, i.Qty)).ToList(),
                    }, userId, cancellationToken);
                    if (labelKey is not null) await shipping.UpdateAsync(created.Shipment.Id, labelFileKey: labelKey, cancellationToken: cancellationToken);
                    await fulfilment.SetReturnStatusAsync(r.Id, "6", ReturnStatus.ReplacementShipped, $"{values.CourierName} AWB {values.Awb}", null, sellerId,
                        userId, cancellationToken);
                    await outbox.EnqueueNoticeAsync(BuyerNotice(r, TemplateCodes.ExchangeReplacementShipped,
                        ("courier", values.CourierName), ("awb", values.Awb), ("trackingUrl", values.TrackingUrl),
                        ("trackText", values.TrackingUrl is null ? string.Empty : $"Track: {values.TrackingUrl}")), cancellationToken);
                    return 0;
                }, cancellationToken);
            }
            catch
            {
                if (booked is not null) await booker.CancelBookingQuietlyAsync(values, booked);
                if (labelKey is not null) await storage.DeleteAsync(labelKey, FileVisibility.Private, CancellationToken.None);
                throw;
            }
            return null;
        });

    public Task<Result<ReturnResponse>> CompleteAsync(long userId, bool admin, string returnNumber, CancellationToken cancellationToken = default) =>
        ActAsync(userId, admin, returnNumber, cancellationToken, async (data, sellerId) =>
        {
            var r = data.Return;
            await WithUnitOfWorkAsync(async () =>
            {
                await fulfilment.SetReturnStatusAsync(r.Id, "9", ReturnStatus.Completed, "Replacement delivered", null, sellerId, userId, cancellationToken);
                await outbox.EnqueueNoticeAsync(BuyerNotice(r, TemplateCodes.ExchangeCompleted), cancellationToken);
                return 0;
            }, cancellationToken);
            return null;
        });

    public async Task<Result<FileDownload>> GetImageAsync(long userId, DocumentViewer viewer, string returnNumber, long imageId,
        CancellationToken cancellationToken = default)
    {
        long? sellerId = null;
        if (viewer == DocumentViewer.Seller)
        {
            var id = await SellerIdAsync(userId, false, cancellationToken);
            if (id.IsFailure) return id.Error;
            sellerId = id.Value;
        }
        var data = await fulfilment.GetReturnAsync(Normalise(returnNumber), null, viewer == DocumentViewer.Buyer ? userId : null, sellerId, cancellationToken);
        var image = data?.Images.FirstOrDefault(i => i.Id == imageId);
        if (image is null) return NotFound;
        var stream = await storage.OpenReadAsync(image.FileKey, FileVisibility.Private, cancellationToken);
        return stream is null ? NotFound : new FileDownload(stream, image.ContentType, $"return-{imageId}{UploadInspector.Extension(image.ContentType)}");
    }

    // ---------------------------------------------------------------- Helpers

    private async Task BookPickupQuietlyAsync(ReturnData data, long userId, CancellationToken cancellationToken)
    {
        var r = data.Return;
        try
        {
            var profile = await sellerInfo.GetShippingProfileAsync(r.SellerId, cancellationToken);
            var so = await fulfilment.GetSellerOrderAsync(null, r.SellerOrderId, null, cancellationToken);
            var returnTo = profile?.ReturnTo;
            if (profile is null || returnTo is null || so is null)
            {
                logger.LogWarning("Return {ReturnNumber}: no return address for the seller, pickup not booked.", r.ReturnNumber);
                return;
            }

            var booking = Booking(data, ShipmentDirection.ReturnPickup, ToBuyer(r), ShipmentBooker.FromSeller(profile, returnTo), so.SellerOrder);
            var booked = await provider.BookAsync(booking, cancellationToken);
            var labelKey = await booker.SaveLabelAsync(booked.LabelPdf, r.SellerId, cancellationToken);
            await WithUnitOfWorkAsync(async () =>
            {
                var created = await shipping.CreateAsync(new ShipmentWrite
                {
                    OrderId = r.OrderId,
                    SellerOrderId = r.SellerOrderId,
                    SellerId = r.SellerId,
                    ReturnRequestId = r.Id,
                    Direction = ShipmentDirection.ReturnPickup,
                    Mode = ShipmentMode.Aggregator,
                    Provider = provider.Name,
                    ProviderOrderId = booked.ProviderOrderId,
                    ProviderShipmentId = booked.ProviderShipmentId,
                    CourierName = booked.CourierName,
                    Awb = booked.Awb,
                    TrackingUrl = booked.TrackingUrl,
                    LabelUrl = booked.LabelUrl,
                    Status = ShipmentStatus.PickupScheduled,
                    DeclaredValue = booking.DeclaredValue,
                    WeightGrams = booking.WeightGrams,
                    LengthCm = booking.LengthCm,
                    BreadthCm = booking.BreadthCm,
                    HeightCm = booking.HeightCm,
                    From = booking.From,
                    To = booking.To,
                    PickupScheduledAt = booked.PickupScheduledAt,
                    Items = data.Items.Select(i => (i.OrderItemId, i.Qty)).ToList(),
                }, userId, cancellationToken);
                if (labelKey is not null) await shipping.UpdateAsync(created.Shipment.Id, labelFileKey: labelKey, cancellationToken: cancellationToken);
                await fulfilment.SetReturnStatusAsync(r.Id, "2", ReturnStatus.PickupScheduled, $"Pickup booked: {booked.CourierName} AWB {booked.Awb}", null,
                    null, userId, cancellationToken);
                return 0;
            }, cancellationToken);

            // Reverse pickup charge of this seller's parcel, split buyer / seller (50/50 by default). Best effort.
            await shippingCosts.RecordReturnPickupAsync(r, booking, booked, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Return pickup for {ReturnNumber} could not be booked; the seller can arrange it and mark it picked up.", r.ReturnNumber);
        }
    }

    /// <summary>A return parcel: the returned lines, a share of the original parcel size by quantity (at least 250 g).</summary>
    private static ShipmentBooking Booking(ReturnData data, ShipmentDirection direction, ParcelAddress from, ParcelAddress to, SellerOrderDetailRecord so)
    {
        var units = data.Items.Sum(i => i.Qty);
        var share = so.ItemCount <= 0 ? 1m : Math.Min(1m, (decimal)units / so.ItemCount);
        var weight = Math.Max(250, (int)Math.Round((so.WeightGrams ?? 500) * share));
        var lines = data.Items.Select(i => new BookingLine(
            i.ProductName + (direction == ShipmentDirection.Replacement && i.ExchangeVariantText is not null ? $" ({i.ExchangeVariantText})"
                : i.VariantText is null ? "" : $" ({i.VariantText})"),
            i.Sku, i.Qty, i.UnitPrice, i.HsnCode, i.GstRate)).ToList();
        return new ShipmentBooking(direction, data.Return.ReturnNumber, data.Return.RequestedAt, from, to, lines, false, 0,
            data.Items.Sum(i => i.UnitPrice * i.Qty), weight, so.LengthCm ?? 20, so.BreadthCm ?? 15, so.HeightCm ?? 10);
    }

    private static ParcelAddress ToBuyer(ReturnRecord r) => new()
    {
        Name = r.ContactName,
        Mobile = r.ContactMobile,
        Address = string.Join(", ", GstCalculator.AddressLines(r.Line1, r.Line2, r.Landmark)),
        City = r.City,
        State = r.StateName,
        Pincode = r.Pincode,
        Email = r.BuyerEmail,
    };

    private static List<VariantQty> ExchangeUnits(ReturnData data) =>
        data.Items.Where(i => i.ExchangeVariantId is not null).Select(i => new VariantQty(i.ExchangeVariantId!.Value, i.Qty)).ToList();

    private async Task<ShipmentRecord?> ActiveShipmentAsync(ReturnRecord r, ShipmentDirection direction, CancellationToken cancellationToken) =>
        (await shipping.ListAsync(null, null, r.Id, cancellationToken)).Shipments
        .LastOrDefault(s => s.Direction == direction && s.Status != ShipmentStatus.Cancelled);

    private async Task<Result<ReturnResponse>> ActAsync(long userId, bool admin, string returnNumber, CancellationToken cancellationToken,
        Func<ReturnData, long?, Task<Error?>> action)
    {
        var loaded = await LoadAsync(userId, admin, returnNumber, cancellationToken);
        if (loaded.IsFailure) return loaded.Error;
        var error = await action(loaded.Value.Data, loaded.Value.SellerId);
        return error is not null ? error : await GetAsync(userId, admin, returnNumber, cancellationToken);
    }

    private async Task<Result<(ReturnData Data, long? SellerId)>> LoadAsync(long userId, bool admin, string returnNumber, CancellationToken cancellationToken)
    {
        var sellerId = await SellerIdAsync(userId, admin, cancellationToken);
        if (sellerId.IsFailure) return sellerId.Error;
        var data = await fulfilment.GetReturnAsync(Normalise(returnNumber), null, null, sellerId.Value, cancellationToken);
        return data is null ? NotFound : (data, sellerId.Value);
    }

    private async Task<Result<long?>> SellerIdAsync(long userId, bool admin, CancellationToken cancellationToken)
    {
        if (admin) return (long?)null;
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        return seller is { Status: SellerStatus.Approved } ? seller.Id : SellerNotApproved;
    }

    /// <summary>A templated notification to the buyer about their return; returnNumber, orderNumber and requestType are always filled.</summary>
    private static Notifications.NotificationRequest BuyerNotice(ReturnRecord r, string templateCode, params (string Key, string? Value)[] data) =>
        Notices.Make(templateCode, r.UserId, r.BuyerMobile, r.BuyerEmail, r.BuyerName, Notices.ReturnLink(r.ReturnNumber),
            [("returnNumber", r.ReturnNumber), ("orderNumber", r.OrderNumber), ("subOrderNumber", r.SubOrderNumber),
             ("requestType", r.Type == ReturnType.Exchange ? "exchange" : "return"), .. data]);

    private async Task<T> WithUnitOfWorkAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var result = await work();
            await unitOfWork.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private async Task<ReturnResponse> MapAsync(ReturnData data, DocumentViewer viewer, CancellationToken cancellationToken)
    {
        var r = data.Return;
        var market = await marketplace.GetAsync(cancellationToken);
        var shipments = await shipping.ListAsync(null, null, r.Id, cancellationToken);
        var refunds = (await refundRepository.ListAsync(r.OrderId, null, null, null, null, new PagedRequest { PageNumber = 1, PageSize = 50 },
                cancellationToken)).Items.Where(x => x.RefType == "Return" && x.RefId == r.Id).ToList();
        var order = await orders.GetAsync(r.OrderNumber, null, null, cancellationToken);
        var creditNotes = order?.CreditNotes.Where(c => c.RefType == "Return" && c.SellerOrderId == r.SellerOrderId).ToList() ?? [];
        var basePath = viewer switch
        {
            DocumentViewer.Buyer => $"/me/returns/{r.ReturnNumber}",
            DocumentViewer.Seller => $"/seller/returns/{r.ReturnNumber}",
            _ => $"/admin/returns/{r.ReturnNumber}",
        };
        var docsBase = viewer switch
        {
            DocumentViewer.Buyer => "/me/documents",
            DocumentViewer.Seller => "/seller/documents",
            _ => "/admin/documents",
        };

        return new ReturnResponse
        {
            ReturnNumber = r.ReturnNumber,
            OrderNumber = r.OrderNumber,
            SubOrderNumber = r.SubOrderNumber,
            SellerName = r.SellerName,
            BuyerName = r.BuyerName,
            BuyerMobile = viewer == DocumentViewer.Buyer ? null : r.ContactMobile,
            PaymentMethod = r.PaymentMethod,
            Type = r.Type,
            ReasonCode = r.ReasonCode,
            Comment = r.Comment,
            Status = r.Status,
            RefundMethod = r.RefundMethod,
            RefundAmount = r.RefundAmount,

            ReturnShippingDeduction = r.CustomerReturnShippingDeduction,
            NetRefundAmount = r.RefundAmount - r.CustomerReturnShippingDeduction,
            ReverseShippingCost = r.ReverseShippingCost,
            SellerReturnShippingDeduction = viewer == DocumentViewer.Buyer ? null : r.SellerReturnShippingDeduction,
            CustomerReturnShippingSharePercent = market.CustomerReturnShippingSharePercent,
            SellerReturnShippingSharePercent = market.SellerReturnShippingSharePercent,
            SellerNote = r.SellerNote,
            BankAccountLast4 = viewer == DocumentViewer.Seller ? null : r.BankAccountLast4,
            BankIfsc = viewer == DocumentViewer.Seller ? null : r.BankIfsc,
            PickupAddress = new OrderAddressResponse
            {
                ContactName = r.ContactName,
                ContactMobile = r.ContactMobile,
                Line1 = r.Line1,
                Line2 = r.Line2,
                Landmark = r.Landmark,
                City = r.City,
                State = r.StateName,
                Pincode = r.Pincode,
            },
            RequestedAt = r.RequestedAt,
            ApprovedAt = r.ApprovedAt,
            PickedUpAt = r.PickedUpAt,
            ReceivedAt = r.ReceivedAt,
            ClosedAt = r.ClosedAt,
            Items = data.Items.Select(i => new ReturnItemResponse
            {
                OrderItemId = i.OrderItemId,
                ProductName = i.ProductName,
                ProductSlug = i.ProductSlug,
                VariantText = i.VariantText,
                Sku = i.Sku,
                ImageUrl = i.ImageUrl,
                UnitPrice = i.UnitPrice,
                Quantity = i.Qty,
                RefundAmount = i.RefundAmount,
                ExchangeVariantId = i.ExchangeVariantId,
                ExchangeVariantText = i.ExchangeVariantText,
            }).ToList(),
            Images = data.Images.Select(i => new ReturnImageResponse { Id = i.Id, Path = $"{basePath}/images/{i.Id}" }).ToList(),
            Shipments = OrderService.MapShipments(shipments, viewer != DocumentViewer.Buyer),
            Refunds = refunds.Select(OrderService.MapRefund).ToList(),
            CreditNotes = creditNotes.Select(c => new DocumentRefResponse
            {
                Id = c.Id,
                Kind = "creditNote",
                Number = c.Number,
                IssuedAt = c.IssuedAt,
                Total = c.Total,
                DownloadPath = $"{docsBase}/credit-note/{c.Id}",
            }).ToList(),
            AllowedActions = Actions(r, viewer),
        };
    }

    private static IReadOnlyList<string> Actions(ReturnRecord r, DocumentViewer viewer)
    {
        if (viewer == DocumentViewer.Buyer)
            return r.Status is ReturnStatus.Requested or ReturnStatus.Approved or ReturnStatus.PickupScheduled ? ["cancel"] : [];
        return r.Status switch
        {
            ReturnStatus.Requested => ["approve", "reject"],
            ReturnStatus.Approved or ReturnStatus.PickupScheduled => ["pickedUp", "received"],
            ReturnStatus.PickedUp => ["received"],
            ReturnStatus.Received when r.Type == ReturnType.Exchange => ["shipReplacement"],
            ReturnStatus.ReplacementShipped => ["complete"],
            _ => [],
        };
    }

    private static PagedResult<ReturnListItemResponse> MapList(PagedResult<ReturnListRecord> page, bool buyer) =>
        new(page.Items.Select(r => new ReturnListItemResponse
        {
            ReturnNumber = r.ReturnNumber,
            OrderNumber = r.OrderNumber,
            SubOrderNumber = r.SubOrderNumber,
            SellerName = r.SellerName,
            BuyerName = buyer ? null : r.BuyerName,
            Type = r.Type,
            ReasonCode = r.ReasonCode,
            Status = r.Status,
            RefundMethod = r.RefundMethod,
            RefundAmount = r.RefundAmount,

            ReturnShippingDeduction = r.CustomerReturnShippingDeduction,
            NetRefundAmount = r.RefundAmount - r.CustomerReturnShippingDeduction,
            RequestedAt = r.RequestedAt,
            ClosedAt = r.ClosedAt,
            ItemCount = r.ItemCount,
            FirstItemName = r.FirstItemName,
            FirstItemImageUrl = r.FirstItemImageUrl,
            City = buyer ? null : r.City,
            Pincode = buyer ? null : r.Pincode,
        }).ToList(), page.TotalCount, page.PageNumber, page.PageSize);

    /// <summary>"requested,pickedUp" -> "1,5". Unknown names are ignored.</summary>
    private static string? StatusList(string? names)
    {
        if (string.IsNullOrWhiteSpace(names)) return null;
        var values = names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(n => Enum.TryParse<ReturnStatus>(n, true, out var s) ? (byte?)s : null)
            .OfType<byte>().Distinct().ToList();
        return values.Count == 0 ? "0" : string.Join(',', values);
    }

    private static string Normalise(string value) => (value ?? string.Empty).Trim().ToUpperInvariant();

    [GeneratedRegex("^[A-Z]{4}0[A-Z0-9]{6}$")]
    private static partial Regex IfscRegex();
}
