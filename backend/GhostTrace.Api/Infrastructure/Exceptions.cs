namespace GhostTrace.Api.Infrastructure;

/// <summary>Uygulamaya özgü, HTTP durum koduna eşlenen hata tabanı.</summary>
public abstract class ForensicException(string message, int statusCode, string title) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Title { get; } = title;
}

public sealed class NotFoundException(string message) : ForensicException(message, 404, "Kayıt bulunamadı");

public sealed class ValidationException(string message) : ForensicException(message, 400, "Geçersiz istek");

public sealed class ConflictException(string message) : ForensicException(message, 409, "İşlem çakışması");

public sealed class UnsafePathException(string message) : ForensicException(message, 400, "Güvensiz dosya yolu");

public sealed class FileTooLargeException(long limit)
    : ForensicException($"Dosya boyutu sınırı aşıldı. İzin verilen en büyük boyut: {limit / 1024 / 1024} MB.", 413, "Dosya çok büyük")
{
    public long Limit { get; } = limit;
}

public sealed class EmptyFileException() : ForensicException("Yüklenen dosya boş (0 byte).", 400, "Boş dosya");

public sealed class UnsupportedFormatException(string message) : ForensicException(message, 415, "Desteklenmeyen format");
