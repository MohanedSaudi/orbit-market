using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Application.Engine.PriceCart;
using Orbit.Modules.Pricing.Application.IntegrationEventHandlers;
using Orbit.Modules.Pricing.Application.PriceLists.GetSkuPrice;
using Orbit.Modules.Pricing.Application.PriceLists.SetPrice;
using Orbit.Modules.Pricing.Application.PublicApi;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Tests.PublicApi;

public sealed class PricingApiTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AcceptanceFlow_ProductPublishedThenSetPriceThenPriceCart_ReturnsFrozenEgpVatSnapshotWithFlatShipping()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPriceListRepository repository = new();
        StubVendorsApi vendorsApi = new();
        PricingPolicyOptions options = new()
        {
            DefaultTaxRate = 0.14m,
            DefaultCommissionRate = 0.10m,
            DefaultFlatShippingFeeMinorUnits = 5000,
        };

        Guid storeA = Guid.CreateVersion7(BaseTime);
        Guid vendorA = Guid.CreateVersion7(BaseTime);
        Guid skuA = Guid.CreateVersion7(BaseTime);
        vendorsApi.AddMember(storeA, vendorA);

        Guid storeB = Guid.CreateVersion7(BaseTime);
        Guid vendorB = Guid.CreateVersion7(BaseTime);
        Guid skuB = Guid.CreateVersion7(BaseTime);
        vendorsApi.AddMember(storeB, vendorB);

        OnProductPublishedHandler publishedHandler = new(
            repository,
            options,
            clock,
            NullLogger<OnProductPublishedHandler>.Instance);

        await publishedHandler.HandleAsync(
            CreatePublishedContext(storeA, skuA, "SKU-A"),
            TestContext.Current.CancellationToken);
        await publishedHandler.HandleAsync(
            CreatePublishedContext(storeB, skuB, "SKU-B"),
            TestContext.Current.CancellationToken);

        ServiceProvider provider = BuildServiceProvider(repository, vendorsApi, options, clock);
        await using (provider)
        {
            IDispatcher dispatcher = provider.GetRequiredService<IDispatcher>();
            IPricingApi pricingApi = provider.GetRequiredService<IPricingApi>();

            // Unpriced SKU is rejected before vendor sets EGP price.
            PriceCartResultDto unpricedResult = await pricingApi.PriceCartAsync(
                new PriceCartRequestDto(null, null, [new PriceCartLineRequestDto(skuA, 1)]),
                TestContext.Current.CancellationToken);
            Assert.False(unpricedResult.Succeeded);
            Assert.Equal(PriceErrors.SkuNotPriced.Code, unpricedResult.ErrorCode);

            // Vendors set VAT-inclusive EGP prices.
            var setA = await dispatcher.SendAsync(
                new SetPriceCommand(skuA, vendorA, false, 11400, "EGP", null, null),
                TestContext.Current.CancellationToken);
            var setB = await dispatcher.SendAsync(
                new SetPriceCommand(skuB, vendorB, false, 22800, "EGP", null, null),
                TestContext.Current.CancellationToken);
            Assert.True(setA.IsSuccess);
            Assert.True(setB.IsSuccess);

            // Ordering calls IPricingApi.PriceCartAsync.
            PriceCartResultDto priced = await pricingApi.PriceCartAsync(
                new PriceCartRequestDto(
                    CartId: Guid.CreateVersion7(BaseTime),
                    BuyerId: Guid.CreateVersion7(BaseTime),
                    Lines:
                    [
                        new PriceCartLineRequestDto(skuA, 2),
                        new PriceCartLineRequestDto(skuB, 1),
                    ]),
                TestContext.Current.CancellationToken);

            Assert.True(priced.Succeeded);
            Assert.NotNull(priced.Snapshot);
            PriceSnapshotDto snapshot = priced.Snapshot;

            // 2 * 114.00 = 228.00 (VAT 28.00) + 1 * 228.00 = 228.00 (VAT 28.00) => Net 456.00, VAT 56.00
            // 2 distinct vendors * 50.00 flat shipping = 100.00 => GrandTotal 556.00 EGP
            Assert.Equal("EGP", snapshot.CurrencyCode);
            Assert.Equal(BaseTime, snapshot.PricedAt);
            Assert.Equal(45600, snapshot.TotalGrossMinorUnits);
            Assert.Equal(0, snapshot.TotalDiscountMinorUnits);
            Assert.Equal(45600, snapshot.TotalNetMinorUnits);
            Assert.Equal(5600, snapshot.TotalTaxMinorUnits);
            Assert.Equal(10000, snapshot.TotalShippingMinorUnits);
            Assert.Equal(55600, snapshot.GrandTotalMinorUnits);
            Assert.Equal(2, snapshot.VendorShippings.Count);

            SkuPriceDto? fetched = await pricingApi.GetSkuPriceAsync(skuA, TestContext.Current.CancellationToken);
            Assert.NotNull(fetched);
            Assert.Equal(11400, fetched.UnitPriceMinorUnits);
        }
    }

    private static ServiceProvider BuildServiceProvider(
        IPriceListRepository repository,
        IVendorsApi vendorsApi,
        PricingPolicyOptions options,
        TimeProvider clock)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton(clock);
        services.AddSingleton(options);
        services.AddSingleton(repository);
        services.AddSingleton(vendorsApi);
        services.AddScoped<IPricingUnitOfWork, FakePricingUnitOfWork>();
        services.AddModuleUnitOfWork<IPricingUnitOfWork, IPricingUnitOfWork>();
        services.AddScoped<IPricingApi, PricingApi>();
        services.AddOrbitDispatcher(cfg =>
            cfg.RegisterServicesFromAssemblyContaining<SetPriceCommandHandler>());
        return services.BuildServiceProvider();
    }

    private static ConsumeContext<ProductPublishedIntegrationEvent> CreatePublishedContext(
        Guid storeId,
        Guid skuId,
        string skuCode)
    {
        Guid productId = Guid.CreateVersion7(BaseTime);
        ProductPublishedIntegrationEvent message = new(
            Guid.CreateVersion7(BaseTime),
            BaseTime,
            productId,
            storeId,
            Guid.CreateVersion7(BaseTime),
            "منتج",
            "Product",
            [new PublishedVariantItem(skuId, skuCode, "افتراضي", "Default")]);

        return new ConsumeContext<ProductPublishedIntegrationEvent>(
            Message: message,
            EventId: message.EventId,
            EventType: CatalogEventTypes.ProductPublished,
            Version: 1,
            OccurredAt: BaseTime,
            AggregateId: productId.ToString(),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);
    }
}
