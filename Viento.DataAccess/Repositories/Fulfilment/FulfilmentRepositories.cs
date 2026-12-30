using Dapper;
using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories.Fulfilment;
using Viento.Models.Common;
using Viento.Models.Fulfilment;
using Viento.Models.Ordering;

namespace Viento.DataAccess.Repositories.Fulfilment;

internal sealed class FulfilmentRepository(IStoredProcedureExecutor sp) : IFulfilmentRepository
{
    public Task<SellerOrderData?> GetSellerOrderAsync(string? subOrderNumber, long? sellerOrderId, long? sellerId,
        CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[ordering].[usp_SellerOrder_Get]",
            new { SubOrderNumber = subOrderNumber, SellerOrderId = sellerOrderId, SellerId = sellerId }, async grid =>
            {
                var so = await grid.ReadSingleOrDefaultAsync<SellerOrderDetailRecord>();
                var items = (await grid.ReadAsync<OrderItemRecord>()).AsList();
                var address = await grid.ReadSingleOrDefaultAsync<OrderAddressRecord>();
                var invoice = await grid.ReadSingleOrDefaultAsync<DocumentRefRecord>();
                return so is null ? null : new SellerOrderData(so, items, address, invoice);
            }, cancellationToken);

    public async Task<StatusChangeResult> SetSellerOrderStatusAsync(long sellerOrderId, string allowedFrom, OrderStatus toStatus, string? note,
        PackRequest? parcel, long? byUserId, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<StatusChangeResult>("[ordering].[usp_SellerOrder_SetStatus]", new
        {
            SellerOrderId = sellerOrderId,
            AllowedFrom = allowedFrom,
            ToStatus = (byte)toStatus,
            Note = note,
            WeightGrams = parcel?.WeightGrams,
            LengthCm = parcel?.LengthCm,
            BreadthCm = parcel?.BreadthCm,
            HeightCm = parcel?.HeightCm,
            ByUserId = byUserId,
        }, cancellationToken))!;

    public Task<CancelResult> CancelAsync(CancelWrite v, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[ordering].[usp_Order_Cancel]", new
        {
            v.OrderId,
            v.SellerOrderId,
            OrderItemIds = Tvp.IdList(v.OrderItemIds),
            v.UserId,
            v.AllowedStatuses,
            v.RequestId,
            RequestedBy = (byte)v.RequestedBy,
            v.ReasonCode,
            v.Reason,
            v.ByUserId,
        }, async grid => new CancelResult(
            await grid.ReadSingleAsync<CancelSummaryRecord>(),
            (await grid.ReadAsync<CancelledLineRecord>()).AsList(),
            (await grid.ReadAsync<ClosedSellerOrderRecord>()).AsList()), cancellationToken);

    public Task AddRefundAsync(long orderId, decimal amount, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[ordering].[usp_Order_AddRefund]", new { OrderId = orderId, Amount = amount }, cancellationToken);

    public Task<IReadOnlyList<AwaitingAcceptanceRecord>> ListAwaitingAcceptanceAsync(DateTime placedBefore, int top,
        CancellationToken cancellationToken = default) =>
        sp.QueryAsync<AwaitingAcceptanceRecord>("[ordering].[usp_SellerOrder_ListAwaitingAcceptance]",
            new { PlacedBefore = placedBefore, Top = top }, cancellationToken);

    public async Task<ReturnCreatedRecord> CreateReturnAsync(ReturnWrite v, CancellationToken cancellationToken = default)
    {
        var items = Tvp.Create("[ordering].[ReturnItemTvp]", t =>
        {
            t.Columns.Add("OrderItemId", typeof(long));
            t.Columns.Add("Qty", typeof(int));
            t.Columns.Add("ExchangeVariantId", typeof(long));
            t.Columns.Add("ExchangeVariantText", typeof(string));
        }, v.Items.Select(i => new object?[] { i.OrderItemId, i.Qty, i.ExchangeVariantId, i.ExchangeVariantText }));

        var images = Tvp.Create("[ordering].[ReturnImageTvp]", t =>
        {
            t.Columns.Add("FileKey", typeof(string));
            t.Columns.Add("ContentType", typeof(string));
            t.Columns.Add("SortOrder", typeof(int));
        }, v.Images.Select(i => new object?[] { i.FileKey, i.ContentType, i.SortOrder }));

        return (await sp.QuerySingleOrDefaultAsync<ReturnCreatedRecord>("[ordering].[usp_Return_Create]", new
        {
            v.SellerOrderId,
            v.UserId,
            Type = (byte)v.Type,
            v.ReasonCode,
            v.Comment,
            RefundMethod = (byte?)v.RefundMethod,
            v.BankHolderName,
            v.BankAccountEncrypted,
            v.BankAccountLast4,
            v.BankIfsc,
            Items = items,
            Images = images,
        }, cancellationToken))!;
    }

    public async Task<StatusChangeResult> SetReturnStatusAsync(long returnId, string allowedFrom, ReturnStatus toStatus, string? note, long? userId,
        long? sellerId, long? byUserId, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<StatusChangeResult>("[ordering].[usp_Return_SetStatus]", new
        {
            ReturnId = returnId,
            AllowedFrom = allowedFrom,
            ToStatus = (byte)toStatus,
            Note = note,
            UserId = userId,
            SellerId = sellerId,
            ByUserId = byUserId,
        }, cancellationToken))!;

    public Task<ReturnData?> GetReturnAsync(string? returnNumber, long? returnId, long? userId, long? sellerId,
        CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[ordering].[usp_Return_Get]",
            new { ReturnNumber = returnNumber, ReturnId = returnId, UserId = userId, SellerId = sellerId }, async grid =>
            {
                var header = await grid.ReadSingleOrDefaultAsync<ReturnRecord>();
                var items = (await grid.ReadAsync<ReturnItemRecord>()).AsList();
                var images = (await grid.ReadAsync<ReturnImageRecord>()).AsList();
                return header is null ? null : new ReturnData(header, items, images);
            }, cancellationToken);

    public Task<PagedResult<ReturnListRecord>> ListReturnsAsync(long? userId, long? sellerId, string? statuses, string? search, PagedRequest paging,
        CancellationToken cancellationToken = default) =>
        sp.QueryPagedAsync<ReturnListRecord>("[ordering].[usp_Return_List]", new
        {
            UserId = userId,
            SellerId = sellerId,
            Statuses = statuses,
            Search = search,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, paging, cancellationToken);

    public async Task<DocumentCreatedRecord> CreateInvoiceAsync(long sellerOrderId, DocumentWrite v, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<DocumentCreatedRecord>("[ordering].[usp_Invoice_Create]", new
        {
            SellerOrderId = sellerOrderId,
            v.IssuedAt,
            v.IsInterState,
            v.TaxableValue,
            v.Cgst,
            v.Sgst,
            v.Igst,
            v.Total,
            Data = v.DataJson,
        }, cancellationToken))!;

    public async Task<DocumentCreatedRecord> CreateCreditNoteAsync(long invoiceId, long sellerOrderId, string refType, long refId, DocumentWrite v,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<DocumentCreatedRecord>("[ordering].[usp_CreditNote_Create]", new
        {
            InvoiceId = invoiceId,
            SellerOrderId = sellerOrderId,
            RefType = refType,
            RefId = refId,
            v.IssuedAt,
            v.IsInterState,
            v.TaxableValue,
            v.Cgst,
            v.Sgst,
            v.Igst,
            v.Total,
            Data = v.DataJson,
        }, cancellationToken))!;

    public Task<DocumentRecord?> GetDocumentAsync(string docType, long id, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<DocumentRecord>("[ordering].[usp_Document_Get]", new { DocType = docType, Id = id }, cancellationToken);

    public Task SetDocumentFileAsync(string docType, long id, string fileKey, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[ordering].[usp_Document_SetFile]", new { DocType = docType, Id = id, FileKey = fileKey }, cancellationToken);
}

internal sealed class ShippingRepository(IStoredProcedureExecutor sp) : IShippingRepository
{
    public async Task<ShipmentData> CreateAsync(ShipmentWrite v, long? byUserId, CancellationToken cancellationToken = default)
    {
        var items = Tvp.Create("[shipping].[ShipmentItemTvp]", t =>
        {
            t.Columns.Add("OrderItemId", typeof(long));
            t.Columns.Add("Qty", typeof(int));
        }, v.Items.GroupBy(i => i.OrderItemId).Select(g => new object?[] { g.Key, g.Sum(x => x.Qty) }));

        return (await sp.QueryMultipleAsync("[shipping].[usp_Shipment_Create]", new
        {
            v.OrderId,
            v.SellerOrderId,
            v.SellerId,
            v.ReturnRequestId,
            Direction = (byte)v.Direction,
            Mode = (byte)v.Mode,
            v.Provider,
            v.ProviderOrderId,
            v.ProviderShipmentId,
            v.CourierId,
            v.CourierName,
            v.Awb,
            v.TrackingUrl,
            v.LabelUrl,
            Status = (byte)v.Status,
            v.IsCod,
            v.CodAmount,
            v.DeclaredValue,
            v.WeightGrams,
            v.LengthCm,
            v.BreadthCm,
            v.HeightCm,
            FromName = v.From.Name,
            FromMobile = v.From.Mobile,
            FromAddress = v.From.Address,
            FromCity = v.From.City,
            FromState = v.From.State,
            FromPincode = v.From.Pincode,
            ToName = v.To.Name,
            ToMobile = v.To.Mobile,
            ToAddress = v.To.Address,
            ToCity = v.To.City,
            ToState = v.To.State,
            ToPincode = v.To.Pincode,
            v.PickupScheduledAt,
            Items = items,
            ByUserId = byUserId,
        }, ReadShipmentAsync, cancellationToken))!;
    }

    public Task<ShipmentData?> GetAsync(long? id, string? provider, string? awb, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[shipping].[usp_Shipment_Get]", new { Id = id, Provider = provider, Awb = awb }, ReadShipmentAsync, cancellationToken);

    private static async Task<ShipmentData?> ReadShipmentAsync(SqlMapper.GridReader grid)
    {
        var shipment = await grid.ReadSingleOrDefaultAsync<ShipmentRecord>();
        var items = (await grid.ReadAsync<ShipmentItemRecord>()).AsList();
        return shipment is null ? null : new ShipmentData(shipment, items);
    }

    public Task UpdateAsync(long id, string? providerOrderId = null, string? providerShipmentId = null, string? courierName = null, string? awb = null,
        string? trackingUrl = null, string? labelFileKey = null, string? labelUrl = null, DateTime? pickupScheduledAt = null, bool markPolled = false,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[shipping].[usp_Shipment_Update]", new
        {
            Id = id,
            ProviderOrderId = providerOrderId,
            ProviderShipmentId = providerShipmentId,
            CourierName = courierName,
            Awb = awb,
            TrackingUrl = trackingUrl,
            LabelFileKey = labelFileKey,
            LabelUrl = labelUrl,
            PickupScheduledAt = pickupScheduledAt,
            MarkPolled = markPolled,
        }, cancellationToken);

    public async Task<TrackingAppliedRecord> AddEventAsync(long shipmentId, ShipmentStatus? status, string? providerStatus, string? location,
        string? description, DateTime eventAt, TrackingSource source, string? dedupKey, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<TrackingAppliedRecord>("[shipping].[usp_Shipment_AddEvent]", new
        {
            ShipmentId = shipmentId,
            Status = (byte?)status,
            ProviderStatus = Cut(providerStatus, 100),
            Location = Cut(location, 150),
            Description = Cut(description, 300),
            EventAt = eventAt,
            Source = (byte)source,
            DedupKey = Cut(dedupKey, 100),
        }, cancellationToken))!;

    public Task CancelAsync(long id, string? reason, TrackingSource source, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[shipping].[usp_Shipment_Cancel]", new { Id = id, Reason = Cut(reason, 250), Source = (byte)source }, cancellationToken);

    public Task<ShipmentList> ListAsync(long? orderId, long? sellerId, long? returnRequestId, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[shipping].[usp_Shipment_ListByOrder]",
            new { OrderId = orderId, SellerId = sellerId, ReturnRequestId = returnRequestId }, async grid => new ShipmentList(
                (await grid.ReadAsync<ShipmentRecord>()).AsList(),
                (await grid.ReadAsync<TrackingEventRecord>()).AsList()), cancellationToken);

    public Task<IReadOnlyList<ShipmentToPollRecord>> ClaimForTrackingAsync(string provider, int staleMinutes, int top,
        CancellationToken cancellationToken = default) =>
        sp.QueryAsync<ShipmentToPollRecord>("[shipping].[usp_Shipment_ClaimForTracking]",
            new { Provider = provider, StaleMinutes = staleMinutes, Top = top }, cancellationToken);

    public Task<IReadOnlyList<CourierRecord>> ListCouriersAsync(CancellationToken cancellationToken = default) =>
        sp.QueryAsync<CourierRecord>("[shipping].[usp_Courier_List]", null, cancellationToken);

    private static string? Cut(string? value, int max) => value is null ? null : value.Length <= max ? value : value[..max];
}

internal sealed class RefundRepository(IStoredProcedureExecutor sp) : IRefundRepository
{
    public async Task<RefundCreatedRecord> CreateAsync(RefundWrite v, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<RefundCreatedRecord>("[payments].[usp_Refund_Create]", new
        {
            v.IdempotencyKey,
            v.OrderId,
            v.OrderNumber,
            v.UserId,
            v.PaymentIntentId,
            v.Gateway,
            v.GatewayPaymentId,
            Method = (byte)v.Method,
            v.Amount,
            Reason = v.Reason.Length > 300 ? v.Reason[..300] : v.Reason,
            v.RefType,
            v.RefId,
            v.BankHolderName,
            v.BankAccountEncrypted,
            v.BankAccountLast4,
            v.BankIfsc,
            v.CreatedBy,
            v.ReverseShippingCost,
            v.CustomerReturnShippingDeduction,
        }, cancellationToken))!;

    public Task<RefundRecord?> GetAsync(long? id, string? gatewayRefundId, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<RefundRecord>("[payments].[usp_Refund_Get]", new { Id = id, GatewayRefundId = gatewayRefundId }, cancellationToken);

    public async Task<RefundStatusResult> SetStatusAsync(long id, RefundStatus status, string? allowedFrom = null, string? gatewayRefundId = null,
        string? utrNumber = null, string? lastError = null, bool countAttempt = false, long? byUserId = null, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<RefundStatusResult>("[payments].[usp_Refund_SetStatus]", new
        {
            Id = id,
            Status = (byte)status,
            AllowedFrom = allowedFrom,
            GatewayRefundId = gatewayRefundId,
            UtrNumber = utrNumber,
            LastError = lastError is { Length: > 500 } ? lastError[..500] : lastError,
            CountAttempt = countAttempt,
            ByUserId = byUserId,
        }, cancellationToken))!;

    public Task<PagedResult<RefundRecord>> ListAsync(long? orderId, long? userId, RefundStatus? status, RefundMethod? method, string? search,
        PagedRequest paging, CancellationToken cancellationToken = default) =>
        sp.QueryPagedAsync<RefundRecord>("[payments].[usp_Refund_List]", new
        {
            OrderId = orderId,
            UserId = userId,
            Status = (byte?)status,
            Method = (byte?)method,
            Search = search,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, paging, cancellationToken);

    public Task<IReadOnlyList<long>> ListDueAsync(int maxAttempts, int retryAfterSeconds, int checkAfterMinutes, int top,
        CancellationToken cancellationToken = default) =>
        sp.QueryAsync<long>("[payments].[usp_Refund_ListDue]", new
        {
            MaxAttempts = maxAttempts,
            RetryAfterSeconds = retryAfterSeconds,
            CheckAfterMinutes = checkAfterMinutes,
            Top = top,
        }, cancellationToken);

    public Task RecordCodCollectionAsync(long sellerOrderId, long orderId, decimal amount, DateTime collectedAt,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[payments].[usp_CodCollection_Record]",
            new { SellerOrderId = sellerOrderId, OrderId = orderId, Amount = amount, CollectedAt = collectedAt }, cancellationToken);

    public Task<IReadOnlyList<PaidNotPlacedRecord>> ListPaidNotPlacedAsync(int top, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<PaidNotPlacedRecord>("[payments].[usp_PaymentIntent_ListPaidNotPlaced]", new { Top = top }, cancellationToken);
}
