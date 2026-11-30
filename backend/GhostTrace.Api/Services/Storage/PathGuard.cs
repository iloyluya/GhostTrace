using System.Text;
using GhostTrace.Api.Infrastructure;

namespace GhostTrace.Api.Services.Storage;

/// <summary>
/// Dosya yolu doğrulama: path traversal (../), mutlak yol enjeksiyonu,
/// Windows aygıt adları ve geçersiz karakterlere karşı koruma.
/// </summary>
public static class PathGuard
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>
    /// <paramref name="candidate"/> yolunun tam halini hesaplar ve <paramref name="root"/> altında
    /// kaldığını doğrular. Kök dışına çıkan her yol <see cref="UnsafePathException"/> fırlatır.
    /// </summary>
    public static string EnsureWithin(string root, string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) throw new UnsafePathException("Boş dosya yolu.");
        if (candidate.Contains('\0')) throw new UnsafePathException("Dosya yolu NUL karakteri içeriyor.");

        var fullRoot = Path.GetFullPath(root);
        if (!fullRoot.EndsWith(Path.DirectorySeparatorChar)) fullRoot += Path.DirectorySeparatorChar;

        var full = Path.GetFullPath(Path.IsPathRooted(candidate) ? candidate : Path.Combine(fullRoot, candidate));
        if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            throw new UnsafePathException("Dosya yolu izole çalışma klasörünün dışına çıkıyor.");
        return full;
    }

    /// <summary>
    /// İstemciden gelen dosya adını yalnızca görüntüleme amacıyla temizler.
    /// Diskte bu ad ASLA kullanılmaz; dosyalar GUID ile saklanır.
    /// </summary>
    public static string SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "isimsiz";

        // Hem / hem \ ayırıcılarını dikkate alarak yalnızca son bileşeni al.
        var normalized = name.Replace('\\', '/');
        var last = normalized[(normalized.LastIndexOf('/') + 1)..];

        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(last.Length);
        foreach (var c in last)
        {
            if (char.IsControl(c) || invalid.Contains(c) || c is '<' or '>' or ':' or '"' or '|' or '?' or '*')
                sb.Append('_');
            else
                sb.Append(c);
        }

        var cleaned = sb.ToString().Trim().TrimEnd('.', ' ');
        while (cleaned.StartsWith("..")) cleaned = cleaned[1..];
        if (cleaned.Length == 0 || cleaned == ".") cleaned = "isimsiz";
        if (cleaned.Length > 200)
        {
            var ext = Path.GetExtension(cleaned);
            if (ext.Length > 20) ext = "";
            cleaned = cleaned[..(200 - ext.Length)] + ext;
        }

        var stem = Path.GetFileNameWithoutExtension(cleaned);
        if (ReservedNames.Contains(stem)) cleaned = "_" + cleaned;
        return cleaned;
    }

    /// <summary>Uzantıyı küçük harf ve noktasız döndürür ("Rapor.PDF" → "pdf").</summary>
    public static string GetExtension(string fileName)
    {
        var ext = Path.GetExtension(fileName);
        return string.IsNullOrEmpty(ext) ? "" : ext.TrimStart('.').ToLowerInvariant();
    }
}
