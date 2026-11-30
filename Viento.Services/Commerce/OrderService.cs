using Microsoft.Extensions.Options;
using Viento.DataAccess.IRepositories.Commerce;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Catalog;
using Viento.Models.Common;
using Viento.Models.Ordering;
using Viento.Models.Payments;
using Viento.Models.Sellers;

namespace Viento.Services.Commerce;

/// <summary>
/// Reading orders: the buyer's own orders, the seller's part of their orders, and all orders for the admin.
/// (Status changes, cancellations and returns arrive in Phase 5.)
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
    IOptions<CheckoutOptions> options) : IOrderService
{
    private readonly CheckoutOptions _options = options.Value;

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

        var page = await orders.ListForSellerAsync(seller.Id, query.Status, query.Search, query, cancellationToken);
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
        }).ToList(), page.TotalCount, page.PageNumber, page.PageSize);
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
            SellerOrders = data.SellerOrders.Select(s => new SellerOrderResponse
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
                Items = data.Items.Where(i => i.SellerOrderId == s.Id).Select(i => new OrderItemResponse
                {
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
                }).ToList(),
            }).ToList(),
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
        };
    }
}
