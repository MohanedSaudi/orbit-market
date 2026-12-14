using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Payments.Application.Commission;
using Orbit.Modules.Payments.Application.Commission.ResolveCommissionRate;
using Orbit.Modules.Payments.Application.Commission.SetCategoryCommissionRate;
using Orbit.Modules.Payments.Application.IntegrationEventHandlers;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Commission;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Payments.IntegrationTests.Commission;

public sealed class CommissionHandlersAndConsumersTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 14, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SetCategoryRateAndVendorEvents_ResolveFashionSilverProTo10PercentAndFloorGroceriesTo3Percent()
    {
        FixedTimeProvider clock = new(BaseNow);
        InMemoryCategoryCommissionRateRepository categoryRepo = new();
        InMemoryVendorCommissionProfileRepository profileRepo = new();
        IOptions<CommissionOptions> options = Options.Create(new CommissionOptions());

        SetCategoryCommissionRateCommandHandler setHandler = new(
            categoryRepo,
            clock,
            NullLogger<SetCategoryCommissionRateCommandHandler>.Instance);
        OnVendorTierChangedHandler tierHandler = new(
            profileRepo,
            clock,
            NullLogger<OnVendorTierChangedHandler>.Instance);
        OnVendorPlanChangedHandler planHandler = new(
            profileRepo,
            clock,
            NullLogger<OnVendorPlanChangedHandler>.Instance);
        ResolveCommissionRatesQueryHandler batchResolver = new(categoryRepo, profileRepo, options);

        Guid fashionCategoryId = Guid.CreateVersion7();
        Guid groceriesCategoryId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        Guid adminId = Guid.CreateVersion7();

        Assert.True((await setHandler.HandleAsync(
            new SetCategoryCommissionRateCommand(fashionCategoryId, "Fashion", 0.12m, 500, "EGP", adminId),
            CancellationToken.None)).IsSuccess);
        Assert.True((await setHandler.HandleAsync(
            new SetCategoryCommissionRateCommand(groceriesCategoryId, "Groceries", 0.05m, 0, "EGP", adminId),
            CancellationToken.None)).IsSuccess);

        await tierHandler.HandleAsync(
            CreateContext(
                new VendorTierChangedIntegrationEvent(Guid.CreateVersion7(), BaseNow, vendorId, "Bronze", "Silver", 0.01m),
                VendorEventTypes.VendorTierChanged,
                aggregateVersion: 2),
            CancellationToken.None);
        await planHandler.HandleAsync(
            CreateContext(
                new VendorPlanChangedIntegrationEvent(Guid.CreateVersion7(), BaseNow, vendorId, "Basic", "Pro", 0.01m),
                VendorEventTypes.VendorPlanChanged,
                aggregateVersion: 1),
            CancellationToken.None);

        // Stale tier event (version 1 < 2) must be ignored
        await tierHandler.HandleAsync(
            CreateContext(
                new VendorTierChangedIntegrationEvent(Guid.CreateVersion7(), BaseNow, vendorId, "Silver", "Bronze", 0m),
                VendorEventTypes.VendorTierChanged,
                aggregateVersion: 1),
            CancellationToken.None);

        Result<IReadOnlyList<ResolvedCommissionRateDto>> batch = await batchResolver.HandleAsync(
            new ResolveCommissionRatesQuery(
            [
                new ResolveCommissionRateRequestDto(vendorId, fashionCategoryId),
                new ResolveCommissionRateRequestDto(vendorId, groceriesCategoryId),
            ]),
            CancellationToken.None);

        Assert.True(batch.IsSuccess);
        Assert.Equal(2, batch.Value.Count);
        Assert.Equal(0.10m, batch.Value[0].EffectiveRate);
        Assert.Equal(500L, batch.Value[0].MinItemFeeMinorUnits);
        Assert.Equal(0.03m, batch.Value[1].EffectiveRate); // 5% - 1% - 1% = 3%

        // Upgrade vendor to Gold (2% reduction): Groceries 5% - 2% - 1% = 2% -> floored at 3%
        await tierHandler.HandleAsync(
            CreateContext(
                new VendorTierChangedIntegrationEvent(Guid.CreateVersion7(), BaseNow.AddMinutes(5), vendorId, "Silver", "Gold", 0.02m),
                VendorEventTypes.VendorTierChanged,
                aggregateVersion: 3),
            CancellationToken.None);

        ResolveCommissionRateQueryHandler singleResolver = new(categoryRepo, profileRepo, options);
        Result<ResolvedCommissionRateDto> groceriesAfterGold = await singleResolver.HandleAsync(
            new ResolveCommissionRateQuery(vendorId, groceriesCategoryId),
            CancellationToken.None);

        Assert.True(groceriesAfterGold.IsSuccess);
        Assert.Equal(0.03m, groceriesAfterGold.Value.EffectiveRate);
    }

    [Fact]
    public void EscrowSettlementCalculator_EnforcesFrozenMinItemFeeAndConservesTotalEscrow()
    {
        Guid subOrderId = Guid.CreateVersion7();
        SubOrderSummaryDto subOrder = new(
            subOrderId,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "Delivered",
            SubtotalMinorUnits: 2_000,
            ShippingFeeMinorUnits: 5_000,
            TotalMinorUnits: 7_000,
            CurrencyCode: "EGP",
            new OrderAddressDto("Buyer", "+201001234567", "12 Nile St", null, "Cairo", "C", null, "EG"),
            BaseNow,
            BaseNow.AddDays(14),
            [
                new OrderLineDto(
                    Guid.CreateVersion7(),
                    Guid.CreateVersion7(),
                    "SKU-LOW-1",
                    Quantity: 2,
                    IsCancelled: false,
                    new OrderLinePriceSnapshotDto(
                        UnitPriceMinorUnits: 1_000,
                        GrossAmountMinorUnits: 2_000,
                        DiscountAmountMinorUnits: 0,
                        NetAmountMinorUnits: 2_000,
                        TaxRate: 0.14m,
                        TaxAmountMinorUnits: 246,
                        CommissionRate: 0.10m,
                        CurrencyCode: "EGP",
                        PricedAt: BaseNow,
                        MinItemCommissionFeeMinorUnits: 300)),
            ]);

        Result<EscrowSettlementBreakdown> breakdown = EscrowSettlementCalculator.Calculate(subOrder, Currency.Egp);

        Assert.True(breakdown.IsSuccess);
        // 10% of 2000 = 200, min item fee = 300 * 2 = 600 -> 600 wins
        Assert.Equal(600L, breakdown.Value.Commission.MinorUnits);
        Assert.Equal(6_400L, breakdown.Value.VendorNet.MinorUnits);
        Assert.Equal(breakdown.Value.TotalEscrow.MinorUnits, breakdown.Value.Commission.MinorUnits + breakdown.Value.VendorNet.MinorUnits);
    }

    private static ConsumeContext<TEvent> CreateContext<TEvent>(
        TEvent message,
        string eventType,
        long aggregateVersion)
        where TEvent : class =>
        new(
            Message: message,
            EventId: Guid.CreateVersion7(),
            EventType: eventType,
            Version: 1,
            OccurredAt: BaseNow,
            AggregateId: Guid.CreateVersion7().ToString("D"),
            AggregateVersion: aggregateVersion,
            CorrelationId: Guid.CreateVersion7().ToString("N"),
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class InMemoryCategoryCommissionRateRepository : ICategoryCommissionRateRepository
    {
        private readonly Dictionary<Guid, CategoryCommissionRate> _rates = [];

        public Task<CategoryCommissionRate?> GetByCategoryIdAsync(Guid categoryId, CancellationToken cancellationToken) =>
            Task.FromResult(_rates.GetValueOrDefault(categoryId));

        public Task<IReadOnlyDictionary<Guid, CategoryCommissionRate>> GetByCategoryIdsAsync(
            IReadOnlyCollection<Guid> categoryIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, CategoryCommissionRate>>(
                categoryIds.Where(_rates.ContainsKey).ToDictionary(id => id, id => _rates[id]));

        public Task AddAsync(CategoryCommissionRate rate, CancellationToken cancellationToken)
        {
            _rates[rate.CategoryId] = rate;
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryVendorCommissionProfileRepository : IVendorCommissionProfileRepository
    {
        private readonly Dictionary<Guid, VendorCommissionProfile> _profiles = [];

        public Task<VendorCommissionProfile?> GetByVendorIdAsync(Guid vendorId, CancellationToken cancellationToken) =>
            Task.FromResult(_profiles.GetValueOrDefault(vendorId));

        public Task<IReadOnlyDictionary<Guid, VendorCommissionProfile>> GetByVendorIdsAsync(
            IReadOnlyCollection<Guid> vendorIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, VendorCommissionProfile>>(
                vendorIds.Where(_profiles.ContainsKey).ToDictionary(id => id, id => _profiles[id]));

        public Task AddAsync(VendorCommissionProfile profile, CancellationToken cancellationToken)
        {
            _profiles[profile.VendorId] = profile;
            return Task.CompletedTask;
        }
    }
}
