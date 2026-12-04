using System.Globalization;
using System.Text;

namespace Viento.Services.Fulfilment;

/// <summary>
/// A small PDF 1.4 writer for invoices, credit notes and shipping labels: text in Helvetica / Helvetica-Bold (the
/// standard fonts every PDF reader has, so nothing is embedded), lines and filled boxes, several pages.
/// Coordinates are in points from the top-left corner. Text is WinAnsi (Latin-1); "₹" is written as "Rs.".
/// </summary>
internal sealed class PdfBuilder(float width, float height)
{
    private readonly List<StringBuilder> _pages = [];
    private StringBuilder _page = null!;

    public float Width { get; } = width;
    public float Height { get; } = height;
    public int PageCount => _pages.Count;

    public static PdfBuilder A4() => new(595.28f, 841.89f);

    public void NewPage()
    {
        _page = new StringBuilder();
        _pages.Add(_page);
    }

    public void Text(float x, float y, string text, float size, bool bold = false, float gray = 0)
    {
        if (_pages.Count == 0) NewPage();
        _page.Append(CultureInfo.InvariantCulture, $"{gray:0.##} g BT /{(bold ? "F2" : "F1")} {size:0.##} Tf {x:0.##} {Height - y:0.##} Td (");
        _page.Append(Escape(text));
        _page.Append(") Tj ET 0 g\n");
    }

    public void TextRight(float right, float y, string text, float size, bool bold = false, float gray = 0) =>
        Text(right - TextWidth(text, size, bold), y, text, size, bold, gray);

    public void TextCenter(float centre, float y, string text, float size, bool bold = false) =>
        Text(centre - TextWidth(text, size, bold) / 2, y, text, size, bold);

    public void Line(float x1, float y1, float x2, float y2, float lineWidth = 0.5f, float gray = 0)
    {
        if (_pages.Count == 0) NewPage();
        _page.Append(CultureInfo.InvariantCulture,
            $"{gray:0.##} G {lineWidth:0.##} w {x1:0.##} {Height - y1:0.##} m {x2:0.##} {Height - y2:0.##} l S 0 G\n");
    }

    public void Box(float x, float y, float w, float h, float lineWidth = 0.5f)
    {
        if (_pages.Count == 0) NewPage();
        _page.Append(CultureInfo.InvariantCulture, $"{lineWidth:0.##} w {x:0.##} {Height - y - h:0.##} {w:0.##} {h:0.##} re S\n");
    }

    public void Fill(float x, float y, float w, float h, float gray)
    {
        if (_pages.Count == 0) NewPage();
        _page.Append(CultureInfo.InvariantCulture, $"{gray:0.##} g {x:0.##} {Height - y - h:0.##} {w:0.##} {h:0.##} re f 0 g\n");
    }

    /// <summary>Splits text into lines that fit <paramref name="maxWidth"/>.</summary>
    public static IReadOnlyList<string> Wrap(string text, float maxWidth, float size, bool bold = false)
    {
        var lines = new List<string>();
        foreach (var paragraph in (text ?? string.Empty).Replace("\r", "").Split('\n'))
        {
            var current = new StringBuilder();
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (TextWidth(candidate, size, bold) <= maxWidth || current.Length == 0)
                {
                    current.Clear().Append(candidate);
                    // A single word longer than the line is cut.
                    while (TextWidth(current.ToString(), size, bold) > maxWidth && current.Length > 1)
                    {
                        var cut = current.Length - 1;
                        while (cut > 1 && TextWidth(current.ToString(0, cut), size, bold) > maxWidth) cut--;
                        lines.Add(current.ToString(0, cut));
                        current.Remove(0, cut);
                    }
                }
                else
                {
                    lines.Add(current.ToString());
                    current.Clear().Append(word);
                }
            }
            lines.Add(current.ToString());
        }
        return lines;
    }

    public static float TextWidth(string text, float size, bool bold = false)
    {
        var widths = bold ? BoldWidths : RegularWidths;
        var total = 0;
        foreach (var c in Clean(text))
            total += c is >= ' ' and <= '~' ? widths[c - ' '] : 556;
        return total * size / 1000f;
    }

    public byte[] Build()
    {
        if (_pages.Count == 0) NewPage();
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            string.Empty, // pages, filled below
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>",
        };
        var kids = new List<string>();
        foreach (var page in _pages)
        {
            var content = page.ToString();
            var length = Encoding.Latin1.GetByteCount(content);
            objects.Add($"<< /Length {length} >>\nstream\n{content}endstream");
            var contentId = objects.Count;
            objects.Add(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Width:0.##} {Height:0.##}] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {contentId} 0 R >>"));
            kids.Add($"{objects.Count} 0 R");
        }
        objects[1] = $"<< /Type /Pages /Kids [{string.Join(' ', kids)}] /Count {_pages.Count} >>";

        using var output = new MemoryStream();
        void Write(string s)
        {
            var bytes = Encoding.Latin1.GetBytes(s);
            output.Write(bytes, 0, bytes.Length);
        }

        Write("%PDF-1.4\n%âãÏÓ\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(output.Position);
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = output.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) Write($"{offset:0000000000} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }

    /// <summary>Latin-1 only: the rupee sign becomes "Rs.", other characters outside Latin-1 become "?".</summary>
    private static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text ?? string.Empty)
        {
            if (c == '₹') sb.Append("Rs.");
            else if (c is '–' or '—') sb.Append('-');
            else if (c is '‘' or '’') sb.Append('\'');
            else if (c is '“' or '”') sb.Append('"');
            else if (c == '•') sb.Append('-');
            else if (c < 32) sb.Append(' ');
            else if (c > 255) sb.Append('?');
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private static string Escape(string text) => Clean(text).Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

    // Advance widths (1/1000 em) of the standard Helvetica fonts for characters 32-126.
    private static readonly int[] RegularWidths =
    [
        278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556,
        556, 556, 278, 278, 584, 584, 584, 556, 1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556, 333, 556, 556, 500, 556, 556, 278, 556,
        556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584,
    ];

    private static readonly int[] BoldWidths =
    [
        278, 333, 474, 556, 556, 889, 722, 238, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556,
        556, 556, 333, 333, 584, 584, 584, 611, 975, 722, 722, 722, 722, 667, 611, 778, 722, 278, 556, 722, 611, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 333, 278, 333, 584, 556, 333, 556, 611, 556, 611, 556, 333, 611,
        611, 278, 278, 556, 278, 889, 611, 611, 611, 611, 389, 556, 333, 611, 556, 778, 556, 556, 500, 389, 280, 389, 584,
    ];
}

/// <summary>Amounts in Indian words for invoices ("Rupees One Thousand Two Hundred and Fifty Paise Only").</summary>
internal static class IndianWords
{
    private static readonly string[] Ones =
    [
        "", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten", "Eleven", "Twelve", "Thirteen",
        "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen",
    ];

    private static readonly string[] Tens = ["", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"];

    public static string Rupees(decimal amount)
    {
        amount = Math.Round(Math.Abs(amount), 2);
        var rupees = (long)Math.Floor(amount);
        var paise = (int)Math.Round((amount - rupees) * 100);
        var words = "Rupees " + (rupees == 0 ? "Zero" : Number(rupees));
        if (paise > 0) words += " and " + Number(paise) + " Paise";
        return words + " Only";
    }

    private static string Number(long n)
    {
        var parts = new List<string>();
        void Add(long value, string unit)
        {
            if (value > 0) parts.Add(BelowHundred((int)value) + " " + unit);
        }

        var crore = n / 10000000; n %= 10000000;
        var lakh = n / 100000; n %= 100000;
        var thousand = n / 1000; n %= 1000;
        var hundred = n / 100; n %= 100;
        if (crore > 0) parts.Add(Number(crore) + " Crore");
        Add(lakh, "Lakh");
        Add(thousand, "Thousand");
        Add(hundred, "Hundred");
        if (n > 0) parts.Add(BelowHundred((int)n));
        return string.Join(' ', parts);
    }

    private static string BelowHundred(int n) => n < 20 ? Ones[n] : Tens[n / 10] + (n % 10 > 0 ? " " + Ones[n % 10] : "");
}
