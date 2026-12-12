using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Infrastructure.StockItems;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Application.Tests;

internal sealed class FakeTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private DateTimeOffset _utcNow = initialUtcNow.ToUniversalTime();

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
}

internal sealed record EnqueuedOutboxRecord(
    Guid EventId,
    string EventType,
    int Version,
    DateTimeOffset OccurredAt,
    string AggregateId,
    long AggregateVersion,
    object Payload);

internal sealed class FakeInventoryOutbox : IInventoryOutbox
{
    public List<EnqueuedOutboxRecord> Messages { get; } = [];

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
        Messages.Add(new EnqueuedOutboxRecord(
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

internal sealed class FakeWarehouseRepository : IWarehouseRepository
{
    public List<Warehouse> Items { get; } = [];

    public Task<Warehouse?> GetDefaultByStoreIdAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(w => w.StoreId == storeId && w.IsDefault));

    public Task<IReadOnlyList<Warehouse>> GetByStoreIdAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Warehouse>>([.. Items.Where(w => w.StoreId == storeId)]);

    public void Add(Warehouse warehouse) => Items.Add(warehouse);
}

internal sealed class FakeStockItemRepository : IStockItemRepository
{
    public List<StockItem> Items { get; } = [];

    public Task<StockItem?> GetByIdAsync(StockItemId id, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(x => x.Id == id));

    public Task<StockItem?> GetBySkuIdAsync(SkuId skuId, WarehouseId warehouseId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(x => x.SkuId == skuId && x.WarehouseId == warehouseId));

    public Task<IReadOnlyList<StockItem>> GetBySkuIdsAsync(
        IReadOnlyCollection<SkuId> skuIds,
        CancellationToken cancellationToken)
    {
        HashSet<SkuId> set = [.. skuIds];
        IReadOnlyList<StockItem> result = [.. Items.Where(x => set.Contains(x.SkuId))];
        return Task.FromResult(result);
    }

    public void Add(StockItem stockItem) => Items.Add(stockItem);

    public void AddRange(IEnumerable<StockItem> stockItems) => Items.AddRange(stockItems);
}

internal sealed class FakeReservationRepository : IReservationRepository
{
    public List<Reservation> Items { get; } = [];

    public Task<Reservation?> GetByIdAsync(ReservationId id, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(x => x.Id == id));

    public Task<Reservation?> GetByOrderGroupIdAsync(Guid orderGroupId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(x => x.OrderGroupId == orderGroupId));

    public void Add(Reservation reservation) => Items.Add(reservation);
}

internal sealed class FakeStockItemReadRepository : IStockItemReadRepository
{
    public Dictionary<Guid, StockItemDto> BySkuId { get; } = [];

    public Task<StockItemDto?> GetBySkuIdAsync(Guid skuId, CancellationToken cancellationToken) =>
        Task.FromResult(BySkuId.GetValueOrDefault(skuId));

    public Task<IReadOnlyList<StockItemDto>> GetBySkuIdsAsync(
        IReadOnlyCollection<Guid> skuIds,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<StockItemDto> list = [.. skuIds.Where(BySkuId.ContainsKey).Select(id => BySkuId[id])];
        return Task.FromResult(list);
    }
}

internal sealed class FakeReservationReadRepository : IReservationReadRepository
{
    public Dictionary<Guid, ReservationDto> ById { get; } = [];

    public Task<ReservationDto?> GetByIdAsync(Guid reservationId, CancellationToken cancellationToken) =>
        Task.FromResult(ById.GetValueOrDefault(reservationId));
}

internal sealed class FakeVendorsApi : IVendorsApi
{
    public HashSet<(Guid StoreId, Guid UserId)> Memberships { get; } = [];

    public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult<StoreDto?>(null);

    public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult(true);

    public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(Memberships.Contains((storeId, userId)));
}

internal sealed class FakeAtomicStockUpdater : IAtomicStockUpdater
{
    public Func<IReadOnlyCollection<AtomicStockLineRequest>, AtomicReserveResult>? OnReserve { get; set; }

    public Func<IReadOnlyCollection<AtomicStockItemLine>, Result>? OnCommit { get; set; }

    public Func<IReadOnlyCollection<AtomicStockItemLine>, Result>? OnRelease { get; set; }

    public List<Guid> ReserveBuyerIds { get; } = [];

    public List<IReadOnlyCollection<AtomicStockLineRequest>> ReserveCalls { get; } = [];

    public List<IReadOnlyCollection<AtomicStockItemLine>> CommitCalls { get; } = [];

    public List<IReadOnlyCollection<AtomicStockItemLine>> ReleaseCalls { get; } = [];

    public Task<AtomicReserveResult> TryReserveAsync(
        Guid buyerId,
        IReadOnlyCollection<AtomicStockLineRequest> lines,
        CancellationToken cancellationToken)
    {
        ReserveBuyerIds.Add(buyerId);
        ReserveCalls.Add(lines);
        return Task.FromResult(OnReserve is not null
            ? OnReserve(lines)
            : throw new InvalidOperationException("OnReserve handler not configured."));
    }

    public Task<Result> TryCommitAsync(
        IReadOnlyCollection<AtomicStockItemLine> lines,
        CancellationToken cancellationToken)
    {
        CommitCalls.Add(lines);
        return Task.FromResult(OnCommit is not null ? OnCommit(lines) : Result.Success());
    }

    public Task<Result> TryReleaseAsync(
        IReadOnlyCollection<AtomicStockItemLine> lines,
        CancellationToken cancellationToken)
    {
        ReleaseCalls.Add(lines);
        return Task.FromResult(OnRelease is not null ? OnRelease(lines) : Result.Success());
    }
}

internal sealed class SpyAtomicStockSqlSession : IAtomicStockSqlSession
{
    public sealed class SimulatedRow
    {
        public required Guid StockItemId { get; init; }

        public required Guid StoreId { get; init; }

        public required Guid SkuId { get; init; }

        public int OnHand { get; set; }

        public int Reserved { get; set; }

        public int LowStockThreshold { get; init; }

        public bool IsActive { get; set; } = true;
    }

    private readonly Dictionary<Guid, SimulatedRow> _rowsBySku = [];
    private readonly Dictionary<Guid, SimulatedRow> _rowsById = [];
    private Dictionary<Guid, (int OnHand, int Reserved)>? _savepointSnapshot;

    public bool HasActiveTransaction { get; set; } = true;

    public List<Guid> ReserveSkuExecutionOrder { get; } = [];

    public List<Guid> CommitStockItemExecutionOrder { get; } = [];

    public List<Guid> ReleaseStockItemExecutionOrder { get; } = [];

    public List<string> ExecutedSqlStatements { get; } = [];

    public List<string> SavepointEvents { get; } = [];

    public void Seed(SimulatedRow row)
    {
        _rowsBySku[row.SkuId] = row;
        _rowsById[row.StockItemId] = row;
    }

    public SimulatedRow GetBySku(Guid skuId) => _rowsBySku[skuId];

    public Task CreateSavepointAsync(string name, CancellationToken cancellationToken)
    {
        SavepointEvents.Add($"SAVEPOINT:{name}");
        _savepointSnapshot = _rowsById.ToDictionary(
            static kv => kv.Key,
            static kv => (kv.Value.OnHand, kv.Value.Reserved));
        return Task.CompletedTask;
    }

    public Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken)
    {
        SavepointEvents.Add($"ROLLBACK:{name}");
        if (_savepointSnapshot is not null)
        {
            foreach (var (id, state) in _savepointSnapshot)
            {
                _rowsById[id].OnHand = state.OnHand;
                _rowsById[id].Reserved = state.Reserved;
            }
        }

        return Task.CompletedTask;
    }

    public Task ReleaseSavepointAsync(string name, CancellationToken cancellationToken)
    {
        SavepointEvents.Add($"RELEASE:{name}");
        _savepointSnapshot = null;
        return Task.CompletedTask;
    }

    public Task<AtomicReserveSqlRow?> ExecuteConditionalReserveAsync(
        string sql,
        Guid skuId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        ExecutedSqlStatements.Add(sql);
        ReserveSkuExecutionOrder.Add(skuId);

        if (!_rowsBySku.TryGetValue(skuId, out SimulatedRow? row))
        {
            return Task.FromResult<AtomicReserveSqlRow?>(null);
        }

        int available = row.OnHand - row.Reserved;
        if (!row.IsActive || available < quantity)
        {
            return Task.FromResult<AtomicReserveSqlRow?>(null);
        }

        row.Reserved += quantity;
        return Task.FromResult<AtomicReserveSqlRow?>(new AtomicReserveSqlRow
        {
            StockItemId = row.StockItemId,
            StoreId = row.StoreId,
            SkuId = row.SkuId,
            OnHand = row.OnHand,
            Reserved = row.Reserved,
            LowStockThreshold = row.LowStockThreshold,
        });
    }

    public Task<StockDiagnosticSqlRow?> QueryStockDiagnosticAsync(
        string sql,
        Guid skuId,
        CancellationToken cancellationToken)
    {
        ExecutedSqlStatements.Add(sql);
        if (!_rowsBySku.TryGetValue(skuId, out SimulatedRow? row))
        {
            return Task.FromResult<StockDiagnosticSqlRow?>(null);
        }

        return Task.FromResult<StockDiagnosticSqlRow?>(new StockDiagnosticSqlRow
        {
            IsActive = row.IsActive,
            Available = row.OnHand - row.Reserved,
        });
    }

    public Task<int> ExecuteConditionalCommitAsync(
        string sql,
        Guid stockItemId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        ExecutedSqlStatements.Add(sql);
        CommitStockItemExecutionOrder.Add(stockItemId);

        if (!_rowsById.TryGetValue(stockItemId, out SimulatedRow? row) ||
            row.Reserved < quantity ||
            row.OnHand < quantity)
        {
            return Task.FromResult(0);
        }

        row.OnHand -= quantity;
        row.Reserved -= quantity;
        return Task.FromResult(1);
    }

    public Task<int> ExecuteConditionalReleaseAsync(
        string sql,
        Guid stockItemId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        ExecutedSqlStatements.Add(sql);
        ReleaseStockItemExecutionOrder.Add(stockItemId);

        if (!_rowsById.TryGetValue(stockItemId, out SimulatedRow? row) || row.Reserved < quantity)
        {
            return Task.FromResult(0);
        }

        row.Reserved -= quantity;
        return Task.FromResult(1);
    }
}

internal sealed class StubDispatcher : IDispatcher
{
    public Func<object, CancellationToken, Task<object>>? OnSend { get; set; }

    public Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken)
        where TResponse : Result
    {
        ArgumentNullException.ThrowIfNull(OnSend);
        return CastAsync<TResponse>(OnSend(request, cancellationToken));
    }

    public Task<Result> SendAsync(object request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(OnSend);
        return CastAsync<Result>(OnSend(request, cancellationToken));
    }

    public Task PublishAsync<TNotification>(TNotification notification, CancellationToken cancellationToken)
        where TNotification : INotification =>
        Task.CompletedTask;

    public Task PublishAsync(object notification, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    private static async Task<TResponse> CastAsync<TResponse>(Task<object> task) =>
        (TResponse)await task.ConfigureAwait(false);
}
