using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Infrastructure.Media;

internal sealed class BlobMediaStorage(
    IMediaScanner mediaScanner,
    IBlobObjectStore blobObjectStore,
    IOptions<CatalogMediaOptions> options,
    TimeProvider timeProvider,
    ILogger<BlobMediaStorage> logger) : IBlobMediaStorage
{
    public async Task<Result<StoredMedia>> UploadAsync(
        MediaUploadRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = MediaTelemetry.ActivitySource.StartActivity("catalog.media.upload");
        activity?.SetTag("orbit.catalog.store_id", request.StoreId);
        activity?.SetTag("orbit.catalog.product_id", request.ProductId);

        Result<SanitizedMedia> scanResult = await mediaScanner
            .ValidateAndSanitizeAsync(request, cancellationToken)
            .ConfigureAwait(false);
        if (scanResult.IsFailure)
        {
            return Result.Failure<StoredMedia>(scanResult.Error);
        }

        SanitizedMedia sanitized = scanResult.Value;
        CatalogMediaOptions cfg = options.Value;
        string prefix = string.IsNullOrWhiteSpace(cfg.KeyPrefix) ? "catalog" : cfg.KeyPrefix.Trim().Trim('/');
        Guid assetId = StronglyTypedId.NewGuid(timeProvider);
        string storageKey = $"{prefix}/{request.StoreId:D}/{request.ProductId:D}/{assetId:D}{sanitized.FileExtension}";

        try
        {
            await blobObjectStore
                .PutAsync(storageKey, sanitized.Content, sanitized.ContentType, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            MediaTelemetry.MediaUploads.Add(
                1,
                new KeyValuePair<string, object?>("outcome", "storage_failed"),
                new KeyValuePair<string, object?>("content_type", sanitized.ContentType));
            MediaTelemetry.MediaStorageFailed(logger, ex, storageKey, request.StoreId, request.ProductId);
            return Result.Failure<StoredMedia>(MediaErrors.StorageFailed);
        }

        string baseUrl = cfg.PublicBaseUrl.Trim().TrimEnd('/');
        string publicUrl = $"{baseUrl}/{storageKey}";

        MediaTelemetry.MediaUploads.Add(
            1,
            new KeyValuePair<string, object?>("outcome", "stored"),
            new KeyValuePair<string, object?>("content_type", sanitized.ContentType));
        MediaTelemetry.MediaStored(logger, storageKey, request.StoreId, request.ProductId, sanitized.Content.Length);

        return Result.Success(new StoredMedia(
            storageKey,
            publicUrl,
            sanitized.ContentType,
            sanitized.Content.Length));
    }
}

internal sealed class LocalFileBlobObjectStore(IOptions<CatalogMediaOptions> options) : IBlobObjectStore
{
    public async Task PutAsync(
        string storageKey,
        ReadOnlyMemory<byte> content,
        string contentType,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        string rootPath = Path.GetFullPath(options.Value.StorageRootPath);
        string relativePath = storageKey.Replace('/', Path.DirectorySeparatorChar);
        string targetPath = Path.GetFullPath(Path.Combine(rootPath, relativePath));

        string rootWithSeparator = rootPath.EndsWith(Path.DirectorySeparatorChar)
            ? rootPath
            : rootPath + Path.DirectorySeparatorChar;
        if (!targetPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Resolved storage path for key '{storageKey}' escapes configured root.");
        }

        string? directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllBytesAsync(targetPath, content.ToArray(), cancellationToken).ConfigureAwait(false);
    }
}
