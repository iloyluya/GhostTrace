using System.Buffers;
using System.Diagnostics;
using System.Security.Cryptography;
using GhostTrace.Api.Infrastructure;

namespace GhostTrace.Api.Services.Storage;

public sealed record StoredFile(
    string FullPath,
    string StoredName,
    long Size,
    string Sha256,
    string Md5,
    byte[] Header,
    double ElapsedMs);

public interface ISecureFileStore
{
    Task<StoredFile> SaveAsync(Stream source, StorageArea area, string subDirectory, long maxBytes,
        IProgress<long>? progress = null, CancellationToken ct = default);
    string GetPath(StorageArea area, string subDirectory, string storedName);
    bool Exists(StorageArea area, string subDirectory, string storedName);
    void Delete(StorageArea area, string subDirectory, string storedName);
    void DeleteDirectory(StorageArea area, string subDirectory);
}

/// <summary>
/// Güvenli dosya deposu.
///  * Gelen veri stream olarak okunur, önce staging/*.part dosyasına yazılır.
///  * Yazma sırasında SHA-256 + MD5 aynı anda hesaplanır (edinim hash'i).
///  * Boyut sınırı byte byte sayılarak uygulanır; aşılırsa kısmi dosya silinir.
///  * Tamamlanan dosya atomik olarak hedefe taşınır ve SALT-OKUNUR işaretlenir.
///  * Dosya adı her zaman GUID + ".bin" olur; orijinal uzantı kullanılmadığından
///    işletim sistemi tarafından yanlışlıkla çalıştırılamaz.
/// </summary>
public sealed class SecureFileStore(WorkspacePaths paths) : ISecureFileStore
{
    public const int HeaderCaptureSize = 512;
    private const int BufferSize = 81920;

    public async Task<StoredFile> SaveAsync(Stream source, StorageArea area, string subDirectory, long maxBytes,
        IProgress<long>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (maxBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxBytes));

        var targetDir = paths.Resolve(area, subDirectory);
        Directory.CreateDirectory(targetDir);

        var storedName = $"{Guid.NewGuid():N}.bin";
        var stagingPath = paths.Resolve(StorageArea.Staging, storedName + ".part");
        var finalPath = PathGuard.EnsureWithin(paths.Root, Path.Combine(targetDir, storedName));

        var sw = Stopwatch.StartNew();
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        var header = new byte[HeaderCaptureSize];
        var headerLen = 0;
        long total = 0;
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);

        try
        {
            await using (var dest = new FileStream(stagingPath, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                BufferSize = BufferSize,
                Options = FileOptions.Asynchronous | FileOptions.SequentialScan
            }))
            {
                int read;
                while ((read = await source.ReadAsync(buffer.AsMemory(0, BufferSize), ct)) > 0)
                {
                    total += read;
                    if (total > maxBytes) throw new FileTooLargeException(maxBytes);

                    if (headerLen < HeaderCaptureSize)
                    {
                        var take = Math.Min(read, HeaderCaptureSize - headerLen);
                        Buffer.BlockCopy(buffer, 0, header, headerLen, take);
                        headerLen += take;
                    }

                    sha.AppendData(buffer, 0, read);
                    md5.AppendData(buffer, 0, read);
                    await dest.WriteAsync(buffer.AsMemory(0, read), ct);
                    progress?.Report(total);
                }

                await dest.FlushAsync(ct);
            }

            if (total == 0) throw new EmptyFileException();

            File.Move(stagingPath, finalPath, overwrite: false);
            File.SetAttributes(finalPath, FileAttributes.ReadOnly);

            return new StoredFile(
                finalPath,
                storedName,
                total,
                Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant(),
                Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant(),
                header[..headerLen],
                sw.Elapsed.TotalMilliseconds);
        }
        catch
        {
            TryDeleteFile(stagingPath);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public string GetPath(StorageArea area, string subDirectory, string storedName)
    {
        if (storedName.Contains('/') || storedName.Contains('\\'))
            throw new UnsafePathException("Saklanan dosya adı dizin ayırıcı içeremez.");
        return paths.Resolve(area, subDirectory, storedName);
    }

    public bool Exists(StorageArea area, string subDirectory, string storedName) =>
        File.Exists(GetPath(area, subDirectory, storedName));

    public void Delete(StorageArea area, string subDirectory, string storedName) =>
        TryDeleteFile(GetPath(area, subDirectory, storedName));

    public void DeleteDirectory(StorageArea area, string subDirectory)
    {
        var dir = paths.Resolve(area, subDirectory);
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) TryDeleteFile(f);
        try { Directory.Delete(dir, recursive: true); } catch (IOException) { /* başka işlem kullanıyor olabilir */ }
    }

    internal static void TryDeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            File.SetAttributes(path, FileAttributes.Normal); // salt-okunur bayrağını kaldır
            File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
