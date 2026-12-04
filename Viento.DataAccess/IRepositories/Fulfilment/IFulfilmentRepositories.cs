using Viento.Models.Common;
using Viento.Models.Fulfilment;
using Viento.Models.Ordering;

namespace Viento.DataAccess.IRepositories.Fulfilment;

/// <summary>ordering schema, Phase 5: fulfilment status, cancellations, returns and GST documents.</summary>
public interface IFulfilmentRepository
{
    Task<SellerOrderData?> GetSellerOrderAsync(string? subOrderNumber, long? sellerOrderId, long? sellerId, CancellationToken cancellationToken = default);

    /// <param name="allowedFrom">Comma-separated statuses the move is allowed from.</param>
    Task<StatusChangeResult> SetSellerOrderStatusAsync(long sellerOrderId, string allowedFrom, OrderStatus toStatus, string? note,
        PackRequest? parcel, long? byUserId, CancellationToken cancellationToken = default);

    Task<CancelResult> CancelAsync(CancelWrite values, CancellationToken cancellationToken = default);

    Task AddRefundAsync(long orderId, decimal amount, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AwaitingAcceptanceRecord>> ListAwaitingAcceptanceAsync(DateTime placedBefore, int top, CancellationToken cancellationToken = default);

    Task<ReturnCreatedRecord> CreateReturnAsync(ReturnWrite values, CancellationToken cancellationToken = default);

    Task<StatusChangeResult> SetReturnStatusAsync(long returnId, string allowedFrom, ReturnStatus toStatus, string? note, long? userId, long? sellerId,
        long? byUserId, CancellationToken cancellationToken = default);

    Task<ReturnData?> GetReturnAsync(string? returnNumber, long? returnId, long? userId, long? sellerId, CancellationToken cancellationToken = default);

    Task<PagedResult<ReturnListRecord>> ListReturnsAsync(long? userId, long? sellerId, string? statuses, string? search, PagedRequest paging,
        CancellationToken cancellationToken = default);

    Task<DocumentCreatedRecord> CreateInvoiceAsync(long sellerOrderId, DocumentWrite values, CancellationToken cancellationToken = default);

    Task<DocumentCreatedRecord> CreateCreditNoteAsync(long invoiceId, long sellerOrderId, string refType, long refId, DocumentWrite values,
        CancellationToken cancellationToken = default);

    /// <param name="docType">"IN" (invoice) or "CN" (credit note).</param>
    Task<DocumentRecord?> GetDocumentAsync(string docType, long id, CancellationToken cancellationToken = default);

    Task SetDocumentFileAsync(string docType, long id, string fileKey, CancellationToken cancellationToken = default);
}

/// <summary>shipping schema: shipments, tracking and couriers.</summary>
public interface IShippingRepository
{
    Task<ShipmentData> CreateAsync(ShipmentWrite values, long? byUserId, CancellationToken cancellationToken = default);

    Task<ShipmentData?> GetAsync(long? id, string? provider, string? awb, CancellationToken cancellationToken = default);

    Task UpdateAsync(long id, string? providerOrderId = null, string? providerShipmentId = null, string? courierName = null, string? awb = null,
        string? trackingUrl = null, string? labelFileKey = null, string? labelUrl = null, DateTime? pickupScheduledAt = null, bool markPolled = false,
        CancellationToken cancellationToken = default);

    Task<TrackingAppliedRecord> AddEventAsync(long shipmentId, ShipmentStatus? status, string? providerStatus, string? location, string? description,
        DateTime eventAt, TrackingSource source, string? dedupKey, CancellationToken cancellationToken = default);

    Task CancelAsync(long id, string? reason, TrackingSource source, CancellationToken cancellationToken = default);

    Task<ShipmentList> ListAsync(long? orderId, long? sellerId, long? returnRequestId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ShipmentToPollRecord>> ClaimForTrackingAsync(string provider, int staleMinutes, int top, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CourierRecord>> ListCouriersAsync(CancellationToken cancellationToken = default);
}

/// <summary>payments schema, Phase 5: refunds and cash-on-delivery collections.</summary>
public interface IRefundRepository
{
    Task<RefundCreatedRecord> CreateAsync(RefundWrite values, CancellationToken cancellationToken = default);

    Task<RefundRecord?> GetAsync(long? id, string? gatewayRefundId, CancellationToken cancellationToken = default);

    Task<RefundStatusResult> SetStatusAsync(long id, RefundStatus status, string? allowedFrom = null, string? gatewayRefundId = null,
        string? utrNumber = null, string? lastError = null, bool countAttempt = false, long? byUserId = null, CancellationToken cancellationToken = default);

    Task<PagedResult<RefundRecord>> ListAsync(long? orderId, long? userId, RefundStatus? status, RefundMethod? method, string? search,
        PagedRequest paging, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<long>> ListDueAsync(int maxAttempts, int retryAfterSeconds, int checkAfterMinutes, int top, CancellationToken cancellationToken = default);

    Task RecordCodCollectionAsync(long sellerOrderId, long orderId, decimal amount, DateTime collectedAt, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PaidNotPlacedRecord>> ListPaidNotPlacedAsync(int top, CancellationToken cancellationToken = default);
}
