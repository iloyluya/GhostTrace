using System.Text;

namespace GhostTrace.Api.Services.Binary;

public sealed record FileSignature(
    string Name,
    string Mime,
    string Category,
    string[] Extensions,
    int Offset,
    byte[] Magic,
    bool Executable = false,
    byte[]? SecondaryMagic = null,
    int SecondaryOffset = 0);

public sealed record SignatureMatch(
    string TypeName,
    string Mime,
    string Category,
    bool Recognized,
    bool ExtensionMismatch,
    bool PotentiallyDangerous,
    string MagicHex,
    string[] ExpectedExtensions,
    string Explanation);

/// <summary>
/// "Magic number" tabanlı gerçek format tespiti. Dosya uzantısına güvenilmez;
/// ilk byte'lar bilinen imzalarla karşılaştırılır.
/// </summary>
public static class FileSignatureDetector
{
    private static byte[] A(string s) => Encoding.ASCII.GetBytes(s);

    public static readonly IReadOnlyList<FileSignature> Signatures =
    [
        new("PNG Image", "image/png", "Image", ["png"], 0, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
        new("JPEG Image", "image/jpeg", "Image", ["jpg", "jpeg", "jfif"], 0, [0xFF, 0xD8, 0xFF]),
        new("GIF Image", "image/gif", "Image", ["gif"], 0, A("GIF87a")),
        new("GIF Image", "image/gif", "Image", ["gif"], 0, A("GIF89a")),
        new("WEBP Image", "image/webp", "Image", ["webp"], 0, A("RIFF"), SecondaryMagic: A("WEBP"), SecondaryOffset: 8),
        new("TIFF Image", "image/tiff", "Image", ["tif", "tiff"], 0, [0x49, 0x49, 0x2A, 0x00]),
        new("TIFF Image", "image/tiff", "Image", ["tif", "tiff"], 0, [0x4D, 0x4D, 0x00, 0x2A]),
        new("PDF Document", "application/pdf", "Document", ["pdf"], 0, A("%PDF-")),
        new("Rich Text Format", "application/rtf", "Document", ["rtf"], 0, A("{\\rtf")),
        new("OLE2 Compound File (DOC/XLS/MSG)", "application/x-ole-storage", "Document", ["doc", "xls", "ppt", "msg"], 0, [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]),
        new("ZIP Archive", "application/zip", "Archive", ["zip", "docx", "xlsx", "pptx", "jar", "apk", "odt", "ods"], 0, [0x50, 0x4B, 0x03, 0x04]),
        new("ZIP Archive (empty)", "application/zip", "Archive", ["zip"], 0, [0x50, 0x4B, 0x05, 0x06]),
        new("RAR Archive", "application/vnd.rar", "Archive", ["rar"], 0, [0x52, 0x61, 0x72, 0x21, 0x1A, 0x07]),
        new("7-Zip Archive", "application/x-7z-compressed", "Archive", ["7z"], 0, [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C]),
        new("GZIP Archive", "application/gzip", "Archive", ["gz", "tgz"], 0, [0x1F, 0x8B]),
        new("Windows PE Executable", "application/vnd.microsoft.portable-executable", "Executable", ["exe", "dll", "sys", "scr", "ocx", "cpl"], 0, [0x4D, 0x5A], Executable: true),
        new("ELF Executable", "application/x-elf", "Executable", ["elf", "so", "bin", "o"], 0, [0x7F, 0x45, 0x4C, 0x46], Executable: true),
        new("Mach-O Executable", "application/x-mach-binary", "Executable", ["macho", "dylib"], 0, [0xCF, 0xFA, 0xED, 0xFE], Executable: true),
        new("Mach-O Executable", "application/x-mach-binary", "Executable", ["macho", "dylib"], 0, [0xFE, 0xED, 0xFA, 0xCE], Executable: true),
        new("Java Class File", "application/java-vm", "Executable", ["class"], 0, [0xCA, 0xFE, 0xBA, 0xBE], Executable: true),
        new("Windows Shortcut (LNK)", "application/x-ms-shortcut", "System", ["lnk"], 0, [0x4C, 0x00, 0x00, 0x00, 0x01, 0x14, 0x02, 0x00]),
        new("Windows Event Log (EVTX)", "application/x-evtx", "Log", ["evtx"], 0, A("ElfFile\0")),
        new("SQLite Database", "application/vnd.sqlite3", "Database", ["db", "sqlite", "sqlite3"], 0, A("SQLite format 3\0")),
        new("PCAP Capture", "application/vnd.tcpdump.pcap", "Network", ["pcap", "cap"], 0, [0xD4, 0xC3, 0xB2, 0xA1]),
        new("PCAP Capture", "application/vnd.tcpdump.pcap", "Network", ["pcap", "cap"], 0, [0xA1, 0xB2, 0xC3, 0xD4]),
        new("PCAP-NG Capture", "application/x-pcapng", "Network", ["pcapng"], 0, [0x0A, 0x0D, 0x0D, 0x0A]),
        new("MP3 Audio (ID3)", "audio/mpeg", "Media", ["mp3"], 0, A("ID3")),
        new("WAV Audio", "audio/wav", "Media", ["wav"], 0, A("RIFF"), SecondaryMagic: A("WAVE"), SecondaryOffset: 8),
        new("AVI Video", "video/x-msvideo", "Media", ["avi"], 0, A("RIFF"), SecondaryMagic: A("AVI "), SecondaryOffset: 8),
        new("MP4/ISO Media", "video/mp4", "Media", ["mp4", "m4a", "mov", "heic"], 4, A("ftyp")),
        new("Shell Script", "text/x-shellscript", "Script", ["sh", "bash", "py", "pl"], 0, A("#!"), Executable: true),
        new("XML Document", "application/xml", "Text", ["xml", "svg", "config", "xaml"], 0, A("<?xml")),
        new("BMP Image", "image/bmp", "Image", ["bmp"], 0, A("BM")),
    ];

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "txt", "log", "csv", "tsv", "json", "md", "xml", "html", "htm", "ini", "cfg", "conf", "yaml", "yml",
        "ps1", "bat", "cmd", "sh", "py", "js", "ts", "cs", "java", "c", "h", "cpp", "sql", "css", "eml", "reg", "vbs", "svg", ""
    };

    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "dll", "sys", "scr", "com", "bat", "cmd", "ps1", "vbs", "vbe", "js", "jse", "wsf", "hta",
        "msi", "jar", "sh", "cpl", "ocx", "lnk", "reg", "class", "elf", "so", "dylib", "apk", "php", "phtml", "asp", "aspx", "jsp"
    };

    /// <summary>Uzantısı binary bir format olan ama içeriği metin olan dosyalar uyumsuz sayılır.</summary>
    private static readonly HashSet<string> BinaryExtensions =
        new(Signatures.Where(s => s.Category != "Text" && s.Category != "Script").SelectMany(s => s.Extensions), StringComparer.OrdinalIgnoreCase);

    public static SignatureMatch Detect(ReadOnlySpan<byte> header, string claimedExtension)
    {
        var ext = claimedExtension.TrimStart('.').ToLowerInvariant();
        var magicHex = Convert.ToHexString(header[..Math.Min(16, header.Length)]);
        var dangerousExt = DangerousExtensions.Contains(ext);

        if (header.Length == 0)
            return new SignatureMatch("Empty file", "application/octet-stream", "Unknown", false, false, dangerousExt, "", [], "Dosya boş; imza yok.");

        foreach (var sig in Signatures)
        {
            if (!Matches(header, sig.Offset, sig.Magic)) continue;
            if (sig.SecondaryMagic is not null && !Matches(header, sig.SecondaryOffset, sig.SecondaryMagic)) continue;

            // "BM" ve "#!" gibi kısa imzalar için ek doğrulama
            if (sig.Name == "BMP Image" && !(header.Length >= 14 && ext is "bmp" or "dib")) continue;

            var mismatch = ext.Length > 0 && !sig.Extensions.Contains(ext);
            var explanation = mismatch
                ? $"Uzantı .{ext} ancak dosya imzası {sig.Name} ({Convert.ToHexString(sig.Magic)} @ {sig.Offset}). Dosya gizlenmiş olabilir."
                : $"İmza {Convert.ToHexString(sig.Magic)} @ offset {sig.Offset} → {sig.Name}.";
            return new SignatureMatch(sig.Name, sig.Mime, sig.Category, true, mismatch,
                sig.Executable || dangerousExt, magicHex, sig.Extensions, explanation);
        }

        // BOM veya yazdırılabilir içerik → metin
        var text = ClassifyText(header);
        if (text is not null)
        {
            var mismatch = BinaryExtensions.Contains(ext) && !TextExtensions.Contains(ext);
            var looksHtml = LooksLike(header, "<!doctype html") || LooksLike(header, "<html");
            var name = looksHtml ? "HTML Document" : text;
            return new SignatureMatch(name, looksHtml ? "text/html" : "text/plain", "Text", true, mismatch,
                dangerousExt, magicHex, ["txt", "log", "csv", "json"],
                mismatch
                    ? $"Uzantı .{ext} binary bir formatı ifade ediyor ancak içerik düz metin."
                    : "Bilinen binary imza yok; içerik yazdırılabilir metin.");
        }

        return new SignatureMatch("Unknown binary", "application/octet-stream", "Unknown", false, false,
            dangerousExt, magicHex, [],
            "Desteklenmeyen / tanınmayan format: imza veritabanında eşleşme bulunamadı.");
    }

    private static bool Matches(ReadOnlySpan<byte> data, int offset, byte[] magic) =>
        data.Length >= offset + magic.Length && data.Slice(offset, magic.Length).SequenceEqual(magic);

    private static bool LooksLike(ReadOnlySpan<byte> data, string prefix)
    {
        var start = 0;
        while (start < data.Length && (data[start] is (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t' or 0xEF or 0xBB or 0xBF)) start++;
        if (data.Length - start < prefix.Length) return false;
        for (var i = 0; i < prefix.Length; i++)
            if (char.ToLowerInvariant((char)data[start + i]) != prefix[i]) return false;
        return true;
    }

    /// <summary>Metin kodlamasını tahmin eder; binary ise null döndürür.</summary>
    internal static string? ClassifyText(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) return "UTF-8 Text (BOM)";
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) return "UTF-16 LE Text";
        if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF) return "UTF-16 BE Text";

        var printable = 0;
        foreach (var b in data)
        {
            if (b == 0) return null; // NUL byte → büyük olasılıkla binary
            if (b is 9 or 10 or 13 || (b >= 32 && b < 127) || b >= 0x80) printable++;
        }
        if ((double)printable / data.Length < 0.95) return null;

        try
        {
            // Sondaki yarım UTF-8 dizisini tolere etmek için son 3 byte'ı kırp
            var probe = data.Length > 4 ? data[..^3] : data;
            new UTF8Encoding(false, true).GetString(probe);
            return "ASCII/UTF-8 Text";
        }
        catch (DecoderFallbackException)
        {
            return "Extended ASCII Text";
        }
    }
}
