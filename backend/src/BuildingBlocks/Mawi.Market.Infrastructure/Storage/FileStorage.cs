using System.Collections.Concurrent;
using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Application.Abstractions;
using SkiaSharp;

namespace Mawi.Market.Infrastructure.Storage;

public sealed class StorageOptions
{
    public const string Section = "Storage";

    /// <summary>"s3" (SeaweedFS/AWS) ou "memory" (testes).</summary>
    public string Provider { get; set; } = "s3";

    public string ServiceUrl { get; set; } = "http://localhost:9010";

    public string Bucket { get; set; } = "mawi-market";

    public string AccessKey { get; set; } = "dev";

    public string SecretKey { get; set; } = "dev";

    public string Region { get; set; } = "us-east-1";
}

public static class StorageRegistration
{
    public static IServiceCollection AddFileStorage(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(StorageOptions.Section).Get<StorageOptions>() ?? new StorageOptions();
        services.AddSingleton(options);
        services.AddSingleton<IImageProcessor, SkiaImageProcessor>();
        if (string.Equals(options.Provider, "memory", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IFileStorage, InMemoryFileStorage>();
        }
        else
        {
            services.AddSingleton<IFileStorage, S3FileStorage>();
        }

        return services;
    }
}

/// <summary>S3 com endereço por caminho (SeaweedFS aceita qualquer credencial em desenvolvimento). Cria o bucket na primeira escrita.</summary>
internal sealed class S3FileStorage(StorageOptions options) : IFileStorage, IDisposable
{
    private readonly AmazonS3Client _client = new(
        new BasicAWSCredentials(options.AccessKey, options.SecretKey),
        new AmazonS3Config { ServiceURL = options.ServiceUrl, ForcePathStyle = true, AuthenticationRegion = options.Region });

    private readonly SemaphoreSlim _bucketLock = new(1, 1);
    private bool _bucketReady;

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        await EnsureBucketAsync(cancellationToken);
        await _client.PutObjectAsync(new PutObjectRequest { BucketName = options.Bucket, Key = key, InputStream = content, ContentType = contentType, AutoCloseStream = false }, cancellationToken);
    }

    public async Task<StoredFile?> GetAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _client.GetObjectAsync(options.Bucket, key, cancellationToken);
            var buffer = new MemoryStream();
            await using (response.ResponseStream)
            {
                await response.ResponseStream.CopyToAsync(buffer, cancellationToken);
            }

            buffer.Position = 0;
            return new StoredFile(buffer, response.Headers.ContentType ?? "application/octet-stream", buffer.Length);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode is HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken) =>
        await _client.DeleteObjectAsync(options.Bucket, key, cancellationToken);

    private async Task EnsureBucketAsync(CancellationToken cancellationToken)
    {
        if (_bucketReady)
        {
            return;
        }

        await _bucketLock.WaitAsync(cancellationToken);
        try
        {
            if (!_bucketReady)
            {
                try
                {
                    await _client.PutBucketAsync(options.Bucket, cancellationToken);
                }
                catch (AmazonS3Exception ex) when (ex.ErrorCode is "BucketAlreadyOwnedByYou" or "BucketAlreadyExists")
                {
                }

                _bucketReady = true;
            }
        }
        finally
        {
            _bucketLock.Release();
        }
    }

    public void Dispose()
    {
        _client.Dispose();
        _bucketLock.Dispose();
    }
}

/// <summary>Armazenamento em memória para a suíte de testes (Storage:Provider = memory).</summary>
public sealed class InMemoryFileStorage : IFileStorage
{
    private readonly ConcurrentDictionary<string, (byte[] Bytes, string ContentType)> _files = new();

    public IReadOnlyCollection<string> Keys => _files.Keys.ToList();

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        _files[key] = (buffer.ToArray(), contentType);
    }

    public Task<StoredFile?> GetAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(_files.TryGetValue(key, out var file) ? new StoredFile(new MemoryStream(file.Bytes), file.ContentType, file.Bytes.Length) : null);

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        _files.TryRemove(key, out _);
        return Task.CompletedTask;
    }
}

/// <summary>Validação e miniatura com SkiaSharp (MIT).</summary>
internal sealed class SkiaImageProcessor : IImageProcessor
{
    public ProcessedImage? Process(byte[] bytes, int thumbSize)
    {
        using var codec = SKCodec.Create(new MemoryStream(bytes));
        if (codec is null)
        {
            return null;
        }

        var contentType = codec.EncodedFormat switch
        {
            SKEncodedImageFormat.Jpeg => "image/jpeg",
            SKEncodedImageFormat.Png => "image/png",
            SKEncodedImageFormat.Webp => "image/webp",
            _ => null,
        };
        if (contentType is null)
        {
            return null;
        }

        using var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null || bitmap.Width == 0 || bitmap.Height == 0)
        {
            return null;
        }

        // Re-codifica a imagem original via SkiaSharp para remover metadados EXIF/GPS (RN-CLS-01, privacidade).
        using var fullImage = SKImage.FromBitmap(bitmap);
        var encodeQuality = codec.EncodedFormat == SKEncodedImageFormat.Png ? 100 : 88;
        using var cleanData = fullImage.Encode(codec.EncodedFormat, encodeQuality);
        if (cleanData is null)
        {
            return null;
        }

        var scale = Math.Min(1f, (float)thumbSize / Math.Max(bitmap.Width, bitmap.Height));
        var width = Math.Max(1, (int)Math.Round(bitmap.Width * scale));
        var height = Math.Max(1, (int)Math.Round(bitmap.Height * scale));
        using var resized = bitmap.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)) ?? bitmap.Copy();
        using var image = SKImage.FromBitmap(resized);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 82);
        return new ProcessedImage(cleanData.ToArray(), contentType, data.ToArray(), bitmap.Width, bitmap.Height);
    }
}
