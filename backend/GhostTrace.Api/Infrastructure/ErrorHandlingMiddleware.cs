using System.Text.Json;
using GhostTrace.Api.Services.Audit;

namespace GhostTrace.Api.Infrastructure;

/// <summary>
/// Tüm işlenmemiş hataları yakalar, RFC 7807 (ProblemDetails) biçiminde JSON döndürür
/// ve işlem günlüğüne yazar. İç hata ayrıntıları istemciye sızdırılmaz.
/// </summary>
public sealed class ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, IAuditService audit)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // İstemci bağlantıyı kapattı; yanıt yazmaya gerek yok.
            logger.LogInformation("İstek istemci tarafından iptal edildi: {Path}", context.Request.Path);
            if (!context.Response.HasStarted) context.Response.StatusCode = 499;
        }
        catch (ForensicException ex)
        {
            audit.Warn("api", $"{context.Request.Method} {context.Request.Path} → {ex.StatusCode}: {ex.Message}");
            await WriteProblemAsync(context, ex.StatusCode, ex.Title, ex.Message);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            audit.Warn("api", $"İstek gövdesi sınırı aşıldı: {context.Request.Path}");
            await WriteProblemAsync(context, 413, "Dosya çok büyük", "İstek gövdesi sunucu sınırını aşıyor.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "İşlenmeyen hata: {Path}", context.Request.Path);
            audit.Error("api", $"{context.Request.Method} {context.Request.Path} → 500: {ex.GetType().Name}");
            await WriteProblemAsync(context, 500, "Sunucu hatası", "Beklenmeyen bir hata oluştu. Ayrıntılar işlem günlüğüne yazıldı.");
        }
    }

    private static async Task WriteProblemAsync(HttpContext ctx, int status, string title, string detail)
    {
        if (ctx.Response.HasStarted) return;
        ctx.Response.Clear();
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/problem+json; charset=utf-8";
        var body = new { type = "about:blank", title, status, detail, traceId = ctx.TraceIdentifier };
        await JsonSerializer.SerializeAsync(ctx.Response.Body, body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }
}
