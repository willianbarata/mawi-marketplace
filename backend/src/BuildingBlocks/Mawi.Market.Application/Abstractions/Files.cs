namespace Mawi.Market.Application.Abstractions;

/// <summary>Arquivo lido do armazenamento.</summary>
public sealed record StoredFile(Stream Content, string ContentType, long Length);

/// <summary>
/// Armazenamento de arquivos compatível com S3 (SeaweedFS em desenvolvimento). Chaves começando por "public/" podem ser
/// servidas sem login (fotos de produto); o resto só passa por rotas autorizadas do módulo dono (documentos, provas de entrega).
/// </summary>
public interface IFileStorage
{
    Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken);

    Task<StoredFile?> GetAsync(string key, CancellationToken cancellationToken);

    Task DeleteAsync(string key, CancellationToken cancellationToken);
}

/// <summary>Imagem já validada (decodificada de verdade) e a miniatura em JPEG.</summary>
public sealed record ProcessedImage(byte[] Original, string ContentType, byte[] Thumbnail, int Width, int Height);

public interface IImageProcessor
{
    /// <summary>Decodifica a imagem (JPEG, PNG ou WebP); nulo se não for imagem válida. A miniatura cabe em <paramref name="thumbSize"/> px.</summary>
    ProcessedImage? Process(byte[] bytes, int thumbSize);
}

public static class FileKinds
{
    public const long MaxImageBytes = 5 * 1024 * 1024;
    public const long MaxDocumentBytes = 10 * 1024 * 1024;

    /// <summary>Tipo do documento pelo conteúdo (não pela extensão): PDF, JPEG ou PNG; nulo se outro.</summary>
    public static string? DocumentType(ReadOnlySpan<byte> head) =>
        head.StartsWith("%PDF"u8) ? "application/pdf"
        : head.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }) ? "image/jpeg"
        : head.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47 }) ? "image/png"
        : null;
}

public static class FileUrls
{
    /// <summary>Caminho da API para uma chave pública ("public/..."); o cliente prefixa com o endereço da API.</summary>
    public static string Public(string key) => $"/api/v1/files/{key}";
}
