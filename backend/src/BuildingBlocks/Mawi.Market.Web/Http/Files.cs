using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Web.Http;

/// <summary>Leitura de upload (multipart) e entrega de arquivos guardados no S3.</summary>
public static class Files
{
    public const string PublicPrefix = "public/";

    public static readonly Error FileMissing = Error.Validation("files.missing", "Envie o arquivo.");
    public static readonly Error FileTooBig = Error.Validation("files.too_big", "Arquivo grande demais.");
    public static readonly Error FileType = Error.Validation("files.type_not_allowed", "Tipo de arquivo não aceito.");

    /// <summary>Caminho público da API para uma chave "public/..." (o cliente prefixa com o endereço da API).</summary>
    public static string PublicUrl(string key) => FileUrls.Public(key);

    public static async Task<Result<byte[]>> ReadAsync(IFormFile? file, long maxBytes, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return FileMissing;
        }

        if (file.Length > maxBytes)
        {
            return FileTooBig;
        }

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }

    /// <summary>Serve um arquivo já autorizado pelo módulo dono.</summary>
    public static async Task<IResult> ServeAsync(IFileStorage storage, string key, CancellationToken cancellationToken, bool cachePublic = false, HttpContext? context = null)
    {
        var file = await storage.GetAsync(key, cancellationToken);
        if (file is null)
        {
            return Results.NotFound();
        }

        if (context is not null)
        {
            context.Response.Headers.CacheControl = cachePublic ? "public, max-age=31536000, immutable" : "private, no-store";
        }

        return Results.Stream(file.Content, file.ContentType);
    }

    internal static void MapPublicFiles(IEndpointRouteBuilder api) =>
        api.MapGet("/files/public/{*path}", async (string path, IFileStorage storage, HttpContext context, CancellationToken ct) =>
                path.Contains("..", StringComparison.Ordinal) ? Results.NotFound() : await ServeAsync(storage, PublicPrefix + path, ct, cachePublic: true, context))
            .AllowAnonymous()
            .WithTags("Files")
            .ExcludeFromDescription()
            .WithName("GetPublicFile");
}
