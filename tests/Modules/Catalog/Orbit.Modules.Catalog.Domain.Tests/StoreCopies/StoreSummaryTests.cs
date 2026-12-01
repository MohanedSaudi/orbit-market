using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Domain.StoreCopies;
using Orbit.Modules.Catalog.Domain.StoreCopies.Events;

namespace Orbit.Modules.Catalog.Domain.Tests.StoreCopies;

public sealed class StoreSummaryTests
{
    private static readonly DateTimeOffset InitialTime = new(2026, 6, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateAndRefresh_ShouldTrackVersionAndIgnoreStaleUpdates()
    {
        FakeTimeProvider timeProvider = new(InitialTime);
        StoreSummaryId storeId = StoreSummaryId.From(Guid.CreateVersion7());

        Assert.True(StoreSummary.Create(null, "Cairo Tech", null, true, 1, timeProvider).IsFailure);
        Assert.True(StoreSummary.Create(storeId, " ", null, true, 1, timeProvider).IsFailure);
        Assert.True(StoreSummary.Create(storeId, "Cairo Tech", null, true, -1, timeProvider).IsFailure);
        Assert.True(StoreSummary.Create(storeId, "Cairo Tech", new string('أ', StoreSummary.MaxNameLength + 1), true, 1, timeProvider).IsFailure);

        Result<StoreSummary> created = StoreSummary.Create(
            storeId,
            "Cairo Tech",
            "كايرو تك",
            isActive: true,
            sourceAggregateVersion: 2,
            timeProvider);

        Assert.True(created.IsSuccess);
        StoreSummary summary = created.Value;
        Assert.Single(summary.DomainEvents.OfType<StoreSummaryRefreshedDomainEvent>());
        summary.ClearDomainEvents();

        timeProvider.Advance(TimeSpan.FromMinutes(5));
        Result stale = summary.Refresh("Old Name", null, isActive: false, sourceAggregateVersion: 1, timeProvider);
        Assert.True(stale.IsSuccess);
        Assert.Equal("Cairo Tech", summary.Name);
        Assert.True(summary.IsActive);
        Assert.Empty(summary.DomainEvents);

        timeProvider.Advance(TimeSpan.FromMinutes(5));
        Result fresh = summary.Refresh("Cairo Tech Hub", "مركز كايرو تك", isActive: false, sourceAggregateVersion: 3, timeProvider);
        Assert.True(fresh.IsSuccess);
        Assert.Equal("Cairo Tech Hub", summary.Name);
        Assert.False(summary.IsActive);
        Assert.Equal(3, summary.SourceAggregateVersion);
        Assert.Single(summary.DomainEvents.OfType<StoreSummaryRefreshedDomainEvent>());
    }
}
