using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Application.Carts.AddCartItem;
using Orbit.Modules.Ordering.Application.Checkout.StartCheckout;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Infrastructure.Persistence;
using Orbit.Modules.Ordering.IntegrationTests.Fixtures;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ordering.IntegrationTests;

[Collection(OrderingIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class CheckoutSagaIntegrationTests(OrderingIntegrationFixture fixture)
{
    private static readonly StartCheckoutAddressInput CairoAddress = new(
        "Mona Hassan",
        "+201001234567",
        "14 Maadi Street",
        null,
        "Cairo",
        "EG-C",
        "11728",
        "EG");

    [Fact]
    public async Task StartCheckout_DoubleClickIdempotentReplay_AndPaymentAuthorizedPlacesMultiVendorSubOrders()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid buyerId = Guid.CreateVersion7();
        Guid storeA = Guid.CreateVersion7();
        Guid storeB = Guid.CreateVersion7();
        Guid skuA = Guid.CreateVersion7();
        Guid skuB = Guid.CreateVersion7();
        fixture.PricingApi.SetPrice(skuA, storeA, 10_000, "EGP");
        fixture.PricingApi.SetPrice(skuB, storeB, 15_000, "EGP");

        await using (AsyncServiceScope cartScope = fixture.CreateScope())
        {
            IDispatcher dispatcher = cartScope.ServiceProvider.GetRequiredService<IDispatcher>();
            Assert.True((await dispatcher.SendAsync(new AddCartItemCommand(buyerId, null, skuA, storeA, 2), ct)).IsSuccess);
            Assert.True((await dispatcher.SendAsync(new AddCartItemCommand(buyerId, null, skuB, storeB, 1), ct)).IsSuccess);
        }

        // First StartCheckout
        var command = new StartCheckoutCommand(buyerId, EmailVerifiedClaim: true, "idem-double-click", "Card", CairoAddress);
        Result<StartCheckoutResponse> first;
        await using (AsyncServiceScope scope1 = fixture.CreateScope())
        {
            first = await scope1.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(command, ct);
        }

        Assert.True(first.IsSuccess);
        Assert.Equal("3ds-live-token", first.Value.ClientToken);

        // Double-click replay with identical Idempotency-Key -> same OrderGroupId, zero duplicate rows
        Result<StartCheckoutResponse> replay;
        await using (AsyncServiceScope scope2 = fixture.CreateScope())
        {
            replay = await scope2.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(command, ct);
        }

        Assert.True(replay.IsSuccess);
        Assert.Equal(first.Value.OrderGroupId, replay.Value.OrderGroupId);

        // Same key with altered payload -> PayloadMismatch (422)
        var altered = command with { PaymentMethod = "Meeza" };
        Result<StartCheckoutResponse> mismatch;
        await using (AsyncServiceScope scope3 = fixture.CreateScope())
        {
            mismatch = await scope3.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(altered, ct);
        }

        Assert.True(mismatch.IsFailure);
        Assert.Equal(IdempotencyErrors.PayloadMismatchCode, mismatch.Error.Code);

        // PaymentAuthorized -> creates 2 SubOrders + stages OrderGroupPlaced in outbox atomically
        await using (AsyncServiceScope authScope = fixture.CreateScope())
        {
            var handler = authScope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<PaymentAuthorizedIntegrationEvent>>();
            var db = authScope.ServiceProvider.GetRequiredService<OrderingDbContext>();

            var evt = new PaymentAuthorizedIntegrationEvent(
                Guid.CreateVersion7(),
                fixture.Clock.GetUtcNow(),
                first.Value.PaymentIntentId,
                first.Value.OrderGroupId,
                buyerId,
                first.Value.GrandTotalMinorUnits,
                "EGP",
                "Paymob",
                "tx-int-1");

            await handler.HandleAsync(CreateConsumeContext(evt), ct);
            await db.SaveChangesAsync(ct);
        }

        await using (AsyncServiceScope verifyScope = fixture.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<OrderingDbContext>();
            var subOrderRepo = verifyScope.ServiceProvider.GetRequiredService<ISubOrderRepository>();
            OrderGroup group = await db.OrderGroups.SingleAsync(x => x.Id == OrderGroupId.From(first.Value.OrderGroupId), ct);
            Assert.Equal(CheckoutStep.Completed, group.Step);

            IReadOnlyList<SubOrder> subOrders = await subOrderRepo.GetByOrderGroupIdAsync(group.Id, ct);
            Assert.Equal(2, subOrders.Count);
            Assert.Contains(subOrders, s => s.StoreId == storeA && s.Total.MinorUnits == 25_000 && s.Lines.Count == 1);
            Assert.Contains(subOrders, s => s.StoreId == storeB && s.Total.MinorUnits == 20_000 && s.Lines.Count == 1);
        }

        IReadOnlyList<string> outboxTypes = await fixture.GetOutboxEventTypesAsync(ct);
        Assert.Contains(OrderingEventTypes.CheckoutStarted, outboxTypes);
        Assert.Contains(OrderingEventTypes.OrderGroupPlaced, outboxTypes);
    }

    [Fact]
    public async Task XminConcurrencyGuard_WhenReservationExpiresConcurrentlyWithPaymentAuthorized_ConflictForcesReloadAndLateAuthVoid()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid buyerId = Guid.CreateVersion7();
        Guid storeA = Guid.CreateVersion7();
        Guid skuA = Guid.CreateVersion7();
        fixture.PricingApi.SetPrice(skuA, storeA, 12_000, "EGP");

        await using (AsyncServiceScope cartScope = fixture.CreateScope())
        {
            IDispatcher dispatcher = cartScope.ServiceProvider.GetRequiredService<IDispatcher>();
            Assert.True((await dispatcher.SendAsync(new AddCartItemCommand(buyerId, null, skuA, storeA, 1), ct)).IsSuccess);
        }

        Result<StartCheckoutResponse> started;
        await using (AsyncServiceScope startScope = fixture.CreateScope())
        {
            started = await startScope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(
                new StartCheckoutCommand(buyerId, EmailVerifiedClaim: true, "idem-xmin-race", "Card", CairoAddress),
                ct);
        }

        Assert.True(started.IsSuccess);
        Guid orderGroupId = started.Value.OrderGroupId;
        Guid paymentIntentId = started.Value.PaymentIntentId;
        Guid reservationId = fixture.InventoryApi.ReservedIds[0];

        // Simulate concurrent race: Scope A (PaymentAuthorized) and Scope B (ReservationExpired) BOTH load the same xmin version
        await using AsyncServiceScope authScope = fixture.CreateScope();
        await using AsyncServiceScope expScope = fixture.CreateScope();

        var authDb = authScope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        var expDb = expScope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        var authHandler = authScope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<PaymentAuthorizedIntegrationEvent>>();
        var expHandler = expScope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<ReservationExpiredIntegrationEvent>>();

        var authEvt = new PaymentAuthorizedIntegrationEvent(
            Guid.CreateVersion7(),
            fixture.Clock.GetUtcNow(),
            paymentIntentId,
            orderGroupId,
            buyerId,
            started.Value.GrandTotalMinorUnits,
            "EGP",
            "Paymob",
            "tx-race-1");

        var expEvt = new ReservationExpiredIntegrationEvent(
            Guid.CreateVersion7(),
            fixture.Clock.GetUtcNow(),
            reservationId,
            orderGroupId);

        // Both handlers load OrderGroup at xmin v1 before either commits
        await authHandler.HandleAsync(CreateConsumeContext(authEvt), ct);
        await expHandler.HandleAsync(CreateConsumeContext(expEvt), ct);

        // ReservationExpired wins commit first -> xmin advances to v2
        await expDb.SaveChangesAsync(ct);

        // PaymentAuthorized attempts to commit stale xmin v1 -> PostgreSQL xmin guard rejects with DbUpdateConcurrencyException
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => authDb.SaveChangesAsync(ct));

        // On consumer retry in fresh scope, PaymentAuthorized reloads Expired OrderGroup and auto-voids late authorization (AR-11)
        await using (AsyncServiceScope retryScope = fixture.CreateScope())
        {
            var retryDb = retryScope.ServiceProvider.GetRequiredService<OrderingDbContext>();
            var retryHandler = retryScope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<PaymentAuthorizedIntegrationEvent>>();
            await retryHandler.HandleAsync(CreateConsumeContext(authEvt), ct);
            await retryDb.SaveChangesAsync(ct);
        }

        await using (AsyncServiceScope verifyScope = fixture.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<OrderingDbContext>();
            OrderGroup finalGroup = await verifyDb.OrderGroups.SingleAsync(x => x.Id == OrderGroupId.From(orderGroupId), ct);
            Assert.Equal(CheckoutStep.Expired, finalGroup.Step);
            Assert.Empty(await verifyDb.SubOrders.ToListAsync(ct));
        }

        Assert.Contains(fixture.PaymentsApi.Voided, v => v.PaymentIntentId == paymentIntentId && v.Reason == "LatePaymentAuthorized");
    }

    [Fact]
    public async Task StartCheckout_ConcurrentDoubleClickWithSameIdempotencyKey_CreatesExactlyOneOrderGroup()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid buyerId = await SeedSingleItemCartAsync(ct);

        TaskCompletionSource enteredGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.PaymentsApi.OnInitiateAsync = async token =>
        {
            enteredGate.TrySetResult();
            await releaseGate.Task.WaitAsync(token);
        };

        var command = new StartCheckoutCommand(buyerId, EmailVerifiedClaim: true, "idem-concurrent-dbl", "Card", CairoAddress);
        Task<Result<StartCheckoutResponse>> leaderTask = SendInScopeAsync(command, ct);
        await enteredGate.Task.WaitAsync(ct);

        Result<StartCheckoutResponse>[] inFlightCollisions = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => SendInScopeAsync(command, ct)));
        Assert.All(inFlightCollisions, r =>
        {
            Assert.True(r.IsFailure);
            Assert.Equal(IdempotencyErrors.InProgressCode, r.Error.Code);
        });

        releaseGate.TrySetResult();
        Result<StartCheckoutResponse> leader = await leaderTask;
        Assert.True(leader.IsSuccess);

        Result<StartCheckoutResponse>[] parallelReplays = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => SendInScopeAsync(command, ct)));
        Assert.All(parallelReplays, r =>
        {
            Assert.True(r.IsSuccess);
            Assert.Equal(leader.Value.OrderGroupId, r.Value.OrderGroupId);
            Assert.Equal(leader.Value.PaymentIntentId, r.Value.PaymentIntentId);
        });

        Assert.Single(fixture.InventoryApi.ReservedIds);
        Assert.Equal(1, fixture.PaymentsApi.InitiateCallCount);
        Assert.Equal(1, await fixture.GetIdempotencyRecordCountAsync(ct));

        await using AsyncServiceScope verifyScope = fixture.CreateScope();
        OrderingDbContext db = verifyScope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        Assert.Equal(1, await db.OrderGroups.CountAsync(ct));
        Assert.Equal(1, (await fixture.GetOutboxEventTypesAsync(ct)).Count(t => t == OrderingEventTypes.CheckoutStarted));
    }

    [Fact]
    public async Task OnPaymentAuthorized_AfterExpiryWindowPasses_AutoVoidsPaymentAndReleasesStockWithoutSubOrders()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (Guid buyerId, StartCheckoutResponse started, Guid reservationId) = await StartSingleItemCheckoutAsync("idem-late-auth-clock", ct);

        // Advance past the 10-minute reservation TTL before ReservationExpired arrives (US-INV-02 / AR-11).
        fixture.Clock.Advance(TimeSpan.FromMinutes(11));

        await DeliverEventAsync(new PaymentAuthorizedIntegrationEvent(
            Guid.CreateVersion7(), fixture.Clock.GetUtcNow(), started.PaymentIntentId, started.OrderGroupId,
            buyerId, started.GrandTotalMinorUnits, "EGP", "Paymob", "tx-late-clock"), ct);

        // Subsequent ReservationExpired must be an idempotent no-op.
        await DeliverEventAsync(new ReservationExpiredIntegrationEvent(Guid.CreateVersion7(), fixture.Clock.GetUtcNow(), reservationId, started.OrderGroupId), ct);

        await using AsyncServiceScope verifyScope = fixture.CreateScope();
        OrderingDbContext db = verifyScope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        OrderGroup group = await db.OrderGroups.SingleAsync(x => x.Id == OrderGroupId.From(started.OrderGroupId), ct);
        Assert.Equal(CheckoutStep.Expired, group.Step);
        Assert.Empty(await db.SubOrders.ToListAsync(ct));
        Assert.Equal([reservationId], fixture.InventoryApi.ReleasedIds);
        Assert.Single(fixture.PaymentsApi.Voided, v => v.PaymentIntentId == started.PaymentIntentId && v.Reason == "LatePaymentAuthorized");

        IReadOnlyList<string> outbox = await fixture.GetOutboxEventTypesAsync(ct);
        Assert.Equal(1, outbox.Count(t => t == OrderingEventTypes.OrderGroupRejected));
        Assert.DoesNotContain(OrderingEventTypes.OrderGroupPlaced, outbox);
    }

    [Fact]
    public async Task OnPaymentFailed_DeclinedPayment_ReleasesStockRejectsOrderGroupAndIsIdempotent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (Guid buyerId, StartCheckoutResponse started, Guid reservationId) = await StartSingleItemCheckoutAsync("idem-declined-release", ct);

        var failedEvt = new PaymentFailedIntegrationEvent(
            Guid.CreateVersion7(), fixture.Clock.GetUtcNow(), started.PaymentIntentId, started.OrderGroupId,
            buyerId, "Card declined: insufficient funds", "Paymob", "tx-declined-1");
        await DeliverEventAsync(failedEvt, ct);
        await DeliverEventAsync(failedEvt, ct);

        await using AsyncServiceScope verifyScope = fixture.CreateScope();
        OrderingDbContext db = verifyScope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        OrderGroup group = await db.OrderGroups.SingleAsync(x => x.Id == OrderGroupId.From(started.OrderGroupId), ct);
        Assert.Equal(CheckoutStep.Rejected, group.Step);
        Assert.Empty(await db.SubOrders.ToListAsync(ct));
        Assert.Equal([reservationId], fixture.InventoryApi.ReleasedIds);
        Assert.Empty(fixture.PaymentsApi.Voided);

        IReadOnlyList<string> outbox = await fixture.GetOutboxEventTypesAsync(ct);
        Assert.Equal(1, outbox.Count(t => t == OrderingEventTypes.OrderGroupRejected));
        Assert.DoesNotContain(OrderingEventTypes.OrderGroupPlaced, outbox);
    }

    private async Task<Guid> SeedSingleItemCartAsync(CancellationToken ct)
    {
        await fixture.ResetDatabaseAsync(ct);
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid skuId = Guid.CreateVersion7();
        fixture.PricingApi.SetPrice(skuId, storeId, 14_000, "EGP");
        await using AsyncServiceScope scope = fixture.CreateScope();
        Assert.True((await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new AddCartItemCommand(buyerId, null, skuId, storeId, 1), ct)).IsSuccess);
        return buyerId;
    }

    private async Task<Result<StartCheckoutResponse>> SendInScopeAsync(StartCheckoutCommand command, CancellationToken ct)
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(command, ct);
    }

    private async Task<(Guid BuyerId, StartCheckoutResponse Started, Guid ReservationId)> StartSingleItemCheckoutAsync(
        string idempotencyKey, CancellationToken ct)
    {
        Guid buyerId = await SeedSingleItemCartAsync(ct);
        Result<StartCheckoutResponse> started = await SendInScopeAsync(
            new StartCheckoutCommand(buyerId, EmailVerifiedClaim: true, idempotencyKey, "Card", CairoAddress), ct);
        Assert.True(started.IsSuccess);
        return (buyerId, started.Value, fixture.InventoryApi.ReservedIds[0]);
    }

    private async Task DeliverEventAsync<TEvent>(TEvent evt, CancellationToken ct)
        where TEvent : class
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<TEvent>>().HandleAsync(CreateConsumeContext(evt), ct);
        await scope.ServiceProvider.GetRequiredService<OrderingDbContext>().SaveChangesAsync(ct);
    }

    private ConsumeContext<TEvent> CreateConsumeContext<TEvent>(TEvent message)
        where TEvent : class =>
        new(
            Message: message,
            EventId: Guid.CreateVersion7(),
            EventType: typeof(TEvent).Name,
            Version: 1,
            OccurredAt: fixture.Clock.GetUtcNow(),
            AggregateId: Guid.CreateVersion7().ToString(),
            AggregateVersion: 1,
            CorrelationId: "corr-int",
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);
}
