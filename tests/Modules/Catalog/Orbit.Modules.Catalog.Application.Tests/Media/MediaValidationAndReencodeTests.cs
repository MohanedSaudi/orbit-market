using System.Buffers.Binary;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Tests.TestDoubles;
using Orbit.Modules.Catalog.Infrastructure.Media;

namespace Orbit.Modules.Catalog.Application.Tests.Media;

public sealed class MediaValidationAndReencodeTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("image/svg+xml")]
    [InlineData("application/pdf")]
    [InlineData("text/html")]
    [InlineData("image/gif")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task UploadAsync_RejectsDisallowedMimeTypes(string mimeType)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (BlobMediaStorage storage, InMemoryBlobObjectStore blobStore) = CreateStorage();

        byte[] jpegBytes = BuildValidJpegWithExifAndComment("ExifSecretGPS", "CommentPayload");
        MediaUploadRequest request = CreateRequest(mimeType, jpegBytes);

        Result<StoredMedia> result = await storage.UploadAsync(request, ct);

        Assert.True(result.IsFailure);
        Assert.Equal("Catalog.Media.DisallowedMimeType", result.Error.Code);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Empty(blobStore.Objects);
    }

    [Fact]
    public async Task UploadAsync_RejectsEmptyAndOversizedPayloads()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CatalogMediaOptions options = new()
        {
            MaxFileSizeBytes = 64,
            PublicBaseUrl = "https://cdn.orbit.eg/media",
        };
        (BlobMediaStorage storage, InMemoryBlobObjectStore blobStore) = CreateStorage(options);

        Result<StoredMedia> emptyResult = await storage.UploadAsync(CreateRequest("image/jpeg", []), ct);
        Assert.True(emptyResult.IsFailure);
        Assert.Equal("Catalog.Media.EmptyPayload", emptyResult.Error.Code);

        byte[] oversizedJpeg = BuildValidJpegWithExifAndComment(new string('A', 120), "Comment");
        Assert.True(oversizedJpeg.Length > options.MaxFileSizeBytes);

        Result<StoredMedia> oversizedResult = await storage.UploadAsync(CreateRequest("image/jpeg", oversizedJpeg), ct);
        Assert.True(oversizedResult.IsFailure);
        Assert.Equal("Catalog.Media.FileTooLarge", oversizedResult.Error.Code);
        Assert.Empty(blobStore.Objects);
    }

    [Fact]
    public async Task UploadAsync_RejectsMismatchedMagicBytes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (BlobMediaStorage storage, InMemoryBlobObjectStore blobStore) = CreateStorage();

        byte[] pngBytes = BuildValidPngWithMetadata("SecretCameraModel", "EXIF_SECRET_PAYLOAD");
        byte[] jpegBytes = BuildValidJpegWithExifAndComment("ExifSecret", "Comment");
        byte[] htmlBytes = Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>");

        Result<StoredMedia> pngAsJpeg = await storage.UploadAsync(CreateRequest("image/jpeg", pngBytes), ct);
        Assert.True(pngAsJpeg.IsFailure);
        Assert.Equal("Catalog.Media.MagicBytesMismatch", pngAsJpeg.Error.Code);

        Result<StoredMedia> jpegAsPng = await storage.UploadAsync(CreateRequest("image/png", jpegBytes), ct);
        Assert.True(jpegAsPng.IsFailure);
        Assert.Equal("Catalog.Media.MagicBytesMismatch", jpegAsPng.Error.Code);

        Result<StoredMedia> htmlAsWebp = await storage.UploadAsync(CreateRequest("image/webp", htmlBytes), ct);
        Assert.True(htmlAsWebp.IsFailure);
        Assert.Equal("Catalog.Media.MagicBytesMismatch", htmlAsWebp.Error.Code);

        Assert.Empty(blobStore.Objects);
    }

    [Fact]
    public async Task UploadAsync_JpegWithExifCommentAndTrailingPayload_StripsMetadataAndPersistsCleanImage()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (BlobMediaStorage storage, InMemoryBlobObjectStore blobStore) = CreateStorage();

        const string exifMarkerPayload = "EXIF_GPS_CAIRO_30.0444_31.2357";
        const string commentPayload = "SECRET_CREATOR_COMMENT";
        const string trailingPolyglot = "<script>alert('polyglot')</script>";

        byte[] dirtyJpeg = BuildValidJpegWithExifAndComment(exifMarkerPayload, commentPayload, trailingPolyglot);
        MediaUploadRequest request = CreateRequest("IMAGE/JPEG", dirtyJpeg);

        Result<StoredMedia> result = await storage.UploadAsync(request, ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Description : string.Empty);
        Assert.Equal("image/jpeg", result.Value.ContentType);
        Assert.StartsWith($"catalog/{request.StoreId:D}/{request.ProductId:D}/", result.Value.StorageKey, StringComparison.Ordinal);
        Assert.EndsWith(".jpg", result.Value.StorageKey, StringComparison.Ordinal);
        Assert.Equal($"https://cdn.orbit.eg/media/{result.Value.StorageKey}", result.Value.PublicUrl);

        Assert.True(blobStore.Objects.TryGetValue(result.Value.StorageKey, out (byte[] Bytes, string ContentType) stored));
        Assert.Equal("image/jpeg", stored.ContentType);
        Assert.Equal(stored.Bytes.Length, result.Value.SizeBytes);

        // Must begin with SOI (FF D8) and end with EOI (FF D9).
        Assert.True(stored.Bytes.Length >= 4);
        Assert.Equal(0xFF, stored.Bytes[0]);
        Assert.Equal(0xD8, stored.Bytes[1]);
        Assert.Equal(0xFF, stored.Bytes[^2]);
        Assert.Equal(0xD9, stored.Bytes[^1]);

        string storedAscii = Encoding.ASCII.GetString(stored.Bytes);
        Assert.DoesNotContain(exifMarkerPayload, storedAscii, StringComparison.Ordinal);
        Assert.DoesNotContain(commentPayload, storedAscii, StringComparison.Ordinal);
        Assert.DoesNotContain(trailingPolyglot, storedAscii, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UploadAsync_PngWithExifTextAndTrailingPayload_StripsMetadataAndPersistsValidPng()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (BlobMediaStorage storage, InMemoryBlobObjectStore blobStore) = CreateStorage();

        const string textPayload = "Author=InternalTool;GPS=30.04";
        const string exifPayload = "PNG_EXIF_RAW_SENSITIVE_DATA";
        const string trailingPayload = "TRAILING_POLYGLOT_BYTES";

        byte[] dirtyPng = BuildValidPngWithMetadata(textPayload, exifPayload, trailingPayload);
        MediaUploadRequest request = CreateRequest("image/png", dirtyPng);

        Result<StoredMedia> result = await storage.UploadAsync(request, ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Description : string.Empty);
        Assert.Equal("image/png", result.Value.ContentType);
        Assert.EndsWith(".png", result.Value.StorageKey, StringComparison.Ordinal);

        Assert.True(blobStore.Objects.TryGetValue(result.Value.StorageKey, out (byte[] Bytes, string ContentType) stored));
        string storedAscii = Encoding.ASCII.GetString(stored.Bytes);
        Assert.DoesNotContain(textPayload, storedAscii, StringComparison.Ordinal);
        Assert.DoesNotContain(exifPayload, storedAscii, StringComparison.Ordinal);
        Assert.DoesNotContain(trailingPayload, storedAscii, StringComparison.Ordinal);
        Assert.DoesNotContain("eXIf", storedAscii, StringComparison.Ordinal);
        Assert.DoesNotContain("tEXt", storedAscii, StringComparison.Ordinal);
        Assert.Contains("IHDR", storedAscii, StringComparison.Ordinal);
        Assert.Contains("IDAT", storedAscii, StringComparison.Ordinal);
        Assert.Contains("IEND", storedAscii, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UploadAsync_WebpWithExifAndXmpChunks_StripsMetadataAndUpdatesRiffSize()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (BlobMediaStorage storage, InMemoryBlobObjectStore blobStore) = CreateStorage();

        const string exifPayload = "WEBP_EXIF_DEVICE_SERIAL_999";
        const string xmpPayload = "<x:xmpmeta>SECRET_XMP</x:xmpmeta>";

        byte[] dirtyWebp = BuildValidWebpWithMetadata(exifPayload, xmpPayload);
        MediaUploadRequest request = CreateRequest("image/webp", dirtyWebp);

        Result<StoredMedia> result = await storage.UploadAsync(request, ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Description : string.Empty);
        Assert.Equal("image/webp", result.Value.ContentType);
        Assert.EndsWith(".webp", result.Value.StorageKey, StringComparison.Ordinal);

        Assert.True(blobStore.Objects.TryGetValue(result.Value.StorageKey, out (byte[] Bytes, string ContentType) stored));
        string storedAscii = Encoding.ASCII.GetString(stored.Bytes);
        Assert.StartsWith("RIFF", storedAscii, StringComparison.Ordinal);
        Assert.Equal("WEBP", Encoding.ASCII.GetString(stored.Bytes, 8, 4));
        Assert.Equal((uint)(stored.Bytes.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(stored.Bytes.AsSpan(4, 4)));
        Assert.DoesNotContain(exifPayload, storedAscii, StringComparison.Ordinal);
        Assert.DoesNotContain(xmpPayload, storedAscii, StringComparison.Ordinal);
        Assert.DoesNotContain("EXIF", storedAscii, StringComparison.Ordinal);
        Assert.DoesNotContain("XMP ", storedAscii, StringComparison.Ordinal);
        Assert.Contains("VP8L", storedAscii, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UploadAsync_CorruptImageHeader_RejectedWithoutWritingBlob()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (BlobMediaStorage storage, InMemoryBlobObjectStore blobStore) = CreateStorage();

        // Starts with valid JPEG SOI (FF D8) but has no SOF/SOS/EOI.
        byte[] truncatedJpeg = [0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x10, 0x45, 0x78];
        Result<StoredMedia> result = await storage.UploadAsync(CreateRequest("image/jpeg", truncatedJpeg), ct);

        Assert.True(result.IsFailure);
        Assert.Equal("Catalog.Media.CorruptImage", result.Error.Code);
        Assert.Empty(blobStore.Objects);
    }

    private static (BlobMediaStorage Storage, InMemoryBlobObjectStore BlobStore) CreateStorage(
        CatalogMediaOptions? options = null)
    {
        CatalogMediaOptions resolvedOptions = options ?? new CatalogMediaOptions
        {
            MaxFileSizeBytes = 5 * 1024 * 1024,
            PublicBaseUrl = "https://cdn.orbit.eg/media",
            KeyPrefix = "catalog",
        };

        IOptions<CatalogMediaOptions> optionsWrapper = Options.Create(resolvedOptions);
        ImageReencodingMediaScanner scanner = new(optionsWrapper, NullLogger<ImageReencodingMediaScanner>.Instance);
        InMemoryBlobObjectStore blobStore = new();
        FakeTimeProvider timeProvider = new(FixedNow);
        BlobMediaStorage storage = new(
            scanner,
            blobStore,
            optionsWrapper,
            timeProvider,
            NullLogger<BlobMediaStorage>.Instance);

        return (storage, blobStore);
    }

    private static MediaUploadRequest CreateRequest(string contentType, byte[] content) =>
        new(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "photo.img",
            contentType,
            content);

    private static byte[] BuildValidJpegWithExifAndComment(
        string exifText,
        string commentText,
        string? trailingPayload = null)
    {
        using MemoryStream ms = new();

        // SOI
        ms.Write([0xFF, 0xD8]);

        // APP1 (EXIF)
        byte[] exifData = Encoding.ASCII.GetBytes($"Exif\0\0{exifText}");
        WriteJpegSegment(ms, 0xE1, exifData);

        // COM (Comment)
        WriteJpegSegment(ms, 0xFE, Encoding.ASCII.GetBytes(commentText));

        // SOF0 (minimal 1x1 8-bit grayscale frame)
        WriteJpegSegment(ms, 0xC0, [0x08, 0x00, 0x01, 0x00, 0x01, 0x01, 0x01, 0x11, 0x00]);

        // SOS (1 component scan header) + entropy-coded data
        WriteJpegSegment(ms, 0xDA, [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]);
        ms.Write([0x7F, 0x00, 0xFF, 0x00, 0x12]);

        // EOI
        ms.Write([0xFF, 0xD9]);

        if (!string.IsNullOrEmpty(trailingPayload))
        {
            ms.Write(Encoding.ASCII.GetBytes(trailingPayload));
        }

        return ms.ToArray();
    }

    private static void WriteJpegSegment(Stream stream, byte marker, ReadOnlySpan<byte> payload)
    {
        int segmentLength = payload.Length + 2;
        stream.WriteByte(0xFF);
        stream.WriteByte(marker);
        stream.WriteByte((byte)(segmentLength >> 8));
        stream.WriteByte((byte)(segmentLength & 0xFF));
        stream.Write(payload);
    }

    private static byte[] BuildValidPngWithMetadata(
        string textMetadata,
        string exifMetadata,
        string? trailingPayload = null)
    {
        using MemoryStream ms = new();

        // PNG signature
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        // IHDR: 1x1, 8-bit RGB
        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0, 4), 1);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4, 4), 1);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // color type RGB
        WritePngChunk(ms, "IHDR", ihdr);

        // Ancillary tEXt and eXIf chunks
        WritePngChunk(ms, "tEXt", Encoding.ASCII.GetBytes($"Comment\0{textMetadata}"));
        WritePngChunk(ms, "eXIf", Encoding.ASCII.GetBytes(exifMetadata));

        // IDAT (minimal zlib block payload)
        WritePngChunk(ms, "IDAT", [0x78, 0x9C, 0x63, 0x60, 0x00, 0x00, 0x00, 0x04, 0x00, 0x01]);

        // IEND
        WritePngChunk(ms, "IEND", []);

        if (!string.IsNullOrEmpty(trailingPayload))
        {
            ms.Write(Encoding.ASCII.GetBytes(trailingPayload));
        }

        return ms.ToArray();
    }

    private static void WritePngChunk(Stream stream, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> lengthBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lengthBytes, (uint)data.Length);
        stream.Write(lengthBytes);

        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);

        uint crc = ComputeCrc32(typeBytes, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static byte[] BuildValidWebpWithMetadata(string exifText, string xmpText)
    {
        using MemoryStream body = new();

        // VP8X extended header (10 bytes): flags mark EXIF (bit 3) and XMP (bit 2), 1x1 canvas.
        byte[] vp8x = [0x0C, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];
        WriteRiffChunk(body, "VP8X", vp8x);

        // VP8L lossless bitstream signature byte 0x2F + minimal header.
        WriteRiffChunk(body, "VP8L", [0x2F, 0x00, 0x00, 0x00, 0x00, 0x00]);

        // EXIF & XMP metadata chunks to be stripped.
        WriteRiffChunk(body, "EXIF", Encoding.ASCII.GetBytes(exifText));
        WriteRiffChunk(body, "XMP ", Encoding.ASCII.GetBytes(xmpText));

        byte[] bodyBytes = body.ToArray();
        using MemoryStream riff = new();
        riff.Write(Encoding.ASCII.GetBytes("RIFF"));
        Span<byte> sizeBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(sizeBytes, (uint)(4 + bodyBytes.Length));
        riff.Write(sizeBytes);
        riff.Write(Encoding.ASCII.GetBytes("WEBP"));
        riff.Write(bodyBytes);
        return riff.ToArray();
    }

    private static void WriteRiffChunk(Stream stream, string fourCc, ReadOnlySpan<byte> payload)
    {
        stream.Write(Encoding.ASCII.GetBytes(fourCc));
        Span<byte> sizeBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(sizeBytes, (uint)payload.Length);
        stream.Write(sizeBytes);
        stream.Write(payload);
        if ((payload.Length & 1) == 1)
        {
            stream.WriteByte(0x00);
        }
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> typeBytes, ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in typeBytes)
        {
            crc = UpdateCrc(crc, b);
        }

        foreach (byte b in data)
        {
            crc = UpdateCrc(crc, b);
        }

        return ~crc;

        static uint UpdateCrc(uint current, byte b)
        {
            current ^= b;
            for (int bit = 0; bit < 8; bit++)
            {
                current = (current & 1) != 0
                    ? (current >> 1) ^ 0xEDB88320u
                    : current >> 1;
            }

            return current;
        }
    }
}
