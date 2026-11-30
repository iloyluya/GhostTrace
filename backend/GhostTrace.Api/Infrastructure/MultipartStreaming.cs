using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace GhostTrace.Api.Infrastructure;

/// <summary>
/// multipart/form-data isteğini model binding OLMADAN, doğrudan istek gövdesinden stream olarak okur.
/// Böylece büyük dosyalar belleğe veya geçici IFormFile dosyasına tamponlanmaz;
/// her byte doğrudan güvenli depoya akar.
/// </summary>
public static class MultipartStreaming
{
    public static async Task<T> ReadSingleFileAsync<T>(HttpRequest request,
        Func<Stream, string, Task<T>> handler, CancellationToken ct)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType)
            || !mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            throw new ValidationException("İstek 'multipart/form-data' türünde olmalı.");

        var boundary = HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value;
        if (string.IsNullOrWhiteSpace(boundary) || boundary.Length > 70)
            throw new ValidationException("Geçersiz multipart sınırı (boundary).");

        var reader = new MultipartReader(boundary, request.Body) { HeadersLengthLimit = 16 * 1024 };
        MultipartSection? section;
        while ((section = await reader.ReadNextSectionAsync(ct)) is not null)
        {
            if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var cd)) continue;
            if (!cd.DispositionType.Equals("form-data")) continue;

            var fileName = cd.FileNameStar.HasValue ? cd.FileNameStar.Value : cd.FileName.Value;
            if (string.IsNullOrEmpty(fileName)) continue; // dosya olmayan form alanlarını atla

            return await handler(section.Body, HeaderUtilities.RemoveQuotes(fileName).Value ?? "isimsiz");
        }
        throw new ValidationException("İstekte dosya bulunamadı ('file' alanı ile gönderin).");
    }
}

/// <summary>
/// MVC'nin form değer sağlayıcılarını kaldırır. Aksi halde model binding isteği
/// IFormCollection'a tamponlamak için gövdeyi önceden okur ve stream tabanlı okuma bozulur.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DisableFormValueModelBindingAttribute : Attribute, Microsoft.AspNetCore.Mvc.Filters.IResourceFilter
{
    public void OnResourceExecuting(Microsoft.AspNetCore.Mvc.Filters.ResourceExecutingContext context)
    {
        var factories = context.ValueProviderFactories;
        factories.RemoveType<Microsoft.AspNetCore.Mvc.ModelBinding.FormValueProviderFactory>();
        factories.RemoveType<Microsoft.AspNetCore.Mvc.ModelBinding.FormFileValueProviderFactory>();
        factories.RemoveType<Microsoft.AspNetCore.Mvc.ModelBinding.JQueryFormValueProviderFactory>();
    }

    public void OnResourceExecuted(Microsoft.AspNetCore.Mvc.Filters.ResourceExecutedContext context) { }
}
