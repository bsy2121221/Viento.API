using System.Globalization;
using Viento.Models.Fulfilment;
using Viento.Models.Ordering;

namespace Viento.Services.Fulfilment;

/// <summary>JSON snapshot of a GST invoice or credit note (ordering.Invoices.Data / CreditNotes.Data). The PDF is rendered from it.</summary>
public sealed class GstDocumentData
{
    public GstParty Seller { get; set; } = new();
    public GstParty Buyer { get; set; } = new();
    public string OrderNumber { get; set; } = string.Empty;
    public string SubOrderNumber { get; set; } = string.Empty;
    public DateTime OrderDate { get; set; }
    public string PlaceOfSupply { get; set; } = string.Empty;
    public bool IsInterState { get; set; }
    public string PaymentMethod { get; set; } = string.Empty;
    public List<GstLine> Lines { get; set; } = [];
    public decimal TaxableValue { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }
    public decimal Total { get; set; }

    /// <summary>Credit notes: why the value is credited (return, cancellation, RTO).</summary>
    public string? Reason { get; set; }
}

public sealed class GstParty
{
    public string Name { get; set; } = string.Empty;
    public string? TradeName { get; set; }
    public string? Gstin { get; set; }
    public string? Pan { get; set; }
    public string? EnrolmentId { get; set; }
    public string? Mobile { get; set; }
    public List<string> AddressLines { get; set; } = [];
    public string StateName { get; set; } = string.Empty;

    /// <summary>The state code used for the inter-state check (e.g. "DL").</summary>
    public string StateCode { get; set; } = string.Empty;

    /// <summary>2-digit GST state code, when known.</summary>
    public string? GstStateCode { get; set; }
}

public sealed class GstLine
{
    public string Description { get; set; } = string.Empty;
    public string? Sku { get; set; }
    public string? Hsn { get; set; }
    public int Qty { get; set; }

    /// <summary>Price per unit including GST, before the coupon.</summary>
    public decimal UnitPrice { get; set; }

    public decimal Discount { get; set; }
    public decimal TaxableValue { get; set; }
    public decimal GstRate { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }

    /// <summary>Amount including GST.</summary>
    public decimal Total { get; set; }
}

/// <summary>
/// GST maths for invoices and credit notes. Prices include GST. For an order line the tax is the GST already worked
/// out at checkout (OrderItems.TaxAmount), so documents agree with the order to the paisa; a part quantity takes its
/// share. Intra-state: tax split into CGST + SGST (SGST takes the odd paisa); inter-state: IGST.
/// The delivery charge is part of a composite supply, so it is taxed at the rate of the principal supply (the highest
/// rate among the goods), SAC 996812.
/// </summary>
internal static class GstCalculator
{
    public const string DeliverySac = "996812";

    public static GstLine ItemLine(OrderItemRecord item, int qty, decimal total, bool interState)
    {
        var tax = qty == item.Qty ? item.TaxAmount : Math.Round(item.TaxAmount * qty / item.Qty, 2, MidpointRounding.AwayFromZero);
        if (tax > total) tax = total;
        var discount = qty == item.Qty ? item.Discount : Math.Round(item.Discount * qty / item.Qty, 2, MidpointRounding.AwayFromZero);
        return Build(item.ProductName + (string.IsNullOrWhiteSpace(item.VariantText) ? "" : $" ({item.VariantText})"), item.Sku, item.HsnCode,
            qty, item.UnitPrice, discount, item.GstRate, total, tax, interState);
    }

    public static GstLine DeliveryLine(decimal fee, decimal rate, bool interState)
    {
        var tax = Math.Round(fee - fee / (1 + rate / 100m), 2, MidpointRounding.AwayFromZero);
        return Build("Delivery charges", null, DeliverySac, 1, fee, 0, rate, fee, tax, interState);
    }

    private static GstLine Build(string description, string? sku, string? hsn, int qty, decimal unitPrice, decimal discount, decimal rate,
        decimal total, decimal tax, bool interState)
    {
        var cgst = interState ? 0 : Math.Round(tax / 2, 2, MidpointRounding.ToZero);
        return new GstLine
        {
            Description = description,
            Sku = sku,
            Hsn = hsn,
            Qty = qty,
            UnitPrice = unitPrice,
            Discount = discount,
            GstRate = rate,
            TaxableValue = total - tax,
            Cgst = cgst,
            Sgst = interState ? 0 : tax - cgst,
            Igst = interState ? tax : 0,
            Total = total,
        };
    }

    public static void Total(GstDocumentData data)
    {
        data.TaxableValue = data.Lines.Sum(l => l.TaxableValue);
        data.Cgst = data.Lines.Sum(l => l.Cgst);
        data.Sgst = data.Lines.Sum(l => l.Sgst);
        data.Igst = data.Lines.Sum(l => l.Igst);
        data.Total = data.Lines.Sum(l => l.Total);
    }

    public static DocumentWrite ToWrite(GstDocumentData data, DateTime issuedAt) =>
        new(issuedAt, data.IsInterState, data.TaxableValue, data.Cgst, data.Sgst, data.Igst, data.Total, Commerce.CommerceJson.Serialize(data));

    public static GstParty SellerParty(SellerShippingProfile profile)
    {
        var a = profile.Registered ?? profile.Pickup;
        return new GstParty
        {
            Name = profile.Seller.LegalName ?? profile.Seller.StoreName ?? profile.Seller.SellerCode,
            TradeName = profile.Seller.StoreName,
            Gstin = profile.Seller.Gstin,
            Pan = profile.Seller.Pan,
            EnrolmentId = profile.Seller.EnrolmentId,
            Mobile = profile.Seller.SupportPhone,
            AddressLines = a is null ? [] : AddressLines(a.Line1, a.Line2, a.Landmark, $"{a.City} - {a.Pincode}"),
            StateName = a?.StateName ?? string.Empty,
            StateCode = a?.StateCode ?? string.Empty,
            GstStateCode = a?.GstStateCode,
        };
    }

    public static GstParty BuyerParty(string name, string? mobile, OrderAddressRecord a) => new()
    {
        Name = string.IsNullOrWhiteSpace(a.ContactName) ? name : a.ContactName,
        Mobile = mobile,
        AddressLines = AddressLines(a.Line1, a.Line2, a.Landmark, $"{a.City} - {a.Pincode}"),
        StateName = a.StateName,
        StateCode = a.StateCode,
    };

    public static List<string> AddressLines(params string?[] parts) => parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
}

/// <summary>Renders tax invoices and credit notes (A4) and shipping labels (4 x 6 inch).</summary>
internal static class DocumentPdf
{
    private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");

    private static string Money(decimal value) => value.ToString("#,##0.00", India);

    public static byte[] GstDocument(GstDocumentData d, bool creditNote, string number, DateTime issuedAt, string? againstInvoice)
    {
        var pdf = PdfBuilder.A4();
        const float left = 36, right = 559;
        var y = 0f;

        void Header()
        {
            pdf.NewPage();
            y = 40;
            pdf.Text(left, y, creditNote ? "CREDIT NOTE" : "TAX INVOICE", 16, bold: true);
            pdf.TextRight(right, y, "Original for recipient", 8, gray: 0.4f);
            y += 16;
            pdf.Text(left, y, "Sold through VIENTO marketplace", 8, gray: 0.4f);
            y += 10;
            pdf.Line(left, y, right, y, 1);
            y += 16;
        }

        Header();

        // Document details (right) and seller (left)
        var top = y;
        pdf.Text(left, y, "Sold by", 8, bold: true, gray: 0.4f);
        y += 12;
        pdf.Text(left, y, d.Seller.Name, 10, bold: true);
        y += 12;
        if (!string.IsNullOrWhiteSpace(d.Seller.TradeName) && d.Seller.TradeName != d.Seller.Name)
        {
            pdf.Text(left, y, "Trading as " + d.Seller.TradeName, 8);
            y += 11;
        }
        foreach (var line in d.Seller.AddressLines.Concat([d.Seller.StateName]))
        {
            pdf.Text(left, y, line, 8);
            y += 11;
        }
        pdf.Text(left, y, d.Seller.Gstin is not null ? $"GSTIN: {d.Seller.Gstin}" : d.Seller.EnrolmentId is not null ? $"Not GST registered (Enrolment ID {d.Seller.EnrolmentId})" : "GSTIN: not provided", 8, bold: true);
        y += 11;
        if (!string.IsNullOrWhiteSpace(d.Seller.Pan))
        {
            pdf.Text(left, y, $"PAN: {d.Seller.Pan}", 8);
            y += 11;
        }

        var ry = top;
        void Detail(string label, string value)
        {
            pdf.Text(340, ry, label, 8, gray: 0.4f);
            pdf.TextRight(right, ry, value, 8, bold: true);
            ry += 12;
        }
        Detail(creditNote ? "Credit note number" : "Invoice number", number);
        Detail(creditNote ? "Credit note date" : "Invoice date", PricingDate(issuedAt));
        if (againstInvoice is not null) Detail("Against invoice", againstInvoice);
        Detail("Order number", d.SubOrderNumber);
        Detail("Order date", PricingDate(d.OrderDate));
        Detail("Payment", d.PaymentMethod);
        Detail("Place of supply", d.PlaceOfSupply);

        y = Math.Max(y, ry) + 8;
        pdf.Line(left, y, right, y);
        y += 14;

        pdf.Text(left, y, creditNote ? "Customer" : "Bill to / Ship to", 8, bold: true, gray: 0.4f);
        y += 12;
        pdf.Text(left, y, d.Buyer.Name, 10, bold: true);
        y += 12;
        foreach (var line in d.Buyer.AddressLines.Concat([d.Buyer.StateName]))
        {
            pdf.Text(left, y, line, 8);
            y += 11;
        }
        if (!string.IsNullOrWhiteSpace(d.Buyer.Mobile))
        {
            pdf.Text(left, y, "Phone: " + d.Buyer.Mobile, 8);
            y += 11;
        }
        if (d.Reason is not null)
        {
            y += 4;
            pdf.Text(left, y, "Reason: " + d.Reason, 8, bold: true);
            y += 11;
        }
        y += 10;

        // Lines table
        float[] cols = d.IsInterState
            ? [left, 230, 272, 294, 344, 400, 430, 484, right]
            : [left, 210, 252, 274, 318, 366, 394, 436, 480, right];
        string[] heads = d.IsInterState
            ? ["Description", "HSN/SAC", "Qty", "Unit price", "Taxable", "IGST %", "IGST", "Amount"]
            : ["Description", "HSN/SAC", "Qty", "Unit price", "Taxable", "GST %", "CGST", "SGST", "Amount"];

        void TableHead()
        {
            pdf.Fill(left, y - 10, right - left, 16, 0.92f);
            for (var i = 0; i < heads.Length; i++)
            {
                if (i == 0) pdf.Text(cols[0] + 4, y + 1, heads[i], 7.5f, bold: true);
                else pdf.TextRight(cols[i + 1] - 4, y + 1, heads[i], 7.5f, bold: true);
            }
            y += 16;
        }

        TableHead();
        foreach (var line in d.Lines)
        {
            var desc = PdfBuilder.Wrap(line.Description + (line.Sku is null ? "" : $"  SKU {line.Sku}"), cols[1] - cols[0] - 8, 8);
            var rowHeight = Math.Max(1, desc.Count) * 10 + 4 + (line.Discount > 0 ? 10 : 0);
            if (y + rowHeight > 760)
            {
                Header();
                TableHead();
            }
            for (var i = 0; i < desc.Count; i++) pdf.Text(cols[0] + 4, y + i * 10, desc[i], 8);
            if (line.Discount > 0) pdf.Text(cols[0] + 4, y + desc.Count * 10, $"Coupon discount -{Money(line.Discount)}", 7, gray: 0.35f);
            pdf.TextRight(cols[2] - 4, y, line.Hsn ?? "-", 8);
            pdf.TextRight(cols[3] - 4, y, line.Qty.ToString(India), 8);
            pdf.TextRight(cols[4] - 4, y, Money(line.UnitPrice), 8);
            pdf.TextRight(cols[5] - 4, y, Money(line.TaxableValue), 8);
            pdf.TextRight(cols[6] - 4, y, line.GstRate.ToString("0.##", India), 8);
            if (d.IsInterState)
                pdf.TextRight(cols[7] - 4, y, Money(line.Igst), 8);
            else
            {
                pdf.TextRight(cols[7] - 4, y, Money(line.Cgst), 8);
                pdf.TextRight(cols[8] - 4, y, Money(line.Sgst), 8);
            }
            pdf.TextRight(right - 4, y, Money(line.Total), 8, bold: true);
            y += rowHeight;
            pdf.Line(left, y - 8, right, y - 8, 0.3f, 0.8f);
        }

        if (y > 690)
        {
            Header();
        }

        // Totals
        y += 6;
        void TotalRow(string label, decimal value, bool bold = false)
        {
            pdf.Text(360, y, label, 9, bold);
            pdf.TextRight(right, y, Money(value), 9, bold);
            y += 14;
        }
        TotalRow("Taxable value", d.TaxableValue);
        if (d.IsInterState) TotalRow("IGST", d.Igst);
        else
        {
            TotalRow("CGST", d.Cgst);
            TotalRow("SGST / UTGST", d.Sgst);
        }
        pdf.Line(360, y - 9, right, y - 9);
        TotalRow(creditNote ? "Total credit (Rs.)" : "Invoice total (Rs.)", d.Total, bold: true);
        y += 4;
        foreach (var line in PdfBuilder.Wrap(IndianWords.Rupees(d.Total), right - left, 8))
        {
            pdf.Text(left, y, line, 8, bold: true);
            y += 11;
        }

        y += 18;
        pdf.Text(left, y, "Amounts in Indian Rupees. Prices include GST. Tax is not payable on reverse charge.", 7.5f, gray: 0.4f);
        y += 10;
        pdf.Text(left, y, "This is a computer generated document and does not need a signature.", 7.5f, gray: 0.4f);
        pdf.TextRight(right, y + 20, "For " + d.Seller.Name, 8, bold: true);
        pdf.TextRight(right, y + 46, "Authorised signatory", 7.5f, gray: 0.4f);

        return pdf.Build();
    }

    /// <summary>Shipping label for parcels booked with the simulated provider.</summary>
    public static byte[] Label(ShipmentBooking b, string awb, string courierName)
    {
        var pdf = new PdfBuilder(288, 432);
        pdf.NewPage();
        pdf.Box(8, 8, 272, 416, 1);
        pdf.Text(16, 30, courierName, 14, bold: true);
        pdf.TextRight(272, 30, b.IsCod ? "COD" : "PREPAID", 14, bold: true);
        pdf.Line(8, 40, 280, 40, 1);

        // A stripe pattern derived from the AWB (looks like a barcode; this label is for development only).
        var x = 24f;
        foreach (var c in awb)
        {
            var v = c % 7 + 1;
            for (var i = 0; i < 4 && x < 262; i++)
            {
                var w = ((v >> (i % 3)) & 1) == 1 ? 2.4f : 1.1f;
                pdf.Fill(x, 50, w, 46, 0);
                x += w + 1.6f;
            }
        }
        pdf.TextCenter(144, 112, "AWB " + awb, 12, bold: true);
        pdf.TextCenter(144, 124, "SIMULATED LABEL - NOT FOR REAL SHIPPING", 7);
        pdf.Line(8, 132, 280, 132, 1);

        var y = 148f;
        pdf.Text(16, y, b.Direction == ShipmentDirection.ReturnPickup ? "RETURN TO" : "DELIVER TO", 8, bold: true, gray: 0.4f);
        y += 13;
        pdf.Text(16, y, b.To.Name, 11, bold: true);
        y += 13;
        foreach (var line in PdfBuilder.Wrap(b.To.Address, 250, 9).Take(4))
        {
            pdf.Text(16, y, line, 9);
            y += 11;
        }
        pdf.Text(16, y, $"{b.To.City}, {b.To.State} - {b.To.Pincode}", 9, bold: true);
        y += 11;
        pdf.Text(16, y, "Phone " + b.To.Mobile, 9);
        y += 14;
        if (b.IsCod)
        {
            pdf.Fill(16, y - 10, 256, 18, 0.9f);
            pdf.Text(22, y + 2, $"COLLECT CASH: Rs. {Money(b.CodAmount)}", 11, bold: true);
            y += 22;
        }
        pdf.Line(8, y, 280, y, 0.5f);
        y += 14;
        pdf.Text(16, y, "FROM", 8, bold: true, gray: 0.4f);
        y += 12;
        pdf.Text(16, y, b.From.Name, 9, bold: true);
        y += 11;
        foreach (var line in PdfBuilder.Wrap($"{b.From.Address}, {b.From.City}, {b.From.State} - {b.From.Pincode}", 250, 8).Take(3))
        {
            pdf.Text(16, y, line, 8);
            y += 10;
        }
        pdf.Line(8, y + 2, 280, y + 2, 0.5f);
        y += 16;
        pdf.Text(16, y, $"Order {b.Reference}", 9, bold: true);
        pdf.TextRight(272, y, $"{b.WeightGrams / 1000m:0.###} kg  {b.LengthCm:0.#}x{b.BreadthCm:0.#}x{b.HeightCm:0.#} cm", 8);
        y += 12;
        foreach (var l in b.Lines.Take(4))
        {
            pdf.Text(16, y, $"{l.Qty} x {Short(l.Name, 46)}", 8);
            y += 10;
        }
        if (b.Lines.Count > 4) pdf.Text(16, y, $"+ {b.Lines.Count - 4} more", 8);
        return pdf.Build();
    }

    private static string Short(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";

    private static string PricingDate(DateTime utc) => Commerce.PricingEngine.ToIst(utc).ToString("dd MMM yyyy", India);
}
