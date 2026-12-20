using System.Data;
using System.Data.Common;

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

        string key = ClickDeduplicationPolicy.BuildKey(sessionId, payload.CampaignId, payload.ProductId);
        DateTimeOffset expiresAt = deduplicationPolicy.ComputeExpiresAt(now);

        bool claimed = await dedupStore
            .TryClaimWindowAsync(key, now, expiresAt, cancellationToken)
            .ConfigureAwait(false);

        return claimed
            ? ClickFraudDecision.Valid()
            : ClickFraudDecision.Invalid(ClickValidity.DuplicateSession, "duplicate_session_within_window");
    }
}
