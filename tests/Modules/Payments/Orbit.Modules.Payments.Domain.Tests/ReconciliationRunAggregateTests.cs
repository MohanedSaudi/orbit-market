using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Reconciliation;
using Orbit.Modules.Payments.Domain.Reconciliation.Events;

namespace Orbit.Modules.Payments.Domain.Tests;

public sealed class ReconciliationRunAggregateTests
{
    private static readonly DateTimeOffset BaseUtcNow = new(2026, 12, 6, 2, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Yesterday = new(2026, 12, 5);

    [Fact]
    public void Reconcile_WhenLedgerAndProviderMatchExactly_ReturnsMatchedWithNoEvents()
    {
        FakeTimeProvider clock = new(BaseUtcNow);
        Guid intent1 = Guid.CreateVersion7();
        Guid intent2 = Guid.CreateVersion7();

        IReadOnlyList<LedgerSettlementItem> ledger =
        [
            new("tx-100", intent1, SettlementOperationType.Capture, Money.FromMinorUnits(15_000, Currency.Egp).Value),
            new("tx-200", intent2, SettlementOperationType.Refund, Money.FromMinorUnits(4_000, Currency.Egp).Value),
        ];

        IReadOnlyList<ProviderSettlementItem> provider =
        [
            new("TX-100", SettlementOperationType.Capture, Money.FromMinorUnits(15_000, Currency.Egp).Value),
            new("tx-200", SettlementOperationType.Refund, Money.FromMinorUnits(4_000, Currency.Egp).Value),
        ];

        Result<ReconciliationRun> result = ReconciliationRun.Reconcile(
            Yesterday,
            "paymob",
            Currency.Egp,
            ledger,
            provider,
            clock);

        Assert.True(result.IsSuccess);
        ReconciliationRun run = result.Value;
        Assert.Equal(Yesterday, run.ReportDate);
        Assert.Equal("paymob", run.ProviderName);
        Assert.Equal(Currency.Egp, run.Currency);
        Assert.Equal(ReconciliationStatus.Matched, run.Status);
        Assert.Equal(2, run.LedgerItemCount);
        Assert.Equal(2, run.ProviderItemCount);
        Assert.Equal(11_000, run.LedgerNetMinorUnits);
        Assert.Equal(11_000, run.ProviderNetMinorUnits);
        Assert.Empty(run.Discrepancies);
        Assert.Empty(run.DomainEvents);
    }

    [Fact]
    public void Reconcile_AggregatesMultiplePartialLinesForSameTransactionAndOperation()
    {
        FakeTimeProvider clock = new(BaseUtcNow);
        Guid intentId = Guid.CreateVersion7();

        IReadOnlyList<LedgerSettlementItem> ledger =
        [
            new("tx-partial", intentId, SettlementOperationType.Capture, Money.FromMinorUnits(6_000, Currency.Egp).Value),
            new("tx-partial", intentId, SettlementOperationType.Capture, Money.FromMinorUnits(4_000, Currency.Egp).Value),
        ];

        IReadOnlyList<ProviderSettlementItem> provider =
        [
            new("tx-partial", SettlementOperationType.Capture, Money.FromMinorUnits(10_000, Currency.Egp).Value),
        ];

        Result<ReconciliationRun> result = ReconciliationRun.Reconcile(
            Yesterday,
            "paymob",
            Currency.Egp,
            ledger,
            provider,
            clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(ReconciliationStatus.Matched, result.Value.Status);
        Assert.Empty(result.Value.Discrepancies);
        Assert.Empty(result.Value.DomainEvents);
    }

    [Fact]
    public void Reconcile_WhenMismatchesExist_ClassifiesAllThreeTypesAndRaisesSingleSummaryEvent()
    {
        FakeTimeProvider clock = new(BaseUtcNow);
        Guid intentMatched = Guid.CreateVersion7();
        Guid intentAmountDiff = Guid.CreateVersion7();
        Guid intentMissingInProvider = Guid.CreateVersion7();

        IReadOnlyList<LedgerSettlementItem> ledger =
        [
            new("tx-ok", intentMatched, SettlementOperationType.Capture, Money.FromMinorUnits(10_000, Currency.Egp).Value),
            new("tx-diff", intentAmountDiff, SettlementOperationType.Capture, Money.FromMinorUnits(20_000, Currency.Egp).Value),
            new("tx-ledger-only", intentMissingInProvider, SettlementOperationType.Refund, Money.FromMinorUnits(5_000, Currency.Egp).Value),
        ];

        IReadOnlyList<ProviderSettlementItem> provider =
        [
            new("tx-ok", SettlementOperationType.Capture, Money.FromMinorUnits(10_000, Currency.Egp).Value),
            new("tx-diff", SettlementOperationType.Capture, Money.FromMinorUnits(19_500, Currency.Egp).Value),
            new("tx-provider-only", SettlementOperationType.Capture, Money.FromMinorUnits(7_500, Currency.Egp).Value),
        ];

        Result<ReconciliationRun> result = ReconciliationRun.Reconcile(
            Yesterday,
            "paymob",
            Currency.Egp,
            ledger,
            provider,
            clock);

        Assert.True(result.IsSuccess);
        ReconciliationRun run = result.Value;
        Assert.Equal(ReconciliationStatus.DiscrepanciesFound, run.Status);
        Assert.Equal(25_000, run.LedgerNetMinorUnits);
        Assert.Equal(37_000, run.ProviderNetMinorUnits);
        Assert.Equal(3, run.Discrepancies.Count);

        Discrepancy amountMismatch = Assert.Single(run.Discrepancies, d => d.Type == DiscrepancyType.AmountMismatch);
        Assert.Equal("tx-diff", amountMismatch.ProviderTransactionId);
        Assert.Equal(intentAmountDiff, amountMismatch.PaymentIntentId);
        Assert.Equal(20_000, amountMismatch.ExpectedLedgerAmount.MinorUnits);
        Assert.Equal(19_500, amountMismatch.ProviderReportedAmount.MinorUnits);
        Assert.Equal(-500, amountMismatch.DifferenceMinorUnits);

        Discrepancy missingInProvider = Assert.Single(run.Discrepancies, d => d.Type == DiscrepancyType.MissingInProvider);
        Assert.Equal("tx-ledger-only", missingInProvider.ProviderTransactionId);
        Assert.Equal(SettlementOperationType.Refund, missingInProvider.OperationType);
        Assert.Equal(5_000, missingInProvider.ExpectedLedgerAmount.MinorUnits);
        Assert.Equal(0, missingInProvider.ProviderReportedAmount.MinorUnits);
        Assert.Equal(-5_000, missingInProvider.DifferenceMinorUnits);

        Discrepancy missingInLedger = Assert.Single(run.Discrepancies, d => d.Type == DiscrepancyType.MissingInLedger);
        Assert.Equal("tx-provider-only", missingInLedger.ProviderTransactionId);
        Assert.Null(missingInLedger.PaymentIntentId);
        Assert.Equal(0, missingInLedger.ExpectedLedgerAmount.MinorUnits);
        Assert.Equal(7_500, missingInLedger.ProviderReportedAmount.MinorUnits);
        Assert.Equal(7_500, missingInLedger.DifferenceMinorUnits);

        ReconciliationDiscrepancyFoundDomainEvent domainEvent = Assert.IsType<ReconciliationDiscrepancyFoundDomainEvent>(
            Assert.Single(run.DomainEvents));
        Assert.Equal(run.Id, domainEvent.ReconciliationRunId);
        Assert.Equal(Yesterday, domainEvent.ReportDate);
        Assert.Equal("paymob", domainEvent.ProviderName);
        Assert.Equal(Currency.Egp, domainEvent.Currency);
        Assert.Equal(3, domainEvent.DiscrepancyCount);
        Assert.Equal(25_000, domainEvent.LedgerNetMinorUnits);
        Assert.Equal(37_000, domainEvent.ProviderNetMinorUnits);
        Assert.Equal(13_000, domainEvent.TotalAbsoluteVarianceMinorUnits);
    }

    [Fact]
    public void Reconcile_WhenCurrencyMismatchesOrProviderNameMissing_ReturnsFailure()
    {
        FakeTimeProvider clock = new(BaseUtcNow);

        Result<ReconciliationRun> blankProvider = ReconciliationRun.Reconcile(
            Yesterday,
            "   ",
            Currency.Egp,
            [],
            [],
            clock);
        Assert.True(blankProvider.IsFailure);
        Assert.Equal(ReconciliationErrors.InvalidProviderName.Code, blankProvider.Error.Code);

        Result<ReconciliationRun> wrongCurrency = ReconciliationRun.Reconcile(
            Yesterday,
            "paymob",
            Currency.Egp,
            [],
            [new("tx-sar", SettlementOperationType.Capture, Money.FromMinorUnits(1_000, Currency.Sar).Value)],
            clock);
        Assert.True(wrongCurrency.IsFailure);
        Assert.Equal(ReconciliationErrors.CurrencyMismatch.Code, wrongCurrency.Error.Code);

        Result<ReconciliationRun> zeroAmount = ReconciliationRun.Reconcile(
            Yesterday,
            "paymob",
            Currency.Egp,
            [],
            [new("tx-zero", SettlementOperationType.Capture, Money.Zero(Currency.Egp))],
            clock);
        Assert.True(zeroAmount.IsFailure);
        Assert.Equal(ReconciliationErrors.InvalidAmount.Code, zeroAmount.Error.Code);
    }
}
