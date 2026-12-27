using System.Buffers.Text;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Orbit.Modules.Ads.Application.Clicks;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Infrastructure.Persistence;

namespace Orbit.Modules.Ads.Infrastructure.Fraud;

internal interface IClickDedupStore
{
    Task<bool> TryClaimWindowAsync(
        string dedupKey,
        DateTimeOffset now,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken);
}

internal sealed class ClickDedupKey
{
    public string DedupKey { get; set; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; set; }
}

internal sealed class PostgresClickDedupStore(AdsDbContext dbContext) : IClickDedupStore
{
    internal const string ClaimDedupWindowSql = """
        INSERT INTO ads.click_dedup_keys (dedup_key, expires_at)
        VALUES (@DedupKey, @ExpiresAt)
        ON CONFLICT (dedup_key) DO UPDATE
        SET expires_at = EXCLUDED.expires_at
        WHERE ads.click_dedup_keys.expires_at <= @Now
        RETURNING 1;
        """;

    public async Task<bool> TryClaimWindowAsync(
        string dedupKey,
        DateTimeOffset now,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dedupKey);

        DbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        DbTransaction? transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();
        int? claimed = await connection.QuerySingleOrDefaultAsync<int?>(
            new CommandDefinition(
                commandText: ClaimDedupWindowSql,
                parameters: new
                {
                    DedupKey = dedupKey,
                    Now = now.ToUniversalTime(),
                    ExpiresAt = expiresAt.ToUniversalTime(),
                },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return claimed.HasValue;
    }
}

internal sealed class ClickFraudFilter(
    BotSignatureStore botSignatures,
    ClickDeduplicationPolicy deduplicationPolicy,
    IClickDedupStore dedupStore) : IClickFraudFilter
{
    public async Task<ClickFraudDecision> EvaluateAsync(
        ClickTokenPayload payload,
        string sessionId,
        string? userAgent,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        if (botSignatures.IsBot(userAgent, out string? matchedSignature))
        {
            return ClickFraudDecision.Invalid(ClickValidity.Bot, $"bot_signature:{matchedSignature}");
        }

        string tokenKey = BuildTokenKey(payload.AuctionId, payload.SlotPosition);
        DateTimeOffset tokenExpiresAt = payload.ExpiresAt > now ? payload.ExpiresAt : deduplicationPolicy.ComputeExpiresAt(now);
        if (!await dedupStore.TryClaimWindowAsync(tokenKey, now, tokenExpiresAt, cancellationToken).ConfigureAwait(false))
        {
            return ClickFraudDecision.Invalid(ClickValidity.DuplicateSession, "click_token_already_used");
        }

        string key = ClickDeduplicationPolicy.BuildKey(sessionId, payload.CampaignId, payload.ProductId);
        bool claimed = await dedupStore
            .TryClaimWindowAsync(key, now, deduplicationPolicy.ComputeExpiresAt(now), cancellationToken)
            .ConfigureAwait(false);

        return claimed
            ? ClickFraudDecision.Valid()
            : ClickFraudDecision.Invalid(ClickValidity.DuplicateSession, "duplicate_session_within_window");
    }

    internal static string BuildTokenKey(Guid auctionId, int slotPosition) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"token|v1|{auctionId:N}|{slotPosition}"))));
}

internal sealed class HmacClickTelemetryHasher : IClickTelemetryHasher
{
    private readonly byte[] _key;

    public HmacClickTelemetryHasher(ReadOnlySpan<byte> rootSigningKey)
    {
        if (rootSigningKey.Length < 32)
        {
            throw new ArgumentException("Signing key must be at least 32 bytes.", nameof(rootSigningKey));
        }

        _key = HMACSHA256.HashData(rootSigningKey, "orbit-ads-telemetry-v1"u8);
    }

    public string ComputeIpHash(string remoteIp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remoteIp);
        return Convert.ToHexStringLower(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"ip|v1|{remoteIp.Trim()}")));
    }

    public string ComputeSessionFingerprint(string remoteIp, string? userAgent) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(
            _key,
            Encoding.UTF8.GetBytes($"fp|v1|{remoteIp.Trim()}|{userAgent?.Trim() ?? string.Empty}")));

    internal string SignSessionCookie(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        string trimmed = sessionId.Trim();
        return $"{trimmed}.{Base64Url.EncodeToString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"cookie|v1|{trimmed}")))}";
    }

    public bool TryVerifySignedSessionCookie(string? cookieValue, out string sessionId)
    {
        sessionId = string.Empty;
        string trimmed = cookieValue?.Trim() ?? string.Empty;
        int dot = trimmed.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || dot > 96 || dot == trimmed.Length - 1 || trimmed.IndexOf('.', dot + 1) >= 0)
        {
            return false;
        }

        string candidateId = trimmed[..dot];
        if (candidateId.Any(char.IsWhiteSpace))
        {
            return false;
        }

        byte[] actualSig;
        try
        {
            actualSig = Base64Url.DecodeFromChars(trimmed.AsSpan(dot + 1));
        }
        catch (FormatException)
        {
            return false;
        }

        byte[] expectedSig = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"cookie|v1|{candidateId}"));
        if (actualSig.Length != expectedSig.Length || !CryptographicOperations.FixedTimeEquals(actualSig, expectedSig))
        {
            return false;
        }

        sessionId = candidateId;
        return true;
    }
}
