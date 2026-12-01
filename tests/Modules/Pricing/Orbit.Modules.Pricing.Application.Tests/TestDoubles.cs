using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Application.Tests;

internal sealed class FakePricingUnitOfWork : IPricingUnitOfWork
{
    public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IUnitOfWorkTransaction>(new NoOpTransaction());

    private sealed class NoOpTransaction : IUnitOfWorkTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

internal sealed class FakeTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private DateTimeOffset _utcNow = initialUtcNow.ToUniversalTime();

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
}

internal sealed class InMemoryPriceListRepository : IPriceListRepository
{
    private readonly List<PriceList> _lists = [];

    public IReadOnlyList<PriceList> All => _lists;

    public void Add(PriceList priceList) => _lists.Add(priceList);

    public Task<PriceList?> GetDefaultByStoreIdAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult(_lists.FirstOrDefault(list => list.StoreId == storeId && list.IsDefault));

    public Task<PriceList?> GetBySkuIdAsync(SkuId skuId, CancellationToken cancellationToken) =>
        Task.FromResult(_lists.FirstOrDefault(list => list.Entries.Any(entry => entry.SkuId == skuId)));

    public Task<IReadOnlyList<PriceList>> GetBySkuIdsAsync(
        IReadOnlyCollection<SkuId> skuIds,
        CancellationToken cancellationToken)
    {
        HashSet<SkuId> lookup = [.. skuIds];
        IReadOnlyList<PriceList> matches =
        [
            .. _lists.Where(list => list.Entries.Any(entry => lookup.Contains(entry.SkuId))),
        ];
        return Task.FromResult(matches);
    }
}

internal sealed class StubVendorsApi : IVendorsApi
{
    private readonly HashSet<(Guid StoreId, Guid UserId)> _memberships = [];

    public void AddMember(Guid storeId, Guid userId) => _memberships.Add((storeId, userId));

    public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult<StoreDto?>(null);

    public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult(true);

    public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(_memberships.Contains((storeId, userId)));
}

internal sealed record EnqueuedOutboxMessage(
    Guid EventId,
    string EventType,
    int Version,
    DateTimeOffset OccurredAt,
    string AggregateId,
    long AggregateVersion,
    object Payload);

internal sealed class RecordingPricingOutbox : IPricingOutbox
{
    private readonly List<EnqueuedOutboxMessage> _messages = [];

    public IReadOnlyList<EnqueuedOutboxMessage> Messages => _messages;

    public Task EnqueueAsync<TEvent>(
        Guid eventId,
        string eventType,
        int version,
        DateTimeOffset occurredAt,
        string aggregateId,
        long aggregateVersion,
        TEvent payload,
        CancellationToken cancellationToken)
        where TEvent : class
    {
        _messages.Add(new EnqueuedOutboxMessage(
            eventId,
            eventType,
            version,
            occurredAt,
            aggregateId,
            aggregateVersion,
            payload));
        return Task.CompletedTask;
    }
}
