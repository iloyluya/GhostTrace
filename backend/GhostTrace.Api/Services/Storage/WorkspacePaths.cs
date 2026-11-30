using GhostTrace.Api.Options;
using Microsoft.Extensions.Options;

namespace GhostTrace.Api.Services.Storage;

public enum StorageArea { Evidence, Logs, Reports, Samples, Staging, OperationLogs }

/// <summary>
/// İzole çalışma klasörünün düzeni:
///   workspace/
///     evidence/{caseId}/{guid}.bin   (salt-okunur deliller)
///     logs/{caseId}/{guid}.bin       (yüklenen log dosyaları)
///     reports/                        (PDF raporlar)
///     samples/{challengeId}/          (Challenge Mode örnek dosyaları)
///     staging/                        (yükleme sırasında geçici .part dosyaları)
///     oplogs/                         (işlem günlükleri)
/// </summary>
public sealed class WorkspacePaths
{
    public string Root { get; }

    public WorkspacePaths(IOptions<GhostTraceOptions> options, IHostEnvironment env)
        : this(ResolveRoot(options.Value.WorkspaceRoot, env.ContentRootPath)) { }

    public WorkspacePaths(string root)
    {
        Root = Path.GetFullPath(root);
        foreach (StorageArea area in Enum.GetValues<StorageArea>())
            Directory.CreateDirectory(GetAreaPath(area));
    }

    public static string ResolveRoot(string configured, string contentRoot) =>
        Path.GetFullPath(Path.IsPathRooted(configured) ? configured : Path.Combine(contentRoot, configured));

    public string GetAreaPath(StorageArea area) => Path.Combine(Root, area switch
    {
        StorageArea.Evidence => "evidence",
        StorageArea.Logs => "logs",
        StorageArea.Reports => "reports",
        StorageArea.Samples => "samples",
        StorageArea.Staging => "staging",
        StorageArea.OperationLogs => "oplogs",
        _ => throw new ArgumentOutOfRangeException(nameof(area))
    });

    /// <summary>Alan + alt parçalardan yol oluşturur ve kök dışına çıkmadığını doğrular.</summary>
    public string Resolve(StorageArea area, params string[] parts)
    {
        var combined = Path.Combine([GetAreaPath(area), .. parts]);
        return PathGuard.EnsureWithin(Root, combined);
    }
}
