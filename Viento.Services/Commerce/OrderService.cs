using Microsoft.Extensions.Options;
using Viento.DataAccess.IRepositories.Commerce;
using Viento.DataAccess.IRepositories.Fulfilment;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Catalog;
using Viento.Models.Common;
using Viento.Models.Fulfilment;
using Viento.Models.Ordering;
using Viento.Models.Payments;
using Viento.Models.Sellers;
using Viento.Services.Fulfilment;

namespace Viento.Services.Commerce;

/// <summary>
/// Reading orders: the buyer's own orders, the seller's part of their orders, and all orders for the admin.
/// Phase 5 adds the fulfilment details: shipments with tracking, GST documents, refunds, returns, and what the viewer
/// can do next (buyer: cancel / return lines; seller and admin: the fulfilment actions).
/// </summary>
public interface IOrderService
{
    Task<PagedResult<OrderListItemResponse>> ListMineAsync(long userId, OrderListQuery query, CancellationToken cancellationToken = default);
    Task<Result<OrderResponse>> GetMineAsync(long userId, string orderNumber, CancellationToken cancellationToken = default);

    Task<PagedResult<OrderListItemResponse>> ListAllAsync(OrderListQuery query, CancellationToken cancellationToken = default);
    Task<Result<OrderResponse>> GetAnyAsync(string orderNumber, CancellationToken cancellationToken = default);

    Task<Result<PagedResult<SellerOrderListItemResponse>>> ListForSellerAsync(long userId, OrderListQuery query, CancellationToken cancellationToken = default);
    Task<Result<OrderResponse>> GetForSellerAsync(long userId, string orderNumber, CancellationToken cancellationToken = default);
}

internal sealed class OrderService(
    IOrderRepository orders,
    IPaymentRepository payments,
    ISellerRepository sellers,
    IShippingRepository shipmentsRepository,
    IRefundRepository refunds,
    IShippingProvider shippingProvider,
    IOptions<CheckoutOptions> options,
    IOptions<FulfilmentOptions> fulfilmentOptions) : IOrderService
{
    private readonly CheckoutOptions _options = options.Value;
    private readonly FulfilmentOptions _fulfilment = fulfilmentOptions.Value;

    private static readonly Error OrderNotFound = Error.NotFound("Ordering.OrderNotFound", "Order not found.");
    private static readonly Error SellerNotApproved = Error.Forbidden("Ordering.SellerNotApproved", "Your seller account is not approved.");

    private enum Viewer
    {
        Buyer,
        Seller,
        Admin,
    }

    public async Task<PagedResult<OrderListItemResponse>> ListMineAsync(long userId, OrderListQuery query, CancellationToken cancellationToken = default)
    {
        var page = await orders.ListAsync(new OrderListFilter(userId, query.Status, query.PaymentStatus, query.PaymentMethod, query.Search, null, null),
            query, cancellationToken);
        return MapList(page, admin: false);
    }

    public async Task<Result<OrderResponse>> GetMineAsync(long userId, string orderNumber, CancellationToken cancellationToken = default)
    {
        var data = await orders.GetAsync(Normalise(orderNumber), userId, null, cancellationToken);
        return data is null ? OrderNotFound : await MapAsync(data, Viewer.Buyer, cancellationToken);
    }

    public async Task<PagedResult<OrderListItemResponse>> ListAllAsync(OrderListQuery query, CancellationToken cancellationToken = default)
    {
        var page = await orders.ListAsync(new OrderListFilter(null, query.Status, query.PaymentStatus, query.PaymentMethod, query.Search, query.From,
            query.To), query, cancellationToken);
        return MapList(page, admin: true);
    }

    public async Task<Result<OrderResponse>> GetAnyAsync(string orderNumber, CancellationToken cancellationToken = default)
    {
        var data = await orders.GetAsync(Normalise(orderNumber), null, null, cancellationToken);
        return data is null ? OrderNotFound : await MapAsync(data, Viewer.Admin, cancellationToken);
    }

    public async Task<Result<PagedResult<SellerOrderListItemResponse>>> ListForSellerAsync(long userId, OrderListQuery query,
        CancellationToken cancellationToken = default)
    {
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        if (seller is not { Status: SellerStatus.Approved }) return SellerNotApproved;

        var page = await orders.ListForSellerAsync(seller.Id, query.Status, StatusList(query.Statuses), query.Search, query, cancellationToken);
        return new PagedResult<SellerOrderListItemResponse>(page.Items.Select(o => new SellerOrderListItemResponse
        {
            SellerOrderId = o.SellerOrderId,
            SubOrderNumber = o.SubOrderNumber,
            OrderNumber = o.OrderNumber,
            Status = o.Status,
            ItemCount = o.ItemCount,
            LineCount = o.LineCount,
            ItemsTotal = o.ItemsTotal,
            Discount = o.DiscountTotal,
            Shipping = o.ShippingFee,
            Total = o.Total,
            PaymentMethod = o.PaymentMethod,
            PaymentStatus = o.PaymentStatus,
            PlacedAt = o.PlacedAt,
            ShipCity = o.ShipCity,
            ShipPincode = o.ShipPincode,
            FirstItemName = o.FirstItemName,
            FirstItemImageUrl = o.FirstItemImageUrl,
            AcceptBy = o.Status == OrderStatus.Placed ? o.PlacedAt.AddHours(_fulfilment.AcceptSlaHours) : null,
            ShippedAt = o.ShippedAt,
            DeliveredAt = o.DeliveredAt,
            OpenReturns = o.OpenReturns,
        }).ToList(), page.TotalCount, page.PageNumber, page.PageSize);
    }

    /// <summary>"packed,readyToShip" -> "3,4". Unknown names are ignored; nothing valid -> no rows ("0").</summary>
    private static string? StatusList(string? names)
    {
        if (string.IsNullOrWhiteSpace(names)) return null;
        var values = names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(n => Enum.TryParse<OrderStatus>(n, true, out var st) ? (byte?)st : null).OfType<byte>().Distinct().ToList();
        return values.Count == 0 ? "0" : string.Join(',', values);
    }

    public async Task<Result<OrderResponse>> GetForSellerAsync(long userId, string orderNumber, CancellationToken cancellationToken = default)
    {
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        if (seller is not { Status: SellerStatus.Approved }) return SellerNotApproved;

        // Accepts the order number or the seller's sub-order number (VN2611300001-2).
        var number = Normalise(orderNumber);
        var dash = number.IndexOf('-');
        if (dash > 0) number = number[..dash];

        var data = await orders.GetAsync(number, null, seller.Id, cancellationToken);
        return data is null ? OrderNotFound : await MapAsync(data, Viewer.Seller, cancellationToken);
    }

    private static string Normalise(string orderNumber) => (orderNumber ?? string.Empty).Trim().ToUpperInvariant();

    private static PagedResult<OrderListItemResponse> MapList(PagedResult<OrderListRecord> page, bool admin) =>
        new(page.Items.Select(o => new OrderListItemResponse
        {
            OrderNumber = o.OrderNumber,
            Status = o.Status,
            PaymentMethod = o.PaymentMethod,
            PaymentStatus = o.PaymentStatus,
            ItemCount = o.ItemCount,
            LineCount = o.LineCount,
            GrandTotal = o.GrandTotal,
            PlacedAt = o.PlacedAt,
            FirstItemName = o.FirstItemName,
            FirstItemImageUrl = o.FirstItemImageUrl,
            SellerCount = o.SellerCount,
            BuyerName = admin ? o.BuyerName : null,
            BuyerMobile = admin ? o.BuyerMobile : null,
            ShipCity = o.ShipCity,
            ShipPincode = o.ShipPincode,
            CouponCode = o.CouponCode,
        }).ToList(), page.TotalCount, page.PageNumber, page.PageSize);

    private async Task<OrderResponse> MapAsync(OrderData data, Viewer viewer, CancellationToken cancellationToken)
    {
        var o = data.Order;
        var seller = viewer == Viewer.Seller;
        var subNumbers = data.SellerOrders.ToDictionary(s => s.Id, s => s.SubOrderNumber);
        var address = data.Addresses.FirstOrDefault(a => a.Type == 1);

        OrderPaymentResponse? payment = null;
        if (o.PaymentMethod == PaymentMethod.Online && viewer != Viewer.Seller)
        {
            var intent = await payments.GetAsync(null, null, null, o.Id, null, cancellationToken);
            if (intent is not null)
            {
                var captured = intent.Transactions.FirstOrDefault(t => t.Status == PaymentTransactionStatus.Captured);
                payment = new OrderPaymentResponse
                {
                    Gateway = intent.Intent.Gateway,
                    GatewayOrderId = viewer == Viewer.Admin ? intent.Intent.GatewayOrderId : null,
                    GatewayPaymentId = captured?.GatewayPaymentId,
                    Method = captured?.Method,
                    Status = intent.Intent.Status.ToString(),
                    Amount = intent.Intent.Amount,
                    PaidAt = intent.Intent.PaidAt,
                };
            }
        }

        // A seller sees only their part of the money; the buyer and the admin see the whole order.
        var itemsTotal = seller ? data.SellerOrders.Sum(s => s.ItemsTotal) : o.ItemsTotal;
        var discount = seller ? data.SellerOrders.Sum(s => s.DiscountTotal) : o.DiscountTotal;
        var shipping = seller ? data.SellerOrders.Sum(s => s.ShippingFee) : o.ShippingTotal;
        var tax = seller ? data.SellerOrders.Sum(s => s.TaxTotal) : o.TaxTotal;
        var grand = seller ? data.SellerOrders.Sum(s => s.Total) : o.GrandTotal;
        var mrpSavings = data.Items.Sum(i => (i.Mrp - i.UnitPrice) * i.Qty);
        var placedIst = PricingEngine.ToIst(o.PlacedAt).Date;

        var shipments = await shipmentsRepository.ListAsync(o.Id, seller ? data.SellerOrders.FirstOrDefault()?.SellerId : null, null, cancellationToken);
        IReadOnlyList<RefundRecord> refundList = viewer == Viewer.Seller
            ? []
            : (await refunds.ListAsync(o.Id, null, null, null, null, new PagedRequest { PageNumber = 1, PageSize = 50 }, cancellationToken)).Items;
        var now = DateTime.UtcNow;
        var docs = viewer switch
        {
            Viewer.Buyer => "/me/documents",
            Viewer.Seller => "/seller/documents",
            _ => "/admin/documents",
        };
        DocumentRefResponse Doc(DocumentRefRecord d, bool invoice) => new()
        {
            Id = d.Id,
            Kind = invoice ? "invoice" : "creditNote",
            Number = d.Number,
            IssuedAt = d.IssuedAt,
            Total = d.Total,
            DownloadPath = $"{docs}/{(invoice ? "invoice" : "credit-note")}/{d.Id}",
        };
        var mappedShipments = MapShipments(shipments, viewer != Viewer.Buyer);
        var shipmentIds = shipments.Shipments.ToDictionary(x => x.Id, x => x);

        OrderItemResponse Item(OrderItemRecord i, SellerOrderRecord so)
        {
            var returnBy = so.DeliveredAt is { } delivered && i.ReturnPolicyDays > 0 ? delivered.AddDays(i.ReturnPolicyDays) : (DateTime?)null;
            var returnable = viewer == Viewer.Buyer && so.Status == OrderStatus.Delivered && returnBy > now
                             && i.Status is OrderStatus.Delivered or OrderStatus.ReturnRequested or OrderStatus.Returned
                ? i.Qty - i.ReturnedQty : 0;
            var c = data.Cancellations.FirstOrDefault(x => x.OrderItemId == i.Id);
            return new OrderItemResponse
            {
                Id = i.Id,
                VariantId = i.VariantId,
                ProductId = i.ProductId,
                ProductName = i.ProductName,
                ProductSlug = i.ProductSlug,
                VariantText = i.VariantText,
                Sku = i.Sku,
                ImageUrl = i.ImageUrl,
                HsnCode = i.HsnCode,
                GstRate = i.GstRate,
                Mrp = i.Mrp,
                UnitPrice = i.UnitPrice,
                Quantity = i.Qty,
                Discount = i.Discount,
                TaxAmount = i.TaxAmount,
                LineTotal = i.LineTotal,
                ReturnPolicyDays = i.ReturnPolicyDays,
                Status = i.Status,
                ReturnedQty = i.ReturnedQty,
                CanCancel = viewer == Viewer.Buyer && i.Status != OrderStatus.Cancelled && FulfilmentRules.BuyerCanCancel(so.Status),
                ReturnableQty = Math.Max(0, returnable),
                ReturnBy = returnBy,
                Cancellation = c is null ? null : new CancellationInfoResponse { By = c.RequestedBy, ReasonCode = c.ReasonCode, Reason = c.Reason, At = c.At },
            };
        }

        var firstActive = data.SellerOrders.FirstOrDefault(x => x.Status != OrderStatus.Cancelled)?.Id;
        // COD fee per seller parcel; orders placed before that rule carry the whole fee on the first active parcel.
        var perSellerCod = data.SellerOrders.Any(x => x.CodFeeAmount > 0);
        decimal CodShare(SellerOrderRecord x) => o.PaymentMethod != PaymentMethod.Cod ? 0 : perSellerCod ? x.CodFeeAmount : x.Id == firstActive ? o.CodFee : 0;
        var sellerOrders = data.SellerOrders.Select(s =>
        {
            var items = data.Items.Where(i => i.SellerOrderId == s.Id).Select(i => Item(i, s)).ToList();
            var forward = shipments.Shipments.LastOrDefault(x => x.SellerOrderId == s.Id && x.Direction == ShipmentDirection.Forward
                                                               && x.Status != ShipmentStatus.Cancelled);
            var active = data.Items.Where(i => i.SellerOrderId == s.Id && i.Status != OrderStatus.Cancelled).ToList();
            return new SellerOrderResponse
            {
                SubOrderNumber = s.SubOrderNumber,
                Seller = new SellerRefResponse { Id = s.SellerId, Name = s.SellerName, Slug = s.SellerSlug },
                Status = s.Status,
                ItemCount = s.ItemCount,
                ItemsTotal = s.ItemsTotal,
                Discount = s.DiscountTotal,
                PlatformDiscount = viewer == Viewer.Buyer ? null : s.PlatformDiscount,
                SellerDiscount = viewer == Viewer.Buyer ? null : s.SellerDiscount,
                Shipping = s.ShippingFee,
                Tax = s.TaxTotal,
                Total = s.Total,
                Items = items,
                AcceptedAt = s.AcceptedAt,
                PackedAt = s.PackedAt,
                ShippedAt = s.ShippedAt,
                DeliveredAt = s.DeliveredAt,
                CancelledAt = s.CancelledAt,
                AcceptBy = viewer != Viewer.Buyer && s.Status == OrderStatus.Placed ? s.CreatedAt.AddHours(_fulfilment.AcceptSlaHours) : null,
                Parcel = viewer == Viewer.Buyer || s.WeightGrams is null ? null : new ParcelResponse
                {
                    WeightGrams = s.WeightGrams.Value,
                    LengthCm = s.LengthCm ?? 0,
                    BreadthCm = s.BreadthCm ?? 0,
                    HeightCm = s.HeightCm ?? 0,
                },
                CodAmount = viewer == Viewer.Buyer || o.PaymentMethod != PaymentMethod.Cod || s.Status == OrderStatus.Cancelled
                    ? null
                    : active.Sum(i => i.LineTotal) + s.ShippingFee + CodShare(s),
                CodFee = o.PaymentMethod == PaymentMethod.Cod ? CodShare(s) : 0,
                ShippingCosts = viewer == Viewer.Buyer ? null : new SellerOrderShippingCostResponse
                {
                    EstimatedForward = s.EstimatedForwardShippingCost,
                    ActualForward = s.ActualForwardShippingCost,
                    Rto = s.RtoShippingCost,
                    ReverseTotal = s.ReverseShippingCost,
                    BuyerReturnShare = s.CustomerReturnShippingDeduction,
                    SellerReturnShare = s.SellerReturnShippingDeduction,
                    CourierName = s.ShippingCourierName,
                    ChargedToSeller = (s.ActualForwardShippingCost ?? s.EstimatedForwardShippingCost ?? 0) + (s.RtoShippingCost ?? 0) + s.SellerReturnShippingDeduction,
                },
                Shipments = mappedShipments.Where(x => shipmentIds[x.Id].SellerOrderId == s.Id && shipmentIds[x.Id].ReturnRequestId is null).ToList(),
                Invoice = data.Invoices.Where(d => d.SellerOrderId == s.Id).Select(d => Doc(d, true)).FirstOrDefault(),
                CreditNotes = data.CreditNotes.Where(d => d.SellerOrderId == s.Id).Select(d => Doc(d, false)).ToList(),
                AllowedActions = viewer == Viewer.Buyer ? [] : FulfilmentRules.Actions(s.Status, forward, viewer == Viewer.Admin, shippingProvider.IsAvailable),
            };
        }).ToList();

        return new OrderResponse
        {
            OrderNumber = o.OrderNumber,
            Status = o.Status,
            PaymentMethod = o.PaymentMethod,
            PaymentStatus = o.PaymentStatus,
            PlacedAt = o.PlacedAt,
            PaidAt = o.PaidAt,
            ItemCount = seller ? data.SellerOrders.Sum(s => s.ItemCount) : o.ItemCount,
            ItemsTotal = itemsTotal,
            Discount = discount,
            Shipping = shipping,
            Tax = tax,
            CodFee = seller ? 0 : o.CodFee,
            GrandTotal = grand,
            Savings = mrpSavings + discount,
            CouponCode = o.CouponCode,
            BuyerName = o.BuyerName,
            BuyerMobile = seller ? null : o.BuyerMobile,
            BuyerEmail = viewer == Viewer.Admin ? o.BuyerEmail : null,
            ShippingAddress = address is null ? null : new OrderAddressResponse
            {
                ContactName = address.ContactName,
                ContactMobile = address.ContactMobile,
                Line1 = address.Line1,
                Line2 = address.Line2,
                Landmark = address.Landmark,
                City = address.City,
                State = address.StateName,
                Pincode = address.Pincode,
            },
            SellerOrders = sellerOrders,
            History = data.History.Select(h => new OrderHistoryResponse
            {
                SubOrderNumber = h.SellerOrderId is { } id && subNumbers.TryGetValue(id, out var n) ? n : null,
                FromStatus = h.FromStatus,
                Status = h.ToStatus,
                Note = h.Note,
                At = h.At,
            }).ToList(),
            EstimatedDeliveryFrom = DateTime.SpecifyKind(placedIst.AddDays(_options.DeliveryDaysMin), DateTimeKind.Utc),
            EstimatedDeliveryTo = DateTime.SpecifyKind(placedIst.AddDays(_options.DeliveryDaysMax), DateTimeKind.Utc),
            Payment = payment,
            RefundedTotal = seller ? 0 : o.RefundedTotal,
            DeliveredAt = o.DeliveredAt,
            CancelledAt = o.CancelledAt,
            CanCancel = sellerOrders.Any(x => x.Items.Any(i => i.CanCancel)),
            CanReturn = sellerOrders.Any(x => x.Items.Any(i => i.ReturnableQty > 0)),
            Refunds = refundList.Select(MapRefund).ToList(),
            Returns = data.Returns.Select(r => new OrderReturnSummaryResponse
            {
                ReturnNumber = r.ReturnNumber,
                SubOrderNumber = subNumbers.TryGetValue(r.SellerOrderId, out var sub) ? sub : string.Empty,
                Type = r.Type,
                Status = r.Status,
                RefundAmount = r.RefundAmount,
                RequestedAt = r.RequestedAt,
            }).ToList(),
        };
    }

    internal static RefundSummaryResponse MapRefund(RefundRecord r) => new()
    {
        RefundNumber = r.RefundNumber,
        Amount = r.Amount,
        Method = r.Method,
        Status = r.Status,
        Reason = r.Reason,
        UtrNumber = r.UtrNumber,
        BankAccountLast4 = r.BankAccountLast4,
        CreatedAt = r.CreatedAt,
        CompletedAt = r.CompletedAt,
    };

    internal static IReadOnlyList<ShipmentResponse> MapShipments(ShipmentList list, bool internalView) =>
        list.Shipments.Select(s => new ShipmentResponse
        {
            Id = s.Id,
            Direction = s.Direction,
            Mode = s.Mode,
            Provider = s.Provider,
            CourierName = s.CourierName,
            Awb = s.Awb,
            TrackingUrl = s.TrackingUrl,
            Status = s.Status,
            HasLabel = internalView && (s.LabelFileKey is not null || s.LabelUrl is not null),
            CodAmount = internalView && s.IsCod ? s.CodAmount : null,
            WeightGrams = internalView ? s.WeightGrams : null,
            PickupScheduledAt = s.PickupScheduledAt,
            PickedUpAt = s.PickedUpAt,
            DeliveredAt = s.DeliveredAt,
            CreatedAt = s.CreatedAt,
            Events = list.Events.Where(e => e.ShipmentId == s.Id).Select(e => new TrackingEventResponse
            {
                Status = e.Status,
                Description = e.Description ?? e.ProviderStatus,
                Location = e.Location,
                At = e.EventAt,
            }).ToList(),
        }).ToList();
}
