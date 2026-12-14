using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Infrastructure;
using Orbit.Modules.Vendors.Infrastructure.Jobs;
using Orbit.Modules.Vendors.Infrastructure.Messaging;

namespace Orbit.Modules.Vendors.IntegrationTests;

public sealed class VendorsModuleRegistrationSanityTests
{
    [Fact]
    public void AddVendorsModule_RegistersPublicApiUnitOfWorkJobAndIntegrationEvents()
    {
        ServiceCollection services = [];
        services.AddLogging();
        services.AddOrbitPersistence();
        services.AddVendorsModule("Host=localhost;Database=orbit_sanity;Username=orbit;Password=orbit");
        services.AddVendorsConsumers();

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<IVendorsApi>());
        Assert.NotNull(scope.ServiceProvider.GetService<IUnitOfWorkResolver>());
        Assert.NotNull(scope.ServiceProvider.GetService<RecalculateTiersJob>());

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterVendorsIntegrationEvents();
        registry.RegisterVendorsConsumedEvents();
        Assert.True(registry.IsKnownEventType(VendorEventTypes.VendorApproved));
        Assert.True(registry.IsKnownEventType(VendorEventTypes.VendorSuspended));
        Assert.True(registry.IsKnownEventType(VendorEventTypes.VendorTierChanged));
        Assert.True(registry.IsKnownEventType(VendorEventTypes.VendorTierDowngradeWarning));
        Assert.True(registry.IsKnownEventType(VendorEventTypes.VendorPlanChanged));
        Assert.True(registry.IsKnownEventType("reviews.review-published"));
    }

    [Fact]
    public async Task RecalculateTiersJob_DrainsBatchesAndStopsWhenLastBatchIsPartial()
    {
        StubDispatcher dispatcher = new(
            new RecalculateTiersResultDto(EvaluatedCount: 2, UpgradedCount: 1, DowngradedCount: 0, WarnedCount: 1, SkippedCount: 0),
            new RecalculateTiersResultDto(EvaluatedCount: 1, UpgradedCount: 0, DowngradedCount: 1, WarnedCount: 0, SkippedCount: 0));
        ServiceCollection services = [];
        services.AddScoped<IDispatcher>(_ => dispatcher);
        using ServiceProvider provider = services.BuildServiceProvider();

        RecalculateTiersJob job = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new RecalculateTiersOptions { BatchSize = 2, MaxBatchesPerRun = 10 },
            NullLogger<RecalculateTiersJob>.Instance);

        RecalculateTiersJobResult result = await job.ExecuteAsync(CancellationToken.None);

        Assert.Equal(2, result.BatchesExecuted);
        Assert.Equal(3, result.TotalEvaluated);
        Assert.Equal(1, result.TotalUpgraded);
        Assert.Equal(1, result.TotalDowngraded);
        Assert.Equal(1, result.TotalWarned);
        Assert.Equal(0, result.TotalSkipped);
    }

    private sealed class StubDispatcher(params RecalculateTiersResultDto[] responses) : IDispatcher
    {
        private int _index;

        public Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken)
            where TResponse : Result
        {
            RecalculateTiersResultDto next = _index < responses.Length
                ? responses[_index++]
                : new RecalculateTiersResultDto(0, 0, 0, 0, 0);
            return Task.FromResult((TResponse)(object)Result.Success(next));
        }

        public Task<Result> SendAsync(object request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task PublishAsync<TNotification>(TNotification notification, CancellationToken cancellationToken)
            where TNotification : INotification =>
            Task.CompletedTask;

        public Task PublishAsync(object notification, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
