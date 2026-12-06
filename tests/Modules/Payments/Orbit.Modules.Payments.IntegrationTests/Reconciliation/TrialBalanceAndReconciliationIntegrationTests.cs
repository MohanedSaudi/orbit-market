using System.Text.Json;

using Dapper;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.Ledger.GetTrialBalance;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Application.Reconciliation;
using Orbit.Modules.Payments.Application.Reconciliation.GetReconciliationReport;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Infrastructure.Jobs;
using Orbit.Modules.Payments.Infrastructure.Ledger;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;

namespace Orbit.Modules.Payments.IntegrationTests.Reconciliation;

[Collection(PaymentsIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class TrialBalanceAndReconciliationIntegrationTests(PaymentsIntegrationFixture fixture)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = null,
    };

    [Fact]
    public async Task GetTrialBalance_AsOfAnyPastDate_DebitsEqualCreditsDirectlyFromLedger_AndIsolatesCurrencies()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        DateTimeOffset day1 = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset day2 = new(2026, 12, 4, 14, 0, 0, TimeSpan.Zero);
        DateTimeOffset day3 = new(2026, 12, 5, 16, 0, 0, TimeSpan.Zero);

        // Day 1: Capture 25_000 EGP + 10_000 SAR.
        fixture.Clock.SetUtcNow(day1);
        PaymentIntent intentDay1Egp = await PostCaptureAsync(25_000, Currency.Egp, "tx-tb-1", ct);
        await PostCaptureAsync(10_000, Currency.Sar, "tx-tb-sar-1", ct);

        // Day 2: Refund 5_000 EGP on intentDay1Egp + capture 15_000 EGP.
        fixture.Clock.SetUtcNow(day2);
        await PostRefundAsync(intentDay1Egp, 5_000, "ref-tb-1", ct);
        await PostCaptureAsync(15_000, Currency.Egp, "tx-tb-2", ct);

        // Day 3: Capture 30_000 EGP.
        fixture.Clock.SetUtcNow(day3);
        await PostCaptureAsync(30_000, Currency.Egp, "tx-tb-3", ct);

        await using AsyncServiceScope scope = fixture.CreateScope();
        IPaymentsApi paymentsApi = scope.ServiceProvider.GetRequiredService<IPaymentsApi>();

        // Before Day 1: empty balanced report.
        TrialBalanceDto beforeDay1 = await paymentsApi.GetTrialBalanceAsync(day1.AddHours(-1), "EGP", ct);
        Assert.Equal(0, beforeDay1.TotalDebitsMinorUnits);
        Assert.Equal(0, beforeDay1.TotalCreditsMinorUnits);
        Assert.Empty(beforeDay1.Lines);

        // As of Day 1: EGP has 25_000 debits == 25_000 credits; SAR isolated with 10_000 == 10_000.
        TrialBalanceDto asOfDay1 = await paymentsApi.GetTrialBalanceAsync(day1, "EGP", ct);
        Assert.Equal(25_000, asOfDay1.TotalDebitsMinorUnits);
        Assert.Equal(asOfDay1.TotalDebitsMinorUnits, asOfDay1.TotalCreditsMinorUnits);
        Assert.Equal(2, asOfDay1.Lines.Count);

        TrialBalanceDto asOfDay1Sar = await paymentsApi.GetTrialBalanceAsync(day1, "SAR", ct);
        Assert.Equal(10_000, asOfDay1Sar.TotalDebitsMinorUnits);
        Assert.Equal(asOfDay1Sar.TotalDebitsMinorUnits, asOfDay1Sar.TotalCreditsMinorUnits);

        // As of Day 2: includes Day 1 (25k) + Day 2 refund (5k) + Day 2 capture (15k) = 45k; strictly excludes Day 3 (30k).
        TrialBalanceDto asOfDay2 = await paymentsApi.GetTrialBalanceAsync(day2, "EGP", ct);
        Assert.Equal(45_000, asOfDay2.TotalDebitsMinorUnits);
        Assert.Equal(asOfDay2.TotalDebitsMinorUnits, asOfDay2.TotalCreditsMinorUnits);
        Assert.Contains(asOfDay2.Lines, l => l.AccountCode == PlatformLedgerAccountProvider.PlatformCashCode("EGP")
            && l.TotalDebitsMinorUnits == 40_000 && l.TotalCreditsMinorUnits == 5_000);
        Assert.Contains(asOfDay2.Lines, l => l.AccountCode == PlatformLedgerAccountProvider.EscrowCode("EGP")
            && l.TotalDebitsMinorUnits == 5_000 && l.TotalCreditsMinorUnits == 40_000);

        // As of Day 3: includes all 3 days = 75k debits == 75k credits.
        TrialBalanceDto asOfDay3 = await paymentsApi.GetTrialBalanceAsync(day3, "EGP", ct);
        Assert.Equal(75_000, asOfDay3.TotalDebitsMinorUnits);
        Assert.Equal(asOfDay3.TotalDebitsMinorUnits, asOfDay3.TotalCreditsMinorUnits);
    }

    [Fact]
    public async Task ReconciliationJob_WhenProviderReportMatchesLedger_PersistsMatchedRun_AndStagesNoOutboxEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        DateOnly yesterday = new(2026, 12, 5);
        fixture.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 5, 11, 0, 0, TimeSpan.Zero));
        PaymentIntent intent1 = await PostCaptureAsync(18_000, Currency.Egp, "tx-match-1", ct);
        await PostRefundAsync(intent1, 3_000, "ref-match-1", ct);

        fixture.SettlementReports.SetReport(
            yesterday,
            "EGP",
            [
                new ProviderSettlementLine("tx-match-1", "Capture", 18_000, "EGP", new DateTimeOffset(2026, 12, 5, 11, 5, 0, TimeSpan.Zero)),
                new ProviderSettlementLine("tx-match-1", "Refund", 3_000, "EGP", new DateTimeOffset(2026, 12, 5, 11, 10, 0, TimeSpan.Zero)),
            ]);

        // Run daily job at 02:00 UTC next day (2026-12-06).
        fixture.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 6, 2, 0, 0, TimeSpan.Zero));
        ReconciliationJob job = fixture.Services.GetRequiredService<ReconciliationJob>();
        ReconciliationJobResult jobResult = await job.ExecuteAsync(ct);

        Assert.Equal(yesterday, jobResult.ReportDate);
        Assert.Equal(1, jobResult.RunsExecuted);
        Assert.Equal(0, jobResult.TotalDiscrepanciesFound);

        await using AsyncServiceScope scope = fixture.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
        Result<ReconciliationRunDto> report = await dispatcher.SendAsync(
            new GetReconciliationReportQuery(yesterday, "EGP"), ct);

        Assert.True(report.IsSuccess);
        Assert.Equal("Matched", report.Value.Status);
        Assert.Equal(15_000, report.Value.LedgerNetMinorUnits);
        Assert.Equal(15_000, report.Value.ProviderNetMinorUnits);
        Assert.Empty(report.Value.Discrepancies);

        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        int outboxCount = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM payments.outbox_messages WHERE type = @Type;",
            new { Type = PaymentsEventTypes.ReconciliationDiscrepancyFound },
            cancellationToken: ct));
        Assert.Equal(0, outboxCount);
    }

    [Fact]
    public async Task ReconciliationJob_WhenProviderReportMismatchesLedger_PublishesDiscrepancyEvent_AndIsIdempotentOnRerun()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        DateOnly yesterday = new(2026, 12, 5);
        fixture.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 5, 9, 30, 0, TimeSpan.Zero));
        PaymentIntent intent1 = await PostCaptureAsync(15_000, Currency.Egp, "tx-rec-1", ct);
        await PostCaptureAsync(20_000, Currency.Egp, "tx-rec-2", ct);
        await PostRefundAsync(intent1, 5_000, "ref-rec-1", ct);

        // Provider report has: tx-rec-1 capture matched, tx-rec-2 capture short by 800, tx-rec-1 refund missing, tx-ghost capture missing in ledger.
        fixture.SettlementReports.SetReport(
            yesterday,
            "EGP",
            [
                new ProviderSettlementLine("tx-rec-1", "Capture", 15_000, "EGP", new DateTimeOffset(2026, 12, 5, 9, 31, 0, TimeSpan.Zero)),
                new ProviderSettlementLine("tx-rec-2", "Capture", 19_200, "EGP", new DateTimeOffset(2026, 12, 5, 9, 32, 0, TimeSpan.Zero)),
                new ProviderSettlementLine("tx-ghost", "Capture", 7_500, "EGP", new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero)),
            ]);

        fixture.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 6, 2, 0, 0, TimeSpan.Zero));
        ReconciliationJob job = fixture.Services.GetRequiredService<ReconciliationJob>();

        ReconciliationJobResult firstRun = await job.ExecuteAsync(ct);
        Assert.Equal(yesterday, firstRun.ReportDate);
        Assert.Equal(1, firstRun.RunsExecuted);
        Assert.Equal(3, firstRun.TotalDiscrepanciesFound);

        // Idempotent re-run on the same day must return existing run without duplicating DB rows or outbox events.
        ReconciliationJobResult secondRun = await job.ExecuteAsync(ct);
        Assert.Equal(1, secondRun.RunsExecuted);
        Assert.Equal(3, secondRun.TotalDiscrepanciesFound);

        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Result<ReconciliationRunDto> report = await dispatcher.SendAsync(
                new GetReconciliationReportQuery(yesterday, "EGP"), ct);

            Assert.True(report.IsSuccess);
            Assert.Equal("DiscrepanciesFound", report.Value.Status);
            Assert.Equal(30_000, report.Value.LedgerNetMinorUnits);
            Assert.Equal(41_700, report.Value.ProviderNetMinorUnits);
            Assert.Equal(3, report.Value.Discrepancies.Count);
            Assert.Contains(report.Value.Discrepancies, d => d.Type == "AmountMismatch" && d.ProviderTransactionId == "tx-rec-2" && d.DifferenceMinorUnits == -800);
            Assert.Contains(report.Value.Discrepancies, d => d.Type == "MissingInProvider" && d.ProviderTransactionId == "tx-rec-1" && d.OperationType == "Refund" && d.DifferenceMinorUnits == -5_000);
            Assert.Contains(report.Value.Discrepancies, d => d.Type == "MissingInLedger" && d.ProviderTransactionId == "tx-ghost" && d.DifferenceMinorUnits == 7_500);
        }

        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        List<string> payloads = [.. await conn.QueryAsync<string>(new CommandDefinition(
            "SELECT payload FROM payments.outbox_messages WHERE type = @Type;",
            new { Type = PaymentsEventTypes.ReconciliationDiscrepancyFound },
            cancellationToken: ct))];

        string payload = Assert.Single(payloads);
        ReconciliationDiscrepancyFoundIntegrationEvent? ev =
            JsonSerializer.Deserialize<ReconciliationDiscrepancyFoundIntegrationEvent>(payload, JsonOptions);
        Assert.NotNull(ev);
        Assert.Equal(yesterday, ev.ReportDate);
        Assert.Equal("paymob", ev.ProviderName);
        Assert.Equal("EGP", ev.CurrencyCode);
        Assert.Equal(3, ev.DiscrepancyCount);
        Assert.Equal(30_000, ev.LedgerNetMinorUnits);
        Assert.Equal(41_700, ev.ProviderNetMinorUnits);
        Assert.Equal(13_300, ev.TotalAbsoluteVarianceMinorUnits);
    }

    [Fact]
    public async Task GetTrialBalanceQueryHandler_WhenReadRepositoryReturnsImbalancedTotals_ReturnsFailure()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ImbalancedLedgerReadRepository fakeRepo = new();
        GetTrialBalanceQueryHandler handler = new(
            fakeRepo,
            fixture.Clock,
            NullLogger<GetTrialBalanceQueryHandler>.Instance);

        Result<TrialBalanceDto> result = await handler.HandleAsync(
            new GetTrialBalanceQuery(fixture.Clock.GetUtcNow(), "EGP"),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal(LedgerErrors.ImbalancedTrialBalance.Code, result.Error.Code);
    }

    private async Task<PaymentIntent> PostCaptureAsync(long amountMinorUnits, Currency currency, string txId, CancellationToken ct)
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        IPaymentIntentRepository intentRepo = scope.ServiceProvider.GetRequiredService<IPaymentIntentRepository>();
        PaymentLedgerPoster poster = scope.ServiceProvider.GetRequiredService<PaymentLedgerPoster>();
        IPaymentsUnitOfWork uow = scope.ServiceProvider.GetRequiredService<IPaymentsUnitOfWork>();

        Money amount = Money.FromMinorUnits(amountMinorUnits, currency).Value;
        PaymentIntent intent = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            amount,
            PaymentMethod.Meeza,
            CaptureMode.CaptureAtCheckout,
            $"pi-{txId}",
            fixture.Clock).Value;
        Assert.True(intent.Capture(amount, ProviderReference.Create("paymob", txId).Value, fixture.Clock).IsSuccess);

        await using IUnitOfWorkTransaction tx = await uow.BeginTransactionAsync(ct);
        await intentRepo.AddAsync(intent, ct);
        Result posted = await poster.PostCaptureAsync(intent, amount, $"cap-{txId}", $"Capture {txId}", ct);
        Assert.True(posted.IsSuccess);
        await tx.CommitAsync(ct);

        return intent;
    }

    private async Task PostRefundAsync(PaymentIntent intent, long amountMinorUnits, string refundKey, CancellationToken ct)
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        PaymentLedgerPoster poster = scope.ServiceProvider.GetRequiredService<PaymentLedgerPoster>();
        IPaymentsUnitOfWork uow = scope.ServiceProvider.GetRequiredService<IPaymentsUnitOfWork>();

        Money amount = Money.FromMinorUnits(amountMinorUnits, intent.Amount.Currency).Value;

        await using IUnitOfWorkTransaction tx = await uow.BeginTransactionAsync(ct);
        Result posted = await poster.PostRefundAsync(intent, amount, refundKey, $"Refund {refundKey}", ct);
        Assert.True(posted.IsSuccess);
        await tx.CommitAsync(ct);
    }

    private sealed class ImbalancedLedgerReadRepository : ILedgerReadRepository
    {
        public Task<VendorBalanceDto?> GetVendorBalanceAsync(Guid vendorId, string currencyCode, DateTimeOffset asOfUtc, CancellationToken cancellationToken) =>
            Task.FromResult<VendorBalanceDto?>(null);

        public Task<AccountStatementDto?> GetAccountStatementAsync(
            Guid ledgerAccountId,
            DateTimeOffset? fromUtc,
            DateTimeOffset? toUtc,
            int limit,
            DateTimeOffset? cursorPostedAt,
            Guid? cursorLineId,
            CancellationToken cancellationToken) =>
            Task.FromResult<AccountStatementDto?>(null);

        public Task<TrialBalanceDto> GetTrialBalanceAsync(DateTimeOffset asOfUtc, string currencyCode, CancellationToken cancellationToken) =>
            Task.FromResult(new TrialBalanceDto(asOfUtc, currencyCode, TotalDebitsMinorUnits: 10_000, TotalCreditsMinorUnits: 9_500, []));
    }
}
