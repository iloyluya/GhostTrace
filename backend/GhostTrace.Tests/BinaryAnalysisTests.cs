using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using GhostTrace.Api.Infrastructure;
using GhostTrace.Api.Services.Binary;
using GhostTrace.Api.Services.Challenges;

namespace GhostTrace.Tests;

public class FileSignatureDetectorTests
{
    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0 }, "png", "PNG Image", false)]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10 }, "jpg", "JPEG Image", false)]
    [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37 }, "pdf", "PDF Document", false)]
    [InlineData(new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00 }, "jpg", "ZIP Archive", true)]
    [InlineData(new byte[] { 0x4D, 0x5A, 0x90, 0x00 }, "txt", "Windows PE Executable", true)]
    [InlineData(new byte[] { 0x7F, 0x45, 0x4C, 0x46, 2, 1 }, "", "ELF Executable", false)]
    public void Detect_RecognisesMagicNumbers(byte[] header, string ext, string expectedType, bool mismatch)
    {
        var m = FileSignatureDetector.Detect(header, ext);
        Assert.True(m.Recognized);
        Assert.Equal(expectedType, m.TypeName);
        Assert.Equal(mismatch, m.ExtensionMismatch);
    }

    [Fact]
    public void Detect_ExecutableIsMarkedDangerous()
    {
        var m = FileSignatureDetector.Detect([0x4D, 0x5A, 0x90, 0x00], "exe");
        Assert.True(m.PotentiallyDangerous);
        Assert.False(m.ExtensionMismatch);
    }

    [Fact]
    public void Detect_PlainText()
    {
        var m = FileSignatureDetector.Detect(Encoding.UTF8.GetBytes("Nov  3 02:14:07 host sshd[1]: hello\n"), "log");
        Assert.Equal("Text", m.Category);
        Assert.False(m.ExtensionMismatch);
    }

    [Fact]
    public void Detect_TextDisguisedAsPng_IsMismatch()
    {
        var m = FileSignatureDetector.Detect(Encoding.ASCII.GetBytes("just some text pretending"), "png");
        Assert.Equal("Text", m.Category);
        Assert.True(m.ExtensionMismatch);
    }

    [Fact]
    public void Detect_UnknownBinary_IsUnsupported()
    {
        var m = FileSignatureDetector.Detect([0x00, 0x13, 0x37, 0x00, 0xAB, 0xCD], "dat");
        Assert.False(m.Recognized);
        Assert.Equal("Unknown", m.Category);
        Assert.Contains("Desteklenmeyen", m.Explanation);
    }

    [Fact]
    public void Detect_SecondaryMagic_WebpVsWav()
    {
        var webp = Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBPVP8 ");
        var wav = Encoding.ASCII.GetBytes("RIFF\0\0\0\0WAVEfmt ");
        Assert.Equal("WEBP Image", FileSignatureDetector.Detect(webp, "webp").TypeName);
        Assert.Equal("WAV Audio", FileSignatureDetector.Detect(wav, "wav").TypeName);
    }
}

public class BinaryInspectorTests
{
    [Fact]
    public async Task ReadHexPage_FormatsRowsAndAscii()
    {
        using var ws = new TempWorkspace();
        var data = Encoding.ASCII.GetBytes("GhostTrace\x00\x01\x02 binary inspector test!");
        var path = ws.WriteFile("a.bin", data);

        var page = await BinaryInspector.ReadHexPageAsync(path, 0, 64, 4096);

        Assert.Equal(data.Length, page.Length);
        Assert.Equal(data.Length, page.FileSize);
        Assert.Equal("47", page.Rows[0].Hex[0]); // 'G'
        Assert.StartsWith("GhostTrace...", page.Rows[0].Ascii);
        Assert.Equal(16, page.Rows[1].Offset);
    }

    [Fact]
    public async Task ReadHexPage_SeeksToOffset_AndClampsLength()
    {
        using var ws = new TempWorkspace();
        var data = Enumerable.Range(0, 1000).Select(i => (byte)i).ToArray();
        var path = ws.WriteFile("b.bin", data);

        var page = await BinaryInspector.ReadHexPageAsync(path, 990, 512, 4096);
        Assert.Equal(10, page.Length);
        Assert.Equal("DE", page.Rows[0].Hex[0]); // 990 % 256 = 222 = 0xDE
    }

    [Fact]
    public async Task ReadHexPage_OffsetOutOfRange_Throws()
    {
        using var ws = new TempWorkspace();
        var path = ws.WriteFile("c.bin", [1, 2, 3]);
        await Assert.ThrowsAsync<ValidationException>(() => BinaryInspector.ReadHexPageAsync(path, 3, 16, 4096));
        await Assert.ThrowsAsync<ValidationException>(() => BinaryInspector.ReadHexPageAsync(path, -1, 16, 4096));
    }

    [Fact]
    public async Task ReadHexPage_EmptyFile_IsUnsupported()
    {
        using var ws = new TempWorkspace();
        var path = ws.WriteFile("empty.bin", []);
        await Assert.ThrowsAsync<UnsupportedFormatException>(() => BinaryInspector.ReadHexPageAsync(path, 0, 16, 4096));
    }

    [Fact]
    public void Entropy_UniformIs8_ConstantIs0()
    {
        var uniform = Enumerable.Repeat(10L, 256).ToArray();
        Assert.Equal(8.0, BinaryInspector.ShannonEntropy(uniform, 2560), 3);
        var constant = new long[256];
        constant[0x41] = 1000;
        Assert.Equal(0.0, BinaryInspector.ShannonEntropy(constant, 1000), 3);
    }

    [Fact]
    public async Task Scan_SinglePass_ComputesHashHistogramAndStrings()
    {
        using var ws = new TempWorkspace();
        var data = Encoding.ASCII.GetBytes("hello\0world\0ab\0longerstring");
        var path = ws.WriteFile("s.bin", data);

        var scan = await BinaryInspector.ScanAsync(path, 4);

        Assert.Equal(data.Length, scan.Length);
        Assert.Equal(3, scan.PrintableStringCount); // "ab" kısa
        Assert.Equal(3, scan.Histogram[0]);
        Assert.True(scan.Entropy is > 0 and < 8);
    }

    [Fact]
    public async Task Search_FindsMatchesAcrossBufferBoundary()
    {
        using var ws = new TempWorkspace();
        var data = new byte[200_000];
        var pattern = Encoding.ASCII.GetBytes("NEEDLE");
        // Biri tampon sınırına (81920) taşacak şekilde yerleştir
        var positions = new[] { 10, 81917, 150_000 };
        foreach (var p in positions) pattern.CopyTo(data, p);
        var path = ws.WriteFile("n.bin", data);

        var hits = await BinaryInspector.SearchAsync(path, pattern, 100);

        Assert.Equal(positions.Select(p => (long)p), hits.Select(h => h.Offset));
    }

    [Fact]
    public async Task ExtractStrings_ReturnsOffsets()
    {
        using var ws = new TempWorkspace();
        var path = ws.WriteFile("x.bin", [0, 0, .. "/bin/bash"u8.ToArray(), 0, 1, .. "sysupd"u8.ToArray(), 0]);
        var strings = await BinaryInspector.ExtractStringsAsync(path, 4, 10);
        Assert.Equal(2, strings.Count);
        Assert.Equal(2, strings[0].Offset);
        Assert.Equal("/bin/bash", strings[0].Value);
        Assert.Equal("sysupd", strings[1].Value);
    }

    [Theory]
    [InlineData("4D 5A 90 00", new byte[] { 0x4D, 0x5A, 0x90, 0x00 })]
    [InlineData("0x50,0x4B", new byte[] { 0x50, 0x4B })]
    [InlineData("cafebabe", new byte[] { 0xCA, 0xFE, 0xBA, 0xBE })]
    public void ParseHexPattern_Accepts_CommonFormats(string input, byte[] expected) =>
        Assert.Equal(expected, BinaryInspector.ParseHexPattern(input));

    [Fact]
    public void ParseHexPattern_RejectsOddLength() =>
        Assert.Throws<ValidationException>(() => BinaryInspector.ParseHexPattern("ABC"));
}

public class StructureParserTests
{
    [Fact]
    public async Task ParsePe_ReadsCoffHeaderAndSections()
    {
        // Minimal PE: DOS başlığı + PE imzası + COFF + PE32+ optional header + 1 bölüm
        var pe = new byte[1024];
        pe[0] = (byte)'M'; pe[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(pe.AsSpan(0x3C), 0x80);
        "PE\0\0"u8.CopyTo(pe.AsSpan(0x80));
        BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(0x84), 0x8664);          // Machine x64
        BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(0x86), 1);               // 1 bölüm
        BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(0x88), 1_762_300_000);    // TimeDateStamp
        BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(0x94), 240);             // SizeOfOptionalHeader
        BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(0x96), 0x0022);          // EXECUTABLE_IMAGE
        BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(0x98), 0x20B);           // PE32+
        BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(0x98 + 68), 3);          // Console
        var sec = 0x98 + 240;
        ".text\0\0\0"u8.CopyTo(pe.AsSpan(sec));
        BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(sec + 8), 0x200);
        BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(sec + 12), 0x1000);

        using var ws = new TempWorkspace();
        var path = ws.WriteFile("t.exe", pe);
        var s = await StructureParser.ParsePeAsync(path, CancellationToken.None);

        Assert.Empty(s.Warnings);
        Assert.Contains(s.Fields, f => f.Name == "Machine" && f.Value.StartsWith("x64"));
        Assert.Contains(s.Fields, f => f.Name == "OptionalHeader.Magic" && f.Value.StartsWith("PE32+"));
        Assert.Contains(s.Fields, f => f.Name == "Subsystem" && f.Value == "Windows Console");
        Assert.Single(s.Sections);
        Assert.Equal(".text", s.Sections[0].Name);
        Assert.Equal(DateTime.UnixEpoch.AddSeconds(1_762_300_000), s.EmbeddedTimestamp);
    }

    [Fact]
    public async Task ParsePe_InvalidLfanew_ProducesWarning()
    {
        var pe = new byte[128];
        pe[0] = (byte)'M'; pe[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(pe.AsSpan(0x3C), 0x7FFF_0000);
        using var ws = new TempWorkspace();
        var s = await StructureParser.ParsePeAsync(ws.WriteFile("bad.exe", pe), CancellationToken.None);
        Assert.NotEmpty(s.Warnings);
    }

    [Fact]
    public void ParseZip_ListsEntriesWithoutExtracting()
    {
        using var ws = new TempWorkspace();
        var path = Path.Combine(ws.Root, "a.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            var e = zip.CreateEntry("docs/secret.txt");
            e.LastWriteTime = new DateTimeOffset(2026, 1, 2, 3, 4, 6, TimeSpan.Zero);
            using (var w = new StreamWriter(e.Open())) w.Write("x");
            zip.CreateEntry("payload.exe");
        }

        var s = StructureParser.ParseZip(path);
        Assert.Equal(2, s.ArchiveEntries.Count);
        Assert.Contains(s.Warnings, w => w.Contains("payload.exe"));
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 6, DateTimeKind.Utc), s.ArchiveEntries[0].LastWriteUtc);
        Assert.Empty(Directory.GetDirectories(ws.Root)); // hiçbir şey çıkarılmadı
    }

    [Fact]
    public void ParsePng_ReadsIhdrFromGeneratedImage()
    {
        var png = PngWriter.Create(12, 7, (_, _) => (1, 2, 3));
        var s = StructureParser.ParsePng(png);
        Assert.Contains(s.Fields, f => f.Name == "Width" && f.Value == "12");
        Assert.Contains(s.Fields, f => f.Name == "Height" && f.Value == "7");
    }

    [Fact]
    public void Crc32_MatchesReferenceValue() =>
        // "123456789" için standart CRC-32 değeri 0xCBF43926
        Assert.Equal(0xCBF43926u, PngWriter.Crc32("123456789"u8) ^ 0xFFFFFFFFu);
}
