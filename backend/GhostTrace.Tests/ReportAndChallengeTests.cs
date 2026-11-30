using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using GhostTrace.Api.Services.Binary;
using GhostTrace.Api.Services.Challenges;
using GhostTrace.Api.Services.Reports;

namespace GhostTrace.Tests;

public class PdfDocumentWriterTests
{
    [Fact]
    public void Build_ProducesValidStructure_WithCorrectXrefOffsets()
    {
        var pdf = new PdfDocumentWriter { Title = "Test (rapor)" };
        pdf.AddPage();
        pdf.Text(40, 60, "Merhaba GhostTrace", PdfFont.Bold, 14);
        pdf.AddPage();
        pdf.Rect(40, 40, 100, 20, PdfColor.Hex("14B8A6"));
        var bytes = pdf.Build();
        var text = Encoding.Latin1.GetString(bytes);

        Assert.StartsWith("%PDF-1.4", text);
        Assert.EndsWith("%%EOF\n", text);
        Assert.Equal(2, pdf.PageCount);
        Assert.Contains("/Count 2", text);

        // startxref gerçekten "xref" kelimesini göstermeli
        var startXref = int.Parse(Regex.Match(text, @"startxref\n(\d+)").Groups[1].Value);
        Assert.Equal("xref", text.Substring(startXref, 4));

        // Her xref girdisi bir "N 0 obj" başlangıcını göstermeli
        var offsets = Regex.Matches(text, @"(\d{10}) 00000 n").Select(m => int.Parse(m.Groups[1].Value)).ToList();
        Assert.NotEmpty(offsets);
        for (var i = 0; i < offsets.Count; i++)
            Assert.StartsWith($"{i + 1} 0 obj", text[offsets[i]..]);
    }

    [Fact]
    public void ContentStreams_AreFlateCompressed_AndDecodable()
    {
        var pdf = new PdfDocumentWriter();
        pdf.AddPage();
        pdf.Text(10, 10, "a(b)c\\d");
        var bytes = pdf.Build();
        var text = Encoding.Latin1.GetString(bytes);
        var m = Regex.Match(text, @"/Length (\d+) /Filter /FlateDecode >>\nstream\n");
        Assert.True(m.Success);
        var start = m.Index + m.Length;
        var len = int.Parse(m.Groups[1].Value);

        using var z = new ZLibStream(new MemoryStream(bytes, start, len), CompressionMode.Decompress);
        using var r = new StreamReader(z, Encoding.Latin1);
        var content = r.ReadToEnd();
        Assert.Contains(@"(a\(b\)c\\d) Tj", content); // parantez ve ters bölü kaçışı
    }

    [Fact]
    public void TurkishCharacters_AreEncodedAndComposed()
    {
        Assert.Equal("Sorusturma Gunlugu", PdfDocumentWriter.Decompose("Soruşturma Gunluğu").Replace('ğ', 'g'));
        Assert.Equal(0x82, PdfDocumentWriter.EncodeChar('ı'));
        Assert.Equal(0xE7, PdfDocumentWriter.EncodeChar('ç'));

        var pdf = new PdfDocumentWriter();
        pdf.AddPage();
        pdf.Text(10, 10, "İŞĞ");
        var text = Encoding.Latin1.GetString(pdf.Build());
        Assert.Contains("/Differences [128 /breve /dotaccent /dotlessi]", text);
    }

    [Fact]
    public void Wrap_SplitsLongTextWithinWidth()
    {
        var lines = PdfDocumentWriter.Wrap("bir iki üç dört beş altı yedi sekiz dokuz on", PdfFont.Regular, 10, 60);
        Assert.True(lines.Count > 1);
        Assert.All(lines, l => Assert.True(PdfDocumentWriter.Measure(l, PdfFont.Regular, 10) <= 60.01));

        // Boşluksuz uzun hash karakter bazında bölünür
        var hash = new string('a', 64);
        Assert.All(PdfDocumentWriter.Wrap(hash, PdfFont.Mono, 8, 100), l => Assert.True(PdfDocumentWriter.Measure(l, PdfFont.Mono, 8) <= 100));
    }
}

public class ChallengeTests
{
    [Fact]
    public void Catalog_HasAtLeastThreeScenarios_WithArtifacts()
    {
        Assert.True(ChallengeCatalog.All.Count >= 3);
        foreach (var c in ChallengeCatalog.All)
        {
            Assert.NotEmpty(c.Tasks);
            Assert.NotEmpty(ChallengeArtifacts.For(c.Id));
            Assert.All(c.Tasks, t => Assert.NotEmpty(t.AcceptedAnswers()));
        }
    }

    [Theory]
    [InlineData(" 185.220.101.47 ", true)]
    [InlineData("\"185.220.101.47\"", true)]
    [InlineData("185.220.101.4", false)]
    [InlineData("", false)]
    public void IsCorrect_NormalisesAnswers(string answer, bool expected)
    {
        var task = ChallengeCatalog.Find("night-owl")!.Tasks.Single(t => t.Id == "attacker-ip");
        Assert.Equal(expected, ChallengeCatalog.IsCorrect(task, answer));
    }

    [Theory]
    [InlineData(20, 0, false, 20)]
    [InlineData(20, 1, false, 16)]
    [InlineData(20, 10, false, 8)]   // en az %40
    [InlineData(20, 0, true, 14)]    // ipucu -%30
    [InlineData(25, 2, true, 11)]
    public void Score_AppliesPenalties(int basePoints, int wrong, bool hint, int expected) =>
        Assert.Equal(expected, ChallengeCatalog.Score(basePoints, wrong, hint));

    [Fact]
    public void SilentExfil_JpgIsActuallyZip_WithTwoEntries()
    {
        var jpg = ChallengeArtifacts.For("silent-exfil").Single(a => a.FileName == "holiday_photo.jpg");
        var sig = FileSignatureDetector.Detect(jpg.Content, "jpg");
        Assert.Equal("ZIP Archive", sig.TypeName);
        Assert.True(sig.ExtensionMismatch);
        using var zip = new ZipArchive(new MemoryStream(jpg.Content));
        Assert.Equal(2, zip.Entries.Count);
    }

    [Fact]
    public void BrokenChain_ManifestMatchesAllFilesExceptTamperedOne()
    {
        var files = ChallengeArtifacts.For("broken-chain");
        var manifest = Encoding.UTF8.GetString(files.Single(f => f.FileName == "custody_manifest.txt").Content);
        var recorded = Regex.Matches(manifest, @"^([0-9a-f]{64})  (\S+)$", RegexOptions.Multiline)
            .ToDictionary(m => m.Groups[2].Value, m => m.Groups[1].Value);

        Assert.Equal(4, recorded.Count);
        var mismatched = files.Where(f => recorded.ContainsKey(f.FileName) && recorded[f.FileName] != f.Sha256).Select(f => f.FileName).ToList();
        Assert.Equal(["badge_access.csv"], mismatched);

        var tampered = files.Single(f => f.FileName == "badge_access.csv");
        Assert.Equal(ChallengeArtifacts.BrokenChainTamperedHashPrefix, Convert.ToHexString(SHA256.HashData(tampered.Content)).ToLowerInvariant()[..8]);
    }

    [Fact]
    public void BrokenChain_GeneratedPdfAndPng_HaveValidSignatures()
    {
        var files = ChallengeArtifacts.For("broken-chain");
        Assert.Equal("PDF Document", FileSignatureDetector.Detect(files.Single(f => f.FileName.EndsWith(".pdf")).Content, "pdf").TypeName);
        Assert.Equal("PNG Image", FileSignatureDetector.Detect(files.Single(f => f.FileName.EndsWith(".png")).Content, "png").TypeName);
    }

    [Fact]
    public void PdfWriter_WithFixedCreationDate_IsByteForByteDeterministic()
    {
        byte[] Make()
        {
            var w = new PdfDocumentWriter { CreationDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
            w.AddPage();
            w.Text(10, 10, "Aynı içerik → aynı hash");
            return w.Build();
        }
        Assert.Equal(SHA256.HashData(Make()), SHA256.HashData(Make()));
    }

    [Fact]
    public void Artifacts_AreDeterministic()
    {
        // Aynı süreç içinde önbellekten gelir; içerik hash'leri sabit kalmalı
        var a = ChallengeArtifacts.For("web-shell").Select(x => x.Sha256).ToList();
        var b = ChallengeArtifacts.For("web-shell").Select(x => x.Sha256).ToList();
        Assert.Equal(a, b);
    }
}
