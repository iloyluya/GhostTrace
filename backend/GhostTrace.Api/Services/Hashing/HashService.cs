using System.Buffers;
using System.Diagnostics;
using System.Security.Cryptography;

namespace GhostTrace.Api.Services.Hashing;

public sealed record HashResult(string Sha256, string Md5, long Length, double ElapsedMs);

/// <summary>
/// Stream tabanlı hash hesaplama. Dosya belleğe tamamen yüklenmez; ArrayPool'dan kiralanan
/// sabit boyutlu bir tampon ile parça parça okunur ve SHA-256 + MD5 tek geçişte hesaplanır.
/// </summary>
public static class HashService
{
    public const int BufferSize = 81920; // LOH eşiğinin altında

    public static async Task<HashResult> ComputeAsync(
        Stream stream, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var sw = Stopwatch.StartNew();
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        long total = 0;
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, BufferSize), ct).ConfigureAwait(false)) > 0)
            {
                sha.AppendData(buffer, 0, read);
                md5.AppendData(buffer, 0, read);
                total += read;
                progress?.Report(total);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return new HashResult(
            Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant(),
            Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant(),
            total,
            sw.Elapsed.TotalMilliseconds);
    }

    public static async Task<HashResult> ComputeFileAsync(
        string path, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        await using var fs = OpenForRead(path);
        return await ComputeAsync(fs, progress, ct).ConfigureAwait(false);
    }

    /// <summary>Delil dosyalarını paylaşımlı-okuma, asenkron ve sıralı erişim ipucuyla açar.</summary>
    public static FileStream OpenForRead(string path) =>
        new(path, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.Read,
            BufferSize = BufferSize,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan
        });

    /// <summary>Zamanlama saldırılarına karşı sabit süreli hex karşılaştırma.</summary>
    public static bool HashEquals(string? a, string? b)
    {
        if (a is null || b is null || a.Length != b.Length) return false;
        try
        {
            return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(a), Convert.FromHexString(b));
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
