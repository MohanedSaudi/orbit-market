using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Domain.Auction;

internal sealed record ClickTokenPayload(
    Guid AuctionId,
    CampaignId CampaignId,
    Guid StoreId,
    Guid ProductId,
    int SlotPosition,
    Money ClickPrice,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt);

internal interface IClickTokenSigner
{
    string Sign(ClickTokenPayload payload);

    Result<ClickTokenPayload> Verify(string token, DateTimeOffset now);
}

internal sealed class HmacClickTokenSigner : IClickTokenSigner
{
    private const string Version = "v1";
    private const int MinKeyLengthBytes = 32;
    private readonly byte[] _key;

    public HmacClickTokenSigner(ReadOnlySpan<byte> signingKey)
    {
        if (signingKey.Length < MinKeyLengthBytes)
        {
            throw new ArgumentException($"Signing key must be at least {MinKeyLengthBytes} bytes.", nameof(signingKey));
        }

        _key = signingKey.ToArray();
    }

    public string Sign(ClickTokenPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        string canonical = string.Create(
            CultureInfo.InvariantCulture,
            $"{Version}|{payload.AuctionId:N}|{payload.CampaignId.Value:N}|{payload.StoreId:N}|{payload.ProductId:N}|{payload.SlotPosition}|{payload.ClickPrice.MinorUnits}|{payload.ClickPrice.Currency.Code}|{payload.IssuedAt.ToUnixTimeSeconds()}|{payload.ExpiresAt.ToUnixTimeSeconds()}");

        string encodedPayload = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(canonical));
        byte[] sigBytes = HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(encodedPayload));
        return $"{encodedPayload}.{Base64Url.EncodeToString(sigBytes)}";
    }

    public Result<ClickTokenPayload> Verify(string token, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return AuctionErrors.InvalidClickToken;
        }

        int dot = token.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || dot == token.Length - 1 || token.IndexOf('.', dot + 1) >= 0)
        {
            return AuctionErrors.InvalidClickToken;
        }

        string encodedPayload = token[..dot];
        string encodedSig = token[(dot + 1)..];

        byte[] actualSig;
        byte[] payloadBytes;
        try
        {
            actualSig = Base64Url.DecodeFromChars(encodedSig);
            payloadBytes = Base64Url.DecodeFromChars(encodedPayload);
        }
        catch (FormatException)
        {
            return AuctionErrors.InvalidClickToken;
        }

        byte[] expectedSig = HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(encodedPayload));
        if (actualSig.Length != expectedSig.Length || !CryptographicOperations.FixedTimeEquals(actualSig, expectedSig))
        {
            return AuctionErrors.InvalidClickToken;
        }

        string[] parts = Encoding.UTF8.GetString(payloadBytes).Split('|');
        if (parts.Length != 10
            || !string.Equals(parts[0], Version, StringComparison.Ordinal)
            || !Guid.TryParseExact(parts[1], "N", out Guid auctionId)
            || !Guid.TryParseExact(parts[2], "N", out Guid campaignGuid)
            || !Guid.TryParseExact(parts[3], "N", out Guid storeId)
            || !Guid.TryParseExact(parts[4], "N", out Guid productId)
            || !int.TryParse(parts[5], NumberStyles.None, CultureInfo.InvariantCulture, out int slotPosition)
            || slotPosition < 1
            || !long.TryParse(parts[6], NumberStyles.None, CultureInfo.InvariantCulture, out long priceMinor)
            || priceMinor <= 0
            || !long.TryParse(parts[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out long issuedUnix)
            || !long.TryParse(parts[9], NumberStyles.Integer, CultureInfo.InvariantCulture, out long expiresUnix)
            || expiresUnix <= issuedUnix)
        {
            return AuctionErrors.InvalidClickToken;
        }

        Result<Currency> currency = Currency.FromCode(parts[7]);
        if (currency.IsFailure)
        {
            return AuctionErrors.InvalidClickToken;
        }

        DateTimeOffset issuedAt = DateTimeOffset.FromUnixTimeSeconds(issuedUnix);
        DateTimeOffset expiresAt = DateTimeOffset.FromUnixTimeSeconds(expiresUnix);
        if (now >= expiresAt)
        {
            return AuctionErrors.ExpiredClickToken;
        }

        Money price = Money.FromMinorUnits(priceMinor, currency.Value).Value;
        return Result.Success(new ClickTokenPayload(
            auctionId,
            CampaignId.From(campaignGuid),
            storeId,
            productId,
            slotPosition,
            price,
            issuedAt,
            expiresAt));
    }
}
