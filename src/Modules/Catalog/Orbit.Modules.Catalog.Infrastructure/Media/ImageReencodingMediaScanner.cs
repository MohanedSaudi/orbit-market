using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Infrastructure.Media;

/// <summary>
/// R1 <see cref="IMediaScanner"/> implementation enforcing strict MIME allow-list, size cap,
/// magic-byte signature verification, and lossless binary container re-encoding that strips
/// EXIF/XMP/IPTC/comment metadata and trailing polyglot bytes for JPEG, PNG, and WebP.
/// </summary>
internal sealed class ImageReencodingMediaScanner(
    IOptions<CatalogMediaOptions> options,
    ILogger<ImageReencodingMediaScanner> logger) : IMediaScanner
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly HashSet<string> SupportedCanonicalMimes = new(StringComparer.Ordinal)
    {
        "image/jpeg",
        "image/png",
        "image/webp",
    };

    private static readonly uint[] Crc32Table = BuildCrc32Table();

    public Task<Result<SanitizedMedia>> ValidateAndSanitizeAsync(
        MediaUploadRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        CatalogMediaOptions cfg = options.Value;

        using Activity? activity = MediaTelemetry.ActivitySource.StartActivity("catalog.media.scan_and_reencode");
        activity?.SetTag("orbit.catalog.store_id", request.StoreId);
        activity?.SetTag("orbit.catalog.product_id", request.ProductId);

        if (request.StoreId == Guid.Empty || request.ProductId == Guid.Empty)
        {
            return Task.FromResult(Reject(request, MediaErrors.InvalidOwner));
        }

        string normalizedMime = NormalizeMimeType(request.ContentType);
        bool isAllowed = !string.IsNullOrWhiteSpace(normalizedMime)
            && SupportedCanonicalMimes.Contains(normalizedMime)
            && cfg.AllowedMimeTypes.Any(allowed => string.Equals(NormalizeMimeType(allowed), normalizedMime, StringComparison.Ordinal));

        if (!isAllowed)
        {
            return Task.FromResult(Reject(request, MediaErrors.DisallowedMimeType(request.ContentType)));
        }

        ReadOnlySpan<byte> payload = request.Content.Span;
        if (payload.IsEmpty)
        {
            return Task.FromResult(Reject(request, MediaErrors.EmptyPayload));
        }

        if (payload.Length > cfg.MaxFileSizeBytes)
        {
            return Task.FromResult(Reject(request, MediaErrors.FileTooLarge(cfg.MaxFileSizeBytes)));
        }

        if (!MatchesMagicBytes(normalizedMime, payload))
        {
            return Task.FromResult(Reject(request, MediaErrors.MagicBytesMismatch));
        }

        Result<SanitizedMedia> sanitized = normalizedMime switch
        {
            "image/jpeg" => SanitizeJpeg(payload),
            "image/png" => SanitizePng(payload),
            "image/webp" => SanitizeWebp(payload),
            _ => Result.Failure<SanitizedMedia>(MediaErrors.DisallowedMimeType(normalizedMime)),
        };

        if (sanitized.IsFailure)
        {
            return Task.FromResult(Reject(request, sanitized.Error));
        }

        MediaTelemetry.MediaUploads.Add(
            1,
            new KeyValuePair<string, object?>("outcome", "sanitized"),
            new KeyValuePair<string, object?>("content_type", normalizedMime));
        MediaTelemetry.MediaSanitized(
            logger,
            request.StoreId,
            request.ProductId,
            normalizedMime,
            payload.Length,
            sanitized.Value.Content.Length);

        return Task.FromResult(sanitized);
    }

    private Result<SanitizedMedia> Reject(MediaUploadRequest request, Error error)
    {
        MediaTelemetry.MediaUploads.Add(
            1,
            new KeyValuePair<string, object?>("outcome", "rejected"),
            new KeyValuePair<string, object?>("error_code", error.Code));
        MediaTelemetry.MediaRejected(
            logger,
            request.StoreId,
            request.ProductId,
            error.Code,
            request.ContentType ?? string.Empty,
            request.Content.Length);

        return Result.Failure<SanitizedMedia>(error);
    }

    private static string NormalizeMimeType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return string.Empty;
        }

        string trimmed = contentType.Trim().ToLowerInvariant();
        int semicolonIndex = trimmed.IndexOf(';', StringComparison.Ordinal);
        if (semicolonIndex >= 0)
        {
            trimmed = trimmed[..semicolonIndex].Trim();
        }

        return string.Equals(trimmed, "image/jpg", StringComparison.Ordinal)
            ? "image/jpeg"
            : trimmed;
    }

    private static bool MatchesMagicBytes(string mimeType, ReadOnlySpan<byte> payload) =>
        mimeType switch
        {
            "image/jpeg" => payload.Length >= 3 && payload[0] == 0xFF && payload[1] == 0xD8 && payload[2] == 0xFF,
            "image/png" => payload.Length >= PngSignature.Length && payload[..PngSignature.Length].SequenceEqual(PngSignature),
            "image/webp" => payload.Length >= 12
                && payload[0] == (byte)'R' && payload[1] == (byte)'I' && payload[2] == (byte)'F' && payload[3] == (byte)'F'
                && payload[8] == (byte)'W' && payload[9] == (byte)'E' && payload[10] == (byte)'B' && payload[11] == (byte)'P',
            _ => false,
        };

    private static Result<SanitizedMedia> SanitizeJpeg(ReadOnlySpan<byte> input)
    {
        using MemoryStream output = new(input.Length);
        output.WriteByte(0xFF);
        output.WriteByte(0xD8);

        int pos = 2;
        bool sawSof = false;
        bool sawSos = false;
        bool sawEoi = false;

        while (pos < input.Length)
        {
            if (input[pos] != 0xFF)
            {
                return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
            }

            while (pos < input.Length && input[pos] == 0xFF)
            {
                pos++;
            }

            if (pos >= input.Length)
            {
                return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
            }

            byte marker = input[pos++];

            if (marker == 0xD9)
            {
                sawEoi = true;
                break;
            }

            if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
            {
                continue;
            }

            if (pos + 2 > input.Length)
            {
                return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
            }

            int segmentLength = (input[pos] << 8) | input[pos + 1];
            if (segmentLength < 2 || pos + segmentLength > input.Length)
            {
                return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
            }

            ReadOnlySpan<byte> segmentBody = input.Slice(pos, segmentLength);
            pos += segmentLength;

            if (IsJpegSofMarker(marker))
            {
                if (segmentLength < 8)
                {
                    return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
                }

                int height = (segmentBody[3] << 8) | segmentBody[4];
                int width = (segmentBody[5] << 8) | segmentBody[6];
                if (width <= 0 || height <= 0 || segmentBody[7] == 0)
                {
                    return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
                }

                sawSof = true;
                WriteJpegMarkerAndBody(output, marker, segmentBody);
                continue;
            }

            if (marker is 0xC4 or 0xCC or 0xDB or 0xDD)
            {
                WriteJpegMarkerAndBody(output, marker, segmentBody);
                continue;
            }

            if (marker == 0xDA)
            {
                sawSos = true;
                WriteJpegMarkerAndBody(output, marker, segmentBody);

                int scanStart = pos;
                while (pos < input.Length)
                {
                    if (input[pos] != 0xFF)
                    {
                        pos++;
                        continue;
                    }

                    int ffStart = pos;
                    while (pos < input.Length && input[pos] == 0xFF)
                    {
                        pos++;
                    }

                    if (pos >= input.Length)
                    {
                        return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
                    }

                    byte nextByte = input[pos];
                    if (nextByte == 0x00 || (nextByte >= 0xD0 && nextByte <= 0xD7))
                    {
                        pos++;
                        continue;
                    }

                    // Reached the next non-stuffed marker; emit entropy scan bytes up to ffStart.
                    output.Write(input[scanStart..ffStart]);
                    pos = ffStart;
                    break;
                }

                if (pos >= input.Length)
                {
                    return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
                }

                continue;
            }

            // Strip APP0-APP15 (EXIF/XMP/IPTC/ICC), COM comments, and any non-essential markers.
        }

        if (!sawSof || !sawSos || !sawEoi)
        {
            return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
        }

        output.WriteByte(0xFF);
        output.WriteByte(0xD9);

        return Result.Success(new SanitizedMedia(output.ToArray(), "image/jpeg", ".jpg"));
    }

    private static bool IsJpegSofMarker(byte marker) =>
        marker is (>= 0xC0 and <= 0xC3) or (>= 0xC5 and <= 0xC7) or (>= 0xC9 and <= 0xCB) or (>= 0xCD and <= 0xCF);

    private static void WriteJpegMarkerAndBody(Stream output, byte marker, ReadOnlySpan<byte> lengthAndPayload)
    {
        output.WriteByte(0xFF);
        output.WriteByte(marker);
        output.Write(lengthAndPayload);
    }

    private static Result<SanitizedMedia> SanitizePng(ReadOnlySpan<byte> input)
    {
        using MemoryStream output = new(input.Length);
        output.Write(PngSignature);

        int pos = PngSignature.Length;
        bool sawIhdr = false;
        bool sawIdat = false;
        bool sawIend = false;

        while (pos < input.Length)
        {
            if (pos + 12 > input.Length)
            {
                return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
            }

            uint chunkLength = BinaryPrimitives.ReadUInt32BigEndian(input.Slice(pos, 4));
            if (chunkLength > int.MaxValue || pos + 12L + chunkLength > input.Length)
            {
                return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
            }

            ReadOnlySpan<byte> typeSpan = input.Slice(pos + 4, 4);
            if (!IsAsciiLetters(typeSpan))
            {
                return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
            }

            int dataLength = (int)chunkLength;
            ReadOnlySpan<byte> dataSpan = input.Slice(pos + 8, dataLength);
            uint declaredCrc = BinaryPrimitives.ReadUInt32BigEndian(input.Slice(pos + 8 + dataLength, 4));
            uint computedCrc = ComputeCrc32(typeSpan, dataSpan);
            if (declaredCrc != computedCrc)
            {
                return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
            }

            string chunkType = Encoding.ASCII.GetString(typeSpan);
            pos += 12 + dataLength;

            if (!sawIhdr)
            {
                if (!string.Equals(chunkType, "IHDR", StringComparison.Ordinal) || dataLength != 13)
                {
                    return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
                }

                uint width = BinaryPrimitives.ReadUInt32BigEndian(dataSpan[..4]);
                uint height = BinaryPrimitives.ReadUInt32BigEndian(dataSpan.Slice(4, 4));
                if (width == 0 || height == 0)
                {
                    return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
                }

                sawIhdr = true;
                WritePngChunk(output, typeSpan, dataSpan, computedCrc);
                continue;
            }

            if (string.Equals(chunkType, "IDAT", StringComparison.Ordinal))
            {
                sawIdat = true;
                WritePngChunk(output, typeSpan, dataSpan, computedCrc);
                continue;
            }

            if (string.Equals(chunkType, "PLTE", StringComparison.Ordinal)
                || string.Equals(chunkType, "tRNS", StringComparison.Ordinal))
            {
                WritePngChunk(output, typeSpan, dataSpan, computedCrc);
                continue;
            }

            if (string.Equals(chunkType, "IEND", StringComparison.Ordinal))
            {
                if (dataLength != 0)
                {
                    return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
                }

                sawIend = true;
                WritePngChunk(output, typeSpan, dataSpan, computedCrc);
                break;
            }

            // Strip all ancillary chunks (eXIf, tEXt, zTXt, iTXt, tIME, pHYs, iCCP, etc.).
        }

        if (!sawIhdr || !sawIdat || !sawIend)
        {
            return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
        }

        return Result.Success(new SanitizedMedia(output.ToArray(), "image/png", ".png"));
    }

    private static Result<SanitizedMedia> SanitizeWebp(ReadOnlySpan<byte> input)
    {
        uint riffDeclaredSize = BinaryPrimitives.ReadUInt32LittleEndian(input.Slice(4, 4));
        if (riffDeclaredSize < 4 || 8L + riffDeclaredSize > input.Length)
        {
            return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
        }

        int riffEnd = (int)(8L + riffDeclaredSize);
        int pos = 12;

        byte[]? vp8xPayload = null;
        byte[]? alphPayload = null;
        string? bitstreamFourCc = null;
        byte[]? bitstreamPayload = null;

        while (pos < riffEnd)
        {
            if (pos + 8 > riffEnd)
            {
                return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
            }

            string fourCc = Encoding.ASCII.GetString(input.Slice(pos, 4));
            uint chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(input.Slice(pos + 4, 4));
            if (chunkSize > int.MaxValue || pos + 8L + chunkSize > riffEnd)
            {
                return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
            }

            ReadOnlySpan<byte> chunkData = input.Slice(pos + 8, (int)chunkSize);
            long paddedAdvance = 8L + chunkSize + (chunkSize & 1u);
            if (pos + paddedAdvance > riffEnd)
            {
                return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
            }

            pos += (int)paddedAdvance;

            switch (fourCc)
            {
                case "VP8X":
                    if (chunkData.Length != 10)
                    {
                        return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
                    }

                    vp8xPayload = chunkData.ToArray();
                    // Clear ICCP (0x20), EXIF (0x08), XMP (0x04) metadata flags.
                    vp8xPayload[0] = (byte)(vp8xPayload[0] & ~0x2C);
                    break;

                case "ALPH":
                    alphPayload = chunkData.ToArray();
                    break;

                case "VP8 ":
                    if (chunkData.Length < 10)
                    {
                        return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
                    }

                    bitstreamFourCc = "VP8 ";
                    bitstreamPayload = chunkData.ToArray();
                    break;

                case "VP8L":
                    if (chunkData.Length < 5 || chunkData[0] != 0x2F)
                    {
                        return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
                    }

                    bitstreamFourCc = "VP8L";
                    bitstreamPayload = chunkData.ToArray();
                    break;

                default:
                    // Strip EXIF, XMP, ICCP, and any unknown metadata chunks.
                    break;
            }
        }

        if (bitstreamFourCc is null || bitstreamPayload is null)
        {
            return Result.Failure<SanitizedMedia>(MediaErrors.CorruptImage);
        }

        using MemoryStream body = new(input.Length);
        if (alphPayload is not null && vp8xPayload is not null)
        {
            WriteRiffChunk(body, "VP8X", vp8xPayload);
            WriteRiffChunk(body, "ALPH", alphPayload);
        }

        WriteRiffChunk(body, bitstreamFourCc, bitstreamPayload);

        byte[] bodyBytes = body.ToArray();
        byte[] output = new byte[12 + bodyBytes.Length];
        output[0] = (byte)'R';
        output[1] = (byte)'I';
        output[2] = (byte)'F';
        output[3] = (byte)'F';
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(4, 4), (uint)(4 + bodyBytes.Length));
        output[8] = (byte)'W';
        output[9] = (byte)'E';
        output[10] = (byte)'B';
        output[11] = (byte)'P';
        bodyBytes.CopyTo(output, 12);

        return Result.Success(new SanitizedMedia(output, "image/webp", ".webp"));
    }

    private static void WriteRiffChunk(Stream stream, string fourCc, ReadOnlySpan<byte> payload)
    {
        Span<byte> header = stackalloc byte[8];
        Encoding.ASCII.GetBytes(fourCc, header[..4]);
        BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(4, 4), (uint)payload.Length);
        stream.Write(header);
        stream.Write(payload);
        if ((payload.Length & 1) == 1)
        {
            stream.WriteByte(0x00);
        }
    }

    private static void WritePngChunk(Stream stream, ReadOnlySpan<byte> typeSpan, ReadOnlySpan<byte> dataSpan, uint crc)
    {
        Span<byte> lengthBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lengthBytes, (uint)dataSpan.Length);
        stream.Write(lengthBytes);
        stream.Write(typeSpan);
        stream.Write(dataSpan);

        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static bool IsAsciiLetters(ReadOnlySpan<byte> span)
    {
        foreach (byte b in span)
        {
            bool isUpper = b is >= (byte)'A' and <= (byte)'Z';
            bool isLower = b is >= (byte)'a' and <= (byte)'z';
            if (!isUpper && !isLower)
            {
                return false;
            }
        }

        return true;
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> typeSpan, ReadOnlySpan<byte> dataSpan)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in typeSpan)
        {
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        foreach (byte b in dataSpan)
        {
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return ~crc;
    }

    private static uint[] BuildCrc32Table()
    {
        uint[] table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int bit = 0; bit < 8; bit++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[i] = c;
        }

        return table;
    }
}
