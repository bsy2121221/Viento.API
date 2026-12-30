using System.ComponentModel.DataAnnotations;
using Viento.Models.Ordering;

namespace Viento.Models.Fulfilment;

// ---------------------------------------------------------------- Enums (values match the SQL CHECK constraints)

/// <summary>shipping.Shipments.Status.</summary>
public enum ShipmentStatus : byte
{
    Created = 1,
    PickupScheduled = 2,
    InTransit = 3,
    OutForDelivery = 4,
    Delivered = 5,
    DeliveryFailed = 6,
    RtoInitiated = 7,
    RtoDelivered = 8,
    Cancelled = 9,
}

/// <summary>shipping.Shipments.Direction.</summary>
public enum ShipmentDirection : byte
{
    Forward = 1,
    ReturnPickup = 2,
    Replacement = 3,
}

/// <summary>shipping.Shipments.Mode.</summary>
public enum ShipmentMode : byte
{
    /// <summary>Booked through the shipping provider (Shiprocket, or the simulated provider in development).</summary>
    Aggregator = 1,

    /// <summary>The seller books the courier and enters the AWB.</summary>
    SelfShip = 2,
}

/// <summary>shipping.ShipmentTrackingEvents.Source.</summary>
public enum TrackingSource : byte
{
    Webhook = 1,
    Poll = 2,
    Seller = 3,
    Admin = 4,
    System = 5,
}

/// <summary>ordering.ReturnRequests.Type.</summary>
public enum ReturnType : byte
{
    Return = 1,
    Exchange = 2,
}

/// <summary>ordering.ReturnRequests.Status.</summary>
public enum ReturnStatus : byte
{
    Requested = 1,
    Approved = 2,
    Rejected = 3,
    PickupScheduled = 4,
    PickedUp = 5,
    Received = 6,
    Refunded = 7,
    Cancelled = 8,
    ReplacementShipped = 9,
    Completed = 10,
}

/// <summary>payments.Refunds.Method and ordering.ReturnRequests.RefundMethod.</summary>
public enum RefundMethod : byte
{
    /// <summary>Back to the original online payment, through the gateway.</summary>
    Source = 1,

    /// <summary>Cash on delivery orders: the admin transfers the money to the buyer's bank account.</summary>
    BankTransfer = 2,
}

/// <summary>payments.Refunds.Status.</summary>
public enum RefundStatus : byte
{
    Pending = 1,
    Processing = 2,
    Completed = 3,
    Failed = 4,
    Cancelled = 5,
}

/// <summary>ordering.Cancellations.RequestedBy.</summary>
public enum CancelledBy : byte
{
    Customer = 1,
    Seller = 2,
    Admin = 3,
    System = 4,
}

/// <summary>Who performs a fulfilment action: the seller (their own orders) or an admin (any order).</summary>
public sealed record FulfilmentActor(long UserId, long? SellerId)
{
    public bool IsAdmin => SellerId is null;
}

// ---------------------------------------------------------------- Records (stored procedure results)

/// <summary>ordering.usp_SellerOrder_Get result 1.</summary>
public sealed class SellerOrderDetailRecord
{
    public long Id { get; init; }
    public long OrderId { get; init; }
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
    public string OrderNumber { get; init; } = string.Empty;
    public long UserId { get; init; }
    public OrderStatus OrderStatus { get; init; }
    public PaymentMethod PaymentMethod { get; init; }
    public PaymentStatus PaymentStatus { get; init; }
    public decimal OrderGrandTotal { get; init; }
    public string BuyerName { get; init; } = string.Empty;
    public string BuyerMobile { get; init; } = string.Empty;
    public string? BuyerEmail { get; init; }
    public DateTime PlacedAt { get; init; }
    public decimal CodFeeShare { get; init; }

    /// <summary>This parcel's own COD fee (per-seller rule).</summary>
    public decimal CodFeeAmount { get; init; }

    public decimal? EstimatedForwardShippingCost { get; init; }
    public decimal? ActualForwardShippingCost { get; init; }
    public decimal? RtoShippingCost { get; init; }
    public decimal ReverseShippingCost { get; init; }
    public decimal CustomerReturnShippingDeduction { get; init; }
    public decimal SellerReturnShippingDeduction { get; init; }
    public string? ShippingCourierName { get; init; }
}

public sealed class DocumentRefRecord
{
    public long Id { get; init; }
    public long SellerOrderId { get; init; }
    public string Number { get; init; } = string.Empty;
    public DateTime IssuedAt { get; init; }
    public decimal Total { get; init; }
    public string? RefType { get; init; }
    public string? FileKey { get; init; }
    public string? InvoiceNumber { get; init; }
}

public sealed record SellerOrderData(
    SellerOrderDetailRecord SellerOrder,
    IReadOnlyList<OrderItemRecord> Items,
    OrderAddressRecord? Address,
    DocumentRefRecord? Invoice);

/// <summary>ordering.usp_SellerOrder_SetStatus / usp_Return_SetStatus result.</summary>
public sealed class StatusChangeResult
{
    public long? SellerOrderId { get; init; }
    public long? ReturnId { get; init; }
    public long? OrderId { get; init; }
    public byte FromStatus { get; init; }
    public byte ToStatus { get; init; }
    public bool Changed { get; init; }
}

/// <summary>ordering.usp_Order_Cancel result 1.</summary>
public sealed class CancelSummaryRecord
{
    public Guid RequestId { get; init; }
    public long OrderId { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public long UserId { get; init; }
    public PaymentMethod PaymentMethod { get; init; }
    public PaymentStatus PaymentStatus { get; init; }
    public OrderStatus OrderStatus { get; init; }
    public decimal RefundableAmount { get; init; }
}

public sealed class CancelledLineRecord
{
    public long OrderItemId { get; init; }
    public long SellerOrderId { get; init; }
    public long VariantId { get; init; }
    public int Qty { get; init; }
    public decimal LineTotal { get; init; }
    public string ProductName { get; init; } = string.Empty;
}

public sealed class ClosedSellerOrderRecord
{
    public long SellerOrderId { get; init; }
    public long SellerId { get; init; }
    public string SubOrderNumber { get; init; } = string.Empty;
    public OrderStatus FromStatus { get; init; }
    public decimal ShippingFee { get; init; }
}

public sealed record CancelResult(CancelSummaryRecord Summary, IReadOnlyList<CancelledLineRecord> Lines, IReadOnlyList<ClosedSellerOrderRecord> ClosedSellerOrders);

public sealed record CancelWrite(
    long OrderId,
    long? SellerOrderId,
    IReadOnlyList<long> OrderItemIds,
    long? UserId,
    string AllowedStatuses,
    Guid RequestId,
    CancelledBy RequestedBy,
    string ReasonCode,
    string? Reason,
    long ByUserId);

public sealed record ReturnLineWrite(long OrderItemId, int Qty, long? ExchangeVariantId, string? ExchangeVariantText);

public sealed record ReturnImageWrite(string FileKey, string ContentType, int SortOrder);

public sealed record ReturnWrite(
    long SellerOrderId,
    long UserId,
    ReturnType Type,
    string ReasonCode,
    string? Comment,
    RefundMethod? RefundMethod,
    string? BankHolderName,
    string? BankAccountEncrypted,
    string? BankAccountLast4,
    string? BankIfsc,
    IReadOnlyList<ReturnLineWrite> Items,
    IReadOnlyList<ReturnImageWrite> Images);

public sealed class ReturnCreatedRecord
{
    public long ReturnId { get; init; }
    public string ReturnNumber { get; init; } = string.Empty;
    public decimal RefundAmount { get; init; }

    /// <summary>Return pickup charge (null = not quoted: self-arranged pickup).</summary>
    public decimal? ReverseShippingCost { get; init; }

    /// <summary>Buyer's share of the pickup charge, taken off the refund.</summary>
    public decimal CustomerReturnShippingDeduction { get; init; }

    /// <summary>Seller's share of the pickup charge, charged to the seller ledger.</summary>
    public decimal SellerReturnShippingDeduction { get; init; }
}

/// <summary>ordering.usp_Return_Get result 1.</summary>
public sealed class ReturnRecord
{
    public long Id { get; init; }
    public string ReturnNumber { get; init; } = string.Empty;
    public long OrderId { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public long SellerOrderId { get; init; }
    public string SubOrderNumber { get; init; } = string.Empty;
    public long SellerId { get; init; }
    public string? SellerName { get; init; }
    public long UserId { get; init; }
    public string BuyerName { get; init; } = string.Empty;
    public string BuyerMobile { get; init; } = string.Empty;
    public string? BuyerEmail { get; init; }
    public PaymentMethod PaymentMethod { get; init; }
    public ReturnType Type { get; init; }
    public string ReasonCode { get; init; } = string.Empty;
    public string? Comment { get; init; }
    public ReturnStatus Status { get; init; }
    public RefundMethod? RefundMethod { get; init; }
    public decimal RefundAmount { get; init; }

    /// <summary>Return pickup charge (null = not quoted: self-arranged pickup).</summary>
    public decimal? ReverseShippingCost { get; init; }

    /// <summary>Buyer's share of the pickup charge, taken off the refund.</summary>
    public decimal CustomerReturnShippingDeduction { get; init; }

    /// <summary>Seller's share of the pickup charge, charged to the seller ledger.</summary>
    public decimal SellerReturnShippingDeduction { get; init; }
    public string? SellerNote { get; init; }
    public string? BankHolderName { get; init; }
    public string? BankAccountEncrypted { get; init; }
    public string? BankAccountLast4 { get; init; }
    public string? BankIfsc { get; init; }
    public string ContactName { get; init; } = string.Empty;
    public string ContactMobile { get; init; } = string.Empty;
    public string Line1 { get; init; } = string.Empty;
    public string? Line2 { get; init; }
    public string? Landmark { get; init; }
    public string City { get; init; } = string.Empty;
    public string StateName { get; init; } = string.Empty;
    public string StateCode { get; init; } = string.Empty;
    public string Pincode { get; init; } = string.Empty;
    public DateTime RequestedAt { get; init; }
    public DateTime? ApprovedAt { get; init; }
    public DateTime? PickedUpAt { get; init; }
    public DateTime? ReceivedAt { get; init; }
    public DateTime? ClosedAt { get; init; }
    public DateTime? DeliveredAt { get; init; }
}

public sealed class ReturnItemRecord
{
    public long Id { get; init; }
    public long OrderItemId { get; init; }
    public int Qty { get; init; }
    public decimal RefundAmount { get; init; }
    public long? ExchangeVariantId { get; init; }
    public string? ExchangeVariantText { get; init; }
    public long VariantId { get; init; }
    public long ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string? ProductSlug { get; init; }
    public string? VariantText { get; init; }
    public string Sku { get; init; } = string.Empty;
    public string? ImageUrl { get; init; }
    public decimal UnitPrice { get; init; }
    public int LineQty { get; init; }
    public decimal LineTotal { get; init; }
    public string? HsnCode { get; init; }
    public decimal GstRate { get; init; }
}

public sealed class ReturnImageRecord
{
    public long Id { get; init; }
    public string FileKey { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public int SortOrder { get; init; }
}

public sealed record ReturnData(ReturnRecord Return, IReadOnlyList<ReturnItemRecord> Items, IReadOnlyList<ReturnImageRecord> Images);

/// <summary>ordering.usp_Return_List row.</summary>
public sealed class ReturnListRecord
{
    public long Id { get; init; }
    public string ReturnNumber { get; init; } = string.Empty;
    public string OrderNumber { get; init; } = string.Empty;
    public string SubOrderNumber { get; init; } = string.Empty;
    public long SellerId { get; init; }
    public string? SellerName { get; init; }
    public string BuyerName { get; init; } = string.Empty;
    public string BuyerMobile { get; init; } = string.Empty;
    public PaymentMethod PaymentMethod { get; init; }
    public ReturnType Type { get; init; }
    public string ReasonCode { get; init; } = string.Empty;
    public ReturnStatus Status { get; init; }
    public RefundMethod? RefundMethod { get; init; }
    public decimal RefundAmount { get; init; }

    public decimal CustomerReturnShippingDeduction { get; init; }
    public DateTime RequestedAt { get; init; }
    public DateTime? ClosedAt { get; init; }
    public string? City { get; init; }
    public string? Pincode { get; init; }
    public int ItemCount { get; init; }
    public string? FirstItemName { get; init; }
    public string? FirstItemImageUrl { get; init; }
}

/// <summary>ordering.usp_Order_Get result 8.</summary>
public sealed class OrderReturnRecord
{
    public long Id { get; init; }
    public string ReturnNumber { get; init; } = string.Empty;
    public long SellerOrderId { get; init; }
    public ReturnType Type { get; init; }
    public ReturnStatus Status { get; init; }
    public RefundMethod? RefundMethod { get; init; }
    public decimal RefundAmount { get; init; }
    public DateTime RequestedAt { get; init; }
}

/// <summary>ordering.usp_Order_Get result 9.</summary>
public sealed class OrderCancellationRecord
{
    public long OrderItemId { get; init; }
    public long SellerOrderId { get; init; }
    public CancelledBy RequestedBy { get; init; }
    public string ReasonCode { get; init; } = string.Empty;
    public string? Reason { get; init; }
    public decimal Amount { get; init; }
    public DateTime At { get; init; }
}

public sealed class AwaitingAcceptanceRecord
{
    public long SellerOrderId { get; init; }
    public long OrderId { get; init; }
    public string SubOrderNumber { get; init; } = string.Empty;
    public long SellerId { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>ordering.usp_Document_Get.</summary>
public sealed class DocumentRecord
{
    public long Id { get; init; }
    public string DocType { get; init; } = string.Empty;
    public string Number { get; init; } = string.Empty;
    public string? InvoiceNumber { get; init; }
    public DateTime IssuedAt { get; init; }
    public long SellerOrderId { get; init; }
    public long OrderId { get; init; }
    public long SellerId { get; init; }
    public long UserId { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public string SubOrderNumber { get; init; } = string.Empty;
    public bool IsInterState { get; init; }
    public decimal TaxableValue { get; init; }
    public decimal Cgst { get; init; }
    public decimal Sgst { get; init; }
    public decimal Igst { get; init; }
    public decimal Total { get; init; }
    public string Data { get; init; } = "{}";
    public string? FileKey { get; init; }
    public string? RefType { get; init; }
}

public sealed class DocumentCreatedRecord
{
    public long Id { get; init; }
    public string Number { get; init; } = string.Empty;
    public DateTime IssuedAt { get; init; }
    public bool IsNew { get; init; }
}

public sealed record DocumentWrite(
    DateTime IssuedAt,
    bool IsInterState,
    decimal TaxableValue,
    decimal Cgst,
    decimal Sgst,
    decimal Igst,
    decimal Total,
    string DataJson);

/// <summary>shipping.usp_Shipment_Get / _ListByOrder row.</summary>
public sealed class ShipmentRecord
{
    public long Id { get; init; }
    public long OrderId { get; init; }
    public long SellerOrderId { get; init; }
    public long SellerId { get; init; }
    public long? ReturnRequestId { get; init; }
    public ShipmentDirection Direction { get; init; }
    public ShipmentMode Mode { get; init; }
    public string Provider { get; init; } = string.Empty;
    public string? ProviderOrderId { get; init; }
    public string? ProviderShipmentId { get; init; }
    public int? CourierId { get; init; }
    public string? CourierName { get; init; }
    public string? Awb { get; init; }
    public string? TrackingUrl { get; init; }
    public string? LabelFileKey { get; init; }
    public string? LabelUrl { get; init; }
    public ShipmentStatus Status { get; init; }
    public bool IsCod { get; init; }
    public decimal CodAmount { get; init; }
    public decimal DeclaredValue { get; init; }
    public int WeightGrams { get; init; }
    public decimal LengthCm { get; init; }
    public decimal BreadthCm { get; init; }
    public decimal HeightCm { get; init; }
    public string FromName { get; init; } = string.Empty;
    public string FromMobile { get; init; } = string.Empty;
    public string FromAddress { get; init; } = string.Empty;
    public string FromCity { get; init; } = string.Empty;
    public string FromState { get; init; } = string.Empty;
    public string FromPincode { get; init; } = string.Empty;
    public string ToName { get; init; } = string.Empty;
    public string ToMobile { get; init; } = string.Empty;
    public string ToAddress { get; init; } = string.Empty;
    public string ToCity { get; init; } = string.Empty;
    public string ToState { get; init; } = string.Empty;
    public string ToPincode { get; init; } = string.Empty;
    public DateTime? PickupScheduledAt { get; init; }
    public DateTime? PickedUpAt { get; init; }
    public DateTime? DeliveredAt { get; init; }
    public DateTime? CancelledAt { get; init; }
    public DateTime? LastEventAt { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed class ShipmentItemRecord
{
    public long OrderItemId { get; init; }
    public int Qty { get; init; }
}

public sealed record ShipmentData(ShipmentRecord Shipment, IReadOnlyList<ShipmentItemRecord> Items);

public sealed class TrackingEventRecord
{
    public long ShipmentId { get; init; }
    public ShipmentStatus? Status { get; init; }
    public string? ProviderStatus { get; init; }
    public string? Location { get; init; }
    public string? Description { get; init; }
    public DateTime EventAt { get; init; }
    public TrackingSource Source { get; init; }
}

public sealed record ShipmentList(IReadOnlyList<ShipmentRecord> Shipments, IReadOnlyList<TrackingEventRecord> Events);

/// <summary>shipping.usp_Shipment_AddEvent result.</summary>
public sealed class TrackingAppliedRecord
{
    public bool IsNew { get; init; }
    public ShipmentStatus FromStatus { get; init; }
    public ShipmentStatus ToStatus { get; init; }
    public long ShipmentId { get; init; }
    public long OrderId { get; init; }
    public long SellerOrderId { get; init; }
    public long? ReturnRequestId { get; init; }
    public ShipmentDirection Direction { get; init; }
    public ShipmentMode Mode { get; init; }
}

public sealed class ShipmentToPollRecord
{
    public long Id { get; init; }
    public string Provider { get; init; } = string.Empty;
    public string Awb { get; init; } = string.Empty;
    public ShipmentStatus Status { get; init; }
    public long SellerOrderId { get; init; }
    public ShipmentDirection Direction { get; init; }
}

/// <summary>Values for shipping.usp_Shipment_Create.</summary>
public sealed record ShipmentWrite
{
    public long OrderId { get; init; }
    public long SellerOrderId { get; init; }
    public long SellerId { get; init; }
    public long? ReturnRequestId { get; init; }
    public ShipmentDirection Direction { get; init; }
    public ShipmentMode Mode { get; init; }
    public string Provider { get; init; } = string.Empty;
    public string? ProviderOrderId { get; init; }
    public string? ProviderShipmentId { get; init; }
    public int? CourierId { get; init; }
    public string? CourierName { get; init; }
    public string? Awb { get; init; }
    public string? TrackingUrl { get; init; }
    public string? LabelUrl { get; init; }
    public ShipmentStatus Status { get; init; } = ShipmentStatus.Created;
    public bool IsCod { get; init; }
    public decimal CodAmount { get; init; }
    public decimal DeclaredValue { get; init; }
    public int WeightGrams { get; init; }
    public decimal LengthCm { get; init; }
    public decimal BreadthCm { get; init; }
    public decimal HeightCm { get; init; }
    public ParcelAddress From { get; init; } = new();
    public ParcelAddress To { get; init; } = new();
    public DateTime? PickupScheduledAt { get; init; }
    public IReadOnlyList<(long OrderItemId, int Qty)> Items { get; init; } = [];
}

/// <summary>A pickup or delivery address on a parcel.</summary>
public sealed record ParcelAddress
{
    public string Name { get; init; } = string.Empty;
    public string Mobile { get; init; } = string.Empty;
    public string Address { get; init; } = string.Empty;
    public string City { get; init; } = string.Empty;
    public string State { get; init; } = string.Empty;
    public string Pincode { get; init; } = string.Empty;
    public string? Email { get; init; }
}

public sealed class CourierRecord
{
    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? TrackingUrlTemplate { get; init; }
}

/// <summary>payments.usp_Refund_Get / _List row.</summary>
public sealed class RefundRecord
{
    public long Id { get; init; }
    public string RefundNumber { get; init; } = string.Empty;
    public string? IdempotencyKey { get; init; }
    public long? OrderId { get; init; }
    public string? OrderNumber { get; init; }
    public long UserId { get; init; }
    public long? PaymentIntentId { get; init; }
    public string? Gateway { get; init; }
    public string? GatewayPaymentId { get; init; }
    public RefundMethod Method { get; init; }
    public decimal Amount { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string RefType { get; init; } = string.Empty;
    public long? RefId { get; init; }
    public RefundStatus Status { get; init; }
    public string? GatewayRefundId { get; init; }
    public string? BankHolderName { get; init; }
    public string? BankAccountEncrypted { get; init; }
    public string? BankAccountLast4 { get; init; }
    public string? BankIfsc { get; init; }
    public string? UtrNumber { get; init; }
    public int Attempts { get; init; }
    public string? LastError { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? ProcessedAt { get; init; }
    public DateTime? CompletedAt { get; init; }
}

public sealed record RefundWrite
{
    public string IdempotencyKey { get; init; } = string.Empty;
    public long? OrderId { get; init; }
    public string? OrderNumber { get; init; }
    public long UserId { get; init; }
    public long? PaymentIntentId { get; init; }
    public string? Gateway { get; init; }
    public string? GatewayPaymentId { get; init; }
    public RefundMethod Method { get; init; }
    public decimal Amount { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string RefType { get; init; } = string.Empty;
    public long? RefId { get; init; }
    public string? BankHolderName { get; init; }
    public string? BankAccountEncrypted { get; init; }
    public string? BankAccountLast4 { get; init; }
    public string? BankIfsc { get; init; }
    public long? CreatedBy { get; init; }


    /// <summary>Return refunds: the return pickup charge and the buyer's share already taken off Amount.</summary>
    public decimal ReverseShippingCost { get; init; }
    public decimal CustomerReturnShippingDeduction { get; init; }
}

public sealed class RefundCreatedRecord
{
    public long Id { get; init; }
    public bool IsNew { get; init; }
}

public sealed class RefundStatusResult
{
    public long Id { get; init; }
    public RefundStatus FromStatus { get; init; }
    public RefundStatus ToStatus { get; init; }
    public bool BecameCompleted { get; init; }
}

public sealed class PaidNotPlacedRecord
{
    public long Id { get; init; }
    public Guid IntentId { get; init; }
    public long UserId { get; init; }
    public string Gateway { get; init; } = string.Empty;
    public string? GatewayOrderId { get; init; }
    public decimal Amount { get; init; }
    public string? LastError { get; init; }
    public DateTime CreatedAt { get; init; }
    public string? GatewayPaymentId { get; init; }
    public string? PaymentMethodName { get; init; }
    public long? RefundId { get; init; }
    public string? RefundNumber { get; init; }
    public RefundStatus? RefundStatus { get; init; }
}

/// <summary>sellers.usp_Seller_GetShippingProfile result 1.</summary>
public sealed class SellerShippingProfileRecord
{
    public long SellerId { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? StoreName { get; init; }
    public string? Slug { get; init; }
    public string? SupportEmail { get; init; }
    public string? SupportPhone { get; init; }
    public bool IsOfficialStore { get; init; }
    public string OwnerMobileE164 { get; init; } = string.Empty;
    public string? LegalName { get; init; }
    public string? Gstin { get; init; }
    public string? Pan { get; init; }
    public string? EnrolmentId { get; init; }
}

public sealed class SellerProfileAddressRecord
{
    public byte Type { get; init; }
    public string ContactName { get; init; } = string.Empty;
    public string ContactMobile { get; init; } = string.Empty;
    public string Line1 { get; init; } = string.Empty;
    public string? Line2 { get; init; }
    public string? Landmark { get; init; }
    public string City { get; init; } = string.Empty;
    public string Pincode { get; init; } = string.Empty;
    public string StateName { get; init; } = string.Empty;
    public string StateCode { get; init; } = string.Empty;
    public string? GstStateCode { get; init; }
}

public sealed record SellerShippingProfile(SellerShippingProfileRecord Seller, IReadOnlyList<SellerProfileAddressRecord> Addresses)
{
    public SellerProfileAddressRecord? Registered => Addresses.FirstOrDefault(a => a.Type == 1);
    public SellerProfileAddressRecord? Pickup => Addresses.FirstOrDefault(a => a.Type == 2) ?? Registered;
    public SellerProfileAddressRecord? ReturnTo => Addresses.FirstOrDefault(a => a.Type == 3) ?? Pickup;
}

// ---------------------------------------------------------------- Requests

/// <summary>Buyer or admin cancellation.</summary>
public sealed class CancelOrderRequest
{
    /// <summary>Lines to cancel (OrderItem ids from the order). Empty = every line that can still be cancelled.</summary>
    public IReadOnlyList<long>? ItemIds { get; init; }

    /// <summary>changedMind, orderedByMistake, betterPrice, deliveryTooLate, other (buyer); outOfStock, other (seller).</summary>
    [Required, StringLength(30)]
    public string ReasonCode { get; init; } = string.Empty;

    [StringLength(500)]
    public string? Reason { get; init; }
}

public sealed class SellerCancelRequest
{
    /// <summary>outOfStock, cannotShip, pricingError, other.</summary>
    [Required, StringLength(30)]
    public string ReasonCode { get; init; } = string.Empty;

    [StringLength(500)]
    public string? Reason { get; init; }
}

public sealed class PackRequest
{
    [Range(1, 50000)]
    public int WeightGrams { get; init; }

    [Range(0.5, 300)]
    public decimal LengthCm { get; init; }

    [Range(0.5, 300)]
    public decimal BreadthCm { get; init; }

    [Range(0.5, 300)]
    public decimal HeightCm { get; init; }
}

public sealed class CreateShipmentRequest
{
    /// <summary>aggregator (book through the shipping provider) or selfShip (enter your own courier and AWB).</summary>
    public ShipmentMode Mode { get; init; } = ShipmentMode.Aggregator;

    /// <summary>Self-ship: courier from GET seller/couriers.</summary>
    public int? CourierId { get; init; }

    /// <summary>Self-ship: courier name when the courier is "Other".</summary>
    [StringLength(100)]
    public string? CourierName { get; init; }

    [StringLength(40)]
    public string? Awb { get; init; }

    [StringLength(500), Url]
    public string? TrackingUrl { get; init; }

    /// <summary>Self-ship: the parcel has already been handed to the courier (moves the order to Shipped).</summary>
    public bool DispatchNow { get; init; }
}

public sealed class DeliveryUpdateRequest
{
    /// <summary>outForDelivery, delivered, deliveryFailed, rtoInitiated or rtoDelivered (self-shipped parcels; admins: any).</summary>
    public ShipmentStatus Status { get; init; }

    [StringLength(150)]
    public string? Location { get; init; }

    [StringLength(300)]
    public string? Note { get; init; }
}

public sealed class CreateReturnRequestBody
{
    /// <summary>The seller part of the order the items belong to (VN2612010001-1).</summary>
    [Required, StringLength(20)]
    public string SubOrderNumber { get; init; } = string.Empty;

    public ReturnType Type { get; init; } = ReturnType.Return;

    /// <summary>damaged, defective, wrongItem, notAsDescribed, sizeIssue, qualityIssue, changedMind, other.</summary>
    [Required, StringLength(30)]
    public string ReasonCode { get; init; } = string.Empty;

    [StringLength(1000)]
    public string? Comment { get; init; }

    [MinLength(1)]
    public IReadOnlyList<ReturnLineRequest> Items { get; init; } = [];

    /// <summary>Keys returned by POST me/returns/images (up to 5).</summary>
    public IReadOnlyList<string>? ImageKeys { get; init; }

    /// <summary>Cash on delivery orders: where the refund is paid.</summary>
    public RefundBankRequest? Bank { get; init; }
}

public sealed class ReturnLineRequest
{
    [Range(1, long.MaxValue)]
    public long OrderItemId { get; init; }

    [Range(1, 1000)]
    public int Quantity { get; init; } = 1;

    /// <summary>Exchange: the replacement variant (another size or colour of the same product, same price). Default: the same variant.</summary>
    public long? ExchangeVariantId { get; init; }
}

public sealed class RefundBankRequest
{
    [Required, StringLength(150, MinimumLength = 2)]
    public string HolderName { get; init; } = string.Empty;

    [Required, StringLength(18, MinimumLength = 9)]
    public string AccountNumber { get; init; } = string.Empty;

    [Required, StringLength(11, MinimumLength = 11)]
    public string Ifsc { get; init; } = string.Empty;
}

public sealed class ReturnDecisionRequest
{
    [StringLength(500)]
    public string? Note { get; init; }
}

public sealed class ShipReplacementRequest
{
    /// <summary>aggregator (book through the shipping provider) or selfShip.</summary>
    public ShipmentMode Mode { get; init; } = ShipmentMode.Aggregator;

    public int? CourierId { get; init; }

    [StringLength(100)]
    public string? CourierName { get; init; }

    [StringLength(40)]
    public string? Awb { get; init; }

    [StringLength(500), Url]
    public string? TrackingUrl { get; init; }
}

public sealed class MarkRefundPaidRequest
{
    /// <summary>UTR / reference of the bank transfer.</summary>
    [Required, StringLength(40, MinimumLength = 6)]
    public string UtrNumber { get; init; } = string.Empty;
}

public sealed class ReturnListQuery : Common.PagedRequest
{
    /// <summary>Comma-separated statuses, e.g. "requested" or "approved,pickupScheduled,pickedUp".</summary>
    public string? Statuses { get; init; }

    public string? Search { get; init; }
}

public sealed class RefundListQuery : Common.PagedRequest
{
    public RefundStatus? Status { get; init; }
    public RefundMethod? Method { get; init; }

    /// <summary>Refund number, order number or UTR.</summary>
    public string? Search { get; init; }
}

/// <summary>Development: a tracking scan for a simulated parcel.</summary>
public sealed class SimulatedTrackingRequest
{
    /// <summary>pickupScheduled, inTransit, outForDelivery, delivered, deliveryFailed, rtoInitiated, rtoDelivered.</summary>
    public ShipmentStatus Status { get; init; }

    [StringLength(150)]
    public string? Location { get; init; }

    /// <summary>Send the same id twice to see the replay being ignored.</summary>
    [StringLength(60)]
    public string? EventId { get; init; }
}

// ---------------------------------------------------------------- Responses

public sealed class ShipmentResponse
{
    public long Id { get; init; }
    public ShipmentDirection Direction { get; init; }
    public ShipmentMode Mode { get; init; }
    public string Provider { get; init; } = string.Empty;
    public string? CourierName { get; init; }
    public string? Awb { get; init; }
    public string? TrackingUrl { get; init; }
    public ShipmentStatus Status { get; init; }
    public bool HasLabel { get; init; }

    /// <summary>Seller and admin: cash the courier collects.</summary>
    public decimal? CodAmount { get; init; }

    public int? WeightGrams { get; init; }
    public DateTime? PickupScheduledAt { get; init; }
    public DateTime? PickedUpAt { get; init; }
    public DateTime? DeliveredAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public IReadOnlyList<TrackingEventResponse> Events { get; init; } = [];
}

public sealed class TrackingEventResponse
{
    public ShipmentStatus? Status { get; init; }
    public string? Description { get; init; }
    public string? Location { get; init; }
    public DateTime At { get; init; }
}

public sealed class DocumentRefResponse
{
    public long Id { get; init; }

    /// <summary>invoice or creditNote.</summary>
    public string Kind { get; init; } = string.Empty;

    public string Number { get; init; } = string.Empty;
    public DateTime IssuedAt { get; init; }
    public decimal Total { get; init; }

    /// <summary>Path under /api/v1 to download the PDF (for the viewer: buyer, seller or admin).</summary>
    public string DownloadPath { get; init; } = string.Empty;
}

public sealed class RefundSummaryResponse
{
    public string RefundNumber { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public RefundMethod Method { get; init; }
    public RefundStatus Status { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string? UtrNumber { get; init; }
    public string? BankAccountLast4 { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? CompletedAt { get; init; }
}

public sealed class OrderReturnSummaryResponse
{
    public string ReturnNumber { get; init; } = string.Empty;
    public string SubOrderNumber { get; init; } = string.Empty;
    public ReturnType Type { get; init; }
    public ReturnStatus Status { get; init; }
    public decimal RefundAmount { get; init; }
    public DateTime RequestedAt { get; init; }
}

public sealed class CancellationInfoResponse
{
    public CancelledBy By { get; init; }
    public string ReasonCode { get; init; } = string.Empty;
    public string? Reason { get; init; }
    public DateTime At { get; init; }
}

public sealed class ParcelResponse
{
    public int WeightGrams { get; init; }
    public decimal LengthCm { get; init; }
    public decimal BreadthCm { get; init; }
    public decimal HeightCm { get; init; }
}

/// <summary>Result of a buyer, seller or admin cancellation.</summary>
public sealed class CancelResponse
{
    public string OrderNumber { get; init; } = string.Empty;
    public OrderStatus OrderStatus { get; init; }
    public int CancelledItems { get; init; }

    /// <summary>Amount being refunded to the original payment (0 for cash on delivery).</summary>
    public decimal RefundAmount { get; init; }

    public string? RefundNumber { get; init; }
}

public sealed class ReturnListItemResponse
{
    public string ReturnNumber { get; init; } = string.Empty;
    public string OrderNumber { get; init; } = string.Empty;
    public string SubOrderNumber { get; init; } = string.Empty;
    public string? SellerName { get; init; }
    public string? BuyerName { get; init; }
    public ReturnType Type { get; init; }
    public string ReasonCode { get; init; } = string.Empty;
    public ReturnStatus Status { get; init; }
    public RefundMethod? RefundMethod { get; init; }
    public decimal RefundAmount { get; init; }


    /// <summary>Buyer's share of the return pickup charge, taken off the refund (e.g. 50% of 80 = 40).</summary>
    public decimal ReturnShippingDeduction { get; init; }

    /// <summary>What the buyer gets back: RefundAmount - ReturnShippingDeduction.</summary>
    public decimal NetRefundAmount { get; init; }
    public DateTime RequestedAt { get; init; }
    public DateTime? ClosedAt { get; init; }
    public int ItemCount { get; init; }
    public string? FirstItemName { get; init; }
    public string? FirstItemImageUrl { get; init; }
    public string? City { get; init; }
    public string? Pincode { get; init; }
}

public sealed class ReturnResponse
{
    public string ReturnNumber { get; init; } = string.Empty;
    public string OrderNumber { get; init; } = string.Empty;
    public string SubOrderNumber { get; init; } = string.Empty;
    public string? SellerName { get; init; }
    public string? BuyerName { get; init; }
    public string? BuyerMobile { get; init; }
    public PaymentMethod PaymentMethod { get; init; }
    public ReturnType Type { get; init; }
    public string ReasonCode { get; init; } = string.Empty;
    public string? Comment { get; init; }
    public ReturnStatus Status { get; init; }
    public RefundMethod? RefundMethod { get; init; }
    public decimal RefundAmount { get; init; }


    /// <summary>Buyer's share of the return pickup charge, taken off the refund (e.g. 50% of 80 = 40).</summary>
    public decimal ReturnShippingDeduction { get; init; }

    /// <summary>What the buyer gets back: RefundAmount - ReturnShippingDeduction.</summary>
    public decimal NetRefundAmount { get; init; }

    /// <summary>Return pickup charge (null until quoted: the seller may arrange the pickup).</summary>
    public decimal? ReverseShippingCost { get; init; }

    /// <summary>Seller's share of the pickup charge (seller and admin views only).</summary>
    public decimal? SellerReturnShippingDeduction { get; init; }

    public decimal CustomerReturnShippingSharePercent { get; init; }
    public decimal SellerReturnShippingSharePercent { get; init; }
    public string? SellerNote { get; init; }
    public string? BankAccountLast4 { get; init; }
    public string? BankIfsc { get; init; }
    public OrderAddressResponse PickupAddress { get; init; } = new();
    public DateTime RequestedAt { get; init; }
    public DateTime? ApprovedAt { get; init; }
    public DateTime? PickedUpAt { get; init; }
    public DateTime? ReceivedAt { get; init; }
    public DateTime? ClosedAt { get; init; }
    public IReadOnlyList<ReturnItemResponse> Items { get; init; } = [];
    public IReadOnlyList<ReturnImageResponse> Images { get; init; } = [];
    public IReadOnlyList<ShipmentResponse> Shipments { get; init; } = [];
    public IReadOnlyList<RefundSummaryResponse> Refunds { get; init; } = [];
    public IReadOnlyList<DocumentRefResponse> CreditNotes { get; init; } = [];

    /// <summary>What the viewer can do now: cancel (buyer); approve, reject, pickedUp, received, shipReplacement, complete (seller/admin).</summary>
    public IReadOnlyList<string> AllowedActions { get; init; } = [];
}

public sealed class ReturnItemResponse
{
    public long OrderItemId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string? ProductSlug { get; init; }
    public string? VariantText { get; init; }
    public string Sku { get; init; } = string.Empty;
    public string? ImageUrl { get; init; }
    public decimal UnitPrice { get; init; }
    public int Quantity { get; init; }
    public decimal RefundAmount { get; init; }
    public long? ExchangeVariantId { get; init; }
    public string? ExchangeVariantText { get; init; }
}

public sealed class ReturnImageResponse
{
    public long Id { get; init; }

    /// <summary>Path under /api/v1 to load the photo (authorised).</summary>
    public string Path { get; init; } = string.Empty;
}

public sealed class UploadedImageResponse
{
    public string Key { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
}

public sealed class RefundResponse
{
    public long Id { get; init; }
    public string RefundNumber { get; init; } = string.Empty;
    public string? OrderNumber { get; init; }
    public RefundMethod Method { get; init; }
    public decimal Amount { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string RefType { get; init; } = string.Empty;
    public RefundStatus Status { get; init; }
    public string? Gateway { get; init; }
    public string? GatewayPaymentId { get; init; }
    public string? GatewayRefundId { get; init; }
    public string? BankHolderName { get; init; }
    public string? BankAccountLast4 { get; init; }
    public string? BankIfsc { get; init; }
    public string? UtrNumber { get; init; }
    public int Attempts { get; init; }
    public string? LastError { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? ProcessedAt { get; init; }
    public DateTime? CompletedAt { get; init; }
}

/// <summary>Admin only: the full bank details to make a COD refund transfer.</summary>
public sealed class RefundBankDetailsResponse
{
    public string RefundNumber { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public string HolderName { get; init; } = string.Empty;
    public string AccountNumber { get; init; } = string.Empty;
    public string Ifsc { get; init; } = string.Empty;
}

public sealed class PaidNotPlacedResponse
{
    public Guid IntentId { get; init; }
    public string Gateway { get; init; } = string.Empty;
    public string? GatewayOrderId { get; init; }
    public string? GatewayPaymentId { get; init; }
    public string? PaymentMethodName { get; init; }
    public decimal Amount { get; init; }
    public string? Problem { get; init; }
    public DateTime CreatedAt { get; init; }
    public string? RefundNumber { get; init; }
    public RefundStatus? RefundStatus { get; init; }
}

public sealed class CourierResponse
{
    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
}

/// <summary>What the seller panel and the admin shipping screen need to know about the setup.</summary>
public sealed class ShippingSetupResponse
{
    /// <summary>simulated, shiprocket or none.</summary>
    public string Provider { get; init; } = string.Empty;

    public bool AggregatorAvailable { get; init; }
    public int AcceptSlaHours { get; init; }
    public IReadOnlyList<CourierResponse> Couriers { get; init; } = [];
}
