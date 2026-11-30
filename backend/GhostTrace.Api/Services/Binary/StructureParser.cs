using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using GhostTrace.Api.Services.Hashing;

namespace GhostTrace.Api.Services.Binary;

public sealed record StructureField(string Name, string Value);

public sealed record PeSection(string Name, uint VirtualAddress, uint VirtualSize, uint RawOffset, uint RawSize);

public sealed record ArchiveEntry(string Name, long Size, long CompressedSize, DateTime? LastWriteUtc);

public sealed class FileStructure
{
    public string Format { get; set; } = "";
    public List<StructureField> Fields { get; set; } = [];
    public List<PeSection> Sections { get; set; } = [];
    public List<ArchiveEntry> ArchiveEntries { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public DateTime? EmbeddedTimestamp { get; set; }
    public string? EmbeddedTimestampSource { get; set; }
    public string? RefinedType { get; set; }
}

/// <summary>
/// Dosya başlıklarını byte düzeyinde ayrıştırır (PE/COFF, ELF, PNG, PDF, ZIP).
/// İçerik ASLA çalıştırılmaz veya arşivden çıkarılmaz; yalnızca okunur.
/// </summary>
public static class StructureParser
{
    public const int MaxArchiveEntries = 300;

    public static async Task<FileStructure?> ParseAsync(string path, string detectedType, CancellationToken ct = default)
    {
        try
        {
            if (detectedType.StartsWith("Windows PE")) return await ParsePeAsync(path, ct);
            if (detectedType.StartsWith("ELF")) return ParseElf(await BinaryInspector.ReadHeaderAsync(path, 64, ct));
            if (detectedType.StartsWith("PNG")) return ParsePng(await BinaryInspector.ReadHeaderAsync(path, 64, ct));
            if (detectedType.StartsWith("PDF")) return await ParsePdfAsync(path, ct);
            if (detectedType.StartsWith("ZIP")) return ParseZip(path);
            if (detectedType.StartsWith("JPEG")) return await ParseJpegAsync(path, ct);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or EndOfStreamException or ArgumentException)
        {
            return new FileStructure { Format = detectedType, Warnings = { $"Yapı ayrıştırılamadı: {ex.Message}" } };
        }
        return null;
    }

    // ---------------------------------------------------------------- PE / COFF
    public static async Task<FileStructure> ParsePeAsync(string path, CancellationToken ct)
    {
        await using var fs = HashService.OpenForRead(path);
        var s = new FileStructure { Format = "PE/COFF" };
        var dos = new byte[64];
        if (await fs.ReadAtLeastAsync(dos, 64, throwOnEndOfStream: false, ct) < 64)
        {
            s.Warnings.Add("DOS başlığı eksik (64 byte'tan kısa).");
            return s;
        }
        return ParsePe(dos, fs, s);
    }

    internal static FileStructure ParsePe(byte[] dos, Stream fs, FileStructure s)
    {
        var eLfanew = BinaryPrimitives.ReadInt32LittleEndian(dos.AsSpan(0x3C));
        s.Fields.Add(new("e_magic", "MZ (0x5A4D)"));
        s.Fields.Add(new("e_lfanew", $"0x{eLfanew:X}"));
        if (eLfanew <= 0 || eLfanew > fs.Length - 24 || eLfanew > 16 * 1024 * 1024)
        {
            s.Warnings.Add("e_lfanew geçersiz; PE başlığı bulunamadı (yalnızca DOS stub olabilir).");
            return s;
        }

        fs.Seek(eLfanew, SeekOrigin.Begin);
        var nt = new byte[24];
        fs.ReadExactly(nt);
        if (!(nt[0] == 'P' && nt[1] == 'E' && nt[2] == 0 && nt[3] == 0))
        {
            s.Warnings.Add("PE\\0\\0 imzası eksik.");
            return s;
        }

        var machine = BinaryPrimitives.ReadUInt16LittleEndian(nt.AsSpan(4));
        var sections = BinaryPrimitives.ReadUInt16LittleEndian(nt.AsSpan(6));
        var timestamp = BinaryPrimitives.ReadUInt32LittleEndian(nt.AsSpan(8));
        var optSize = BinaryPrimitives.ReadUInt16LittleEndian(nt.AsSpan(20));
        var characteristics = BinaryPrimitives.ReadUInt16LittleEndian(nt.AsSpan(22));

        s.Fields.Add(new("Machine", machine switch
        {
            0x014C => "x86 (0x014C)",
            0x8664 => "x64 (0x8664)",
            0xAA64 => "ARM64 (0xAA64)",
            0x01C4 => "ARMv7 (0x01C4)",
            _ => $"0x{machine:X4}"
        }));
        s.Fields.Add(new("NumberOfSections", sections.ToString()));
        var compiled = DateTime.UnixEpoch.AddSeconds(timestamp);
        s.Fields.Add(new("TimeDateStamp", $"0x{timestamp:X8} ({compiled:yyyy-MM-dd HH:mm:ss} UTC)"));
        s.Fields.Add(new("Characteristics", $"0x{characteristics:X4}{((characteristics & 0x2000) != 0 ? " [DLL]" : "")}{((characteristics & 0x0002) != 0 ? " [EXECUTABLE_IMAGE]" : "")}"));
        if (timestamp > 0 && compiled.Year is > 1990 and < 2100)
        {
            s.EmbeddedTimestamp = compiled;
            s.EmbeddedTimestampSource = "PE TimeDateStamp (derleme zamanı)";
        }
        else s.Warnings.Add("Derleme zaman damgası anlamsız (sıfırlanmış/oynanmış olabilir).");

        if (optSize >= 70)
        {
            var opt = new byte[Math.Min((int)optSize, 240)];
            fs.ReadExactly(opt);
            var magic = BinaryPrimitives.ReadUInt16LittleEndian(opt);
            s.Fields.Add(new("OptionalHeader.Magic", magic switch { 0x10B => "PE32", 0x20B => "PE32+ (64-bit)", _ => $"0x{magic:X}" }));
            var entry = BinaryPrimitives.ReadUInt32LittleEndian(opt.AsSpan(16));
            s.Fields.Add(new("AddressOfEntryPoint", $"0x{entry:X8}"));
            var subsystem = BinaryPrimitives.ReadUInt16LittleEndian(opt.AsSpan(68));
            s.Fields.Add(new("Subsystem", subsystem switch { 2 => "Windows GUI", 3 => "Windows Console", 1 => "Native", _ => subsystem.ToString() }));
            s.RefinedType = (characteristics & 0x2000) != 0 ? "Windows PE DLL" : "Windows PE Executable";
            fs.Seek(eLfanew + 24 + optSize, SeekOrigin.Begin);
        }

        var sectionCount = Math.Min((int)sections, 96);
        var sec = new byte[40];
        for (var i = 0; i < sectionCount; i++)
        {
            if (fs.ReadAtLeast(sec, 40, throwOnEndOfStream: false) < 40) { s.Warnings.Add("Bölüm tablosu kesik."); break; }
            var name = Encoding.ASCII.GetString(sec, 0, 8).TrimEnd('\0');
            s.Sections.Add(new PeSection(name,
                BinaryPrimitives.ReadUInt32LittleEndian(sec.AsSpan(12)),
                BinaryPrimitives.ReadUInt32LittleEndian(sec.AsSpan(8)),
                BinaryPrimitives.ReadUInt32LittleEndian(sec.AsSpan(20)),
                BinaryPrimitives.ReadUInt32LittleEndian(sec.AsSpan(16))));
        }
        if (s.Sections.Any(x => x.Name.StartsWith("UPX", StringComparison.OrdinalIgnoreCase)))
            s.Warnings.Add("UPX bölümü bulundu: dosya paketlenmiş (packed) olabilir.");
        return s;
    }

    // ---------------------------------------------------------------- ELF
    public static FileStructure ParseElf(byte[] h)
    {
        var s = new FileStructure { Format = "ELF" };
        if (h.Length < 20) { s.Warnings.Add("ELF başlığı kesik."); return s; }
        s.Fields.Add(new("Class", h[4] == 2 ? "ELF64" : h[4] == 1 ? "ELF32" : $"?({h[4]})"));
        var little = h[5] == 1;
        s.Fields.Add(new("Endianness", little ? "Little-endian" : "Big-endian"));
        var type = little ? BinaryPrimitives.ReadUInt16LittleEndian(h.AsSpan(16)) : BinaryPrimitives.ReadUInt16BigEndian(h.AsSpan(16));
        s.Fields.Add(new("Type", type switch { 1 => "Relocatable", 2 => "Executable", 3 => "Shared object / PIE", 4 => "Core dump", _ => type.ToString() }));
        var machine = little ? BinaryPrimitives.ReadUInt16LittleEndian(h.AsSpan(18)) : BinaryPrimitives.ReadUInt16BigEndian(h.AsSpan(18));
        s.Fields.Add(new("Machine", machine switch { 0x3E => "x86-64", 0x03 => "x86", 0xB7 => "AArch64", 0x28 => "ARM", _ => $"0x{machine:X}" }));
        return s;
    }

    // ---------------------------------------------------------------- PNG
    public static FileStructure ParsePng(byte[] h)
    {
        var s = new FileStructure { Format = "PNG" };
        if (h.Length >= 33 && Encoding.ASCII.GetString(h, 12, 4) == "IHDR")
        {
            var w = BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(16));
            var hh = BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(20));
            s.Fields.Add(new("Width", w.ToString()));
            s.Fields.Add(new("Height", hh.ToString()));
            s.Fields.Add(new("BitDepth", h[24].ToString()));
            s.Fields.Add(new("ColorType", h[25] switch { 0 => "Grayscale", 2 => "RGB", 3 => "Palette", 4 => "Gray+Alpha", 6 => "RGBA", _ => h[25].ToString() }));
        }
        else s.Warnings.Add("IHDR parçası beklenen konumda değil.");
        return s;
    }

    // ---------------------------------------------------------------- JPEG
    public static async Task<FileStructure> ParseJpegAsync(string path, CancellationToken ct)
    {
        var s = new FileStructure { Format = "JPEG" };
        var h = await BinaryInspector.ReadHeaderAsync(path, 4096, ct);
        // APP1 içinde "Exif\0\0" ara
        var exifIdx = h.AsSpan().IndexOf("Exif\0\0"u8);
        s.Fields.Add(new("EXIF", exifIdx >= 0 ? $"Var (offset 0x{exifIdx:X})" : "Yok"));
        for (var i = 2; i + 9 < h.Length; i++)
        {
            if (h[i] == 0xFF && h[i + 1] is 0xC0 or 0xC2)
            {
                s.Fields.Add(new("Height", BinaryPrimitives.ReadUInt16BigEndian(h.AsSpan(i + 5)).ToString()));
                s.Fields.Add(new("Width", BinaryPrimitives.ReadUInt16BigEndian(h.AsSpan(i + 7)).ToString()));
                break;
            }
        }
        return s;
    }

    // ---------------------------------------------------------------- PDF
    public static async Task<FileStructure> ParsePdfAsync(string path, CancellationToken ct)
    {
        var s = new FileStructure { Format = "PDF" };
        var h = await BinaryInspector.ReadHeaderAsync(path, 1024, ct);
        var header = Encoding.ASCII.GetString(h, 0, Math.Min(16, h.Length));
        var line = header.Split('\n', '\r')[0];
        s.Fields.Add(new("Version", line.Replace("%PDF-", "")));

        await using var fs = HashService.OpenForRead(path);
        var tailLen = (int)Math.Min(2048, fs.Length);
        fs.Seek(-tailLen, SeekOrigin.End);
        var tail = new byte[tailLen];
        await fs.ReadExactlyAsync(tail, ct);
        var tailText = Encoding.ASCII.GetString(tail);
        s.Fields.Add(new("%%EOF", tailText.Contains("%%EOF") ? "Var" : "Yok (dosya kesik olabilir)"));

        var all = Encoding.ASCII.GetString(h) + tailText;
        if (all.Contains("/JavaScript") || all.Contains("/JS")) s.Warnings.Add("PDF JavaScript içeriyor olabilir.");
        if (all.Contains("/Launch")) s.Warnings.Add("PDF /Launch eylemi içeriyor.");
        return s;
    }

    // ---------------------------------------------------------------- ZIP
    public static FileStructure ParseZip(string path)
    {
        var s = new FileStructure { Format = "ZIP" };
        using var fs = HashService.OpenForRead(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);
        long totalUncompressed = 0, totalCompressed = 0;
        var count = 0;
        foreach (var e in zip.Entries)
        {
            count++;
            totalUncompressed += e.Length;
            totalCompressed += e.CompressedLength;
            if (s.ArchiveEntries.Count < MaxArchiveEntries)
                s.ArchiveEntries.Add(new ArchiveEntry(e.FullName, e.Length, e.CompressedLength,
                    // DOS zaman damgası saat dilimi içermez; uygulama genelindeki kural gereği olduğu gibi UTC kabul edilir.
                    e.LastWriteTime.Year > 1980 ? DateTime.SpecifyKind(e.LastWriteTime.DateTime, DateTimeKind.Utc) : null));

            if (e.FullName.Contains("..") || e.FullName.StartsWith('/') || e.FullName.Contains(":\\"))
                s.Warnings.Add($"Zip-slip riski: '{e.FullName}' arşiv dışına yol içeriyor.");
        }
        s.Fields.Add(new("Entries", count.ToString()));
        s.Fields.Add(new("UncompressedTotal", $"{totalUncompressed:N0} B"));
        s.Fields.Add(new("CompressedTotal", $"{totalCompressed:N0} B"));
        if (count > MaxArchiveEntries) s.Warnings.Add($"Yalnızca ilk {MaxArchiveEntries} girdi listelendi.");
        if (totalCompressed > 0 && totalUncompressed / (double)totalCompressed > 100)
            s.Warnings.Add("Sıkıştırma oranı > 100:1 — zip bomb şüphesi. Arşiv çıkarılmadı.");

        var names = s.ArchiveEntries.Select(x => x.Name).ToList();
        if (names.Contains("[Content_Types].xml"))
        {
            s.RefinedType = names.Any(n => n.StartsWith("word/")) ? "Office Open XML (DOCX)"
                : names.Any(n => n.StartsWith("xl/")) ? "Office Open XML (XLSX)"
                : names.Any(n => n.StartsWith("ppt/")) ? "Office Open XML (PPTX)" : "Office Open XML";
        }
        else if (names.Contains("META-INF/MANIFEST.MF")) s.RefinedType = "Java Archive (JAR)";
        else if (names.Contains("AndroidManifest.xml")) s.RefinedType = "Android Package (APK)";

        var exec = s.ArchiveEntries.Where(e => e.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                                             || e.Name.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
                                             || e.Name.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
                                             || e.Name.EndsWith(".js", StringComparison.OrdinalIgnoreCase)).Take(5).ToList();
        foreach (var e in exec) s.Warnings.Add($"Arşiv çalıştırılabilir içerik barındırıyor: {e.Name}");

        var newest = s.ArchiveEntries.Where(e => e.LastWriteUtc.HasValue).MaxBy(e => e.LastWriteUtc);
        if (newest is not null)
        {
            s.EmbeddedTimestamp = newest.LastWriteUtc;
            s.EmbeddedTimestampSource = $"ZIP girdisi en son değişiklik ({newest.Name})";
        }
        return s;
    }
}
