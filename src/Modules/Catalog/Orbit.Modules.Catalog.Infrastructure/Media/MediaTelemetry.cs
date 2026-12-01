using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Catalog.Infrastructure.Media;

internal static partial class MediaTelemetry
{
    public const string ActivitySourceName = "Orbit.Catalog";
    public const string MeterName = "Orbit.Catalog";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    public static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> MediaUploads =
        Meter.CreateCounter<long>(
            "orbit.catalog.media.uploads",
            "{upload}",
            "Catalog media upload validations and storage outcomes.");

    [LoggerMessage(
        EventId = 4340,
        Level = LogLevel.Warning,
        Message = "Rejected catalog media upload for store '{StoreId}', product '{ProductId}': {ErrorCode} ({ContentType}, {SizeBytes} bytes).")]
    public static partial void MediaRejected(
        ILogger logger,
        Guid storeId,
        Guid productId,
        string errorCode,
        string contentType,
        long sizeBytes);

    [LoggerMessage(
        EventId = 4341,
        Level = LogLevel.Information,
        Message = "Sanitized catalog media for store '{StoreId}', product '{ProductId}': {ContentType} ({OriginalBytes} -> {SanitizedBytes} bytes).")]
    public static partial void MediaSanitized(
        ILogger logger,
        Guid storeId,
        Guid productId,
        string contentType,
        int originalBytes,
        int sanitizedBytes);

    [LoggerMessage(
        EventId = 4342,
        Level = LogLevel.Information,
        Message = "Stored catalog media '{StorageKey}' for store '{StoreId}', product '{ProductId}' ({SizeBytes} bytes).")]
    public static partial void MediaStored(
        ILogger logger,
        string storageKey,
        Guid storeId,
        Guid productId,
        long sizeBytes);

    [LoggerMessage(
        EventId = 4343,
        Level = LogLevel.Error,
        Message = "Failed to persist sanitized catalog media '{StorageKey}' for store '{StoreId}', product '{ProductId}'.")]
    public static partial void MediaStorageFailed(
        ILogger logger,
        Exception exception,
        string storageKey,
        Guid storeId,
        Guid productId);
}
