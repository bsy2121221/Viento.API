using System.Globalization;
using System.Text;
using Viento.Models.Finance;
using Viento.Services.Fulfilment;

namespace Viento.Services.Finance;

/// <summary>Builds CSV files (UTF-8 with BOM so Excel shows ₹ and Indian names correctly; formula characters escaped).</summary>
public static class Csv
{
    public static byte[] Build(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<object?>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(Cell)));
        foreach (var row in rows) sb.AppendLine(string.Join(",", row.Select(Cell)));
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static string Cell(object? value)
    {
        var text = value switch
        {
            null => string.Empty,
            decimal d => d.ToString("0.00", CultureInfo.InvariantCulture),
            DateTime dt => dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
        // Spreadsheet formula injection: text starting with = + - @ is prefixed (numbers are left alone).
        if (value is string && text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }
}

/// <summary>The seller account statement as CSV (every entry) or PDF (summary + entries).</summary>
internal static class StatementDocuments
{
    public static byte[] Csv(StatementResponse s, int offsetMinutes) =>
        Viento.Services.Finance.Csv.Build(
            ["Date", "Type", "Description", "Order", "Sub-order", "Amount", "Balance", "Available on", "Settlement", "Settlement status"],
            s.Entries.Select(e => (IReadOnlyList<object?>)
            [
                e.CreatedAt.AddMinutes(offsetMinutes), e.EntryLabel, e.Description, e.OrderNumber, e.SubOrderNumber, e.Amount, e.Balance,
                e.AvailableOn.AddMinutes(offsetMinutes), e.SettlementNumber, e.SettlementStatus?.ToString(),
            ]).Prepend(
            [
                null, "Opening balance", $"Statement {s.From:yyyy-MM-dd} to {s.To:yyyy-MM-dd} for {s.StoreName ?? s.SellerCode} ({s.SellerCode})",
                null, null, null, s.Totals.OpeningBalance, null, null, null,
            ]).Append(
            [
                null, "Closing balance", null, null, null, null, s.Totals.ClosingBalance, null, null, null,
            ]));

    public static byte[] Pdf(StatementResponse s, int offsetMinutes)
    {
        const float left = 40, right = 555;
        var pdf = PdfBuilder.A4();
        pdf.NewPage();
        float y = 50;

        pdf.Text(left, y, "SELLER ACCOUNT STATEMENT", 15, bold: true);
        pdf.TextRight(right, y, "VIENTO Marketplace", 10, bold: true);
        y += 18;
        pdf.Text(left, y, $"{s.From:d MMM yyyy} to {s.To:d MMM yyyy}", 9, gray: 0.35f);
        y += 22;
        pdf.Text(left, y, s.LegalName ?? s.StoreName ?? s.SellerCode, 10, bold: true);
        y += 13;
        pdf.Text(left, y, $"Store: {s.StoreName ?? "-"}   Seller code: {s.SellerCode}", 8);
        y += 11;
        pdf.Text(left, y, $"GSTIN: {s.Gstin ?? "not provided"}", 8);
        y += 20;

        // Summary box
        var t = s.Totals;
        (string Label, decimal Value)[] rows =
        [
            ("Opening balance", t.OpeningBalance), ("Sales", t.Sales), ("Refunds", t.Refunds), ("Commission", t.Commission),
            ("GST on commission", t.CommissionGst), ("TCS", t.Tcs), ("Shipping", t.Shipping), ("Adjustments", t.Adjustments),
            ("Payouts", t.Payouts), ("Closing balance", t.ClosingBalance),
        ];
        pdf.Fill(left, y - 10, right - left, rows.Length * 13 + 8, 0.95f);
        foreach (var (label, value) in rows)
        {
            var bold = label.EndsWith("balance", StringComparison.Ordinal);
            pdf.Text(left + 8, y, label, 8.5f, bold);
            pdf.TextRight(right - 8, y, Money(value), 8.5f, bold);
            y += 13;
        }
        y += 18;

        float[] cols = [left, 100, 330, 410, 485, right];
        string[] heads = ["Date", "Description", "Sub-order", "Amount", "Balance"];
        void Header()
        {
            pdf.Fill(left, y - 9, right - left, 14, 0.88f);
            for (var i = 0; i < heads.Length; i++)
                if (i >= 3) pdf.TextRight(cols[i + 1] - 4, y + 1, heads[i], 7.5f, bold: true);
                else pdf.Text(cols[i] + 4, y + 1, heads[i], 7.5f, bold: true);
            y += 16;
        }
        Header();

        foreach (var e in s.Entries)
        {
            var desc = PdfBuilder.Wrap($"{e.EntryLabel}: {e.Description}", cols[2] - cols[1] - 8, 7.5f);
            var height = Math.Max(1, desc.Count) * 9 + 3;
            if (y + height > pdf.Height - 50)
            {
                pdf.NewPage();
                y = 50;
                Header();
            }
            pdf.Text(cols[0] + 4, y, e.CreatedAt.AddMinutes(offsetMinutes).ToString("dd-MM-yyyy", CultureInfo.InvariantCulture), 7.5f);
            for (var i = 0; i < desc.Count; i++) pdf.Text(cols[1] + 4, y + i * 9, desc[i], 7.5f);
            pdf.Text(cols[2] + 4, y, e.SubOrderNumber ?? e.SettlementNumber ?? "", 7.5f);
            pdf.TextRight(cols[4] - 4, y, Money(e.Amount), 7.5f);
            pdf.TextRight(cols[5] - 4, y, e.Balance is decimal b ? Money(b) : "", 7.5f);
            y += height;
            pdf.Line(left, y - 7, right, y - 7, 0.2f, 0.8f);
        }
        if (s.Entries.Count == 0) pdf.Text(left + 4, y, "No entries in this period.", 8, gray: 0.4f);

        pdf.Text(left, pdf.Height - 30, "Amounts in Indian rupees. Positive amounts are payable to the seller, negative amounts are deductions.", 7, gray: 0.45f);
        return pdf.Build();
    }

    private static string Money(decimal value) =>
        (value < 0 ? "-" : "") + "Rs. " + Math.Abs(value).ToString("#,##0.00", CultureInfo.GetCultureInfo("en-IN"));
}
