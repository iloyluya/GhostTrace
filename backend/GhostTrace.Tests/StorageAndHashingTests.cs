using System.Security.Cryptography;
using System.Text;
using GhostTrace.Api.Infrastructure;
using GhostTrace.Api.Services.Hashing;
using GhostTrace.Api.Services.Storage;

namespace GhostTrace.Tests;

public class HashServiceTests
{
    [Theory]
    [InlineData("", "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", "d41d8cd98f00b204e9800998ecf8427e")]
    [InlineData("abc", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", "900150983cd24fb0d6963f7d28e17f72")]
    public async Task ComputeAsync_KnownVectors(string input, string sha256, string md5)
    {
        await using var ms = new MemoryStream(Encoding.ASCII.GetBytes(input));
        var result = await HashService.ComputeAsync(ms);
        Assert.Equal(sha256, result.Sha256);
        Assert.Equal(md5, result.Md5);
        Assert.Equal(input.Length, result.Length);
    }

    [Fact]
    public async Task ComputeAsync_LargeStream_MatchesOneShotHash_AndReportsProgress()
    {
        // Tampon boyutunun katı olmayan, çok parçalı bir veri
        var data = new byte[HashService.BufferSize * 5 + 123];
        new Random(42).NextBytes(data);
        long lastProgress = 0;
        var progress = new SyncProgress<long>(v => lastProgress = v);

        await using var ms = new MemoryStream(data);
        var result = await HashService.ComputeAsync(ms, progress);

        Assert.Equal(Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(), result.Sha256);
        Assert.Equal(data.Length, lastProgress);
    }

    [Fact]
    public async Task ComputeAsync_HonoursCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await using var ms = new MemoryStream(new byte[1024]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => HashService.ComputeAsync(ms, null, cts.Token));
    }

    [Theory]
    [InlineData("aa", "aa", true)]
    [InlineData("aa", "ab", false)]
    [InlineData("aa", null, false)]
    [InlineData("zz", "zz", false)] // geçersiz hex
    public void HashEquals_ConstantTimeComparison(string a, string? b, bool expected) =>
        Assert.Equal(expected, HashService.HashEquals(a, b));
}

public class PathGuardTests
{
    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("..\\..\\Windows\\win.ini", "win.ini")]
    [InlineData("C:\\Users\\x\\evil.exe", "evil.exe")]
    [InlineData("CON.txt", "_CON.txt")]
    [InlineData("rapor<>:|?.pdf", "rapor_____.pdf")]
    [InlineData("   ", "isimsiz")]
    [InlineData("...", "isimsiz")]
    public void SanitizeFileName_RemovesDangerousParts(string input, string expected) =>
        Assert.Equal(expected, PathGuard.SanitizeFileName(input));

    [Fact]
    public void EnsureWithin_RejectsTraversal()
    {
        using var ws = new TempWorkspace();
        Assert.Throws<UnsafePathException>(() => PathGuard.EnsureWithin(ws.Root, Path.Combine(ws.Root, "..", "outside.txt")));
        Assert.Throws<UnsafePathException>(() => PathGuard.EnsureWithin(ws.Root, "..\\..\\x"));
        Assert.Throws<UnsafePathException>(() => PathGuard.EnsureWithin(ws.Root, "a\0b"));
    }

    [Fact]
    public void EnsureWithin_AllowsNestedPath()
    {
        using var ws = new TempWorkspace();
        var p = PathGuard.EnsureWithin(ws.Root, Path.Combine(ws.Root, "evidence", "1", "x.bin"));
        Assert.StartsWith(Path.GetFullPath(ws.Root), p);
    }

    [Fact]
    public void EnsureWithin_RejectsSiblingWithSamePrefix()
    {
        using var ws = new TempWorkspace();
        // "root" ile "root-evil" aynı önekle başlar; ayırıcı kontrolü bunu engellemeli
        Assert.Throws<UnsafePathException>(() => PathGuard.EnsureWithin(ws.Root, ws.Root + "-evil" + Path.DirectorySeparatorChar + "a"));
    }
}

public class SecureFileStoreTests
{
    [Fact]
    public async Task SaveAsync_WritesReadOnlyGuidFile_AndHashesWhileStreaming()
    {
        using var ws = new TempWorkspace();
        var store = new SecureFileStore(new WorkspacePaths(ws.Root));
        var data = Encoding.UTF8.GetBytes("GhostTrace delil içeriği");

        await using var ms = new MemoryStream(data);
        var stored = await store.SaveAsync(ms, StorageArea.Evidence, "7", 1024);

        Assert.True(File.Exists(stored.FullPath));
        Assert.EndsWith(".bin", stored.StoredName);
        Assert.True(File.GetAttributes(stored.FullPath).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(), stored.Sha256);
        Assert.Equal(data, await File.ReadAllBytesAsync(stored.FullPath));
        Assert.Equal(data.Take(SecureFileStore.HeaderCaptureSize), stored.Header);
        Assert.Contains(Path.Combine("evidence", "7"), stored.FullPath);
    }

    [Fact]
    public async Task SaveAsync_OverLimit_ThrowsAndLeavesNoPartialFile()
    {
        using var ws = new TempWorkspace();
        var paths = new WorkspacePaths(ws.Root);
        var store = new SecureFileStore(paths);
        await using var ms = new MemoryStream(new byte[5000]);

        await Assert.ThrowsAsync<FileTooLargeException>(() => store.SaveAsync(ms, StorageArea.Evidence, "1", 4096));

        Assert.Empty(Directory.EnumerateFiles(paths.GetAreaPath(StorageArea.Staging)));
        Assert.Empty(Directory.EnumerateFiles(paths.GetAreaPath(StorageArea.Evidence), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task SaveAsync_EmptyStream_Throws()
    {
        using var ws = new TempWorkspace();
        var store = new SecureFileStore(new WorkspacePaths(ws.Root));
        await using var ms = new MemoryStream();
        await Assert.ThrowsAsync<EmptyFileException>(() => store.SaveAsync(ms, StorageArea.Evidence, "1", 4096));
    }

    [Fact]
    public async Task SaveAsync_Cancelled_CleansUpStaging()
    {
        using var ws = new TempWorkspace();
        var paths = new WorkspacePaths(ws.Root);
        var store = new SecureFileStore(paths);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await using var ms = new MemoryStream(new byte[100]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(ms, StorageArea.Evidence, "1", 4096, null, cts.Token));
        Assert.Empty(Directory.EnumerateFiles(paths.GetAreaPath(StorageArea.Staging)));
    }

    [Fact]
    public void GetPath_RejectsSeparatorsInStoredName()
    {
        using var ws = new TempWorkspace();
        var store = new SecureFileStore(new WorkspacePaths(ws.Root));
        Assert.Throws<UnsafePathException>(() => store.GetPath(StorageArea.Evidence, "1", "..\\..\\x.bin"));
    }

    [Fact]
    public async Task Delete_RemovesReadOnlyFile()
    {
        using var ws = new TempWorkspace();
        var store = new SecureFileStore(new WorkspacePaths(ws.Root));
        await using var ms = new MemoryStream([1, 2, 3]);
        var stored = await store.SaveAsync(ms, StorageArea.Evidence, "2", 100);

        store.Delete(StorageArea.Evidence, "2", stored.StoredName);
        Assert.False(File.Exists(stored.FullPath));
    }
}

/// <summary>Progress&lt;T&gt; geri çağrıyı SynchronizationContext'e gönderir; testte senkron sürüm kullanılır.</summary>
internal sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
{
    public void Report(T value) => handler(value);
}
