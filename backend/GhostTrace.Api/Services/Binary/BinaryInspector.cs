using System.Buffers;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using GhostTrace.Api.Infrastructure;
using GhostTrace.Api.Services.Hashing;

namespace GhostTrace.Api.Services.Binary;

public sealed record HexRow(long Offset, string[] Hex, string Ascii);

public sealed record HexPage(long Offset, int Length, long FileSize, int BytesPerRow, IReadOnlyList<HexRow> Rows);

public sealed record ExtractedString(long Offset, string Value);

public sealed record SearchHit(long Offset, string Context);

/// <summary>Tek geçişte toplanan içerik metrikleri.</summary>
public sealed record ScanResult(
    string Sha256,
    string Md5,
    long Length,
    double Entropy,
    long[] Histogram,
    int PrintableStringCount,
    double ElapsedMs);

/// <summary>
/// Binary dosya inceleme işlemleri. Hepsi FileStream + Seek + sabit tampon ile çalışır;
/// büyük dosyalar belleğe tamamen yüklenmez.
/// </summary>
public static class BinaryInspector
{
    public const int DefaultBytesPerRow = 16;

    /// <summary>Belirli bir offset'ten itibaren hex + ASCII satırları üretir.</summary>
    public static async Task<HexPage> ReadHexPageAsync(string path, long offset, int length, int maxLength,
        int bytesPerRow = DefaultBytesPerRow, CancellationToken ct = default)
    {
        if (length <= 0) throw new ValidationException("Uzunluk pozitif olmalı.");
        if (offset < 0) throw new ValidationException("Offset negatif olamaz.");
        length = Math.Min(length, maxLength);

        await using var fs = HashService.OpenForRead(path);
        var size = fs.Length;
        if (size == 0) throw new UnsupportedFormatException("Dosya boş; görüntülenecek binary veri yok.");
        if (offset >= size) throw new ValidationException($"Offset ({offset}) dosya boyutunun ({size}) dışında.");

        fs.Seek(offset, SeekOrigin.Begin);
        var toRead = (int)Math.Min(length, size - offset);
        var buffer = new byte[toRead];
        await fs.ReadExactlyAsync(buffer, ct);

        var rows = new List<HexRow>((toRead + bytesPerRow - 1) / bytesPerRow);
        for (var i = 0; i < toRead; i += bytesPerRow)
        {
            var count = Math.Min(bytesPerRow, toRead - i);
            var hex = new string[count];
            var ascii = new StringBuilder(count);
            for (var j = 0; j < count; j++)
            {
                var b = buffer[i + j];
                hex[j] = b.ToString("X2");
                ascii.Append(b is >= 0x20 and < 0x7F ? (char)b : '.');
            }
            rows.Add(new HexRow(offset + i, hex, ascii.ToString()));
        }
        return new HexPage(offset, toRead, size, bytesPerRow, rows);
    }

    /// <summary>Dosyanın ilk N byte'ını okur (imza ve yapı ayrıştırma için).</summary>
    public static async Task<byte[]> ReadHeaderAsync(string path, int count, CancellationToken ct = default)
    {
        await using var fs = HashService.OpenForRead(path);
        var len = (int)Math.Min(count, fs.Length);
        var buf = new byte[len];
        await fs.ReadExactlyAsync(buf, ct);
        return buf;
    }

    /// <summary>
    /// Tek geçiş analiz: SHA-256, MD5, byte histogramı, Shannon entropisi ve
    /// yazdırılabilir string sayısı aynı okuma döngüsünde hesaplanır.
    /// </summary>
    public static async Task<ScanResult> ScanAsync(string path, int minStringLength = 4,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        await using var fs = HashService.OpenForRead(path);
        var size = fs.Length;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        var histogram = new long[256];
        var buffer = ArrayPool<byte>.Shared.Rent(HashService.BufferSize);
        var runLength = 0;
        var strings = 0;
        long total = 0;
        var lastReported = -1;

        try
        {
            int read;
            while ((read = await fs.ReadAsync(buffer.AsMemory(0, HashService.BufferSize), ct)) > 0)
            {
                sha.AppendData(buffer, 0, read);
                md5.AppendData(buffer, 0, read);
                for (var i = 0; i < read; i++)
                {
                    var b = buffer[i];
                    histogram[b]++;
                    if (b is >= 0x20 and < 0x7F) runLength++;
                    else
                    {
                        if (runLength >= minStringLength) strings++;
                        runLength = 0;
                    }
                }
                total += read;

                if (progress is not null && size > 0)
                {
                    var pct = (int)(total * 100 / size);
                    if (pct != lastReported) { lastReported = pct; progress.Report(pct); }
                }
            }
            if (runLength >= minStringLength) strings++;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return new ScanResult(
            Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant(),
            Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant(),
            total, ShannonEntropy(histogram, total), histogram, strings, sw.Elapsed.TotalMilliseconds);
    }

    /// <summary>Shannon entropisi (bit/byte, 0..8). 7.5 üstü şifreli/sıkıştırılmış veriye işaret eder.</summary>
    public static double ShannonEntropy(long[] histogram, long total)
    {
        if (total == 0) return 0;
        double entropy = 0;
        foreach (var count in histogram)
        {
            if (count == 0) continue;
            var p = (double)count / total;
            entropy -= p * Math.Log2(p);
        }
        return Math.Round(entropy, 4);
    }

    /// <summary>Unix "strings" benzeri ASCII string çıkarımı (offset bilgisiyle).</summary>
    public static async Task<List<ExtractedString>> ExtractStringsAsync(string path, int minLength, int maxResults,
        CancellationToken ct = default)
    {
        minLength = Math.Clamp(minLength, 3, 64);
        var results = new List<ExtractedString>();
        await using var fs = HashService.OpenForRead(path);
        var buffer = ArrayPool<byte>.Shared.Rent(HashService.BufferSize);
        var current = new StringBuilder();
        long position = 0, start = 0;

        try
        {
            int read;
            while ((read = await fs.ReadAsync(buffer.AsMemory(0, HashService.BufferSize), ct)) > 0)
            {
                for (var i = 0; i < read; i++, position++)
                {
                    var b = buffer[i];
                    if (b is >= 0x20 and < 0x7F)
                    {
                        if (current.Length == 0) start = position;
                        if (current.Length < 256) current.Append((char)b);
                        continue;
                    }
                    if (current.Length >= minLength)
                    {
                        results.Add(new ExtractedString(start, current.ToString()));
                        if (results.Count >= maxResults) return results;
                    }
                    current.Clear();
                }
            }
            if (current.Length >= minLength) results.Add(new ExtractedString(start, current.ToString()));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
        return results;
    }

    /// <summary>
    /// Stream üzerinde byte deseni arama. Parçalar arasında kalan eşleşmeleri kaçırmamak için
    /// (desen uzunluğu - 1) byte'lık örtüşme penceresi korunur.
    /// </summary>
    public static async Task<List<SearchHit>> SearchAsync(string path, byte[] pattern, int maxResults,
        CancellationToken ct = default)
    {
        if (pattern.Length == 0) throw new ValidationException("Arama deseni boş olamaz.");
        if (pattern.Length > 256) throw new ValidationException("Arama deseni en fazla 256 byte olabilir.");

        var hits = new List<SearchHit>();
        await using var fs = HashService.OpenForRead(path);
        var chunk = HashService.BufferSize;
        var overlap = pattern.Length - 1;
        var buffer = ArrayPool<byte>.Shared.Rent(chunk + overlap);
        var carried = 0;
        long bufferStartOffset = 0;

        try
        {
            while (true)
            {
                var read = await fs.ReadAsync(buffer.AsMemory(carried, chunk), ct);
                if (read == 0) break;
                var available = carried + read;
                if (FindInBuffer(buffer, available, pattern, bufferStartOffset, hits, maxResults)) return hits;

                // Son (desen-1) byte'ı bir sonraki tur için başa taşı
                var keep = Math.Min(overlap, available);
                Buffer.BlockCopy(buffer, available - keep, buffer, 0, keep);
                bufferStartOffset += available - keep;
                carried = keep;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
        return hits;
    }

    /// <summary>Tampon içindeki tüm eşleşmeleri bulur (Span async metotta kullanılamadığı için ayrı senkron metot).</summary>
    private static bool FindInBuffer(byte[] buffer, int available, byte[] pattern, long baseOffset, List<SearchHit> hits, int maxResults)
    {
        var span = buffer.AsSpan(0, available);
        var searchFrom = 0;
        while (searchFrom <= available - pattern.Length)
        {
            var idx = span[searchFrom..].IndexOf(pattern);
            if (idx < 0) break;
            hits.Add(new SearchHit(baseOffset + searchFrom + idx, Preview(span, searchFrom + idx, pattern.Length)));
            if (hits.Count >= maxResults) return true;
            searchFrom += idx + 1;
        }
        return false;
    }

    private static string Preview(ReadOnlySpan<byte> span, int index, int len)
    {
        var from = Math.Max(0, index - 8);
        var to = Math.Min(span.Length, index + len + 8);
        var sb = new StringBuilder(to - from);
        for (var i = from; i < to; i++) sb.Append(span[i] is >= 0x20 and < 0x7F ? (char)span[i] : '.');
        return sb.ToString();
    }

    /// <summary>"4D 5A 90", "4d5a90" veya "0x4D 0x5A" biçimindeki hex desenini çözer.</summary>
    public static byte[] ParseHexPattern(string input)
    {
        var cleaned = new StringBuilder();
        foreach (var token in input.Split(new[] { ' ', ',', '-', ':' }, StringSplitOptions.RemoveEmptyEntries))
            cleaned.Append(token.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? token[2..] : token);
        var hex = cleaned.ToString();
        if (hex.Length == 0 || hex.Length % 2 != 0)
            throw new ValidationException("Hex desen çift sayıda hex karakter içermeli (ör. 4D 5A 90 00).");
        try { return Convert.FromHexString(hex); }
        catch (FormatException) { throw new ValidationException("Geçersiz hex karakteri."); }
    }
}
