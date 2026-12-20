using System.Data;
using System.Data.Common;
using System.Diagnostics;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Application.Clicks;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Infrastructure.Persistence;

namespace Orbit.Modules.Ads.Infrastructure.Campaigns;

internal sealed class AtomicBudgetCounter(
    AdsDbContext dbContext,
    TimeProvider timeProvider) : IAtomicBudgetCounter
{
    internal const string ConditionalSpendSql = """
        UPDATE ads.campaigns
        SET daily_budget_spent_minor_units = daily_budget_spent_minor_units + @AmountMinorUnits,
            status = CASE
                WHEN (daily_budget_spent_minor_units + @AmountMinorUnits) >= daily_budget_limit_minor_units
                THEN 'BudgetExhausted'
                ELSE status
            END,
            updated_at = @UpdatedAt
        WHERE id = @CampaignId
          AND store_id = @StoreId
          AND status = 'Active'
          AND daily_budget_date = @BudgetDate
          AND daily_budget_currency = @CurrencyCode
          AND (daily_budget_spent_minor_units + @AmountMinorUnits) <= daily_budget_limit_minor_units
        RETURNING id AS CampaignId,
                  store_id AS StoreId,
                  daily_budget_limit_minor_units AS LimitMinorUnits,
                  daily_budget_spent_minor_units AS SpentMinorUnits,
                  daily_budget_date AS BudgetDate,
                  status AS StatusAfter;
        """;

    internal const string DiagnosticSql = """
        SELECT store_id AS StoreId,
               status AS Status,
               daily_budget_limit_minor_units AS LimitMinorUnits,
               daily_budget_spent_minor_units AS SpentMinorUnits,
               daily_budget_currency AS CurrencyCode,
               daily_budget_date AS BudgetDate
        FROM ads.campaigns
        WHERE id = @CampaignId
        LIMIT 1;
        """;

    public async Task<AtomicBudgetSpendResult> TrySpendAsync(
        CampaignId campaignId,
        Guid storeId,
        Money amount,
        DateOnly budgetDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(campaignId);
        ArgumentNullException.ThrowIfNull(amount);

        if (amount.MinorUnits <= 0)
        {
            return AtomicBudgetSpendResult.Failure(CampaignErrors.InvalidSpendAmount);
        }

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.atomic_budget.spend");
        activity?.SetTag("orbit.ads.campaign_id", campaignId.Value);

        DbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        DbTransaction? transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();
        DateTimeOffset now = timeProvider.GetUtcNow();

        BudgetSpendRow? row = await connection.QuerySingleOrDefaultAsync<BudgetSpendRow>(
            new CommandDefinition(
                commandText: ConditionalSpendSql,
                parameters: new
                {
                    CampaignId = campaignId.Value,
                    StoreId = storeId,
                    AmountMinorUnits = amount.MinorUnits,
                    CurrencyCode = amount.Currency.Code,
                    BudgetDate = budgetDate,
                    UpdatedAt = now.ToUniversalTime(),
                },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (row is not null)
        {
            bool exhaustedNow = string.Equals(row.StatusAfter, nameof(CampaignStatus.BudgetExhausted), StringComparison.Ordinal);
            return AtomicBudgetSpendResult.Success(
                CampaignId.From(row.CampaignId),
                row.StoreId,
                row.LimitMinorUnits,
                row.SpentMinorUnits,
                row.BudgetDate,
                exhaustedNow);
        }

        BudgetDiagnosticRow? diagnostic = await connection.QuerySingleOrDefaultAsync<BudgetDiagnosticRow>(
            new CommandDefinition(
                commandText: DiagnosticSql,
                parameters: new { CampaignId = campaignId.Value },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        Error error = ClassifyFailure(diagnostic, storeId, amount.Currency.Code, budgetDate);
        activity?.SetTag("orbit.ads.budget_failure_code", error.Code);
        return AtomicBudgetSpendResult.Failure(error);
    }

    private static Error ClassifyFailure(
        BudgetDiagnosticRow? diagnostic,
        Guid storeId,
        string currencyCode,
        DateOnly budgetDate)
    {
        if (diagnostic is null)
        {
            return CampaignErrors.NotFound;
        }

        if (diagnostic.StoreId != storeId)
        {
            return CampaignErrors.InvalidStatusTransition;
        }

        if (string.Equals(diagnostic.Status, nameof(CampaignStatus.BudgetExhausted), StringComparison.Ordinal))
        {
            return CampaignErrors.DailyBudgetExceeded;
        }

        if (!string.Equals(diagnostic.Status, nameof(CampaignStatus.Active), StringComparison.Ordinal))
        {
            return CampaignErrors.InvalidStatusTransition;
        }

        if (!string.Equals(diagnostic.CurrencyCode, currencyCode, StringComparison.OrdinalIgnoreCase))
        {
            return CampaignErrors.CurrencyMismatch;
        }

        if (diagnostic.BudgetDate != budgetDate)
        {
            return ClickErrors.StaleBudgetDate;
        }

        return CampaignErrors.DailyBudgetExceeded;
    }

    private sealed class BudgetSpendRow
    {
        public Guid CampaignId { get; init; }

        public Guid StoreId { get; init; }

        public long LimitMinorUnits { get; init; }

        public long SpentMinorUnits { get; init; }

        public DateOnly BudgetDate { get; init; }

        public string StatusAfter { get; init; } = string.Empty;
    }

    private sealed class BudgetDiagnosticRow
    {
        public Guid StoreId { get; init; }

        public string Status { get; init; } = string.Empty;

        public long LimitMinorUnits { get; init; }

        public long SpentMinorUnits { get; init; }

        public string CurrencyCode { get; init; } = string.Empty;

        public DateOnly BudgetDate { get; init; }
    }
}
