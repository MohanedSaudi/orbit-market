using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Application.Coupons.CreateCoupon;
using Orbit.Modules.Pricing.Application.Coupons.SetCouponStatus;
using Orbit.Modules.Pricing.Application.Coupons.UpdateCoupon;
using Orbit.Modules.Pricing.Application.Promotions.CreatePlatformCampaign;
using Orbit.Modules.Pricing.Application.Promotions.CreatePromotion;
using Orbit.Modules.Pricing.Application.Promotions.DomainEventHandlers;
using Orbit.Modules.Pricing.Application.Promotions.ExpirePromotions;
using Orbit.Modules.Pricing.Application.Promotions.OptInPlatformCampaign;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Discounts;
using Orbit.Modules.Pricing.Domain.Engine;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Pricing.Domain.Promotions.Events;
using Orbit.Modules.Pricing.Infrastructure.Jobs;

namespace Orbit.Modules.Pricing.Application.Tests.Promotions;

public sealed class PromotionAndCampaignHandlersTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CreatePromotion_RestrictsScopeToVendorStoreAndBlocksPlatformSubsidies()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid otherStoreId = Guid.CreateVersion7(BaseTime);
        Guid vendorUserId = Guid.CreateVersion7(BaseTime);
        Guid outsiderUserId = Guid.CreateVersion7(BaseTime);
        Guid ownSkuId = Guid.CreateVersion7(BaseTime);
        Guid foreignSkuId = Guid.CreateVersion7(BaseTime);

        InMemoryPromotionRepository promoRepo = new(clock);
        StubVendorsApi vendorsApi = new();
        vendorsApi.AddMember(storeId, vendorUserId);

        InMemoryPriceListRepository priceLists = CreateStorePriceLists(clock, (storeId, ownSkuId), (otherStoreId, foreignSkuId));

        CreatePromotionCommandHandler handler = new(
            promoRepo,
            priceLists,
            vendorsApi,
            clock,
            NullLogger<CreatePromotionCommandHandler>.Instance);

        PromotionRuleDto validRule = new(
            "Percentage",
            20m,
            null,
            20000,
            50000,
            null,
            null,
            "EGP",
            "Vendor",
            [ownSkuId]);

        Result<PromotionDto> unauthorized = await handler.HandleAsync(
            new CreatePromotionCommand(
                storeId,
                outsiderUserId,
                IsAdmin: false,
                "Vendor 20%",
                "Item",
                "Exclusive",
                Priority: 1,
                BaseTime,
                BaseTime.AddDays(3),
                TotalBudgetMinorUnits: 100000,
                BudgetCurrencyCode: "EGP",
                AllowsCouponStacking: true,
                validRule),
            CancellationToken.None);

        Assert.True(unauthorized.IsFailure);
        Assert.Equal(PromotionErrors.UnauthorizedStoreAction, unauthorized.Error);

        Result<PromotionDto> foreignSku = await handler.HandleAsync(
            new CreatePromotionCommand(
                storeId,
                vendorUserId,
                IsAdmin: false,
                "Vendor 20%",
                "Item",
                "Exclusive",
                Priority: 1,
                BaseTime,
                BaseTime.AddDays(3),
                TotalBudgetMinorUnits: 100000,
                BudgetCurrencyCode: "EGP",
                AllowsCouponStacking: true,
                validRule with { TargetSkuIds = [ownSkuId, foreignSkuId] }),
            CancellationToken.None);

        Assert.True(foreignSku.IsFailure);
        Assert.Equal(PromotionErrors.UnauthorizedSkuScope, foreignSku.Error);

        Result<PromotionDto> platformSubsidy = await handler.HandleAsync(
            new CreatePromotionCommand(
                storeId,
                vendorUserId,
                IsAdmin: false,
                "Subsidy Attempt",
                "Item",
                "Exclusive",
                Priority: 1,
                BaseTime,
                BaseTime.AddDays(3),
                TotalBudgetMinorUnits: 100000,
                BudgetCurrencyCode: "EGP",
                AllowsCouponStacking: true,
                validRule with { Funding = "Platform" }),
            CancellationToken.None);

        Assert.True(platformSubsidy.IsFailure);
        Assert.Equal(PromotionErrors.PlatformSubsidyNotPermitted, platformSubsidy.Error);

        Result<PromotionDto> created = await handler.HandleAsync(
            new CreatePromotionCommand(
                storeId,
                vendorUserId,
                IsAdmin: false,
                "Vendor 20%",
                "Item",
                "Exclusive",
                Priority: 1,
                BaseTime,
                BaseTime.AddDays(3),
                TotalBudgetMinorUnits: 100000,
                BudgetCurrencyCode: "EGP",
                AllowsCouponStacking: true,
                validRule),
            CancellationToken.None);

        Assert.True(created.IsSuccess);
        Assert.Equal(storeId, created.Value.StoreId);
        Assert.Equal("Vendor", created.Value.Rule.Funding);
        Assert.Equal([ownSkuId], created.Value.Rule.TargetSkuIds);
        Assert.Single(promoRepo.Promotions);
    }

    [Fact]
    public async Task OptInPlatformCampaign_RestrictsScopeToStoreItemsAndPreventsDuplicates()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid otherStoreId = Guid.CreateVersion7(BaseTime);
        Guid vendorUserId = Guid.CreateVersion7(BaseTime);
        Guid ownSkuId = Guid.CreateVersion7(BaseTime);
        Guid foreignSkuId = Guid.CreateVersion7(BaseTime);

        InMemoryPromotionRepository promoRepo = new(clock);
        StubVendorsApi vendorsApi = new();
        vendorsApi.AddMember(storeId, vendorUserId);

        InMemoryPriceListRepository priceLists = CreateStorePriceLists(clock, (storeId, ownSkuId), (otherStoreId, foreignSkuId));

        CreatePlatformCampaignCommandHandler createCampaign = new(
            promoRepo,
            clock,
            NullLogger<CreatePlatformCampaignCommandHandler>.Instance);

        Result<PlatformCampaignDto> campaign = await createCampaign.HandleAsync(
            new CreatePlatformCampaignCommand(
                "Ramadan Deals",
                "Opt-in vendor-funded seasonal campaign",
                BaseTime,
                BaseTime.AddDays(14),
                Funding: "Vendor"),
            CancellationToken.None);

        Assert.True(campaign.IsSuccess);

        OptInPlatformCampaignCommandHandler optIn = new(
            promoRepo,
            priceLists,
            vendorsApi,
            clock,
            NullLogger<OptInPlatformCampaignCommandHandler>.Instance);

        PromotionRuleDto rule = new(
            "BuyXGetY",
            100m,
            null,
            null,
            null,
            BuyQuantity: 1,
            GetQuantity: 1,
            "EGP",
            "Vendor",
            [ownSkuId]);

        Result<PromotionDto> foreignScope = await optIn.HandleAsync(
            new OptInPlatformCampaignCommand(
                campaign.Value.CampaignId,
                storeId,
                vendorUserId,
                IsAdmin: false,
                "My BOGO",
                "Item",
                "Exclusive",
                Priority: 1,
                BaseTime.AddHours(1),
                BaseTime.AddDays(7),
                TotalBudgetMinorUnits: null,
                BudgetCurrencyCode: "EGP",
                AllowsCouponStacking: false,
                rule with { TargetSkuIds = [foreignSkuId] }),
            CancellationToken.None);

        Assert.True(foreignScope.IsFailure);
        Assert.Equal(PromotionErrors.UnauthorizedSkuScope, foreignScope.Error);

        Result<PromotionDto> joined = await optIn.HandleAsync(
            new OptInPlatformCampaignCommand(
                campaign.Value.CampaignId,
                storeId,
                vendorUserId,
                IsAdmin: false,
                "My BOGO",
                "Item",
                "Exclusive",
                Priority: 1,
                BaseTime.AddHours(1),
                BaseTime.AddDays(7),
                TotalBudgetMinorUnits: 50000,
                BudgetCurrencyCode: "EGP",
                AllowsCouponStacking: false,
                rule),
            CancellationToken.None);

        Assert.True(joined.IsSuccess);
        Assert.Equal(campaign.Value.CampaignId, joined.Value.CampaignId);
        Assert.Equal(storeId, joined.Value.StoreId);
        Assert.Equal([ownSkuId], joined.Value.Rule.TargetSkuIds);

        Result<PromotionDto> duplicate = await optIn.HandleAsync(
            new OptInPlatformCampaignCommand(
                campaign.Value.CampaignId,
                storeId,
                vendorUserId,
                IsAdmin: false,
                "My BOGO 2",
                "Item",
                "Exclusive",
                Priority: 1,
                BaseTime.AddHours(1),
                BaseTime.AddDays(7),
                TotalBudgetMinorUnits: 50000,
                BudgetCurrencyCode: "EGP",
                AllowsCouponStacking: false,
                rule),
            CancellationToken.None);

        Assert.True(duplicate.IsFailure);
        Assert.Equal(PromotionErrors.AlreadyOptedIn, duplicate.Error);
    }

    [Fact]
    public async Task ExpirePromotions_WhenEndDatePasses_ExpiresAndPublishesPromotionExpiredEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid skuId = Guid.CreateVersion7(BaseTime);
        InMemoryPromotionRepository promoRepo = new(clock);

        Promotion expiredTarget = Promotion.Create(
            storeId,
            "Ending Soon",
            PromotionStage.Item,
            PromotionStackingGroup.Exclusive,
            1,
            DateRange.Create(BaseTime, BaseTime.AddHours(2)).Value,
            PromotionBudget.Create(null, Currency.Egp).Value,
            allowsCouponStacking: true,
            clock,
            PromotionRule.CreatePercentage(10m, null, null, Currency.Egp, DiscountFunding.Vendor, [skuId]).Value).Value;

        Promotion stillActive = Promotion.Create(
            storeId,
            "Still Running",
            PromotionStage.Item,
            PromotionStackingGroup.Exclusive,
            1,
            DateRange.Create(BaseTime, BaseTime.AddDays(2)).Value,
            PromotionBudget.Create(null, Currency.Egp).Value,
            allowsCouponStacking: true,
            clock,
            PromotionRule.CreatePercentage(10m, null, null, Currency.Egp, DiscountFunding.Vendor, [skuId]).Value).Value;

        promoRepo.Add(expiredTarget);
        promoRepo.Add(stillActive);

        clock.Advance(TimeSpan.FromHours(3));

        ExpirePromotionsCommandHandler expireHandler = new(
            promoRepo,
            clock,
            NullLogger<ExpirePromotionsCommandHandler>.Instance);

        Result<ExpirePromotionsResultDto> result = await expireHandler.HandleAsync(
            new ExpirePromotionsCommand(BatchSize: 50),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value.ExpiredCount);
        Assert.False(expiredTarget.IsActive);
        Assert.True(stillActive.IsActive);

        PromotionExpiredDomainEvent domainEvent = Assert.Single(
            expiredTarget.DomainEvents.OfType<PromotionExpiredDomainEvent>());

        RecordingPricingOutbox outbox = new();
        PromotionExpiredDomainEventHandler eventHandler = new(outbox);
        await eventHandler.HandleAsync(
            new DomainEventNotification<PromotionExpiredDomainEvent>(domainEvent),
            CancellationToken.None);

        EnqueuedOutboxMessage message = Assert.Single(outbox.Messages);
        Assert.Equal(PricingEventTypes.PromotionExpired, message.EventType);
        PromotionExpiredIntegrationEvent payload = Assert.IsType<PromotionExpiredIntegrationEvent>(message.Payload);
        Assert.Equal(expiredTarget.Id.Value, payload.PromotionId);
        Assert.Equal(storeId, payload.StoreId);
        Assert.Equal([skuId], payload.TargetSkuIds);
    }

    [Fact]
    public async Task ExpirePromotionsJob_RunsBoundedBatchesUntilRemainingLessThanBatchSize()
    {
        StubDispatcher dispatcher = new([3, 1]);
        ServiceCollection services = new();
        services.AddScoped<IDispatcher>(_ => dispatcher);
        await using ServiceProvider provider = services.BuildServiceProvider();

        ExpirePromotionsJob job = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new ExpirePromotionsOptions { BatchSize = 3, MaxBatchesPerRun = 10 },
            NullLogger<ExpirePromotionsJob>.Instance);

        ExpirePromotionsJobResult jobResult = await job.ExecuteAsync(CancellationToken.None);

        Assert.Equal(4, jobResult.TotalExpired);
        Assert.Equal(2, jobResult.BatchesExecuted);
        Assert.Equal([3, 3], dispatcher.BatchSizes);
    }

    [Fact]
    public async Task CouponCrudHandlers_EnforceStoreOwnershipAndDuplicateProtection()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid vendorUserId = Guid.CreateVersion7(BaseTime);
        InMemoryCouponRepository couponRepo = new();
        StubVendorsApi vendorsApi = new();
        vendorsApi.AddMember(storeId, vendorUserId);

        CreateCouponCommandHandler createHandler = new(
            couponRepo,
            vendorsApi,
            clock,
            NullLogger<CreateCouponCommandHandler>.Instance);

        CreateCouponCommand cmd = new(
            storeId,
            vendorUserId,
            IsAdmin: false,
            "save20",
            "Percentage",
            20m,
            null,
            20000,
            50000,
            "EGP",
            1000,
            1,
            BaseTime,
            BaseTime.AddDays(5),
            IsStackable: true,
            AllowFlashSaleItems: false);

        Result<CouponDto> created = await createHandler.HandleAsync(cmd, CancellationToken.None);
        Assert.True(created.IsSuccess);
        Assert.Equal("SAVE20", created.Value.Code);

        Result<CouponDto> duplicate = await createHandler.HandleAsync(cmd, CancellationToken.None);
        Assert.True(duplicate.IsFailure);
        Assert.Equal(CouponErrors.DuplicateCode, duplicate.Error);

        UpdateCouponCommandHandler updateHandler = new(couponRepo, vendorsApi, clock);
        Result<CouponDto> updated = await updateHandler.HandleAsync(
            new UpdateCouponCommand(
                created.Value.CouponId,
                vendorUserId,
                IsAdmin: false,
                25m,
                null,
                25000,
                50000,
                "EGP",
                2000,
                2,
                BaseTime,
                BaseTime.AddDays(7),
                IsStackable: false,
                AllowFlashSaleItems: false),
            CancellationToken.None);

        Assert.True(updated.IsSuccess);
        Assert.Equal(25m, updated.Value.Percentage);
        Assert.Equal(2000, updated.Value.GlobalCap);

        SetCouponStatusCommandHandler statusHandler = new(couponRepo, vendorsApi, clock);
        Result<CouponDto> deactivated = await statusHandler.HandleAsync(
            new SetCouponStatusCommand(created.Value.CouponId, vendorUserId, IsAdmin: false, Activate: false),
            CancellationToken.None);
        Assert.True(deactivated.IsSuccess);
        Assert.False(deactivated.Value.IsActive);
    }

    private static InMemoryPriceListRepository CreateStorePriceLists(
        TimeProvider clock,
        params (Guid StoreId, Guid SkuId)[] items)
    {
        InMemoryPriceListRepository repo = new();
        foreach ((Guid storeId, Guid skuId) in items)
        {
            PriceList list = PriceList.CreateDefault(storeId, Money.Zero(Currency.Egp), clock).Value;
            list.EnsureDefaultEntry(SkuId.From(skuId), Guid.CreateVersion7(BaseTime), $"SKU-{skuId:N}", 0.14m, clock);
            repo.Add(list);
        }

        return repo;
    }

    private sealed class InMemoryPromotionRepository(TimeProvider timeProvider) : IPromotionRepository
    {
        private readonly List<Promotion> _promotions = [];
        private readonly List<PlatformCampaign> _campaigns = [];
        private readonly List<PromotionBudgetUsage> _usages = [];

        public IReadOnlyList<Promotion> Promotions => _promotions;

        public Task<Promotion?> GetByIdAsync(PromotionId promotionId, CancellationToken cancellationToken) =>
            Task.FromResult(_promotions.FirstOrDefault(p => p.Id == promotionId));

        public Task<IReadOnlyList<Promotion>> GetActiveByStoreIdsAsync(
            IReadOnlyCollection<Guid> storeIds,
            DateTimeOffset asOfUtc,
            CancellationToken cancellationToken)
        {
            HashSet<Guid> lookup = [.. storeIds];
            IReadOnlyList<Promotion> active =
            [
                .. _promotions.Where(p =>
                    lookup.Contains(p.StoreId)
                    && p.IsActive
                    && !p.ExpiredAt.HasValue
                    && p.IsEffectiveAt(asOfUtc)),
            ];
            return Task.FromResult(active);
        }

        public void Add(Promotion promotion) => _promotions.Add(promotion);

        public Task<IReadOnlyList<Promotion>> GetExpiredActiveAsync(
            DateTimeOffset asOfUtc,
            int batchSize,
            CancellationToken cancellationToken)
        {
            IReadOnlyList<Promotion> expired =
            [
                .. _promotions
                    .Where(p => p.IsActive && p.EffectiveWindow.End <= asOfUtc)
                    .OrderBy(p => p.EffectiveWindow.End)
                    .Take(batchSize),
            ];
            return Task.FromResult(expired);
        }

        public Task<PlatformCampaign?> GetPlatformCampaignByIdAsync(
            PlatformCampaignId campaignId,
            CancellationToken cancellationToken) =>
            Task.FromResult(_campaigns.FirstOrDefault(c => c.Id == campaignId));

        public void AddPlatformCampaign(PlatformCampaign campaign) => _campaigns.Add(campaign);

        public Task<bool> HasStoreOptInForCampaignAsync(
            PlatformCampaignId campaignId,
            Guid storeId,
            CancellationToken cancellationToken) =>
            Task.FromResult(_promotions.Any(p => p.CampaignId == campaignId && p.StoreId == storeId));

        public Task<IReadOnlyList<PromotionBudgetUsage>> GetActiveBudgetUsagesByOrderGroupAsync(
            Guid orderGroupId,
            Guid? storeId,
            CancellationToken cancellationToken)
        {
            IReadOnlyList<PromotionBudgetUsage> result =
            [
                .. _usages.Where(u => u.OrderGroupId == orderGroupId && (!storeId.HasValue || u.StoreId == storeId.Value)),
            ];
            return Task.FromResult(result);
        }

        public Task<bool> HasBudgetUsageForOrderGroupAsync(
            Guid orderGroupId,
            IReadOnlyCollection<PromotionId> promotionIds,
            CancellationToken cancellationToken) =>
            Task.FromResult(_usages.Any(u => u.OrderGroupId == orderGroupId && promotionIds.Contains(u.PromotionId)));

        public void AddBudgetUsage(PromotionBudgetUsage usage) => _usages.Add(usage);

        private TimeProvider Clock { get; } = timeProvider;
    }

    private sealed class InMemoryCouponRepository : ICouponRepository
    {
        private readonly List<Coupon> _coupons = [];
        private readonly List<CouponRedemption> _redemptions = [];

        public Task<Coupon?> GetByIdAsync(CouponId couponId, CancellationToken cancellationToken) =>
            Task.FromResult(_coupons.FirstOrDefault(c => c.Id == couponId));

        public Task<Coupon?> GetByCodeAsync(Guid storeId, string normalizedCode, CancellationToken cancellationToken) =>
            Task.FromResult(_coupons.FirstOrDefault(c => c.StoreId == storeId && c.Code == normalizedCode));

        public void Add(Coupon coupon) => _coupons.Add(coupon);

        public Task<CouponRedemption?> GetRedemptionByIdAsync(
            CouponRedemptionId redemptionId,
            CancellationToken cancellationToken) =>
            Task.FromResult(_redemptions.FirstOrDefault(r => r.Id == redemptionId));

        public Task<CouponRedemption?> GetRedemptionByOrderGroupAsync(
            CouponId couponId,
            Guid orderGroupId,
            CancellationToken cancellationToken) =>
            Task.FromResult(_redemptions.FirstOrDefault(r => r.CouponId == couponId && r.OrderGroupId == orderGroupId));

        public Task<IReadOnlyList<CouponRedemption>> GetActiveRedemptionsByOrderGroupAsync(
            Guid orderGroupId,
            Guid? storeId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CouponRedemption>>([]);

        public void AddRedemption(CouponRedemption redemption) => _redemptions.Add(redemption);
    }

    private sealed class StubDispatcher(IReadOnlyList<int> expiredCounts) : IDispatcher
    {
        private int _index;

        public List<int> BatchSizes { get; } = [];

        public Task<TResponse> SendAsync<TResponse>(
            IRequest<TResponse> request,
            CancellationToken cancellationToken)
            where TResponse : Result
        {
            ExpirePromotionsCommand expireCommand = Assert.IsType<ExpirePromotionsCommand>(request);
            BatchSizes.Add(expireCommand.BatchSize);
            int count = _index < expiredCounts.Count ? expiredCounts[_index++] : 0;
            object result = Result.Success(new ExpirePromotionsResultDto(count));
            return Task.FromResult((TResponse)result);
        }

        public Task<Result> SendAsync(object request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());

        public Task PublishAsync<TNotification>(
            TNotification notification,
            CancellationToken cancellationToken)
            where TNotification : INotification =>
            Task.CompletedTask;

        public Task PublishAsync(object notification, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
