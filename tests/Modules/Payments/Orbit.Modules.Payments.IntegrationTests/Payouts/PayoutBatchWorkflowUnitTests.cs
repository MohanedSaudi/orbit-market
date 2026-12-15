using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Security;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Payouts;
using Orbit.Modules.Payments.Application.Payouts.ApprovePayoutBatch;
using Orbit.Modules.Payments.Application.Payouts.BuildPayoutBatch;
using Orbit.Modules.Payments.Application.Payouts.DomainEventHandlers;
using Orbit.Modules.Payments.Application.Payouts.ReviewPayoutBatch;
using Orbit.Modules.Payments.Application.Payouts.SendPayouts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Payments.Domain.Payouts.Events;
using Orbit.Modules.Payments.Infrastructure.Jobs;
using Orbit.Modules.Payments.Infrastructure.Messaging;
using Orbit.Modules.Payments.Infrastructure.Persistence;
using Orbit.Modules.Payments.Infrastructure.Providers;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;
using Orbit.Modules.Payments.Presentation;

namespace Orbit.Modules.Payments.IntegrationTests.Payouts;

public sealed class PayoutBatchWorkflowUnitTests
{
    private const string ValidEgyptIban1 = "EG380019000500000000263180002";
    private const string ValidEgyptIban2 = "EG110019000500000000263180003";
    private const string ValidEgyptIban3 = "EG810019000500000000263180004";
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 10, 1, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task BuildPayoutBatch_SkipsIneligibleVendors_AndIsIdempotentByKey()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MutableTimeProvider clock = new(BaseNow.AddHours(-80));

        Guid vendorEligible = Guid.CreateVersion7();
        Guid vendorCoolingOff = Guid.CreateVersion7();
        Guid vendorSuspended = Guid.CreateVersion7();
        Guid vendorBelowThreshold = Guid.CreateVersion7();
        Guid actor = Guid.CreateVersion7();

        InMemoryBankAccountRepository bankAccounts = new();
        bankAccounts.Seed(BankAccount.Register(
            vendorEligible, "Eligible Store", "Banque Misr", ValidEgyptIban1, "BMISEGCX",
            Currency.Egp, actor, TimeSpan.FromHours(72), clock).Value);
        bankAccounts.Seed(BankAccount.Register(
            vendorSuspended, "Suspended Store", "CIB", ValidEgyptIban2, "CIBEEGCX",
            Currency.Egp, actor, TimeSpan.FromHours(72), clock).Value);
        bankAccounts.Seed(BankAccount.Register(
            vendorBelowThreshold, "Small Store", "QNB", ValidEgyptIban3, "QNBAEGCX",
            Currency.Egp, actor, TimeSpan.FromHours(72), clock).Value);

        clock.SetUtcNow(BaseNow);
        bankAccounts.Seed(BankAccount.Register(
            vendorCoolingOff, "Fresh Bank Store", "Banque Misr", ValidEgyptIban1, "BMISEGCX",
            Currency.Egp, actor, TimeSpan.FromHours(72), clock).Value);

        InMemoryVendorPayoutHoldRepository holds = new();
        VendorPayoutHold suspendedHold = VendorPayoutHold.CreateHeld(vendorSuspended, "Policy review", 1, clock);
        holds.Seed(suspendedHold);

        InMemoryPayoutReadRepository readRepo = new(
        [
            new VendorPayoutExportCandidate(vendorEligible, 250_000, "EGP", "EGP", "Eligible Store", "Banque Misr", ValidEgyptIban1, "BMISEGCX", BaseNow.AddHours(-8), false),
            new VendorPayoutExportCandidate(vendorCoolingOff, 180_000, "EGP", "EGP", "Fresh Bank Store", "Banque Misr", ValidEgyptIban1, "BMISEGCX", BaseNow.AddHours(72), false),
            new VendorPayoutExportCandidate(vendorSuspended, 300_000, "EGP", "EGP", "Suspended Store", "CIB", ValidEgyptIban2, "CIBEEGCX", BaseNow.AddHours(-8), true),
            new VendorPayoutExportCandidate(vendorBelowThreshold, 5_000, "EGP", "EGP", "Small Store", "QNB", ValidEgyptIban3, "QNBAEGCX", BaseNow.AddHours(-8), false),
        ]);

        InMemoryPayoutBatchRepository batchRepo = new();
        BuildPayoutBatchCommandHandler handler = new(
            batchRepo,
            readRepo,
            bankAccounts,
            holds,
            Options.Create(new PayoutOptions { MinimumPayoutThresholdMinorUnits = 10_000 }),
            clock,
            NullLogger<BuildPayoutBatchCommandHandler>.Instance);

        BuildPayoutBatchCommand command = new("EGP", "payout-batch:2026-12-10:EGP");
        Result<BuildPayoutBatchResponse> first = await handler.HandleAsync(command, ct);

        Assert.True(first.IsSuccess);
        Assert.False(first.Value.AlreadyExisted);
        Assert.Single(first.Value.Batch.Lines);
        Assert.Equal(vendorEligible, first.Value.Batch.Lines[0].VendorId);
        Assert.Equal(250_000, first.Value.Batch.TotalAmountMinorUnits);
        Assert.Equal(3, first.Value.SkippedVendors.Count);
        Assert.Contains(first.Value.SkippedVendors, s => s.VendorId == vendorCoolingOff && s.Reason == nameof(PayoutSkipReason.BankAccountCoolingOff));
        Assert.Contains(first.Value.SkippedVendors, s => s.VendorId == vendorSuspended && s.Reason == nameof(PayoutSkipReason.VendorSuspended));
        Assert.Contains(first.Value.SkippedVendors, s => s.VendorId == vendorBelowThreshold && s.Reason == nameof(PayoutSkipReason.BelowMinimumThreshold));

        // Second call with identical nightly idempotency key reuses existing batch.
        Result<BuildPayoutBatchResponse> replay = await handler.HandleAsync(command, ct);
        Assert.True(replay.IsSuccess);
        Assert.True(replay.Value.AlreadyExisted);
        Assert.Equal(first.Value.Batch.Id, replay.Value.Batch.Id);
        Assert.Single(batchRepo.Batches);
    }

    [Fact]
    public async Task BuildPayoutBatchJob_SkipsCurrenciesWithNoEligibleVendors_AndReusesExistingBatchOnRetry()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MutableTimeProvider clock = new(BaseNow);

        Guid existingBatchId = Guid.CreateVersion7();
        int egpCalls = 0;

        StubJobDispatcher dispatcher = new(cmd =>
        {
            BuildPayoutBatchCommand build = Assert.IsType<BuildPayoutBatchCommand>(cmd);
            if (build.CurrencyCode == "SAR")
            {
                return Result.Failure<BuildPayoutBatchResponse>(PayoutErrors.NoEligibleVendors);
            }

            egpCalls++;
            bool alreadyExisted = egpCalls > 1;
            PayoutBatchDto dto = new(
                existingBatchId,
                build.IdempotencyKey,
                "EGP",
                125_000,
                nameof(PayoutBatchStatus.Built),
                null,
                BaseNow,
                null,
                null,
                null,
                null,
                null,
                null,
                []);
            return Result.Success(new BuildPayoutBatchResponse(dto, alreadyExisted, []));
        });

        ServiceCollection services = new();
        services.AddSingleton<IDispatcher>(dispatcher);
        await using ServiceProvider sp = services.BuildServiceProvider();

        BuildPayoutBatchJob job = new(
            sp.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new PayoutBatchJobOptions { Currencies = ["EGP", "SAR"] }),
            clock,
            NullLogger<BuildPayoutBatchJob>.Instance);

        BuildPayoutBatchJobResult firstRun = await job.ExecuteAsync(ct);
        Assert.Equal(new DateOnly(2026, 12, 10), firstRun.BatchDate);
        Assert.Equal(1, firstRun.BatchesCreated);
        Assert.Equal(0, firstRun.BatchesReused);
        Assert.Equal(1, firstRun.CurrenciesSkippedNoEligibleVendors);

        BuildPayoutBatchJobResult secondRun = await job.ExecuteAsync(ct);
        Assert.Equal(0, secondRun.BatchesCreated);
        Assert.Equal(1, secondRun.BatchesReused);
        Assert.Equal(1, secondRun.CurrenciesSkippedNoEligibleVendors);
    }

    [Fact]
    public async Task ReviewAndApprove_EnforcesFourEyes_AndSendsWithIdempotencyAndRestoresBalanceOnFailure()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MutableTimeProvider clock = new(BaseNow.AddHours(-80));

        Guid vendorOk = Guid.CreateVersion7();
        Guid vendorFail = Guid.CreateVersion7();
        Guid financeReviewer = Guid.CreateVersion7();
        Guid financeApprover = Guid.CreateVersion7();

        InMemoryBankAccountRepository bankAccounts = new();
        BankAccount okBank = BankAccount.Register(
            vendorOk, "Nile Electronics", "Banque Misr", ValidEgyptIban1, "BMISEGCX",
            Currency.Egp, vendorOk, TimeSpan.FromHours(72), clock).Value;
        BankAccount failBank = BankAccount.Register(
            vendorFail, "Delta Crafts", "CIB", ValidEgyptIban2, "CIBEEGCX",
            Currency.Egp, vendorFail, TimeSpan.FromHours(72), clock).Value;
        bankAccounts.Seed(okBank);
        bankAccounts.Seed(failBank);

        clock.SetUtcNow(BaseNow);

        PayoutBatch batch = PayoutBatch.Build(
            "payout-batch:2026-12-10:EGP",
            Currency.Egp,
            Money.FromMinorUnits(10_000, Currency.Egp).Value,
            [
                new PayoutCandidate(vendorOk, Money.FromMinorUnits(100_000, Currency.Egp).Value, okBank, false),
                new PayoutCandidate(vendorFail, Money.FromMinorUnits(50_000, Currency.Egp).Value, failBank, false),
            ],
            clock).Value;
        batch.ClearDomainEvents();

        InMemoryPayoutBatchRepository batchRepo = new();
        await batchRepo.AddAsync(batch, ct);

        ReviewPayoutBatchCommandHandler reviewHandler = new(
            batchRepo,
            clock,
            NullLogger<ReviewPayoutBatchCommandHandler>.Instance);

        ApprovePayoutBatchCommandHandler approveHandler = new(
            batchRepo,
            clock,
            NullLogger<ApprovePayoutBatchCommandHandler>.Instance);

        Result<PayoutBatchDto> reviewed = await reviewHandler.HandleAsync(
            new ReviewPayoutBatchCommand(batch.Id.Value, financeReviewer), ct);
        Assert.True(reviewed.IsSuccess);
        Assert.Equal(nameof(PayoutBatchStatus.Reviewed), reviewed.Value.Status);

        // Same Finance officer cannot approve.
        Result<PayoutBatchDto> selfApprove = await approveHandler.HandleAsync(
            new ApprovePayoutBatchCommand(batch.Id.Value, financeReviewer), ct);
        Assert.True(selfApprove.IsFailure);
        Assert.Equal(PayoutErrors.FourEyesViolation, selfApprove.Error);

        // Different Finance officer approves.
        Result<PayoutBatchDto> approved = await approveHandler.HandleAsync(
            new ApprovePayoutBatchCommand(batch.Id.Value, financeApprover), ct);
        Assert.True(approved.IsSuccess);
        Assert.Equal(nameof(PayoutBatchStatus.Approved), approved.Value.Status);
        Assert.Contains(batch.DomainEvents, e => e is PayoutBatchApprovedDomainEvent);
        batch.ClearDomainEvents();

        // SendPayouts with 1 accepted line and 1 bank-rejected line.
        InMemoryJournalEntryRepository journalRepo = new();
        InMemoryPayoutLedgerAccountProvider ledgerAccounts = new();
        RecordingBankTransferGateway gateway = new(req =>
        {
            List<BankTransferLineResult> results = [];
            foreach (BankTransferLineRequest line in req.Lines)
            {
                if (line.VendorId == vendorOk)
                {
                    results.Add(new BankTransferLineResult(line.LineId, true, $"bank_ref_{line.VendorId:N}", null));
                }
                else
                {
                    results.Add(new BankTransferLineResult(line.LineId, false, null, "Beneficiary account closed"));
                }
            }

            return Result.Success(new BankTransferBatchResult(req.BatchIdempotencyKey, results));
        });

        SendPayoutsCommandHandler sendHandler = new(
            batchRepo,
            bankAccounts,
            ledgerAccounts,
            journalRepo,
            gateway,
            clock,
            NullLogger<SendPayoutsCommandHandler>.Instance);

        Result<SendPayoutsResponse> sent = await sendHandler.HandleAsync(new SendPayoutsCommand(batch.Id.Value), ct);
        Assert.True(sent.IsSuccess);
        Assert.Equal(nameof(PayoutBatchStatus.PartiallyFailed), sent.Value.Batch.Status);
        Assert.Equal(1, sent.Value.SentCount);
        Assert.Equal(1, sent.Value.FailedCount);
        Assert.False(sent.Value.AlreadyProcessed);
        Assert.Single(gateway.Requests);
        Assert.Equal(batch.IdempotencyKey, gateway.Requests[0].BatchIdempotencyKey);

        // 2 initial VendorPayout journal entries posted (one per line).
        Assert.Equal(2, journalRepo.Entries.Count);

        // Dispatch PayoutFailedDomainEventHandler -> restores failed vendor's balance via mirror reversal.
        PayoutFailedDomainEvent failedEvent = Assert.Single(batch.DomainEvents.OfType<PayoutFailedDomainEvent>());
        PayoutFailedDomainEventHandler failedHandler = new(
            batchRepo,
            journalRepo,
            clock,
            NullLogger<PayoutFailedDomainEventHandler>.Instance);

        await failedHandler.HandleAsync(new DomainEventNotification<PayoutFailedDomainEvent>(failedEvent), ct);
        Assert.Equal(3, journalRepo.Entries.Count);

        JournalEntry reversal = Assert.Single(journalRepo.Entries, e => e.ReversedEntryId is not null);
        Assert.Equal(50_000, reversal.TotalCredits.MinorUnits);
        Assert.Equal(50_000, reversal.TotalDebits.MinorUnits);

        // Net ledger effect on vendorFail payable account is 0 (debit 50k + credit 50k restore).
        LedgerAccountId failPayableId = (await ledgerAccounts.GetPayoutAccountsAsync(vendorFail, Currency.Egp, ct)).VendorPayableId;
        long failNetChange = journalRepo.Entries
            .SelectMany(e => e.Lines)
            .Where(l => l.LedgerAccountId == failPayableId)
            .Sum(l => l.CreditMinorUnits - l.DebitMinorUnits);
        Assert.Equal(0, failNetChange);

        // Net ledger effect on vendorOk payable account is -100_000 (debited).
        LedgerAccountId okPayableId = (await ledgerAccounts.GetPayoutAccountsAsync(vendorOk, Currency.Egp, ct)).VendorPayableId;
        long okNetChange = journalRepo.Entries
            .SelectMany(e => e.Lines)
            .Where(l => l.LedgerAccountId == okPayableId)
            .Sum(l => l.CreditMinorUnits - l.DebitMinorUnits);
        Assert.Equal(-100_000, okNetChange);

        // Replaying PayoutFailedDomainEventHandler is idempotent (no duplicate reversal).
        await failedHandler.HandleAsync(new DomainEventNotification<PayoutFailedDomainEvent>(failedEvent), ct);
        Assert.Equal(3, journalRepo.Entries.Count);

        // Retrying SendPayouts on finalized batch does NOT call BankTransferGateway again.
        Result<SendPayoutsResponse> retrySend = await sendHandler.HandleAsync(new SendPayoutsCommand(batch.Id.Value), ct);
        Assert.True(retrySend.IsSuccess);
        Assert.True(retrySend.Value.AlreadyProcessed);
        Assert.Single(gateway.Requests);
        Assert.Equal(3, journalRepo.Entries.Count);
    }

    [Fact]
    public async Task BankTransferGateway_StubIsDeterministic_AndSandboxSendsBatchIdempotencyHeader()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        PayoutBatchId batchId = PayoutBatchId.New(TimeProvider.System);
        PayoutLineId line1 = PayoutLineId.New(TimeProvider.System);
        PayoutLineId line2 = PayoutLineId.New(TimeProvider.System);

        BankTransferBatchRequest request = new(
            batchId,
            "payout-batch:2026-12-10:EGP",
            Currency.Egp,
            [
                new BankTransferLineRequest(line1, Guid.CreateVersion7(), "payout-batch:2026-12-10:EGP:v1", Money.FromMinorUnits(100_000, Currency.Egp).Value, "Holder 1", "Banque Misr", ValidEgyptIban1, "BMISEGCX"),
                new BankTransferLineRequest(line2, Guid.CreateVersion7(), "payout-batch:2026-12-10:EGP:v2", Money.FromMinorUnits(50_000, Currency.Egp).Value, "Holder 2", "CIB", ValidEgyptIban2, "CIBEEGCX"),
            ]);

        // Stub mode: deterministic & idempotent across retries.
        using HttpClient unusedClient = new();
        BankTransferGateway stubGateway = new(
            unusedClient,
            Options.Create(new BankTransferOptions { Mode = BankTransferProviderMode.Stub }),
            NullLogger<BankTransferGateway>.Instance);

        Result<BankTransferBatchResult> stub1 = await stubGateway.DispatchBatchAsync(request, ct);
        Result<BankTransferBatchResult> stub2 = await stubGateway.DispatchBatchAsync(request, ct);
        Assert.True(stub1.IsSuccess);
        Assert.True(stub2.IsSuccess);
        Assert.Equal(stub1.Value.LineResults[0].BankTransferReference, stub2.Value.LineResults[0].BankTransferReference);
        Assert.All(stub1.Value.LineResults, r => Assert.True(r.Accepted));

        // Sandbox mode: verifies Idempotency-Key header & mixed response parsing.
        string? capturedIdempotencyHeader = null;
        string responseJson = $$"""
            {
              "batchIdempotencyKey": "{{request.BatchIdempotencyKey}}",
              "results": [
                { "lineId": "{{line1.Value:D}}", "accepted": true, "bankTransferReference": "eft_998877" },
                { "lineId": "{{line2.Value:D}}", "accepted": false, "failureReason": "IBAN frozen" }
              ]
            }
            """;

        using StubHttpMessageHandler httpHandler = new(req =>
        {
            capturedIdempotencyHeader = req.Headers.TryGetValues("Idempotency-Key", out IEnumerable<string>? values)
                ? values.FirstOrDefault()
                : null;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json"),
            };
        });
        using HttpClient sandboxClient = new(httpHandler);
        BankTransferGateway sandboxGateway = new(
            sandboxClient,
            Options.Create(new BankTransferOptions
            {
                Mode = BankTransferProviderMode.Sandbox,
                BaseUrl = "https://sandbox.bank.orbit.test",
                ApiKey = "test-bank-api-key",
            }),
            NullLogger<BankTransferGateway>.Instance);

        Result<BankTransferBatchResult> sandbox = await sandboxGateway.DispatchBatchAsync(request, ct);
        Assert.True(sandbox.IsSuccess);
        Assert.Equal(request.BatchIdempotencyKey, capturedIdempotencyHeader);
        Assert.Equal(2, sandbox.Value.LineResults.Count);
        Assert.True(sandbox.Value.LineResults[0].Accepted);
        Assert.Equal("eft_998877", sandbox.Value.LineResults[0].BankTransferReference);
        Assert.False(sandbox.Value.LineResults[1].Accepted);
        Assert.Equal("IBAN frozen", sandbox.Value.LineResults[1].FailureReason);
    }

    [Fact]
    public void PaymentsDbContext_HasNoPendingModelChanges_After0007AddPayoutBatches()
    {
        PaymentsDbContextFactory factory = new();
        using PaymentsDbContext dbContext = factory.CreateDbContext([]);
        Assert.False(dbContext.Database.HasPendingModelChanges());

        var batchType = dbContext.Model.FindEntityType(typeof(PayoutBatch))!;
        var lineType = dbContext.Model.FindEntityType(typeof(PayoutLine))!;
        Assert.NotNull(batchType.ConstructorBinding);
        Assert.NotNull(lineType.ConstructorBinding);

        // Verify EF Core parameterless constructors bind cleanly and instantiate without throwing
        // (regression check against StronglyTypedId rejecting Guid.Empty during materialization).
        Assert.Empty(batchType.ConstructorBinding.ParameterBindings);
        Assert.Empty(lineType.ConstructorBinding.ParameterBindings);
        Assert.NotNull(batchType.FindNavigation(nameof(PayoutBatch.Lines))?.FieldInfo);
        Assert.NotNull(Activator.CreateInstance(typeof(PayoutBatch), nonPublic: true));
        Assert.NotNull(Activator.CreateInstance(typeof(PayoutLine), nonPublic: true));

        string sql = dbContext.PayoutBatches
            .Include(x => x.Lines)
            .Where(x => x.IdempotencyKey == "payout-batch:2026-12-10:EGP")
            .ToQueryString();
        Assert.Contains("payout_batches", sql, StringComparison.Ordinal);
        Assert.Contains("payout_lines", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void PaymentsOutboxEventMapper_MapsAllFourPayoutDomainEvents()
    {
        MutableTimeProvider clock = new(BaseNow);
        PaymentsOutboxEventMapper mapper = new();
        PayoutBatchId batchId = PayoutBatchId.New(clock);
        PayoutLineId lineId = PayoutLineId.New(clock);
        BankAccountId bankId = BankAccountId.New(clock);
        Money amount = Money.FromMinorUnits(100_000, Currency.Egp).Value;

        OutboxEventDescriptor? built = mapper.Map(new PayoutBatchBuiltDomainEvent(batchId, "k1", amount, 2, 1, clock));
        Assert.NotNull(built);
        Assert.Equal(PaymentsEventTypes.PayoutBatchBuilt, built.EventType);
        Assert.IsType<PayoutBatchBuiltIntegrationEvent>(built.Payload);

        OutboxEventDescriptor? approved = mapper.Map(new PayoutBatchApprovedDomainEvent(
            batchId, "k1", Guid.CreateVersion7(), Guid.CreateVersion7(), amount, 2, clock));
        Assert.NotNull(approved);
        Assert.Equal(PaymentsEventTypes.PayoutBatchApproved, approved.EventType);
        Assert.IsType<PayoutBatchApprovedIntegrationEvent>(approved.Payload);

        OutboxEventDescriptor? sent = mapper.Map(new PayoutSentDomainEvent(
            batchId, lineId, Guid.CreateVersion7(), bankId, amount, "ref_1", clock));
        Assert.NotNull(sent);
        Assert.Equal(PaymentsEventTypes.PayoutSent, sent.EventType);
        Assert.IsType<PayoutSentIntegrationEvent>(sent.Payload);

        OutboxEventDescriptor? failed = mapper.Map(new PayoutFailedDomainEvent(
            batchId, lineId, Guid.CreateVersion7(), bankId, amount, "IBAN closed", clock));
        Assert.NotNull(failed);
        Assert.Equal(PaymentsEventTypes.PayoutFailed, failed.EventType);
        Assert.IsType<PayoutFailedIntegrationEvent>(failed.Payload);
    }

    [Fact]
    public async Task PayoutBatchEndpoints_EnforceStepUpMfa_FourEyes_AndDispatchWithRestoreOverHttp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MutableTimeProvider clock = new(BaseNow.AddHours(-80));

        Guid vendorOk = Guid.CreateVersion7();
        Guid vendorFail = Guid.CreateVersion7();
        Guid financeOfficerA = Guid.CreateVersion7();
        Guid financeOfficerB = Guid.CreateVersion7();

        InMemoryBankAccountRepository bankAccounts = new();
        BankAccount okBank = BankAccount.Register(
            vendorOk, "Nile Goods", "Banque Misr", ValidEgyptIban1, "BMISEGCX",
            Currency.Egp, vendorOk, TimeSpan.FromHours(72), clock).Value;
        BankAccount failBank = BankAccount.Register(
            vendorFail, "Delta Crafts", "CIB", ValidEgyptIban2, "CIBEEGCX",
            Currency.Egp, vendorFail, TimeSpan.FromHours(72), clock).Value;
        bankAccounts.Seed(okBank);
        bankAccounts.Seed(failBank);

        clock.SetUtcNow(BaseNow);

        PayoutBatch batch = PayoutBatch.Build(
            "payout-batch:2026-12-10:EGP",
            Currency.Egp,
            Money.FromMinorUnits(10_000, Currency.Egp).Value,
            [
                new PayoutCandidate(vendorOk, Money.FromMinorUnits(120_000, Currency.Egp).Value, okBank, false),
                new PayoutCandidate(vendorFail, Money.FromMinorUnits(45_000, Currency.Egp).Value, failBank, false),
            ],
            clock).Value;
        batch.ClearDomainEvents();

        InMemoryPayoutBatchRepository batchRepo = new();
        await batchRepo.AddAsync(batch, ct);

        InMemoryJournalEntryRepository journalRepo = new();
        InMemoryPayoutLedgerAccountProvider ledgerAccounts = new();
        RecordingBankTransferGateway gateway = new(req =>
        {
            List<BankTransferLineResult> results = req.Lines.Select(line =>
                line.VendorId == vendorOk
                    ? new BankTransferLineResult(line.LineId, true, $"eft_{line.VendorId:N}", null)
                    : new BankTransferLineResult(line.LineId, false, null, "Account closed")).ToList();
            return Result.Success(new BankTransferBatchResult(req.BatchIdempotencyKey, results));
        });

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton<IPayoutBatchRepository>(batchRepo);
        builder.Services.AddSingleton<IBankAccountRepository>(bankAccounts);
        builder.Services.AddSingleton<IVendorPayoutHoldRepository>(new InMemoryVendorPayoutHoldRepository());
        builder.Services.AddSingleton<IPayoutReadRepository>(new InMemoryPayoutReadRepository([]));
        builder.Services.AddSingleton<IJournalEntryRepository>(journalRepo);
        builder.Services.AddSingleton<IPayoutLedgerAccountProvider>(ledgerAccounts);
        builder.Services.AddSingleton<IBankTransferGateway>(gateway);
        builder.Services.AddScoped<IPaymentsUnitOfWork>(sp =>
            new InMemoryPaymentsUnitOfWork(batchRepo, sp.GetRequiredService<IDispatcher>()));
        builder.Services.AddModuleUnitOfWork<IPaymentsUnitOfWork, IPaymentsUnitOfWork>();
        builder.Services.AddOrbitDispatcher(opts =>
            opts.RegisterServicesFromAssemblyContaining<IPaymentsUnitOfWork>());
        builder.Services.AddPaymentsAuthorization();
        builder.Services
            .AddAuthentication(UnitTestAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, UnitTestAuthHandler>(UnitTestAuthHandler.SchemeName, _ => { });
        builder.Services.AddSingleton<IAuthorizationHandler, UnitTestStepUpHandler>();
        builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, UnitTestStepUpResultHandler>();

        await using WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapPaymentsEndpoints();
        await app.StartAsync(ct);

        using HttpClient client = new() { BaseAddress = new Uri(app.Urls.Single()) };

        // 1. Review by Finance Officer A -> 200 OK.
        using (HttpResponseMessage res = await SendPostAsync(client, $"/api/v1/payments/payout-batches/{batch.Id.Value:D}/review", financeOfficerA, "1", BaseNow, "Finance", ct))
        {
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }

        // 2. Self-approval by Officer A (even with strong MFA) -> 403 Forbidden.
        using (HttpResponseMessage res = await SendPostAsync(client, $"/api/v1/payments/payout-batches/{batch.Id.Value:D}/approve", financeOfficerA, "2", BaseNow, "Finance", ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        }

        // 3. Approval by Officer B with weak MFA (acr=1) -> 401 RFC 9470 challenge.
        using (HttpResponseMessage res = await SendPostAsync(client, $"/api/v1/payments/payout-batches/{batch.Id.Value:D}/approve", financeOfficerB, "1", BaseNow, "Finance", ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            Assert.Contains("insufficient_user_authentication", res.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        }

        // 4. Approval by Officer B with stale auth_time (>300s) -> 401 RFC 9470 challenge.
        using (HttpResponseMessage res = await SendPostAsync(client, $"/api/v1/payments/payout-batches/{batch.Id.Value:D}/approve", financeOfficerB, "2", BaseNow.AddMinutes(-10), "Finance", ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        }

        // 5. Approval by Officer B with fresh step-up MFA (acr=2) -> 200 OK, dispatches with batch idempotency key & restores failed vendor.
        using (HttpResponseMessage res = await SendPostAsync(client, $"/api/v1/payments/payout-batches/{batch.Id.Value:D}/approve", financeOfficerB, "2", BaseNow, "Finance", ct))
        {
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            SendPayoutsResponse? payload = await res.Content.ReadFromJsonAsync<SendPayoutsResponse>(ct);
            Assert.NotNull(payload);
            Assert.Equal(nameof(PayoutBatchStatus.PartiallyFailed), payload.Batch.Status);
            Assert.Equal(1, payload.SentCount);
            Assert.Equal(1, payload.FailedCount);
        }

        Assert.Single(gateway.Requests);
        Assert.Equal("payout-batch:2026-12-10:EGP", gateway.Requests[0].BatchIdempotencyKey);
        Assert.Equal(3, journalRepo.Entries.Count); // 2 initial debits + 1 mirror reversal for vendorFail
        Assert.Single(journalRepo.Entries, e => e.ReversedEntryId is not null);

        await app.StopAsync(ct);
    }

    private static Task<HttpResponseMessage> SendPostAsync(
        HttpClient client,
        string path,
        Guid userId,
        string acr,
        DateTimeOffset authTime,
        string roles,
        CancellationToken ct)
    {
        HttpRequestMessage req = new(HttpMethod.Post, path);
        req.Headers.Add(UnitTestAuthHandler.SubjectHeader, userId.ToString("D", CultureInfo.InvariantCulture));
        req.Headers.Add(UnitTestAuthHandler.AcrHeader, acr);
        req.Headers.Add(UnitTestAuthHandler.AuthTimeHeader, authTime.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        req.Headers.Add(UnitTestAuthHandler.RolesHeader, roles);
        return client.SendAsync(req, ct);
    }

    private sealed class InMemoryPaymentsUnitOfWork(
        InMemoryPayoutBatchRepository batchRepo,
        IDispatcher dispatcher) : IPaymentsUnitOfWork
    {
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IUnitOfWorkTransaction>(new Tx(batchRepo, dispatcher));

        private sealed class Tx(InMemoryPayoutBatchRepository batchRepo, IDispatcher dispatcher) : IUnitOfWorkTransaction
        {
            public async Task CommitAsync(CancellationToken cancellationToken)
            {
                List<IDomainEvent> pending = [];
                foreach (PayoutBatch b in batchRepo.Batches)
                {
                    if (b.DomainEvents.Count > 0)
                    {
                        pending.AddRange(b.DomainEvents);
                        b.ClearDomainEvents();
                    }
                }

                foreach (IDomainEvent domainEvent in pending)
                {
                    Type notificationType = typeof(DomainEventNotification<>).MakeGenericType(domainEvent.GetType());
                    object notification = Activator.CreateInstance(notificationType, domainEvent)!;
                    await dispatcher.PublishAsync(notification, cancellationToken).ConfigureAwait(false);
                }
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class UnitTestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "PayoutUnitTestAuth";
        public const string SubjectHeader = "X-Test-Sub";
        public const string AcrHeader = "X-Test-Acr";
        public const string AuthTimeHeader = "X-Test-AuthTime";
        public const string RolesHeader = "X-Test-Roles";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(SubjectHeader, out var sub) || string.IsNullOrWhiteSpace(sub.ToString()))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new("user_id", sub.ToString()), new("sub", sub.ToString())];
            if (Request.Headers.TryGetValue(AcrHeader, out var acr))
            {
                claims.Add(new Claim("acr", acr.ToString()));
            }

            if (Request.Headers.TryGetValue(AuthTimeHeader, out var authTime))
            {
                claims.Add(new Claim("auth_time", authTime.ToString()));
            }

            if (Request.Headers.TryGetValue(RolesHeader, out var roles))
            {
                foreach (string role in roles.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    claims.Add(new Claim(ClaimTypes.Role, role));
                }
            }

            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName)));
        }
    }

    private sealed class UnitTestStepUpHandler(TimeProvider timeProvider) : AuthorizationHandler<StepUpMfaRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, StepUpMfaRequirement requirement)
        {
            if (context.User.Identity?.IsAuthenticated != true)
            {
                return Task.CompletedTask;
            }

            if (!int.TryParse(context.User.FindFirst("acr")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int acr)
                || acr < requirement.MinimumAcr)
            {
                return Task.CompletedTask;
            }

            if (!long.TryParse(context.User.FindFirst("auth_time")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long epoch))
            {
                return Task.CompletedTask;
            }

            if ((timeProvider.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(epoch)) > TimeSpan.FromSeconds(requirement.MaxAgeSeconds))
            {
                return Task.CompletedTask;
            }

            context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }

    private sealed class UnitTestStepUpResultHandler : IAuthorizationMiddlewareResultHandler
    {
        private readonly AuthorizationMiddlewareResultHandler _defaultHandler = new();

        public async Task HandleAsync(
            RequestDelegate next,
            HttpContext context,
            AuthorizationPolicy policy,
            PolicyAuthorizationResult authorizeResult)
        {
            if (authorizeResult.Forbidden
                && authorizeResult.AuthorizationFailure is { } failure
                && failure.FailedRequirements.All(r => r is StepUpMfaRequirement)
                && failure.FailedRequirements.Any())
            {
                StepUpMfaRequirement[] failed = [.. failure.FailedRequirements.OfType<StepUpMfaRequirement>()];
                string acrValues = failed.Max(r => r.MinimumAcr).ToString(CultureInfo.InvariantCulture);
                string maxAge = failed.Min(r => r.MaxAgeSeconds).ToString(CultureInfo.InvariantCulture);
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate =
                    $"Bearer error=\"insufficient_user_authentication\", acr_values=\"{acrValues}\", max_age=\"{maxAge}\"";
                return;
            }

            await _defaultHandler.HandleAsync(next, context, policy, authorizeResult).ConfigureAwait(false);
        }
    }

    private sealed class InMemoryPayoutBatchRepository : IPayoutBatchRepository
    {
        public List<PayoutBatch> Batches { get; } = [];

        public Task<PayoutBatch?> GetByIdAsync(PayoutBatchId id, CancellationToken cancellationToken) =>
            Task.FromResult(Batches.Find(b => b.Id == id));

        public Task<PayoutBatch?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(Batches.Find(b => string.Equals(b.IdempotencyKey, idempotencyKey, StringComparison.Ordinal)));

        public Task AddAsync(PayoutBatch batch, CancellationToken cancellationToken)
        {
            Batches.Add(batch);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryBankAccountRepository : IBankAccountRepository
    {
        private readonly Dictionary<Guid, BankAccount> _accounts = [];

        public void Seed(BankAccount account) => _accounts[account.VendorId] = account;

        public Task<BankAccount?> GetByVendorIdAsync(Guid vendorId, CancellationToken cancellationToken) =>
            Task.FromResult(_accounts.GetValueOrDefault(vendorId));

        public Task<IReadOnlyDictionary<Guid, BankAccount>> GetByVendorIdsAsync(
            IReadOnlyCollection<Guid> vendorIds,
            CancellationToken cancellationToken)
        {
            Dictionary<Guid, BankAccount> result = [];
            foreach (Guid id in vendorIds)
            {
                if (_accounts.TryGetValue(id, out BankAccount? account))
                {
                    result[id] = account;
                }
            }

            return Task.FromResult<IReadOnlyDictionary<Guid, BankAccount>>(result);
        }

        public Task AddAsync(BankAccount bankAccount, CancellationToken cancellationToken)
        {
            _accounts[bankAccount.VendorId] = bankAccount;
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryVendorPayoutHoldRepository : IVendorPayoutHoldRepository
    {
        private readonly Dictionary<Guid, VendorPayoutHold> _holds = [];

        public void Seed(VendorPayoutHold hold) => _holds[hold.VendorId] = hold;

        public Task<VendorPayoutHold?> GetByVendorIdAsync(Guid vendorId, CancellationToken cancellationToken) =>
            Task.FromResult(_holds.GetValueOrDefault(vendorId));

        public Task<IReadOnlyDictionary<Guid, VendorPayoutHold>> GetByVendorIdsAsync(
            IReadOnlyCollection<Guid> vendorIds,
            CancellationToken cancellationToken)
        {
            Dictionary<Guid, VendorPayoutHold> result = [];
            foreach (Guid id in vendorIds)
            {
                if (_holds.TryGetValue(id, out VendorPayoutHold? hold))
                {
                    result[id] = hold;
                }
            }

            return Task.FromResult<IReadOnlyDictionary<Guid, VendorPayoutHold>>(result);
        }

        public Task<bool> IsPayoutHeldAsync(Guid vendorId, CancellationToken cancellationToken) =>
            Task.FromResult(_holds.TryGetValue(vendorId, out VendorPayoutHold? hold) && hold.IsHeld);

        public Task AddAsync(VendorPayoutHold hold, CancellationToken cancellationToken)
        {
            _holds[hold.VendorId] = hold;
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryPayoutReadRepository(IReadOnlyList<VendorPayoutExportCandidate> candidates) : IPayoutReadRepository
    {
        public Task<IReadOnlyList<VendorPayoutExportCandidate>> GetManualPayoutExportCandidatesAsync(
            string currencyCode,
            DateTimeOffset asOfUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VendorPayoutExportCandidate>>(
                candidates.Where(c => string.Equals(c.CurrencyCode, currencyCode, StringComparison.OrdinalIgnoreCase)).ToList());
    }

    private sealed class InMemoryJournalEntryRepository : IJournalEntryRepository
    {
        public List<JournalEntry> Entries { get; } = [];

        public Task<JournalEntry?> GetByIdAsync(JournalEntryId id, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.Find(e => e.Id == id));

        public Task<JournalEntry?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.Find(e => string.Equals(e.IdempotencyKey, idempotencyKey, StringComparison.Ordinal)));

        public Task<bool> ExistsReversalForAsync(JournalEntryId originalEntryId, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.Any(e => e.ReversedEntryId == originalEntryId));

        public Task AddAsync(JournalEntry entry, CancellationToken cancellationToken)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryPayoutLedgerAccountProvider : IPayoutLedgerAccountProvider
    {
        private readonly Dictionary<string, LedgerAccountId> _accounts = [];

        public Task<PayoutLedgerAccounts> GetPayoutAccountsAsync(
            Guid vendorId,
            Currency currency,
            CancellationToken cancellationToken)
        {
            LedgerAccountId vendorPayable = GetOrCreate($"VP:{vendorId:N}:{currency.Code}");
            LedgerAccountId clearing = GetOrCreate($"PC:{currency.Code}");
            return Task.FromResult(new PayoutLedgerAccounts(vendorPayable, clearing));
        }

        private LedgerAccountId GetOrCreate(string key)
        {
            if (!_accounts.TryGetValue(key, out LedgerAccountId? id))
            {
                id = LedgerAccountId.New(TimeProvider.System);
                _accounts[key] = id;
            }

            return id;
        }
    }

    private sealed class RecordingBankTransferGateway(
        Func<BankTransferBatchRequest, Result<BankTransferBatchResult>> responder) : IBankTransferGateway
    {
        public string ProviderName => "bank-transfer-stub";

        public List<BankTransferBatchRequest> Requests { get; } = [];

        public Task<Result<BankTransferBatchResult>> DispatchBatchAsync(
            BankTransferBatchRequest request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(responder(request));
        }
    }

    private sealed class StubJobDispatcher(Func<object, object> handler) : IDispatcher
    {
        public Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
            where TResponse : Result =>
            Task.FromResult((TResponse)handler(request));

        public Task<Result> SendAsync(object request, CancellationToken cancellationToken = default) =>
            Task.FromResult((Result)handler(request));

        public Task PublishAsync<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification =>
            Task.CompletedTask;

        public Task PublishAsync(object notification, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
