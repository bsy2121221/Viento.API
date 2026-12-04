using Microsoft.Extensions.Logging;
using Viento.DataAccess.IRepositories.Fulfilment;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Common;
using Viento.Models.Fulfilment;
using Viento.Models.Ordering;
using Viento.Models.Sellers;
using Viento.Services.Commerce;
using Viento.Services.Infrastructure.Storage;

namespace Viento.Services.Fulfilment;

/// <summary>A line to credit: the order line, the quantity and the amount (including GST).</summary>
internal sealed record CreditLine(OrderItemRecord Item, int Qty, decimal Total);

/// <summary>Who is downloading a document.</summary>
public enum DocumentViewer
{
    Buyer,
    Seller,
    Admin,
}

/// <summary>
/// GST invoices (one per seller order, issued when the parcel is labelled) and credit notes (returns, cancellations
/// after invoicing, RTO). Numbers come from the seller's own series per financial year. The amounts are worked out by
/// <see cref="GstCalculator"/>, stored with a JSON snapshot, and the PDF is rendered from the snapshot after the unit
/// of work commits (and again on download if the file is missing).
/// </summary>
public interface IGstDocumentService
{
    /// <param name="kind">invoice or credit-note.</param>
    Task<Result<FileDownload>> DownloadAsync(string kind, long id, DocumentViewer viewer, long userId, long? sellerId,
        CancellationToken cancellationToken = default);

    /// <summary>The signed-in seller's own invoice or credit note.</summary>
    Task<Result<FileDownload>> DownloadForSellerAsync(string kind, long id, long userId, CancellationToken cancellationToken = default);
}

internal interface IGstDocumentIssuer
{
    /// <summary>Inside the caller's unit of work. Idempotent (one invoice per seller order).</summary>
    Task<DocumentCreatedRecord> IssueInvoiceAsync(SellerOrderData data, SellerShippingProfile profile, CancellationToken cancellationToken = default);

    /// <summary>Inside the caller's unit of work. Null when the seller order has no invoice yet (nothing to credit).</summary>
    Task<DocumentCreatedRecord?> IssueCreditNoteAsync(SellerOrderData data, string refType, long refId, IReadOnlyList<CreditLine> lines,
        decimal deliveryFee, string reason, CancellationToken cancellationToken = default);

    /// <summary>After commit: renders and stores the PDF. Never throws (the PDF is rendered again on download).</summary>
    Task RenderSafelyAsync(string docType, long id, CancellationToken cancellationToken = default);
}

internal sealed class GstDocumentService(
    IFulfilmentRepository fulfilment,
    IFileStorage storage,
    ISellerRepository sellers,
    ILogger<GstDocumentService> logger) : IGstDocumentService, IGstDocumentIssuer
{
    public const string InvoiceType = "IN";
    public const string CreditNoteType = "CN";

    public async Task<DocumentCreatedRecord> IssueInvoiceAsync(SellerOrderData data, SellerShippingProfile profile, CancellationToken cancellationToken = default)
    {
        var so = data.SellerOrder;
        var address = data.Address ?? throw new InvalidOperationException("The order has no delivery address.");
        var seller = GstCalculator.SellerParty(profile);
        var interState = !string.Equals(seller.StateCode, address.StateCode, StringComparison.OrdinalIgnoreCase);

        var active = data.Items.Where(i => i.Status != OrderStatus.Cancelled).ToList();
        var doc = NewDocument(data, seller, interState);
        doc.Lines.AddRange(active.Select(i => GstCalculator.ItemLine(i, i.Qty, i.LineTotal, interState)));
        if (so.ShippingFee > 0 && active.Count > 0)
            doc.Lines.Add(GstCalculator.DeliveryLine(so.ShippingFee, active.Max(i => i.GstRate), interState));
        GstCalculator.Total(doc);

        var created = await fulfilment.CreateInvoiceAsync(so.Id, GstCalculator.ToWrite(doc, DateTime.UtcNow), cancellationToken);
        if (created.IsNew) logger.LogInformation("Invoice {Number} issued for {SubOrder} ({Total}).", created.Number, so.SubOrderNumber, doc.Total);
        return created;
    }

    public async Task<DocumentCreatedRecord?> IssueCreditNoteAsync(SellerOrderData data, string refType, long refId, IReadOnlyList<CreditLine> lines,
        decimal deliveryFee, string reason, CancellationToken cancellationToken = default)
    {
        if (data.Invoice is null || (lines.Count == 0 && deliveryFee <= 0)) return null;

        var invoice = await fulfilment.GetDocumentAsync(InvoiceType, data.Invoice.Id, cancellationToken);
        if (invoice is null) return null;
        var source = CommerceJson.Deserialize<GstDocumentData>(invoice.Data);
        var interState = invoice.IsInterState;

        var doc = NewDocument(data, source.Seller, interState);
        doc.Buyer = source.Buyer;
        doc.Reason = reason;
        doc.Lines.AddRange(lines.Select(l => GstCalculator.ItemLine(l.Item, l.Qty, l.Total, interState)));
        if (deliveryFee > 0)
        {
            var rate = source.Lines.Where(l => l.Hsn != GstCalculator.DeliverySac).Select(l => l.GstRate).DefaultIfEmpty(18).Max();
            doc.Lines.Add(GstCalculator.DeliveryLine(deliveryFee, rate, interState));
        }
        GstCalculator.Total(doc);

        var created = await fulfilment.CreateCreditNoteAsync(invoice.Id, data.SellerOrder.Id, refType, refId, GstCalculator.ToWrite(doc, DateTime.UtcNow),
            cancellationToken);
        if (created.IsNew)
            logger.LogInformation("Credit note {Number} issued against {Invoice} ({RefType} {RefId}, {Total}).", created.Number, invoice.Number, refType,
                refId, doc.Total);
        return created;
    }

    private static GstDocumentData NewDocument(SellerOrderData data, GstParty seller, bool interState)
    {
        var so = data.SellerOrder;
        var address = data.Address!;
        return new GstDocumentData
        {
            Seller = seller,
            Buyer = GstCalculator.BuyerParty(so.BuyerName, address.ContactMobile, address),
            OrderNumber = so.OrderNumber,
            SubOrderNumber = so.SubOrderNumber,
            OrderDate = so.PlacedAt,
            PlaceOfSupply = $"{address.StateName} ({address.StateCode})",
            IsInterState = interState,
            PaymentMethod = so.PaymentMethod == PaymentMethod.Cod ? "Cash on delivery" : "Prepaid (online)",
        };
    }

    public async Task RenderSafelyAsync(string docType, long id, CancellationToken cancellationToken = default)
    {
        try
        {
            var doc = await fulfilment.GetDocumentAsync(docType, id, cancellationToken);
            if (doc is not null) await RenderAsync(doc, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Rendering {DocType} {Id} failed; it will be rendered on download.", docType, id);
        }
    }

    private async Task<string> RenderAsync(DocumentRecord doc, CancellationToken cancellationToken)
    {
        var data = CommerceJson.Deserialize<GstDocumentData>(doc.Data);
        var pdf = DocumentPdf.GstDocument(data, doc.DocType == CreditNoteType, doc.Number, doc.IssuedAt, doc.InvoiceNumber);
        await using var stream = new MemoryStream(pdf);
        var stored = await storage.SaveAsync(stream, "document.pdf", "application/pdf", $"invoices/s{doc.SellerId}", FileVisibility.Private,
            cancellationToken);
        await fulfilment.SetDocumentFileAsync(doc.DocType, doc.Id, stored.Key, cancellationToken);
        return stored.Key;
    }

    public async Task<Result<FileDownload>> DownloadForSellerAsync(string kind, long id, long userId, CancellationToken cancellationToken = default)
    {
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        if (seller is not { Status: SellerStatus.Approved })
            return Error.Forbidden("Ordering.SellerNotApproved", "Your seller account is not approved.");
        return await DownloadAsync(kind, id, DocumentViewer.Seller, userId, seller.Id, cancellationToken);
    }

    public async Task<Result<FileDownload>> DownloadAsync(string kind, long id, DocumentViewer viewer, long userId, long? sellerId,
        CancellationToken cancellationToken = default)
    {
        var docType = kind switch
        {
            "invoice" => InvoiceType,
            "credit-note" => CreditNoteType,
            _ => null,
        };
        var notFound = Error.NotFound("Ordering.DocumentNotFound", "Document not found.");
        if (docType is null) return notFound;

        var doc = await fulfilment.GetDocumentAsync(docType, id, cancellationToken);
        if (doc is null
            || (viewer == DocumentViewer.Buyer && doc.UserId != userId)
            || (viewer == DocumentViewer.Seller && doc.SellerId != sellerId))
            return notFound;

        var key = doc.FileKey;
        var stream = key is null ? null : await storage.OpenReadAsync(key, FileVisibility.Private, cancellationToken);
        if (stream is null)
        {
            key = await RenderAsync(doc, cancellationToken);
            stream = await storage.OpenReadAsync(key, FileVisibility.Private, cancellationToken);
        }
        if (stream is null) return notFound;

        return new FileDownload(stream, "application/pdf", doc.Number.Replace('/', '-') + ".pdf");
    }
}
