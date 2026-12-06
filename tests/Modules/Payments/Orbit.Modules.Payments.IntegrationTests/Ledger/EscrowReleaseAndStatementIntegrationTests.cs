using System.Text.Json;

using Dapper;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.IntegrationEventHandlers;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.Ledger.ChargeCommission;
using Orbit.Modules.Payments.Application.Ledger.GetAccountStatement;
using Orbit.Modules.Payments.Application.Ledger.ReleaseEscrow;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Infrastructure.Ledger;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;

namespace Orbit.Modules.Payments.IntegrationTests.Ledger;

[Collection(PaymentsIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class EscrowReleaseAndStatementIntegrationTests(PaymentsIntegrationFixture fixture)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = null,
    };

    [Fact]
    public async Task ReturnWindowClosed_PostsBalancedLedgerAndOutbox_DerivesVendorBalanceAndPaginatedStatements_WithoutMutatingHotAccounts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid vendorId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid orderGroup1 = Guid.CreateVersion7();
        Guid subOrder1 = Guid.CreateVersion7();
        Guid orderGroup2 = Guid.CreateVersion7();
        Guid subOrder2 = Guid.CreateVersion7();

        StubOrderingApi orderingApi = new();
        // Order 1: net goods = 10_000 EGP piastres, shipping = 5_000, total = 15_000. 10% R1 commission on net goods -> 1_000, vendor = 14_000.
        orderingApi.Seed(subOrder1, orderGroup1, buyerId, vendorId, subtotal: 10_000, shipping: 5_000, rate: 0.10m, fixture.Clock.GetUtcNow());
        // Order 2: net goods = 20_000, shipping = 0, total = 20_000. 10% -> commission = 2_000, vendor = 18_000.
        orderingApi.Seed(subOrder2, orderGroup2, buyerId, vendorId, subtotal: 20_000, shipping: 0, rate: 0.10m, fixture.Clock.GetUtcNow());

        // Capture Order 1 into Escrow.
        await CaptureIntoEscrowAsync(orderGroup1, buyerId, 15_000, "cap-order-1", ct);

        // Process ReturnWindowClosed for Order 1 (first time creates CommissionRevenue + VendorPayable accounts).
        fixture.Clock.Advance(TimeSpan.FromHours(1));
        DateTimeOffset settlement1At = fixture.Clock.GetUtcNow();
        await ProcessReturnWindowClosedAsync(orderingApi, subOrder1, orderGroup1, vendorId, 15_000, ct);

        // Replay ReturnWindowClosed for Order 1 idempotently (must not duplicate entries or outbox rows).
        await ProcessReturnWindowClosedAsync(orderingApi, subOrder1, orderGroup1, vendorId, 15_000, ct);

        // Record xmin of hot platform accounts after first settlement.
        Guid escrowAccountId = await GetAccountIdByCodeAsync(PlatformLedgerAccountProvider.EscrowCode("EGP"), ct);
        Guid commissionAccountId = await GetAccountIdByCodeAsync(PlatformLedgerAccountProvider.CommissionRevenueCode("EGP"), ct);
        Guid vendorAccountId = await GetAccountIdByCodeAsync(PlatformLedgerAccountProvider.VendorPayableCode(vendorId, "EGP"), ct);
        uint escrowXminBefore = await GetAccountXminAsync(escrowAccountId, ct);
        uint commissionXminBefore = await GetAccountXminAsync(commissionAccountId, ct);

        // Capture & settle Order 2 at a later timestamp.
        fixture.Clock.Advance(TimeSpan.FromHours(2));
        await CaptureIntoEscrowAsync(orderGroup2, buyerId, 20_000, "cap-order-2", ct);
        fixture.Clock.Advance(TimeSpan.FromHours(1));
        DateTimeOffset settlement2At = fixture.Clock.GetUtcNow();
        await ProcessReturnWindowClosedAsync(orderingApi, subOrder2, orderGroup2, vendorId, 20_000, ct);

        // Hot accounts MUST have identical xmin (zero UPDATE locks / zero mutable balance hacks).
        Assert.Equal(escrowXminBefore, await GetAccountXminAsync(escrowAccountId, ct));
        Assert.Equal(commissionXminBefore, await GetAccountXminAsync(commissionAccountId, ct));

        // Verify outbox messages for CommissionCharged, EscrowReleased, VendorBalanceCredited.
        await using (NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct))
        {
            List<OutboxRow> outbox = [.. await conn.QueryAsync<OutboxRow>(new CommandDefinition(
                "SELECT type AS Type, payload AS Payload FROM payments.outbox_messages WHERE type = ANY(@Types) ORDER BY occurred_at;",
                new
                {
                    Types = new[]
                    {
                        PaymentsEventTypes.CommissionCharged,
                        PaymentsEventTypes.EscrowReleased,
                        PaymentsEventTypes.VendorBalanceCredited,
                    },
                },
                cancellationToken: ct))];

            Assert.Equal(6, outbox.Count);
            List<VendorBalanceCreditedIntegrationEvent> creditedEvents = [.. outbox
                .Where(x => x.Type == PaymentsEventTypes.VendorBalanceCredited)
                .Select(x => JsonSerializer.Deserialize<VendorBalanceCreditedIntegrationEvent>(x.Payload, JsonOptions)!)];
            Assert.Equal(2, creditedEvents.Count);
            Assert.Equal(14_000, creditedEvents[0].AmountMinorUnits);
            Assert.Equal(18_000, creditedEvents[1].AmountMinorUnits);
            Assert.All(creditedEvents, e => Assert.Equal(vendorId, e.VendorId));
        }

        // Verify IPaymentsApi.GetVendorBalanceAsync derives 14_000 + 18_000 = 32_000 from append-only journal_lines.
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IPaymentsApi paymentsApi = scope.ServiceProvider.GetRequiredService<IPaymentsApi>();
            VendorBalanceDto? balance = await paymentsApi.GetVendorBalanceAsync(vendorId, "EGP", ct);
            Assert.NotNull(balance);
            Assert.Equal(32_000, balance.AvailableMinorUnits);
            Assert.Equal("EGP", balance.CurrencyCode);

            // Unknown vendor returns null.
            Assert.Null(await paymentsApi.GetVendorBalanceAsync(Guid.CreateVersion7(), "EGP", ct));

            // Verify historical as-of Trial Balance at settlement 1 (Order 1 only: 15k capture + 1k comm + 14k release = 30k).
            TrialBalanceDto tb1 = await paymentsApi.GetTrialBalanceAsync(settlement1At, "EGP", ct);
            Assert.Equal("EGP", tb1.CurrencyCode);
            Assert.Equal(30_000, tb1.TotalDebitsMinorUnits);
            Assert.Equal(tb1.TotalDebitsMinorUnits, tb1.TotalCreditsMinorUnits);
            Assert.Equal(4, tb1.Lines.Count);
            Assert.Contains(tb1.Lines, l => l.AccountCode == PlatformLedgerAccountProvider.CommissionRevenueCode("EGP") && l.TotalCreditsMinorUnits == 1_000);
            Assert.Contains(tb1.Lines, l => l.AccountCode == PlatformLedgerAccountProvider.VendorPayableCode(vendorId, "EGP") && l.TotalCreditsMinorUnits == 14_000);

            // Verify cumulative as-of Trial Balance at settlement 2 (Orders 1 + 2: 35k capture + 3k comm + 32k release = 70k).
            TrialBalanceDto tb2 = await paymentsApi.GetTrialBalanceAsync(settlement2At, "EGP", ct);
            Assert.Equal(70_000, tb2.TotalDebitsMinorUnits);
            Assert.Equal(tb2.TotalDebitsMinorUnits, tb2.TotalCreditsMinorUnits);
            Assert.Contains(tb2.Lines, l => l.AccountCode == PlatformLedgerAccountProvider.EscrowCode("EGP")
                && l.TotalDebitsMinorUnits == 35_000 && l.TotalCreditsMinorUnits == 35_000);
            Assert.Contains(tb2.Lines, l => l.AccountCode == PlatformLedgerAccountProvider.VendorPayableCode(vendorId, "EGP")
                && l.TotalCreditsMinorUnits == 32_000);

            // Unused currency returns balanced zero trial balance.
            TrialBalanceDto tbSar = await paymentsApi.GetTrialBalanceAsync(settlement2At, "SAR", ct);
            Assert.Equal(0, tbSar.TotalDebitsMinorUnits);
            Assert.Equal(0, tbSar.TotalCreditsMinorUnits);
            Assert.Empty(tbSar.Lines);
        }

        // Verify Escrow account statement closes at 0 (every piastre released to CommissionRevenue + VendorPayable).
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Result<AccountStatementDto> escrowStmt = await dispatcher.SendAsync(
                new GetAccountStatementQuery(escrowAccountId), ct);
            Assert.True(escrowStmt.IsSuccess);
            Assert.Equal(0, escrowStmt.Value.OpeningBalanceMinorUnits);
            Assert.Equal(0, escrowStmt.Value.ClosingBalanceMinorUnits);
            Assert.Equal(35_000, escrowStmt.Value.TotalDebitsMinorUnits);
            Assert.Equal(35_000, escrowStmt.Value.TotalCreditsMinorUnits);
            Assert.Equal(6, escrowStmt.Value.Lines.Count);

            // Verify CommissionRevenue statement closes at 3_000 (1_000 + 2_000).
            Result<AccountStatementDto> commStmt = await dispatcher.SendAsync(
                new GetAccountStatementQuery(commissionAccountId), ct);
            Assert.True(commStmt.IsSuccess);
            Assert.Equal(3_000, commStmt.Value.ClosingBalanceMinorUnits);
            Assert.Equal(2, commStmt.Value.Lines.Count);

            // Verify VendorPayable paginated statement (Limit=1) preserves exact running balances across pages.
            Result<AccountStatementDto> page1 = await dispatcher.SendAsync(
                new GetAccountStatementQuery(vendorAccountId, Limit: 1), ct);
            Assert.True(page1.IsSuccess);
            Assert.True(page1.Value.HasMore);
            Assert.Single(page1.Value.Lines);
            Assert.Equal(14_000, page1.Value.Lines[0].RunningBalanceMinorUnits);

            AccountStatementLineDto cursor = page1.Value.Lines[0];
            Result<AccountStatementDto> page2 = await dispatcher.SendAsync(
                new GetAccountStatementQuery(vendorAccountId, Limit: 1, CursorPostedAt: cursor.PostedAt, CursorLineId: cursor.JournalLineId), ct);
            Assert.True(page2.IsSuccess);
            Assert.False(page2.Value.HasMore);
            Assert.Single(page2.Value.Lines);
            Assert.Equal(32_000, page2.Value.Lines[0].RunningBalanceMinorUnits);

            // Verify windowed statement (FromUtc after settlement 1) reports OpeningBalance = 14_000 and ClosingBalance = 32_000.
            Result<AccountStatementDto> windowed = await dispatcher.SendAsync(
                new GetAccountStatementQuery(vendorAccountId, FromUtc: settlement1At.AddMinutes(1), ToUtc: settlement2At.AddMinutes(1)), ct);
            Assert.True(windowed.IsSuccess);
            Assert.Equal(14_000, windowed.Value.OpeningBalanceMinorUnits);
            Assert.Equal(32_000, windowed.Value.ClosingBalanceMinorUnits);
            Assert.Single(windowed.Value.Lines);
            Assert.Equal(32_000, windowed.Value.Lines[0].RunningBalanceMinorUnits);
        }
    }

    private async Task CaptureIntoEscrowAsync(Guid orderGroupId, Guid buyerId, long amountMinorUnits, string key, CancellationToken ct)
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        IPaymentIntentRepository intentRepo = scope.ServiceProvider.GetRequiredService<IPaymentIntentRepository>();
        PaymentLedgerPoster poster = scope.ServiceProvider.GetRequiredService<PaymentLedgerPoster>();
        IPaymentsUnitOfWork uow = scope.ServiceProvider.GetRequiredService<IPaymentsUnitOfWork>();

        Money amount = Money.FromMinorUnits(amountMinorUnits, Currency.Egp).Value;
        PaymentIntent intent = PaymentIntent.Create(
            orderGroupId,
            buyerId,
            amount,
            PaymentMethod.Meeza,
            CaptureMode.CaptureAtCheckout,
            $"pi-{key}",
            fixture.Clock).Value;
        Assert.True(intent.Capture(amount, ProviderReference.Create("paymob", $"tx-{key}").Value, fixture.Clock).IsSuccess);

        await using IUnitOfWorkTransaction tx = await uow.BeginTransactionAsync(ct);
        await intentRepo.AddAsync(intent, ct);
        Result posted = await poster.PostCaptureAsync(intent, amount, key, $"Capture {key}", ct);
        Assert.True(posted.IsSuccess);
        await tx.CommitAsync(ct);
    }

    private async Task ProcessReturnWindowClosedAsync(
        IOrderingApi orderingApi,
        Guid subOrderId,
        Guid orderGroupId,
        Guid vendorId,
        long totalMinorUnits,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        IPaymentIntentRepository intentRepo = scope.ServiceProvider.GetRequiredService<IPaymentIntentRepository>();
        IRequestHandler<ChargeCommissionCommand, Result<Guid>> chargeHandler = scope.ServiceProvider.GetRequiredService<IRequestHandler<ChargeCommissionCommand, Result<Guid>>>();
        IRequestHandler<ReleaseEscrowCommand, Result<Guid>> releaseHandler = scope.ServiceProvider.GetRequiredService<IRequestHandler<ReleaseEscrowCommand, Result<Guid>>>();
        IPaymentsUnitOfWork uow = scope.ServiceProvider.GetRequiredService<IPaymentsUnitOfWork>();

        OnReturnWindowClosedHandler handler = new(
            orderingApi,
            intentRepo,
            chargeHandler,
            releaseHandler,
            NullLogger<OnReturnWindowClosedHandler>.Instance);

        ReturnWindowClosedIntegrationEvent ev = new(
            Guid.CreateVersion7(),
            fixture.Clock.GetUtcNow(),
            subOrderId,
            orderGroupId,
            vendorId,
            totalMinorUnits,
            "EGP");
        ConsumeContext<ReturnWindowClosedIntegrationEvent> context = new(
            ev,
            ev.EventId,
            OrderingEventTypes.ReturnWindowClosed,
            1,
            ev.OccurredAt,
            subOrderId.ToString("D"),
            1,
            null,
            null,
            null,
            1,
            0);

        await using IUnitOfWorkTransaction tx = await uow.BeginTransactionAsync(ct);
        await handler.HandleAsync(context, ct);
        await tx.CommitAsync(ct);
    }

    private async Task<Guid> GetAccountIdByCodeAsync(string code, CancellationToken ct)
    {
        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        return await conn.QuerySingleAsync<Guid>(new CommandDefinition(
            "SELECT id FROM payments.ledger_accounts WHERE code = @Code;",
            new { Code = code },
            cancellationToken: ct));
    }

    private async Task<uint> GetAccountXminAsync(Guid accountId, CancellationToken ct)
    {
        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        return await conn.QuerySingleAsync<uint>(new CommandDefinition(
            "SELECT xmin::text::bigint FROM payments.ledger_accounts WHERE id = @Id;",
            new { Id = accountId },
            cancellationToken: ct));
    }

    private sealed record OutboxRow(string Type, string Payload);

    private sealed class StubOrderingApi : IOrderingApi
    {
        private readonly Dictionary<Guid, SubOrderSummaryDto> _subOrders = [];

        public void Seed(Guid subOrderId, Guid orderGroupId, Guid buyerId, Guid storeId, long subtotal, long shipping, decimal rate, DateTimeOffset now)
        {
            _subOrders[subOrderId] = new SubOrderSummaryDto(
                subOrderId,
                orderGroupId,
                buyerId,
                storeId,
                "Completed",
                subtotal,
                shipping,
                subtotal + shipping,
                "EGP",
                new OrderAddressDto("Mona", "+201001234567", "14 Maadi St", null, "Cairo", "EG-C", "11728", "EG"),
                now,
                now,
                [
                    new OrderLineDto(
                        Guid.CreateVersion7(),
                        Guid.CreateVersion7(),
                        "SKU-1",
                        1,
                        false,
                        new OrderLinePriceSnapshotDto(subtotal, subtotal, 0, subtotal, 0.14m, 0, rate, "EGP", now)),
                ]);
        }

        public Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(Guid subOrderId, CancellationToken cancellationToken) =>
            Task.FromResult(_subOrders.GetValueOrDefault(subOrderId));

        public Task<bool> HasBuyerDeliveredSkuAsync(Guid buyerId, Guid skuId, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }
}
