using System.Data;
using System.Data.Common;
using System.Diagnostics;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Pricing.Infrastructure.Persistence;

namespace Orbit.Modules.Pricing.Infrastructure.Coupons;

internal sealed class AtomicCouponRedeemSqlRow
{
    public Guid CouponId { get; init; }

    public Guid StoreId { get; init; }

    public string Code { get; init; } = string.Empty;

    public int UsedCount { get; init; }

    public int? GlobalCap { get; init; }

    public int PerUserLimit { get; init; }
}

internal sealed class CouponDiagnosticSqlRow
{
    public bool IsActive { get; init; }

    public DateTimeOffset StartsAt { get; init; }

    public DateTimeOffset EndsAt { get; init; }

    public int UsedCount { get; init; }

    public int? GlobalCap { get; init; }

    public int PerUserLimit { get; init; }

    public int BuyerUsedCount { get; init; }
}

internal sealed class AtomicPromotionBudgetSqlRow
{
    public Guid PromotionId { get; init; }

    public Guid StoreId { get; init; }

    public long SpentBudgetMinorUnits { get; init; }

    public long? TotalBudgetMinorUnits { get; init; }

    public string BudgetCurrency { get; init; } = string.Empty;
}

internal sealed class PromotionBudgetDiagnosticSqlRow
{
    public bool IsActive { get; init; }

    public DateTimeOffset StartsAt { get; init; }

    public DateTimeOffset EndsAt { get; init; }

    public long SpentBudgetMinorUnits { get; init; }

    public long? TotalBudgetMinorUnits { get; init; }

    public string BudgetCurrency { get; init; } = string.Empty;
}

internal interface IAtomicCouponSqlSession
{
    bool HasActiveTransaction { get; }

    Task CreateSavepointAsync(string name, CancellationToken cancellationToken);

    Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken);

    Task ReleaseSavepointAsync(string name, CancellationToken cancellationToken);

    Task<int?> ExecuteUpsertPerUserUsageAsync(
        string sql,
        Guid couponId,
        Guid buyerId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);

    Task<AtomicCouponRedeemSqlRow?> ExecuteConditionalRedeemCouponAsync(
        string sql,
        Guid couponId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);

    Task<CouponDiagnosticSqlRow?> QueryCouponDiagnosticAsync(
        string sql,
        Guid couponId,
        Guid buyerId,
        CancellationToken cancellationToken);

    Task<int> ExecuteConditionalRevertUserUsageAsync(
        string sql,
        Guid couponId,
        Guid buyerId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);

    Task<int> ExecuteConditionalRevertCouponAsync(
        string sql,
        Guid couponId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);

    Task<AtomicPromotionBudgetSqlRow?> ExecuteConditionalReservePromotionBudgetAsync(
        string sql,
        Guid promotionId,
        long amountMinorUnits,
        string currencyCode,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);

    Task<PromotionBudgetDiagnosticSqlRow?> QueryPromotionBudgetDiagnosticAsync(
        string sql,
        Guid promotionId,
        CancellationToken cancellationToken);

    Task<int> ExecuteConditionalRevertPromotionBudgetAsync(
        string sql,
        Guid promotionId,
        long amountMinorUnits,
        string currencyCode,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);
}

internal sealed class EfCoreAtomicCouponSqlSession(
    PricingDbContext dbContext) : IAtomicCouponSqlSession
{
    public bool HasActiveTransaction => dbContext.Database.CurrentTransaction is not null;

    public Task CreateSavepointAsync(string name, CancellationToken cancellationToken) =>
        GetRequiredTransaction().CreateSavepointAsync(name, cancellationToken);

    public Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken) =>
        GetRequiredTransaction().RollbackToSavepointAsync(name, cancellationToken);

    public Task ReleaseSavepointAsync(string name, CancellationToken cancellationToken) =>
        GetRequiredTransaction().ReleaseSavepointAsync(name, cancellationToken);

    public async Task<int?> ExecuteUpsertPerUserUsageAsync(
        string sql,
        Guid couponId,
        Guid buyerId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.QuerySingleOrDefaultAsync<int?>(
            new CommandDefinition(
                commandText: sql,
                parameters: new { CouponId = couponId, BuyerId = buyerId, UpdatedAt = updatedAt.ToUniversalTime() },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<AtomicCouponRedeemSqlRow?> ExecuteConditionalRedeemCouponAsync(
        string sql,
        Guid couponId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.QuerySingleOrDefaultAsync<AtomicCouponRedeemSqlRow>(
            new CommandDefinition(
                commandText: sql,
                parameters: new { CouponId = couponId, UpdatedAt = updatedAt.ToUniversalTime() },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<CouponDiagnosticSqlRow?> QueryCouponDiagnosticAsync(
        string sql,
        Guid couponId,
        Guid buyerId,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.QuerySingleOrDefaultAsync<CouponDiagnosticSqlRow>(
            new CommandDefinition(
                commandText: sql,
                parameters: new { CouponId = couponId, BuyerId = buyerId },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<int> ExecuteConditionalRevertUserUsageAsync(
        string sql,
        Guid couponId,
        Guid buyerId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.ExecuteAsync(
            new CommandDefinition(
                commandText: sql,
                parameters: new { CouponId = couponId, BuyerId = buyerId, UpdatedAt = updatedAt.ToUniversalTime() },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<int> ExecuteConditionalRevertCouponAsync(
        string sql,
        Guid couponId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.ExecuteAsync(
            new CommandDefinition(
                commandText: sql,
                parameters: new { CouponId = couponId, UpdatedAt = updatedAt.ToUniversalTime() },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<AtomicPromotionBudgetSqlRow?> ExecuteConditionalReservePromotionBudgetAsync(
        string sql,
        Guid promotionId,
        long amountMinorUnits,
        string currencyCode,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.QuerySingleOrDefaultAsync<AtomicPromotionBudgetSqlRow>(
            new CommandDefinition(
                commandText: sql,
                parameters: new
                {
                    PromotionId = promotionId,
                    AmountMinorUnits = amountMinorUnits,
                    CurrencyCode = currencyCode,
                    UpdatedAt = updatedAt.ToUniversalTime(),
                },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<PromotionBudgetDiagnosticSqlRow?> QueryPromotionBudgetDiagnosticAsync(
        string sql,
        Guid promotionId,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.QuerySingleOrDefaultAsync<PromotionBudgetDiagnosticSqlRow>(
            new CommandDefinition(
                commandText: sql,
                parameters: new { PromotionId = promotionId },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<int> ExecuteConditionalRevertPromotionBudgetAsync(
        string sql,
        Guid promotionId,
        long amountMinorUnits,
        string currencyCode,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.ExecuteAsync(
            new CommandDefinition(
                commandText: sql,
                parameters: new
                {
                    PromotionId = promotionId,
                    AmountMinorUnits = amountMinorUnits,
                    CurrencyCode = currencyCode,
                    UpdatedAt = updatedAt.ToUniversalTime(),
                },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private IDbContextTransaction GetRequiredTransaction() =>
        dbContext.Database.CurrentTransaction
        ?? throw new InvalidOperationException("An active database transaction is required for savepoint operations.");

    private async Task<(DbConnection Connection, DbTransaction? Transaction)> GetConnectionAsync(
        CancellationToken cancellationToken)
    {
        DbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        return (connection, dbContext.Database.CurrentTransaction?.GetDbTransaction());
    }
}

/// <summary>
/// Enforces oversell-proof coupon global/per-user caps and vendor promotion total-budget caps
/// via PostgreSQL conditional <c>UPDATE</c>, unique <c>(coupon_id, buyer_id)</c> upsert,
/// canonical lock ordering, and savepoint rollback.
/// </summary>
internal sealed class AtomicCouponCounter(
    IAtomicCouponSqlSession sqlSession,
    TimeProvider timeProvider,
    ILogger<AtomicCouponCounter> logger) : IAtomicCouponCounter
{
    private const string RedeemCouponSavepointName = "orbit_redeem_coupon";
    private const string ReservePromoBudgetSavepointName = "orbit_reserve_promo_budget";

    internal const string UpsertPerUserUsageSql = """
        INSERT INTO pricing.coupon_user_usages (coupon_id, buyer_id, used_count, updated_at)
        SELECT c.id, @BuyerId, 1, @UpdatedAt
        FROM pricing.coupons c
        WHERE c.id = @CouponId
        ON CONFLICT (coupon_id, buyer_id) DO UPDATE
        SET used_count = pricing.coupon_user_usages.used_count + 1,
            updated_at = @UpdatedAt
        WHERE pricing.coupon_user_usages.used_count < (
            SELECT c2.per_user_limit
            FROM pricing.coupons c2
            WHERE c2.id = @CouponId
        )
        RETURNING used_count;
        """;

    internal const string ConditionalRedeemCouponSql = """
        UPDATE pricing.coupons
        SET used_count = used_count + 1,
            updated_at = @UpdatedAt
        WHERE id = @CouponId
          AND is_active = TRUE
          AND starts_at <= @UpdatedAt
          AND ends_at >= @UpdatedAt
          AND (global_cap IS NULL OR used_count < global_cap)
        RETURNING id AS CouponId,
                  store_id AS StoreId,
                  code AS Code,
                  used_count AS UsedCount,
                  global_cap AS GlobalCap,
                  per_user_limit AS PerUserLimit;
        """;

    internal const string CouponDiagnosticSql = """
        SELECT c.is_active AS IsActive,
               c.starts_at AS StartsAt,
               c.ends_at AS EndsAt,
               c.used_count AS UsedCount,
               c.global_cap AS GlobalCap,
               c.per_user_limit AS PerUserLimit,
               COALESCE(u.used_count, 0) AS BuyerUsedCount
        FROM pricing.coupons c
        LEFT JOIN pricing.coupon_user_usages u
          ON u.coupon_id = c.id AND u.buyer_id = @BuyerId
        WHERE c.id = @CouponId
        LIMIT 1;
        """;

    internal const string ConditionalRevertUserUsageSql = """
        UPDATE pricing.coupon_user_usages
        SET used_count = used_count - 1,
            updated_at = @UpdatedAt
        WHERE coupon_id = @CouponId
          AND buyer_id = @BuyerId
          AND used_count > 0;
        """;

    internal const string ConditionalRevertCouponSql = """
        UPDATE pricing.coupons
        SET used_count = used_count - 1,
            updated_at = @UpdatedAt
        WHERE id = @CouponId
          AND used_count > 0;
        """;

    internal const string ConditionalReservePromotionBudgetSql = """
        UPDATE pricing.promotions
        SET spent_budget_minor_units = spent_budget_minor_units + @AmountMinorUnits,
            updated_at = @UpdatedAt
        WHERE id = @PromotionId
          AND is_active = TRUE
          AND starts_at <= @UpdatedAt
          AND ends_at >= @UpdatedAt
          AND budget_currency = @CurrencyCode
          AND (total_budget_minor_units IS NULL
               OR (spent_budget_minor_units + @AmountMinorUnits) <= total_budget_minor_units)
        RETURNING id AS PromotionId,
                  store_id AS StoreId,
                  spent_budget_minor_units AS SpentBudgetMinorUnits,
                  total_budget_minor_units AS TotalBudgetMinorUnits,
                  budget_currency AS BudgetCurrency;
        """;

    internal const string PromotionBudgetDiagnosticSql = """
        SELECT p.is_active AS IsActive,
               p.starts_at AS StartsAt,
               p.ends_at AS EndsAt,
               p.spent_budget_minor_units AS SpentBudgetMinorUnits,
               p.total_budget_minor_units AS TotalBudgetMinorUnits,
               p.budget_currency AS BudgetCurrency
        FROM pricing.promotions p
        WHERE p.id = @PromotionId
        LIMIT 1;
        """;

    internal const string ConditionalRevertPromotionBudgetSql = """
        UPDATE pricing.promotions
        SET spent_budget_minor_units = spent_budget_minor_units - @AmountMinorUnits,
            updated_at = @UpdatedAt
        WHERE id = @PromotionId
          AND budget_currency = @CurrencyCode
          AND spent_budget_minor_units >= @AmountMinorUnits;
        """;

    public async Task<AtomicCouponRedeemResult> TryRedeemCouponAsync(
        CouponId couponId,
        Guid buyerId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(couponId);

        if (couponId.Value == Guid.Empty || buyerId == Guid.Empty)
        {
            return AtomicCouponRedeemResult.Failure(CouponErrors.InvalidCoupon);
        }

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.atomic_coupon.redeem");
        activity?.SetTag("orbit.pricing.coupon_id", couponId.Value);
        activity?.SetTag("orbit.pricing.buyer_id", buyerId);

        DateTimeOffset now = timeProvider.GetUtcNow();
        bool useSavepoint = sqlSession.HasActiveTransaction;
        if (useSavepoint)
        {
            await sqlSession.CreateSavepointAsync(RedeemCouponSavepointName, cancellationToken).ConfigureAwait(false);
        }

        // Canonical lock order: coupon_user_usages FIRST, coupons SECOND (identical to Revert).
        int? perUserUsedAfter = await sqlSession
            .ExecuteUpsertPerUserUsageAsync(UpsertPerUserUsageSql, couponId.Value, buyerId, now, cancellationToken)
            .ConfigureAwait(false);

        if (!perUserUsedAfter.HasValue)
        {
            if (useSavepoint)
            {
                await RollbackAndReleaseAsync(RedeemCouponSavepointName, cancellationToken).ConfigureAwait(false);
            }

            CouponDiagnosticSqlRow? diag = await sqlSession
                .QueryCouponDiagnosticAsync(CouponDiagnosticSql, couponId.Value, buyerId, cancellationToken)
                .ConfigureAwait(false);

            Error error = ClassifyCouponFailure(diag, now, perUserRejected: true);
            activity?.SetTag("orbit.pricing.failure_code", error.Code);
            return AtomicCouponRedeemResult.Failure(error);
        }

        AtomicCouponRedeemSqlRow? redeemed = await sqlSession
            .ExecuteConditionalRedeemCouponAsync(ConditionalRedeemCouponSql, couponId.Value, now, cancellationToken)
            .ConfigureAwait(false);

        if (redeemed is null)
        {
            if (useSavepoint)
            {
                await RollbackAndReleaseAsync(RedeemCouponSavepointName, cancellationToken).ConfigureAwait(false);
            }

            CouponDiagnosticSqlRow? diag = await sqlSession
                .QueryCouponDiagnosticAsync(CouponDiagnosticSql, couponId.Value, buyerId, cancellationToken)
                .ConfigureAwait(false);

            Error error = ClassifyCouponFailure(diag, now, perUserRejected: false);
            activity?.SetTag("orbit.pricing.failure_code", error.Code);
            return AtomicCouponRedeemResult.Failure(error);
        }

        if (useSavepoint)
        {
            await sqlSession.ReleaseSavepointAsync(RedeemCouponSavepointName, cancellationToken).ConfigureAwait(false);
        }

        return AtomicCouponRedeemResult.Success(
            CouponId.From(redeemed.CouponId),
            redeemed.StoreId,
            redeemed.Code,
            redeemed.UsedCount,
            redeemed.GlobalCap,
            perUserUsedAfter.Value);
    }

    public async Task<Result> TryRevertCouponAsync(
        CouponId couponId,
        Guid buyerId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(couponId);

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.atomic_coupon.revert");
        activity?.SetTag("orbit.pricing.coupon_id", couponId.Value);
        activity?.SetTag("orbit.pricing.buyer_id", buyerId);

        DateTimeOffset now = timeProvider.GetUtcNow();

        // Canonical lock order matching Redeem: coupon_user_usages FIRST, coupons SECOND.
        int userRows = await sqlSession
            .ExecuteConditionalRevertUserUsageAsync(ConditionalRevertUserUsageSql, couponId.Value, buyerId, now, cancellationToken)
            .ConfigureAwait(false);

        if (userRows != 1)
        {
            PricingTelemetry.AtomicCounterRevertRejected(logger, "coupon_user_usage", couponId.Value, "buyer_usage_zero_or_missing");
            return CouponErrors.CounterRevertFailed;
        }

        int couponRows = await sqlSession
            .ExecuteConditionalRevertCouponAsync(ConditionalRevertCouponSql, couponId.Value, now, cancellationToken)
            .ConfigureAwait(false);

        if (couponRows != 1)
        {
            PricingTelemetry.AtomicCounterRevertRejected(logger, "coupon", couponId.Value, "used_count_zero_or_missing");
            return CouponErrors.CounterRevertFailed;
        }

        return Result.Success();
    }

    public async Task<AtomicPromotionBudgetReserveResult> TryReservePromotionBudgetsAsync(
        IReadOnlyCollection<AtomicPromotionBudgetRequest> lines,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (lines.Count == 0)
        {
            throw new ArgumentException("At least one promotion budget line is required.", nameof(lines));
        }

        // Deterministic big-endian PromotionId ASC order prevents circular wait deadlocks.
        List<AtomicPromotionBudgetRequest> sorted = [.. lines.OrderBy(static x => x.PromotionId)];
        for (int i = 1; i < sorted.Count; i++)
        {
            if (sorted[i].PromotionId == sorted[i - 1].PromotionId)
            {
                return AtomicPromotionBudgetReserveResult.Failure(
                    sorted[i].PromotionId,
                    PromotionErrors.DuplicatePromotion);
            }
        }

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.atomic_promotion_budget.reserve");
        activity?.SetTag("orbit.pricing.promotion_count", sorted.Count);

        DateTimeOffset now = timeProvider.GetUtcNow();
        bool useSavepoint = sqlSession.HasActiveTransaction;
        if (useSavepoint)
        {
            await sqlSession.CreateSavepointAsync(ReservePromoBudgetSavepointName, cancellationToken).ConfigureAwait(false);
        }

        List<ReservedPromotionBudgetSnapshot> reserved = new(sorted.Count);
        foreach (AtomicPromotionBudgetRequest line in sorted)
        {
            if (line.Amount.IsZero)
            {
                if (useSavepoint)
                {
                    await RollbackAndReleaseAsync(ReservePromoBudgetSavepointName, cancellationToken).ConfigureAwait(false);
                }

                return AtomicPromotionBudgetReserveResult.Failure(line.PromotionId, PromotionErrors.InvalidBudget);
            }

            AtomicPromotionBudgetSqlRow? updated = await sqlSession
                .ExecuteConditionalReservePromotionBudgetAsync(
                    ConditionalReservePromotionBudgetSql,
                    line.PromotionId.Value,
                    line.Amount.MinorUnits,
                    line.Amount.Currency.Code,
                    now,
                    cancellationToken)
                .ConfigureAwait(false);

            if (updated is null)
            {
                if (useSavepoint)
                {
                    await RollbackAndReleaseAsync(ReservePromoBudgetSavepointName, cancellationToken).ConfigureAwait(false);
                }

                PromotionBudgetDiagnosticSqlRow? diag = await sqlSession
                    .QueryPromotionBudgetDiagnosticAsync(PromotionBudgetDiagnosticSql, line.PromotionId.Value, cancellationToken)
                    .ConfigureAwait(false);

                Error error = ClassifyPromotionBudgetFailure(diag, line.Amount.Currency.Code, now);
                activity?.SetTag("orbit.pricing.failed_promotion_id", line.PromotionId.Value);
                activity?.SetTag("orbit.pricing.failure_code", error.Code);
                return AtomicPromotionBudgetReserveResult.Failure(line.PromotionId, error);
            }

            reserved.Add(new ReservedPromotionBudgetSnapshot(
                PromotionId.From(updated.PromotionId),
                updated.StoreId,
                line.Amount,
                updated.SpentBudgetMinorUnits,
                updated.TotalBudgetMinorUnits));
        }

        if (useSavepoint)
        {
            await sqlSession.ReleaseSavepointAsync(ReservePromoBudgetSavepointName, cancellationToken).ConfigureAwait(false);
        }

        return AtomicPromotionBudgetReserveResult.Success(reserved);
    }

    public async Task<Result> TryRevertPromotionBudgetsAsync(
        IReadOnlyCollection<AtomicPromotionBudgetRequest> lines,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (lines.Count == 0)
        {
            return Result.Success();
        }

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.atomic_promotion_budget.revert");
        activity?.SetTag("orbit.pricing.promotion_count", lines.Count);

        DateTimeOffset now = timeProvider.GetUtcNow();
        foreach (AtomicPromotionBudgetRequest line in lines.OrderBy(static x => x.PromotionId))
        {
            int affected = await sqlSession
                .ExecuteConditionalRevertPromotionBudgetAsync(
                    ConditionalRevertPromotionBudgetSql,
                    line.PromotionId.Value,
                    line.Amount.MinorUnits,
                    line.Amount.Currency.Code,
                    now,
                    cancellationToken)
                .ConfigureAwait(false);

            if (affected != 1)
            {
                PricingTelemetry.AtomicCounterRevertRejected(
                    logger,
                    "promotion_budget",
                    line.PromotionId.Value,
                    line.Amount.Currency.Code);
                return PromotionErrors.BudgetRevertFailed;
            }
        }

        return Result.Success();
    }

    private async Task RollbackAndReleaseAsync(string savepointName, CancellationToken cancellationToken)
    {
        await sqlSession.RollbackToSavepointAsync(savepointName, cancellationToken).ConfigureAwait(false);
        await sqlSession.ReleaseSavepointAsync(savepointName, cancellationToken).ConfigureAwait(false);
    }

    private static Error ClassifyCouponFailure(
        CouponDiagnosticSqlRow? diag,
        DateTimeOffset now,
        bool perUserRejected)
    {
        if (diag is null)
        {
            return CouponErrors.NotFound;
        }

        if (!diag.IsActive)
        {
            return CouponErrors.Inactive;
        }

        if (now < diag.StartsAt || now > diag.EndsAt)
        {
            return CouponErrors.NotInEffectiveWindow;
        }

        if (perUserRejected && diag.BuyerUsedCount >= diag.PerUserLimit)
        {
            return CouponErrors.PerUserLimitReached;
        }

        if (diag.GlobalCap.HasValue && diag.UsedCount >= diag.GlobalCap.Value)
        {
            return CouponErrors.Exhausted;
        }

        return perUserRejected ? CouponErrors.PerUserLimitReached : CouponErrors.Exhausted;
    }

    private static Error ClassifyPromotionBudgetFailure(
        PromotionBudgetDiagnosticSqlRow? diag,
        string currencyCode,
        DateTimeOffset now)
    {
        if (diag is null)
        {
            return PromotionErrors.NotFound;
        }

        if (!diag.IsActive)
        {
            return PromotionErrors.Inactive;
        }

        if (now < diag.StartsAt || now > diag.EndsAt)
        {
            return PromotionErrors.NotInEffectiveWindow;
        }

        if (!string.Equals(diag.BudgetCurrency, currencyCode, StringComparison.OrdinalIgnoreCase))
        {
            return PromotionErrors.BudgetCurrencyMismatch;
        }

        return PromotionErrors.BudgetExhausted;
    }
}
