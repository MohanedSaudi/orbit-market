using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Infrastructure.Media;

internal sealed record MediaUploadRequest(
    Guid StoreId,
    Guid ProductId,
    string FileName,
    string ContentType,
    ReadOnlyMemory<byte> Content);

internal sealed record SanitizedMedia(
    ReadOnlyMemory<byte> Content,
    string ContentType,
    string FileExtension);

internal sealed record StoredMedia(
    string StorageKey,
    string PublicUrl,
    string ContentType,
    long SizeBytes);

/// <summary>
/// Validates uploaded catalog media (MIME allow-list, size, magic bytes) and performs
/// server-side sanitization/re-encoding to strip EXIF/metadata payloads in R1 (ADR-0018).
/// R2 can plug managed cloud antivirus behind this same boundary.
/// </summary>
internal interface IMediaScanner
{
    Task<Result<SanitizedMedia>> ValidateAndSanitizeAsync(
        MediaUploadRequest request,
        CancellationToken cancellationToken);
}

internal interface IBlobMediaStorage
{
    Task<Result<StoredMedia>> UploadAsync(
        MediaUploadRequest request,
        CancellationToken cancellationToken);
}

internal interface IBlobObjectStore
{
    Task PutAsync(
        string storageKey,
        ReadOnlyMemory<byte> content,
        string contentType,
        CancellationToken cancellationToken);
}

internal sealed class CatalogMediaOptions
{
    public const string SectionName = "Catalog:Media";

    public const long DefaultMaxFileSizeBytes = 5 * 1024 * 1024;

    public long MaxFileSizeBytes { get; init; } = DefaultMaxFileSizeBytes;

    public string PublicBaseUrl { get; init; } = "https://cdn.orbit.local/media";

    public string StorageRootPath { get; init; } = Path.Combine(Path.GetTempPath(), "orbit-catalog-media");

    public string KeyPrefix { get; init; } = "catalog";

    public IReadOnlyCollection<string> AllowedMimeTypes { get; init; } =
    [
        "image/jpeg",
        "image/png",
        "image/webp",
    ];
}

internal static class MediaErrors
{
    public static readonly Error InvalidOwner = Error.Validation(
        "Catalog.Media.InvalidOwner",
        "Both store id and product id must be non-empty.");

    public static readonly Error EmptyPayload = Error.Validation(
        "Catalog.Media.EmptyPayload",
        "Uploaded media payload cannot be empty.");

    public static readonly Error MagicBytesMismatch = Error.Validation(
        "Catalog.Media.MagicBytesMismatch",
        "Uploaded file signature does not match the declared MIME type.");

    public static readonly Error CorruptImage = Error.Validation(
        "Catalog.Media.CorruptImage",
        "Uploaded image is malformed or truncated and cannot be re-encoded safely.");

    public static readonly Error StorageFailed = Error.Failure(
        "Catalog.Media.StorageFailed",
        "Failed to persist sanitized catalog media to blob storage.");

    public static Error FileTooLarge(long maxBytes) => Error.Validation(
        "Catalog.Media.FileTooLarge",
        $"Uploaded media exceeds the maximum allowed size of {maxBytes} bytes.");

    public static Error DisallowedMimeType(string? mimeType) => Error.Validation(
        "Catalog.Media.DisallowedMimeType",
        $"Media MIME type '{mimeType ?? string.Empty}' is not allowed.");
}
