namespace GhostTrace.Api.Options;

/// <summary>
/// appsettings.json içindeki "GhostTrace" bölümüne bağlanan yapılandırma.
/// </summary>
public sealed class GhostTraceOptions
{
    public const string Section = "GhostTrace";

    /// <summary>İzole çalışma klasörü. Göreli ise ContentRoot'a göre çözülür.</summary>
    public string WorkspaceRoot { get; set; } = "workspace";

    /// <summary>Tek bir yükleme için izin verilen en büyük dosya boyutu (byte).</summary>
    public long MaxUploadBytes { get; set; } = 50L * 1024 * 1024;

    /// <summary>Aynı anda çalışabilecek en fazla analiz işi (kontrollü eşzamanlılık).</summary>
    public int MaxParallelAnalyses { get; set; } = 3;

    /// <summary>Hex görüntüleyicinin tek istekte döndürebileceği en fazla byte.</summary>
    public int HexPageMaxBytes { get; set; } = 4096;

    /// <summary>Olağan dışı saat aralığı başlangıcı (dahil, 0-23).</summary>
    public int OffHoursStart { get; set; } = 22;

    /// <summary>Olağan dışı saat aralığı bitişi (hariç, 0-24).</summary>
    public int OffHoursEnd { get; set; } = 6;

    /// <summary>Brute-force kabul edilmesi için pencere içindeki başarısız deneme sayısı.</summary>
    public int BruteForceThreshold { get; set; } = 5;

    public int BruteForceWindowMinutes { get; set; } = 10;

    /// <summary>Aynı olayın pencere içinde tekrar ettiği kabul edilen eşik.</summary>
    public int RepeatedEventThreshold { get; set; } = 8;

    public bool SeedDemoData { get; set; } = true;

    public string[] AllowedOrigins { get; set; } = ["http://localhost:5173"];
}
