using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace GhostTrace.Api.Services.Reports;

public enum PdfFont { Regular, Bold, Mono }

public readonly record struct PdfColor(double R, double G, double B)
{
    public static PdfColor Hex(string hex)
    {
        hex = hex.TrimStart('#');
        return new PdfColor(
            Convert.ToInt32(hex[..2], 16) / 255.0,
            Convert.ToInt32(hex[2..4], 16) / 255.0,
            Convert.ToInt32(hex[4..6], 16) / 255.0);
    }

    internal string Op(string op) => string.Create(CultureInfo.InvariantCulture, $"{R:0.###} {G:0.###} {B:0.###} {op}");
}

/// <summary>
/// Bağımlılıksız, minimal bir PDF 1.4 yazıcısı.
///  * PDF nesneleri elle yazılır, xref tablosu gerçek byte offset'leriyle oluşturulur.
///  * Sayfa içerik akışları ZLibStream ile FlateDecode sıkıştırılır.
///  * Standart 14 font (Helvetica, Helvetica-Bold, Courier) kullanılır; gömme gerekmez.
///  * Türkçe ğ, ş, ı, İ, Ğ, Ş karakterleri WinAnsi'de yoktur. Özel bir /Encoding
///    /Differences dizisiyle 0x80-0x82 kodlarına breve, dotaccent, dotlessi glifleri atanır;
///    ğ/ş/İ taban harf + aksan glifi olarak metrik tabanlı konumlandırmayla çizilir.
/// Koordinatlar: API sol-üst köşe tabanlıdır (y aşağı doğru artar), PDF'e çevrilirken ters çevrilir.
/// </summary>
public sealed class PdfDocumentWriter
{
    public const double PageWidth = 595.28;  // A4, point
    public const double PageHeight = 841.89;

    private readonly List<StringBuilder> _pages = [];
    private StringBuilder? _current;

    public int PageCount => _pages.Count;
    public string Title { get; set; } = "Document";
    public string Author { get; set; } = "";
    /// <summary>Belge oluşturma zamanı. Deterministik çıktı (aynı hash) gerekiyorsa sabitlenebilir.</summary>
    public DateTime CreationDate { get; set; } = DateTime.UtcNow;

    public void AddPage()
    {
        _current = new StringBuilder();
        _pages.Add(_current);
    }

    /// <summary>Daha önce oluşturulmuş bir sayfaya içerik ekler (ör. "Sayfa x / n" altbilgisi).</summary>
    public void OnPage(int index, Action action)
    {
        var saved = _current;
        _current = _pages[index];
        action();
        _current = saved;
    }

    private StringBuilder Cur => _current ?? throw new InvalidOperationException("Önce AddPage() çağrılmalı.");

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ Çizim
    public void Text(double x, double baselineFromTop, string text, PdfFont font = PdfFont.Regular, double size = 10, PdfColor? color = null)
    {
        if (string.IsNullOrEmpty(text)) return;
        var c = color ?? new PdfColor(0, 0, 0);
        var y = PageHeight - baselineFromTop;
        var baseText = Decompose(text);
        Cur.Append("BT /").Append(FontKey(font)).Append(' ').Append(F(size)).Append(" Tf ")
           .Append(c.Op("rg")).Append(' ')
           .Append(F(x)).Append(' ').Append(F(y)).Append(" Td (")
           .Append(Escape(baseText)).Append(") Tj ET\n");

        // Türkçe birleşik harfler: taban harfin üzerine/altına aksan glifi ayrıca çizilir.
        // (Standart 14 fontun gömülü sürümlerinde Gbreve/Scedilla/Idotaccent glifi bulunmayabilir;
        //  breve/cedilla/dotaccent ise her standart fontta vardır.)
        for (var i = 0; i < text.Length; i++)
        {
            var accent = AccentFor(text[i]);
            if (accent is null) continue;
            var (code, upper) = accent.Value;
            var prefixWidth = Measure(baseText[..i], font, size);
            var baseWidth = Measure(baseText[i].ToString(), font, size);
            var accentWidth = (font == PdfFont.Mono ? 600 : 333) * size / 1000.0;
            var ax = x + prefixWidth + (baseWidth - accentWidth) / 2;
            var rise = upper && code != CedillaCode ? (font == PdfFont.Mono ? 0.14 : 0.2) * size : 0;
            Cur.Append("BT /").Append(FontKey(font)).Append(' ').Append(F(size)).Append(" Tf ")
               .Append(c.Op("rg")).Append(' ')
               .Append(F(ax)).Append(' ').Append(F(y + rise)).Append(" Td (")
               .Append((char)code).Append(") Tj ET\n");
        }
    }

    private const int BreveCode = 0x80, DotAccentCode = 0x81, DotlessICode = 0x82, CedillaCode = 0xB8;

    /// <summary>Birleşik Türkçe harfleri taban harfe indirger (ğ→g, ş→s, İ→I ...).</summary>
    internal static string Decompose(string text)
    {
        if (text.IndexOfAny(['ğ', 'Ğ', 'ş', 'Ş', 'İ']) < 0) return text;
        var sb = new StringBuilder(text);
        for (var i = 0; i < sb.Length; i++)
            sb[i] = sb[i] switch { 'ğ' => 'g', 'Ğ' => 'G', 'ş' => 's', 'Ş' => 'S', 'İ' => 'I', var ch => ch };
        return sb.ToString();
    }

    private static (int code, bool upper)? AccentFor(char c) => c switch
    {
        'ğ' => (BreveCode, false),
        'Ğ' => (BreveCode, true),
        'ş' => (CedillaCode, false),
        'Ş' => (CedillaCode, true),
        'İ' => (DotAccentCode, true),
        _ => null
    };

    public void TextRight(double rightX, double baselineFromTop, string text, PdfFont font = PdfFont.Regular, double size = 10, PdfColor? color = null) =>
        Text(rightX - Measure(text, font, size), baselineFromTop, text, font, size, color);

    public void Rect(double x, double top, double w, double h, PdfColor fill) =>
        Cur.Append(fill.Op("rg")).Append(' ')
           .Append(F(x)).Append(' ').Append(F(PageHeight - top - h)).Append(' ')
           .Append(F(w)).Append(' ').Append(F(h)).Append(" re f\n");

    public void StrokeRect(double x, double top, double w, double h, PdfColor stroke, double width = 0.5) =>
        Cur.Append(stroke.Op("RG")).Append(' ').Append(F(width)).Append(" w ")
           .Append(F(x)).Append(' ').Append(F(PageHeight - top - h)).Append(' ')
           .Append(F(w)).Append(' ').Append(F(h)).Append(" re S\n");

    public void Line(double x1, double y1, double x2, double y2, PdfColor stroke, double width = 0.5) =>
        Cur.Append(stroke.Op("RG")).Append(' ').Append(F(width)).Append(" w ")
           .Append(F(x1)).Append(' ').Append(F(PageHeight - y1)).Append(" m ")
           .Append(F(x2)).Append(' ').Append(F(PageHeight - y2)).Append(" l S\n");

    // ------------------------------------------------------------------ Metin ölçümü
    public static double Measure(string text, PdfFont font, double size)
    {
        if (font == PdfFont.Mono) return text.Length * 600 * size / 1000.0;
        text = Decompose(text);
        var widths = font == PdfFont.Bold ? HelveticaBoldWidths : HelveticaWidths;
        double total = 0;
        foreach (var ch in text)
        {
            var b = EncodeChar(ch);
            total += b is >= 32 and <= 126 ? widths[b - 32] : SpecialWidth(ch, font);
        }
        return total * size / 1000.0;
    }

    private static int SpecialWidth(char c, PdfFont font) => (c, font == PdfFont.Bold) switch
    {
        ('ı', _) => 278,
        ('ö', false) or ('ü', false) => 556,
        ('ö', true) or ('ü', true) => 611,
        ('ç', false) => 500,
        ('ç', true) => 556,
        ('Ö', _) => 778,
        ('Ç' or 'Ü', _) => 722,
        _ => 556
    };

    /// <summary>Metni verilen genişliğe sığacak şekilde kelime bazlı satırlara böler.</summary>
    public static List<string> Wrap(string text, PdfFont font, double size, double maxWidth)
    {
        var lines = new List<string>();
        foreach (var paragraph in (text ?? "").Replace("\r", "").Split('\n'))
        {
            var current = new StringBuilder();
            foreach (var word in paragraph.Split(' '))
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (Measure(candidate, font, size) <= maxWidth) { current.Clear().Append(candidate); continue; }
                if (current.Length > 0) { lines.Add(current.ToString()); current.Clear(); }
                // Tek kelime satırdan uzunsa (ör. hash) karakter bazında böl
                var w = word;
                while (Measure(w, font, size) > maxWidth && w.Length > 1)
                {
                    var cut = w.Length;
                    while (cut > 1 && Measure(w[..cut], font, size) > maxWidth) cut--;
                    lines.Add(w[..cut]);
                    w = w[cut..];
                }
                current.Append(w);
            }
            lines.Add(current.ToString());
        }
        return lines;
    }

    public static string Ellipsize(string text, PdfFont font, double size, double maxWidth)
    {
        if (Measure(text, font, size) <= maxWidth) return text;
        var t = text;
        while (t.Length > 1 && Measure(t + "...", font, size) > maxWidth) t = t[..^1];
        return t + "...";
    }

    // ------------------------------------------------------------------ Kodlama
    private static string FontKey(PdfFont f) => f switch { PdfFont.Bold => "F2", PdfFont.Mono => "F3", _ => "F1" };

    /// <summary>Unicode karakteri tek byte'lık özel WinAnsi koduna eşler.</summary>
    internal static int EncodeChar(char c) => c switch
    {
        'ı' => DotlessICode,
        '—' => 0x97, '–' => 0x96, '•' => 0x95, '’' or '‘' => 0x27, '“' or '”' => 0x22,
        '…' => '.', '→' => '>', '←' => '<', '·' => 0xB7, '±' => 0xB1, '×' => 0xD7,
        _ when c < 0x80 => c,
        _ when c is >= ' ' and <= 'ÿ' => c, // Latin-1 üst yarısı WinAnsi ile aynı
        _ => '?'
    };

    private static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        foreach (var ch in text)
        {
            var code = EncodeChar(ch);
            switch (code)
            {
                case '(' or ')' or '\\': sb.Append('\\').Append((char)code); break;
                case < 32: sb.Append(' '); break;
                default: sb.Append((char)code); break;
            }
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ Serileştirme
    public byte[] Build()
    {
        if (_pages.Count == 0) AddPage();
        var latin1 = Encoding.Latin1;
        using var ms = new MemoryStream();
        var offsets = new List<long> { 0 }; // nesne 0 serbest

        void Write(string s) { var b = latin1.GetBytes(s); ms.Write(b, 0, b.Length); }
        int BeginObj() { offsets.Add(ms.Position); var id = offsets.Count - 1; Write($"{id} 0 obj\n"); return id; }

        Write("%PDF-1.4\n");
        ms.Write([(byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']); // binary içerik işareti

        // Nesne numaraları önceden planlanır
        const int catalogId = 1, pagesId = 2, encodingId = 3, f1 = 4, f2 = 5, f3 = 6, infoId = 7;
        var firstPageId = 8;
        var pageIds = Enumerable.Range(0, _pages.Count).Select(i => firstPageId + i * 2).ToList();

        BeginObj(); Write($"<< /Type /Catalog /Pages {pagesId} 0 R >>\nendobj\n");
        BeginObj(); Write($"<< /Type /Pages /Kids [{string.Join(' ', pageIds.Select(p => $"{p} 0 R"))}] /Count {_pages.Count} >>\nendobj\n");
        BeginObj(); Write("<< /Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [128 /breve /dotaccent /dotlessi] >>\nendobj\n");
        BeginObj(); Write($"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding {encodingId} 0 R >>\nendobj\n");
        BeginObj(); Write($"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding {encodingId} 0 R >>\nendobj\n");
        BeginObj(); Write($"<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding {encodingId} 0 R >>\nendobj\n");
        BeginObj();
        Write($"<< /Title ({Escape(Title)}) /Author ({Escape(Author)}) /Producer (GhostTrace PdfDocumentWriter) /CreationDate (D:{CreationDate.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}Z) >>\nendobj\n");

        foreach (var content in _pages)
        {
            var pageId = BeginObj();
            Write($"<< /Type /Page /Parent {pagesId} 0 R /MediaBox [0 0 {F(PageWidth)} {F(PageHeight)}] " +
                  $"/Resources << /Font << /F1 {f1} 0 R /F2 {f2} 0 R /F3 {f3} 0 R >> >> /Contents {pageId + 1} 0 R >>\nendobj\n");

            var raw = latin1.GetBytes(content.ToString());
            byte[] compressed;
            using (var cms = new MemoryStream())
            {
                using (var z = new ZLibStream(cms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(raw, 0, raw.Length);
                compressed = cms.ToArray();
            }
            BeginObj();
            Write($"<< /Length {compressed.Length} /Filter /FlateDecode >>\nstream\n");
            ms.Write(compressed, 0, compressed.Length);
            Write("\nendstream\nendobj\n");
        }

        // xref tablosu: her satır tam 20 byte olmalı
        var xrefPos = ms.Position;
        Write($"xref\n0 {offsets.Count}\n");
        Write("0000000000 65535 f \n");
        for (var i = 1; i < offsets.Count; i++) Write($"{offsets[i]:D10} 00000 n \n");
        Write($"trailer\n<< /Size {offsets.Count} /Root {catalogId} 0 R /Info {infoId} 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
        return ms.ToArray();
    }

    // Adobe Core14 AFM genişlikleri (karakter 32..126), 1/1000 em
    private static readonly int[] HelveticaWidths =
    [
        278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
        1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
        333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556,
        556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584
    ];

    private static readonly int[] HelveticaBoldWidths =
    [
        278, 333, 474, 556, 556, 889, 722, 238, 333, 333, 389, 584, 278, 333, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 333, 333, 584, 584, 584, 611,
        975, 722, 722, 722, 722, 667, 611, 778, 722, 278, 556, 722, 611, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 333, 278, 333, 584, 556,
        333, 556, 611, 556, 611, 556, 333, 611, 611, 278, 278, 556, 278, 889, 611, 611,
        611, 611, 389, 556, 333, 611, 556, 778, 556, 556, 500, 389, 280, 389, 584
    ];
}
