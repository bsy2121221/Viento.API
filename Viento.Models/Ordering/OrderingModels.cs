using System.ComponentModel.DataAnnotations;
using Viento.Models.Catalog;
using Viento.Models.Common;
using Viento.Models.Fulfilment;

namespace Viento.Models.Ordering;

/// <summary>Values match ordering.OrderItems.Status (also used for seller orders and orders).</summary>
public enum OrderStatus : byte
{
    Placed = 1,
    Confirmed = 2,
    Packed = 3,
    ReadyToShip = 4,
    Shipped = 5,
    OutForDelivery = 6,
    Delivered = 7,
    Cancelled = 8,
    ReturnRequested = 9,
    Returned = 10,
    Rto = 11,
}

/// <summary>Values match ordering.Orders.PaymentMethod.</summary>
public enum PaymentMethod : byte
{
    Cod = 1,
    Online = 2,
}

/// <summary>Values match ordering.Orders.PaymentStatus.</summary>
public enum PaymentStatus : byte
{
    Pending = 1,
    Paid = 2,
    Refunded = 3,
    PartiallyRefunded = 4,
}

/// <summary>Values match ordering.CheckoutSessions.Status.</summary>
public enum CheckoutSessionStatus : byte
{
    Open = 1,
    PaymentPending = 2,
    Completed = 3,
    Expired = 4,
    Cancelled = 5,
}

// ---------------------------------------------------------------- Records

/// <summary>ordering.usp_CheckoutSession_Get.</summary>
public sealed class CheckoutSessionRecord
{
    public Guid SessionId { get; init; }
    public long UserId { get; init; }
    public long PersonAddressId { get; init; }
    public string ShippingAddress { get; init; } = "{}";
    public int? CouponId { get; init; }
    public string? CouponCode { get; init; }
    public string PricingSnapshot { get; init; } = "{}";
    public int ItemCount { get; init; }
    public decimal ItemsTotal { get; init; }
    public decimal DiscountTotal { get; init; }
    public decimal ShippingTotal { get; init; }
    public decimal TaxTotal { get; init; }
    public decimal GrandTotal { get; init; }
    public decimal CodFee { get; init; }
    public bool IsCodAvailable { get; init; }
    public string? CodUnavailableReason { get; init; }
    public CheckoutSessionStatus Status { get; init; }
    public PaymentMethod? PaymentMethod { get; init; }
    public DateTime ExpiresAt { get; init; }
    public long? OrderId { get; init; }
    public string? OrderNumber { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>Values written by ordering.usp_CheckoutSession_Create.</summary>
public sealed record CheckoutSessionWrite(
    Guid SessionId,
    long UserId,
    long PersonAddressId,
    string ShippingAddressJson,
    int? CouponId,
    string? CouponCode,
    string PricingSnapshotJson,
    PricingResult Pricing,
    DateTime ExpiresAt);

/// <summary>Values written by ordering.usp_Order_Place.</summary>
public sealed record OrderPlaceWrite(
    Guid SessionId,
    long UserId,
    PaymentMethod PaymentMethod,
    PaymentStatus PaymentStatus,
    decimal CodFee,
    string? CouponCode,
    string BuyerName,
    string BuyerMobileE164,
    string? BuyerEmail,
    AddressSnapshot Address,
    PricingResult Pricing,
    bool AllowClosedSession);

/// <summary>usp_Order_Place result 1.</summary>
public sealed class OrderPlaceResult
{
    public long OrderId { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public bool IsNew { get; init; }
    public DateTime PlacedAt { get; init; }
}

/// <summary>usp_Order_Place result 2.</summary>
public sealed class PlacedSellerOrder
{
    public long SellerOrderId { get; init; }
    public long SellerId { get; init; }
    public string SubOrderNumber { get; init; } = string.Empty;
    public int ItemCount { get; init; }
    public decimal Total { get; init; }
}

public sealed record OrderPlaceData(OrderPlaceResult Order, IReadOnlyList<PlacedSellerOrder> SellerOrders);

/// <summary>usp_Order_Get result 1.</summary>
public sealed class OrderRecord
{
    public long Id { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public Guid CheckoutSessionId { get; init; }
    public long UserId { get; init; }
    public OrderStatus Status { get; init; }
    public PaymentMethod PaymentMethod { get; init; }
    public PaymentStatus PaymentStatus { get; init; }
    public int ItemCount { get; init; }
    public decimal ItemsTotal { get; init; }
    public decimal DiscountTotal { get; init; }
    public decimal ShippingTotal { get; init; }
    public decimal TaxTotal { get; init; }
    public decimal CodFee { get; init; }
    public decimal GrandTotal { get; init; }
    public string CurrencyCode { get; init; } = "INR";
    public string? CouponCode { get; init; }
    public string BuyerName { get; init; } = string.Empty;
    public string BuyerMobile { get; init; } = string.Empty;
    public string? BuyerEmail { get; init; }
    public DateTime PlacedAt { get; init; }
    public DateTime? PaidAt { get; init; }
    public decimal RefundedTotal { get; init; }
    public DateTime? DeliveredAt { get; init; }
    public DateTime? CancelledAt { get; init; }
}

public sealed class OrderAddressRecord
{
    public byte Type { get; init; }
    public string ContactName { get; init; } = string.Empty;
    public string ContactMobile { get; init; } = string.Empty;
    public string Line1 { get; init; } = string.Empty;
    public string? Line2 { get; init; }
    public string? Landmark { get; init; }
    public string City { get; init; } = string.Empty;
    public string StateName { get; init; } = string.Empty;
    public string StateCode { get; init; } = string.Empty;
    public string Pincode { get; init; } = string.Empty;
    public string CountryCode { get; init; } = "IN";
}

public sealed class SellerOrderRecord
{
    public long Id { get; init; }
    public long SellerId { get; init; }
    public string? SellerName { get; init; }
    public string? SellerSlug { get; init; }
    public string SubOrderNumber { get; init; } = string.Empty;
    public OrderStatus Status { get; init; }
    public int ItemCount { get; init; }
    public decimal ItemsTotal { get; init; }
    public decimal DiscountTotal { get; init; }
    public decimal PlatformDiscount { get; init; }
    public decimal SellerDiscount { get; init; }
    public decimal ShippingFee { get; init; }
    public decimal TaxTotal { get; init; }
    public decimal Total { get; init; }
    public int? WeightGrams { get; init; }
    public decimal? LengthCm { get; init; }
    public decimal? BreadthCm { get; init; }
    public decimal? HeightCm { get; init; }
    public DateTime? AcceptedAt { get; init; }
    public DateTime? PackedAt { get; init; }
    public DateTime? ReadyToShipAt { get; init; }
    public DateTime? ShippedAt { get; init; }
    public DateTime? DeliveredAt { get; init; }
    public DateTime? CancelledAt { get; init; }
    public DateTime CreatedAt { get; init; }

    public decimal CodFeeAmount { get; init; }
    public decimal? EstimatedForwardShippingCost { get; init; }
    public decimal? ActualForwardShippingCost { get; init; }
    public decimal? RtoShippingCost { get; init; }
    public decimal ReverseShippingCost { get; init; }
    public decimal CustomerReturnShippingDeduction { get; init; }
    public decimal SellerReturnShippingDeduction { get; init; }
    public string? ShippingCourierName { get; init; }
}

public sealed class OrderItemRecord
{
    public long Id { get; init; }
    public long SellerOrderId { get; init; }
    public long VariantId { get; init; }
    public long ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string? ProductSlug { get; init; }
    public string? VariantText { get; init; }
    public string Sku { get; init; } = string.Empty;
    public string? ImageUrl { get; init; }
    public string? HsnCode { get; init; }
    public decimal GstRate { get; init; }
    public decimal Mrp { get; init; }
    public decimal UnitPrice { get; init; }
    public int Qty { get; init; }
    public decimal Discount { get; init; }
    public decimal TaxAmount { get; init; }
    public decimal LineTotal { get; init; }
    public byte ReturnPolicyDays { get; init; }
    public OrderStatus Status { get; init; }
    public int ReturnedQty { get; init; }
    public DateTime? CancelledAt { get; init; }
}

public sealed class OrderHistoryRecord
{
    public long? SellerOrderId { get; init; }
    public long? OrderItemId { get; init; }
    public OrderStatus? FromStatus { get; init; }
    public OrderStatus ToStatus { get; init; }
    public string? Note { get; init; }
    public DateTime At { get; init; }
}

public sealed record OrderData(
    OrderRecord Order,
    IReadOnlyList<OrderAddressRecord> Addresses,
    IReadOnlyList<SellerOrderRecord> SellerOrders,
    IReadOnlyList<OrderItemRecord> Items,
    IReadOnlyList<OrderHistoryRecord> History,
    IReadOnlyList<DocumentRefRecord> Invoices,
    IReadOnlyList<DocumentRefRecord> CreditNotes,
    IReadOnlyList<OrderReturnRecord> Returns,
    IReadOnlyList<OrderCancellationRecord> Cancellations);

/// <summary>usp_Order_List row.</summary>
public sealed class OrderListRecord
{
    public long Id { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public long UserId { get; init; }
    public OrderStatus Status { get; init; }
    public PaymentMethod PaymentMethod { get; init; }
    public PaymentStatus PaymentStatus { get; init; }
    public int ItemCount { get; init; }
    public decimal ItemsTotal { get; init; }
    public decimal DiscountTotal { get; init; }
    public decimal ShippingTotal { get; init; }
    public decimal CodFee { get; init; }
    public decimal GrandTotal { get; init; }
    public string? CouponCode { get; init; }
    public string BuyerName { get; init; } = string.Empty;
    public string BuyerMobile { get; init; } = string.Empty;
    public DateTime PlacedAt { get; init; }
    public DateTime? PaidAt { get; init; }
    public int SellerCount { get; init; }
    public string? FirstItemName { get; init; }
    public string? FirstItemImageUrl { get; init; }
    public int LineCount { get; init; }
    public string? ShipCity { get; init; }
    public string? ShipPincode { get; init; }
}

/// <summary>usp_SellerOrder_List row.</summary>
public sealed class SellerOrderListRecord
{
    public long SellerOrderId { get; init; }
    public string SubOrderNumber { get; init; } = string.Empty;
    public string OrderNumber { get; init; } = string.Empty;
    public OrderStatus Status { get; init; }
    public int ItemCount { get; init; }
    public decimal ItemsTotal { get; init; }
    public decimal DiscountTotal { get; init; }
    public decimal ShippingFee { get; init; }
    public decimal Total { get; init; }
    public PaymentMethod PaymentMethod { get; init; }
    public PaymentStatus PaymentStatus { get; init; }
    public DateTime PlacedAt { get; init; }
    public string? ShipCity { get; init; }
    public string? ShipPincode { get; init; }
    public string? FirstItemName { get; init; }
    public string? FirstItemImageUrl { get; init; }
    public int LineCount { get; init; }
    public DateTime? AcceptedAt { get; init; }
    public DateTime? ShippedAt { get; init; }
    public DateTime? DeliveredAt { get; init; }
    public DateTime? CancelledAt { get; init; }
    public int OpenReturns { get; init; }
}

public sealed record OrderListFilter(
    long? UserId,
    OrderStatus? Status,
    PaymentStatus? PaymentStatus,
    PaymentMethod? PaymentMethod,
    string? Search,
    DateTime? FromDate,
    DateTime? ToDate);

// ---------------------------------------------------------------- Requests

public sealed class CreateCheckoutRequest
{
    /// <summary>Id of one of the buyer's saved addresses (GET me/addresses).</summary>
    [Range(1, long.MaxValue)]
    public long AddressId { get; init; }
}

public sealed class PayRequest
{
    /// <summary>cod or online.</summary>
    public PaymentMethod Method { get; init; }
}

public sealed class OrderListQuery : PagedRequest
{
    public OrderStatus? Status { get; init; }
    public PaymentStatus? PaymentStatus { get; init; }
    public PaymentMethod? PaymentMethod { get; init; }

    /// <summary>Seller panel tabs: comma-separated statuses, e.g. "packed,readyToShip".</summary>
    public string? Statuses { get; init; }

    /// <summary>Order number, buyer name or mobile (admin).</summary>
    public string? Search { get; init; }

    /// <summary>UTC, inclusive.</summary>
    public DateTime? From { get; init; }

    /// <summary>UTC, exclusive.</summary>
    public DateTime? To { get; init; }
}

// ---------------------------------------------------------------- Responses

public sealed class CheckoutSessionResponse
{
    public Guid SessionId { get; init; }
    public CheckoutSessionStatus Status { get; init; }
    public DateTime ExpiresAt { get; init; }
    public AddressSnapshot Address { get; init; } = new();
    public IReadOnlyList<CheckoutSellerResponse> Sellers { get; init; } = [];
    public int ItemCount { get; init; }
    public decimal MrpTotal { get; init; }
    public decimal ItemsTotal { get; init; }
    public decimal Discount { get; init; }
    public decimal Shipping { get; init; }
    public decimal ShippingDiscount { get; init; }
    public decimal Tax { get; init; }

    /// <summary>Amount payable online.</summary>
    public decimal Total { get; init; }

    public decimal CodFee { get; init; }

    /// <summary>COD fee of one seller parcel; CodFee = CodFeePerSeller x CodSellerCount (e.g. 35 x 2 sellers = 70).</summary>
    public decimal CodFeePerSeller { get; init; }

    public int CodSellerCount { get; init; }

    /// <summary>Buyers pay no delivery charge (shown as "Free Delivery").</summary>
    public bool IsFreeDelivery { get; init; }

    /// <summary>Amount payable on delivery (Total + CodFee).</summary>
    public decimal CodTotal { get; init; }

    public bool IsCodAvailable { get; init; }
    public string? CodUnavailableReason { get; init; }
    public CouponEvaluation? Coupon { get; init; }

    /// <summary>Set once the order has been placed.</summary>
    public string? OrderNumber { get; init; }

    /// <summary>Online gateway in use: razorpay or simulated.</summary>
    public string OnlineGateway { get; init; } = string.Empty;
}

public sealed class CheckoutSellerResponse
{
    public SellerRefResponse Seller { get; init; } = new();
    public IReadOnlyList<CheckoutLineResponse> Items { get; init; } = [];
    public decimal ItemsTotal { get; init; }
    public decimal Discount { get; init; }
    public decimal Shipping { get; init; }
    public decimal ShippingWaived { get; init; }

    /// <summary>COD fee of this seller's parcel (charged only for cash on delivery).</summary>
    public decimal CodFee { get; init; }
    public decimal Total { get; init; }
}

public sealed class CheckoutLineResponse
{
    public long VariantId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string ProductSlug { get; init; } = string.Empty;
    public string? VariantText { get; init; }
    public string Sku { get; init; } = string.Empty;
    public string? ImageUrl { get; init; }
    public decimal Mrp { get; init; }
    public decimal UnitPrice { get; init; }
    public int Quantity { get; init; }
    public decimal Discount { get; init; }
    public decimal LineTotal { get; init; }
    public decimal GstRate { get; init; }
    public decimal TaxAmount { get; init; }
}

/// <summary>Result of POST checkout/sessions/{id}/pay.</summary>
public sealed class PayResponse
{
    /// <summary>placed (COD, or already paid) or paymentRequired (open the gateway with <see cref="Payment"/>).</summary>
    public string Status { get; init; } = string.Empty;
    public string? OrderNumber { get; init; }
    public GatewayCheckoutResponse? Payment { get; init; }
}

/// <summary>What the browser needs to open the payment gateway.</summary>
public sealed class GatewayCheckoutResponse
{
    public Guid IntentId { get; init; }

    /// <summary>razorpay or simulated.</summary>
    public string Gateway { get; init; } = string.Empty;

    /// <summary>Razorpay key id (public). Empty for the simulated gateway.</summary>
    public string? KeyId { get; init; }

    public string GatewayOrderId { get; init; } = string.Empty;

    /// <summary>In paise.</summary>
    public long AmountPaise { get; init; }

    public decimal Amount { get; init; }
    public string Currency { get; init; } = "INR";
    public string BusinessName { get; init; } = "VIENTO";
    public string? Description { get; init; }
    public string? PrefillName { get; init; }
    public string? PrefillEmail { get; init; }
    public string? PrefillContact { get; init; }
}

public sealed class OrderListItemResponse
{
    public string OrderNumber { get; init; } = string.Empty;
    public OrderStatus Status { get; init; }
    public PaymentMethod PaymentMethod { get; init; }
    public PaymentStatus PaymentStatus { get; init; }
    public int ItemCount { get; init; }
    public int LineCount { get; init; }
    public decimal GrandTotal { get; init; }
    public DateTime PlacedAt { get; init; }
    public string? FirstItemName { get; init; }
    public string? FirstItemImageUrl { get; init; }
    public int SellerCount { get; init; }

    /// <summary>Admin only.</summary>
    public string? BuyerName { get; init; }

    /// <summary>Admin only.</summary>
    public string? BuyerMobile { get; init; }

    public string? ShipCity { get; init; }
    public string? ShipPincode { get; init; }
    public string? CouponCode { get; init; }
}

public sealed class SellerOrderListItemResponse
{
    public long SellerOrderId { get; init; }
    public string SubOrderNumber { get; init; } = string.Empty;
    public string OrderNumber { get; init; } = string.Empty;
    public OrderStatus Status { get; init; }
    public int ItemCount { get; init; }
    public int LineCount { get; init; }
    public decimal ItemsTotal { get; init; }
    public decimal Discount { get; init; }
    public decimal Shipping { get; init; }
    public decimal Total { get; init; }
    public PaymentMethod PaymentMethod { get; init; }
    public PaymentStatus PaymentStatus { get; init; }
    public DateTime PlacedAt { get; init; }
    public string? ShipCity { get; init; }
    public string? ShipPincode { get; init; }
    public string? FirstItemName { get; init; }
    public string? FirstItemImageUrl { get; init; }

    /// <summary>Placed orders: accept before this time or the order is cancelled automatically.</summary>
    public DateTime? AcceptBy { get; init; }

    public DateTime? ShippedAt { get; init; }
    public DateTime? DeliveredAt { get; init; }
    public int OpenReturns { get; init; }
}

public sealed class OrderResponse
{
    public string OrderNumber { get; init; } = string.Empty;
    public OrderStatus Status { get; init; }
    public PaymentMethod PaymentMethod { get; init; }
    public PaymentStatus PaymentStatus { get; init; }
    public DateTime PlacedAt { get; init; }
    public DateTime? PaidAt { get; init; }
    public int ItemCount { get; init; }

    /// <summary>For a seller these are the seller's part only.</summary>
    public decimal ItemsTotal { get; init; }
    public decimal Discount { get; init; }
    public decimal Shipping { get; init; }
    public decimal Tax { get; init; }
    public decimal CodFee { get; init; }
    public decimal GrandTotal { get; init; }
    public decimal Savings { get; init; }

    public string? CouponCode { get; init; }
    public string BuyerName { get; init; } = string.Empty;
    public string? BuyerMobile { get; init; }
    public string? BuyerEmail { get; init; }
    public OrderAddressResponse? ShippingAddress { get; init; }
    public IReadOnlyList<SellerOrderResponse> SellerOrders { get; init; } = [];
    public IReadOnlyList<OrderHistoryResponse> History { get; init; } = [];

    /// <summary>Earliest expected delivery (estimate).</summary>
    public DateTime EstimatedDeliveryFrom { get; init; }
    public DateTime EstimatedDeliveryTo { get; init; }

    /// <summary>Online payments (buyer and admin): the gateway payment.</summary>
    public OrderPaymentResponse? Payment { get; init; }

    public decimal RefundedTotal { get; init; }
    public DateTime? DeliveredAt { get; init; }
    public DateTime? CancelledAt { get; init; }

    /// <summary>Buyer: at least one line can still be cancelled.</summary>
    public bool CanCancel { get; init; }

    /// <summary>Buyer: at least one line can be returned now.</summary>
    public bool CanReturn { get; init; }

    public IReadOnlyList<RefundSummaryResponse> Refunds { get; init; } = [];
    public IReadOnlyList<OrderReturnSummaryResponse> Returns { get; init; } = [];
}

public sealed class OrderAddressResponse
{
    public string ContactName { get; init; } = string.Empty;
    public string ContactMobile { get; init; } = string.Empty;
    public string Line1 { get; init; } = string.Empty;
    public string? Line2 { get; init; }
    public string? Landmark { get; init; }
    public string City { get; init; } = string.Empty;
    public string State { get; init; } = string.Empty;
    public string Pincode { get; init; } = string.Empty;
}

public sealed class SellerOrderResponse
{
    public string SubOrderNumber { get; init; } = string.Empty;
    public SellerRefResponse Seller { get; init; } = new();
    public OrderStatus Status { get; init; }
    public int ItemCount { get; init; }
    public decimal ItemsTotal { get; init; }
    public decimal Discount { get; init; }

    /// <summary>Admin and seller only.</summary>
    public decimal? PlatformDiscount { get; init; }

    /// <summary>Admin and seller only.</summary>
    public decimal? SellerDiscount { get; init; }

    public decimal Shipping { get; init; }
    public decimal Tax { get; init; }
    public decimal Total { get; init; }
    public IReadOnlyList<OrderItemResponse> Items { get; init; } = [];

    public DateTime? AcceptedAt { get; init; }
    public DateTime? PackedAt { get; init; }
    public DateTime? ShippedAt { get; init; }
    public DateTime? DeliveredAt { get; init; }
    public DateTime? CancelledAt { get; init; }

    /// <summary>Seller and admin, while Placed: accept before this time or the order is cancelled automatically.</summary>
    public DateTime? AcceptBy { get; init; }

    /// <summary>Seller and admin: the packed parcel.</summary>
    public ParcelResponse? Parcel { get; init; }

    /// <summary>Seller and admin: cash the courier collects for this parcel (cash on delivery).</summary>
    public decimal? CodAmount { get; init; }


    /// <summary>COD fee of this seller's parcel (each seller's shipment has its own fee; kept by VIENTO).</summary>
    public decimal CodFee { get; init; }

    /// <summary>Courier charges of this parcel (seller and admin only; charged to the seller ledger).</summary>
    public SellerOrderShippingCostResponse? ShippingCosts { get; init; }

    public IReadOnlyList<ShipmentResponse> Shipments { get; init; } = [];
    public DocumentRefResponse? Invoice { get; init; }
    public IReadOnlyList<DocumentRefResponse> CreditNotes { get; init; } = [];

    /// <summary>
    /// Seller and admin: what can be done now: accept, pack, createShipment, cancelShipment, dispatch, outForDelivery,
    /// delivered, deliveryFailed, rto, cancel.
    /// </summary>
    public IReadOnlyList<string> AllowedActions { get; init; } = [];
}

public sealed class OrderItemResponse
{
    public long VariantId { get; init; }
    public long ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string? ProductSlug { get; init; }
    public string? VariantText { get; init; }
    public string Sku { get; init; } = string.Empty;
    public string? ImageUrl { get; init; }
    public string? HsnCode { get; init; }
    public decimal GstRate { get; init; }
    public decimal Mrp { get; init; }
    public decimal UnitPrice { get; init; }
    public int Quantity { get; init; }
    public decimal Discount { get; init; }
    public decimal TaxAmount { get; init; }
    public decimal LineTotal { get; init; }
    public int ReturnPolicyDays { get; init; }
    public OrderStatus Status { get; init; }

    /// <summary>Order line id (use it to cancel or return the line).</summary>
    public long Id { get; init; }

    public int ReturnedQty { get; init; }

    /// <summary>Buyer: the line can still be cancelled.</summary>
    public bool CanCancel { get; init; }

    /// <summary>Buyer: how many units can be returned now (0 = none).</summary>
    public int ReturnableQty { get; init; }

    /// <summary>Last day of the return window (delivered lines that allow returns).</summary>
    public DateTime? ReturnBy { get; init; }

    public CancellationInfoResponse? Cancellation { get; init; }
}

public sealed class OrderHistoryResponse
{
    public string? SubOrderNumber { get; init; }
    public OrderStatus? FromStatus { get; init; }
    public OrderStatus Status { get; init; }
    public string? Note { get; init; }
    public DateTime At { get; init; }
}

public sealed class OrderPaymentResponse
{
    public string Gateway { get; init; } = string.Empty;
    public string? GatewayOrderId { get; init; }
    public string? GatewayPaymentId { get; init; }
    public string? Method { get; init; }
    public string Status { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public DateTime? PaidAt { get; init; }
}

/// <summary>GET pincodes/{pin}/serviceability.</summary>
public sealed class ServiceabilityResponse
{
    public string Pincode { get; init; } = string.Empty;
    public bool IsServiceable { get; init; }
    public bool IsCodAvailable { get; init; }
    public bool IsKnownPincode { get; init; }
    public string? City { get; init; }
    public string? State { get; init; }
    public string? Message { get; init; }
    public int DeliveryDaysMin { get; init; }
    public int DeliveryDaysMax { get; init; }
}

/// <summary>
/// What VIENTO pays the courier for one seller's parcel, all charged to that seller: forward (100%), RTO (100%, when
/// not delivered) and the seller's share of return pickups. The buyer's share of return pickups is taken off their refund.
/// </summary>
public sealed class SellerOrderShippingCostResponse
{
    public decimal? EstimatedForward { get; init; }
    public decimal? ActualForward { get; init; }
    public decimal? Rto { get; init; }
    public decimal ReverseTotal { get; init; }
    public decimal BuyerReturnShare { get; init; }
    public decimal SellerReturnShare { get; init; }
    public string? CourierName { get; init; }

    /// <summary>Forward (actual, else estimate) + RTO + seller return share.</summary>
    public decimal ChargedToSeller { get; init; }
}
