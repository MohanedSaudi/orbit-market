using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Application.FlashSales.ConfigureFlashSale;
using Orbit.Modules.Inventory.Application.FlashSales.GetFlashSale;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Domain.FlashSales;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Infrastructure.FlashSales;
using Orbit.Modules.Inventory.Infrastructure.StockItems;

namespace Orbit.Modules.Inventory.Application.Tests.FlashSales;

public sealed class FlashSaleHandlersAndAllocatorTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ConfigureFlashSale_CarvesOutStockIntoNBuckets_AndEnforcesAuthAndOverlap()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid vendorUserId = Guid.CreateVersion7(BaseTime);
        Guid outsiderUserId = Guid.CreateVersion7(BaseTime);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));

        StockItem stockItem = StockItem.Create(
            storeId,
            skuId,
            WarehouseId.New(clock),
            "FLASH-SKU-01",
            Quantity.CreatePositive(100).Value,
            lowStockThreshold: 5,
            clock).Value;

        FakeStockItemRepository stockRepo = new();
        stockRepo.Add(stockItem);
        FakeFlashSaleRuleRepository ruleRepo = new();
        FakeVendorsApi vendorsApi = new();
        vendorsApi.Memberships.Add((storeId, vendorUserId));

        ConfigureFlashSaleCommandHandler handler = new(
            stockRepo,
            ruleRepo,
            vendorsApi,
            clock,
            NullLogger<ConfigureFlashSaleCommandHandler>.Instance);

        CancellationToken ct = TestContext.Current.CancellationToken;

        // Non-member rejected with Forbidden
        Result<FlashSaleRuleDto> forbidden = await handler.HandleAsync(
            new ConfigureFlashSaleCommand(
                stockItem.Id.Value,
                outsiderUserId,
                IsAdmin: false,
                MaxPerBuyer: 2,
                TotalAllocated: 40,
                BucketCount: 8,
                BaseTime,
                BaseTime.AddHours(2)),
            ct);
        Assert.Equal(InventoryUseCaseErrors.UnauthorizedStoreAction, forbidden.Error);

        // Over-allocation rejected
        Result<FlashSaleRuleDto> tooMuch = await handler.HandleAsync(
            new ConfigureFlashSaleCommand(
                stockItem.Id.Value,
                vendorUserId,
                IsAdmin: false,
                MaxPerBuyer: 2,
                TotalAllocated: 101,
                BucketCount: 8,
                BaseTime,
                BaseTime.AddHours(2)),
            ct);
        Assert.Equal(FlashSaleErrors.InsufficientStockForAllocation, tooMuch.Error);

        // Valid configure carves out 40 units from StockItem and creates 8 buckets of 5
        Result<FlashSaleRuleDto> configured = await handler.HandleAsync(
            new ConfigureFlashSaleCommand(
                stockItem.Id.Value,
                vendorUserId,
                IsAdmin: false,
                MaxPerBuyer: 2,
                TotalAllocated: 40,
                BucketCount: 8,
                BaseTime,
                BaseTime.AddHours(2)),
            ct);

        Assert.True(configured.IsSuccess);
        Assert.Equal(2, configured.Value.MaxPerBuyer);
        Assert.Equal(40, configured.Value.TotalAllocated);
        Assert.Equal(8, configured.Value.BucketCount);
        Assert.Equal(8, configured.Value.Buckets.Count);
        Assert.All(configured.Value.Buckets, static b => Assert.Equal(5, b.Allocated));
        Assert.Equal(60, stockItem.OnHand.Value);
        Assert.Equal(60, stockItem.Available.Value);
        Assert.Single(ruleRepo.Items);

        // Overlapping window rejected
        Result<FlashSaleRuleDto> overlap = await handler.HandleAsync(
            new ConfigureFlashSaleCommand(
                stockItem.Id.Value,
                vendorUserId,
                IsAdmin: false,
                MaxPerBuyer: 2,
                TotalAllocated: 20,
                BucketCount: 4,
                BaseTime.AddHours(1),
                BaseTime.AddHours(3)),
            ct);
        Assert.Equal(FlashSaleErrors.OverlappingActiveFlashSale, overlap.Error);
    }

    [Fact]
    public async Task BucketAllocator_WithLimit2_RejectsReserve3AndCumulative3_ReservingZeroExcessUnits()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        StockItemId stockItemId = StockItemId.New(clock);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));
        FlashSaleRuleId ruleId = FlashSaleRuleId.New(clock);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        SpyBucketAllocatorSqlSession session = new();
        ActiveFlashSaleRuleSnapshot rule = new(ruleId, storeId, stockItemId, skuId, MaxPerBuyer: 2, BucketCount: 4);
        session.SeedRule(rule, allocatedPerBucket: 5);

        BucketAllocator allocator = new(session, NullLogger<BucketAllocator>.Instance);
        CancellationToken ct = TestContext.Current.CancellationToken;

        // US-INV-03: limit 2, try to reserve 3 -> limit error and 0 units reserved
        BucketReserveResult overLimit = await allocator.TryReserveAsync(
            rule,
            buyerId,
            Quantity.CreatePositive(3).Value,
            BaseTime,
            ct);

        Assert.False(overLimit.Succeeded);
        Assert.Equal(FlashSaleErrors.PurchaseLimitExceeded, overLimit.Error);
        Assert.Equal(0, session.TotalReserved(ruleId.Value));
        Assert.Equal(0, session.GetBuyerUsage(ruleId.Value, buyerId));

        // Reserve 1 succeeds
        BucketReserveResult first = await allocator.TryReserveAsync(
            rule,
            buyerId,
            Quantity.CreatePositive(1).Value,
            BaseTime,
            ct);
        Assert.True(first.Succeeded);
        Assert.Equal(1, session.TotalReserved(ruleId.Value));
        Assert.Equal(1, session.GetBuyerUsage(ruleId.Value, buyerId));

        // Cumulative 1 + 2 = 3 > limit 2 -> rejected and remains 1
        BucketReserveResult second = await allocator.TryReserveAsync(
            rule,
            buyerId,
            Quantity.CreatePositive(2).Value,
            BaseTime,
            ct);
        Assert.False(second.Succeeded);
        Assert.Equal(FlashSaleErrors.PurchaseLimitExceeded, second.Error);
        Assert.Equal(1, session.TotalReserved(ruleId.Value));
        Assert.Equal(1, session.GetBuyerUsage(ruleId.Value, buyerId));

        // Release returns both bucket stock and buyer quota
        Result released = await allocator.TryReleaseAsync(
            ruleId,
            first.BucketId!,
            buyerId,
            Quantity.CreatePositive(1).Value,
            BaseTime,
            ct);
        Assert.True(released.IsSuccess);
        Assert.Equal(0, session.TotalReserved(ruleId.Value));
        Assert.Equal(0, session.GetBuyerUsage(ruleId.Value, buyerId));
    }

    [Fact]
    public async Task BucketAllocator_DistributesAcrossNBuckets_AndSpillsOverWhenStartBucketExhausted()
    {
        FakeTimeProvider clock = new(BaseTime);
        FlashSaleRuleId ruleId = FlashSaleRuleId.New(clock);
        ActiveFlashSaleRuleSnapshot rule = new(
            ruleId,
            Guid.CreateVersion7(BaseTime),
            StockItemId.New(clock),
            SkuId.From(Guid.CreateVersion7(BaseTime)),
            MaxPerBuyer: 2,
            BucketCount: 8);

        SpyBucketAllocatorSqlSession session = new();
        session.SeedRule(rule, allocatedPerBucket: 2);
        BucketAllocator allocator = new(session, NullLogger<BucketAllocator>.Instance);
        CancellationToken ct = TestContext.Current.CancellationToken;

        HashSet<int> usedBuckets = [];
        for (int i = 0; i < 16; i++)
        {
            BucketReserveResult res = await allocator.TryReserveAsync(
                rule,
                Guid.CreateVersion7(BaseTime),
                Quantity.CreatePositive(1).Value,
                BaseTime,
                ct);
            Assert.True(res.Succeeded);
            usedBuckets.Add(res.BucketIndex);
        }

        // All 8 buckets filled (16/16 units) across distinct shards via hash + spillover
        Assert.Equal(8, usedBuckets.Count);
        Assert.Equal(16, session.TotalReserved(ruleId.Value));

        // 17th buyer gets InsufficientStock and buyer usage is cleanly rolled back
        Guid lateBuyer = Guid.CreateVersion7(BaseTime);
        BucketReserveResult exhausted = await allocator.TryReserveAsync(
            rule,
            lateBuyer,
            Quantity.CreatePositive(1).Value,
            BaseTime,
            ct);
        Assert.False(exhausted.Succeeded);
        Assert.Equal(StockErrors.InsufficientStock, exhausted.Error);
        Assert.Equal(0, session.GetBuyerUsage(ruleId.Value, lateBuyer));
    }

    [Fact]
    public async Task BucketAllocator_WhenSkipLockedMissesInTransaction_RollsBackSavepointBeforeFallback()
    {
        FakeTimeProvider clock = new(BaseTime);
        FlashSaleRuleId ruleId = FlashSaleRuleId.New(clock);
        ActiveFlashSaleRuleSnapshot rule = new(
            ruleId,
            Guid.CreateVersion7(BaseTime),
            StockItemId.New(clock),
            SkuId.From(Guid.CreateVersion7(BaseTime)),
            MaxPerBuyer: 2,
            BucketCount: 4);

        SpyBucketAllocatorSqlSession session = new()
        {
            HasActiveTransaction = true,
            SimulateTransientSkipLockedMiss = true,
        };
        session.SeedRule(rule, allocatedPerBucket: 2);

        BucketAllocator allocator = new(session, NullLogger<BucketAllocator>.Instance);
        CancellationToken ct = TestContext.Current.CancellationToken;

        BucketReserveResult result = await allocator.TryReserveAsync(
            rule,
            Guid.CreateVersion7(BaseTime),
            Quantity.CreatePositive(1).Value,
            BaseTime,
            ct);

        Assert.True(result.Succeeded);
        Assert.Equal(
            [
                "CreateSavepoint:orbit_flash_sale_skip_locked",
                "Reserve:SkipLocked",
                "RollbackToSavepoint:orbit_flash_sale_skip_locked",
                "ReleaseSavepoint:orbit_flash_sale_skip_locked",
                "Reserve:Fallback",
            ],
            session.OperationLog);

        // Happy path (SkipLocked succeeds) releases savepoint without rollback or fallback.
        session.SimulateTransientSkipLockedMiss = false;
        session.OperationLog.Clear();

        BucketReserveResult fastPath = await allocator.TryReserveAsync(
            rule,
            Guid.CreateVersion7(BaseTime),
            Quantity.CreatePositive(1).Value,
            BaseTime,
            ct);

        Assert.True(fastPath.Succeeded);
        Assert.Equal(
            [
                "CreateSavepoint:orbit_flash_sale_skip_locked",
                "Reserve:SkipLocked",
                "ReleaseSavepoint:orbit_flash_sale_skip_locked",
            ],
            session.OperationLog);
    }

    [Fact]
    public async Task AtomicStockUpdater_RoutesFlashSaleSkuToBucketAllocator_WithoutTouchingStockItems()
    {
        FakeTimeProvider clock = new(BaseTime);
        SkuId flashSku = SkuId.From(Guid.Parse("00000001-0000-7000-8000-000000000001"));
        SkuId regularSku = SkuId.From(Guid.Parse("00000002-0000-7000-8000-000000000002"));
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        SpyAtomicStockSqlSession stockSession = new();
        stockSession.Seed(new SpyAtomicStockSqlSession.SimulatedRow
        {
            StockItemId = StockItemId.New(clock).Value,
            StoreId = storeId,
            SkuId = regularSku.Value,
            OnHand = 5,
            Reserved = 0,
        });

        SpyBucketAllocatorSqlSession bucketSession = new();
        FlashSaleRuleId ruleId = FlashSaleRuleId.New(clock);
        ActiveFlashSaleRuleSnapshot rule = new(
            ruleId,
            storeId,
            StockItemId.New(clock),
            flashSku,
            MaxPerBuyer: 2,
            BucketCount: 4);
        bucketSession.SeedRule(rule, allocatedPerBucket: 4);

        BucketAllocator allocator = new(bucketSession, NullLogger<BucketAllocator>.Instance);
        AtomicStockUpdater updater = new(
            stockSession,
            clock,
            NullLogger<AtomicStockUpdater>.Instance,
            allocator);

        CancellationToken ct = TestContext.Current.CancellationToken;

        // Limit breach on flashSku -> savepoint rolls back and regularSku is NOT reserved
        AtomicReserveResult limitFailed = await updater.TryReserveAsync(
            buyerId,
            [
                new(flashSku, Quantity.CreatePositive(3).Value),
                new(regularSku, Quantity.CreatePositive(1).Value),
            ],
            ct);

        Assert.False(limitFailed.Succeeded);
        Assert.Equal(FlashSaleErrors.PurchaseLimitExceeded, limitFailed.Error);
        Assert.Equal(flashSku, limitFailed.FailedSkuId);
        Assert.Equal(0, stockSession.GetBySku(regularSku.Value).Reserved);
        Assert.Equal(0, bucketSession.TotalReserved(ruleId.Value));

        // Valid mixed cart reserves flashSku from bucket and regularSku from stock_items
        AtomicReserveResult succeeded = await updater.TryReserveAsync(
            buyerId,
            [
                new(flashSku, Quantity.CreatePositive(2).Value),
                new(regularSku, Quantity.CreatePositive(1).Value),
            ],
            ct);

        Assert.True(succeeded.Succeeded);
        Assert.Equal(2, succeeded.ReservedItems.Count);
        Assert.NotNull(succeeded.ReservedItems[0].FlashSaleBucketId);
        Assert.Null(succeeded.ReservedItems[1].FlashSaleBucketId);
        Assert.Single(stockSession.ReserveSkuExecutionOrder, regularSku.Value);
        Assert.Equal(2, bucketSession.TotalReserved(ruleId.Value));
    }

    [Fact]
    public async Task GetFlashSaleQueryHandler_ReturnsActiveRuleOrNotFound()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid skuId = Guid.CreateVersion7(BaseTime);
        FakeFlashSaleReadRepository readRepo = new();
        GetFlashSaleQueryHandler handler = new(readRepo, clock);
        CancellationToken ct = TestContext.Current.CancellationToken;

        Result<FlashSaleRuleDto> missing = await handler.HandleAsync(new GetFlashSaleQuery(skuId), ct);
        Assert.Equal(FlashSaleErrors.FlashSaleNotFound, missing.Error);

        FlashSaleRuleDto dto = new(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            skuId,
            MaxPerBuyer: 2,
            TotalAllocated: 32,
            BucketCount: 8,
            BaseTime,
            BaseTime.AddHours(1),
            IsActive: true,
            []);
        readRepo.ActiveBySku[skuId] = dto;

        Result<FlashSaleRuleDto> found = await handler.HandleAsync(new GetFlashSaleQuery(skuId), ct);
        Assert.True(found.IsSuccess);
        Assert.Equal(dto, found.Value);
    }

    private sealed class FakeFlashSaleRuleRepository : IFlashSaleRuleRepository
    {
        public List<FlashSaleRule> Items { get; } = [];

        public Task<FlashSaleRule?> GetByIdAsync(FlashSaleRuleId id, CancellationToken cancellationToken) =>
            Task.FromResult(Items.FirstOrDefault(r => r.Id == id));

        public Task<FlashSaleRule?> GetActiveForSkuAsync(
            SkuId skuId,
            DateTimeOffset utcNow,
            CancellationToken cancellationToken) =>
            Task.FromResult(Items.FirstOrDefault(r => r.SkuId == skuId && r.IsActiveAt(utcNow)));

        public Task<bool> HasOverlappingActiveRuleAsync(
            SkuId skuId,
            DateTimeOffset startsAt,
            DateTimeOffset endsAt,
            CancellationToken cancellationToken) =>
            Task.FromResult(Items.Any(r =>
                r.SkuId == skuId
                && r.IsActive
                && r.StartsAt < endsAt
                && r.EndsAt > startsAt));

        public void Add(FlashSaleRule rule) => Items.Add(rule);
    }

    private sealed class FakeFlashSaleReadRepository : IFlashSaleReadRepository
    {
        public Dictionary<Guid, FlashSaleRuleDto> ActiveBySku { get; } = [];

        public Task<FlashSaleRuleDto?> GetActiveBySkuIdAsync(
            Guid skuId,
            DateTimeOffset utcNow,
            CancellationToken cancellationToken) =>
            Task.FromResult(ActiveBySku.GetValueOrDefault(skuId));
    }

    private sealed class SpyBucketAllocatorSqlSession : IBucketAllocatorSqlSession
    {
        private sealed class SimulatedBucket
        {
            public required Guid BucketId { get; init; }

            public required Guid RuleId { get; init; }

            public required int BucketIndex { get; init; }

            public int Allocated { get; init; }

            public int Reserved { get; set; }

            public int Committed { get; set; }

            public int Available => Allocated - Reserved - Committed;
        }

        private readonly Dictionary<Guid, ActiveFlashSaleRuleSqlRow> _rulesBySku = [];
        private readonly List<SimulatedBucket> _buckets = [];
        private readonly Dictionary<(Guid RuleId, Guid BuyerId), int> _buyerUsages = [];

        public bool HasActiveTransaction { get; set; }

        public bool SimulateTransientSkipLockedMiss { get; set; }

        public List<string> OperationLog { get; } = [];

        public Task CreateSavepointAsync(string name, CancellationToken cancellationToken)
        {
            OperationLog.Add($"CreateSavepoint:{name}");
            return Task.CompletedTask;
        }

        public Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken)
        {
            OperationLog.Add($"RollbackToSavepoint:{name}");
            return Task.CompletedTask;
        }

        public Task ReleaseSavepointAsync(string name, CancellationToken cancellationToken)
        {
            OperationLog.Add($"ReleaseSavepoint:{name}");
            return Task.CompletedTask;
        }

        public void SeedRule(ActiveFlashSaleRuleSnapshot rule, int allocatedPerBucket)
        {
            _rulesBySku[rule.SkuId.Value] = new ActiveFlashSaleRuleSqlRow
            {
                RuleId = rule.RuleId.Value,
                StoreId = rule.StoreId,
                StockItemId = rule.StockItemId.Value,
                SkuId = rule.SkuId.Value,
                MaxPerBuyer = rule.MaxPerBuyer,
                BucketCount = rule.BucketCount,
            };

            for (int i = 0; i < rule.BucketCount; i++)
            {
                _buckets.Add(new SimulatedBucket
                {
                    BucketId = Guid.CreateVersion7(),
                    RuleId = rule.RuleId.Value,
                    BucketIndex = i,
                    Allocated = allocatedPerBucket,
                });
            }
        }

        public int TotalReserved(Guid ruleId) => _buckets.Where(b => b.RuleId == ruleId).Sum(static b => b.Reserved);

        public int GetBuyerUsage(Guid ruleId, Guid buyerId) => _buyerUsages.GetValueOrDefault((ruleId, buyerId));

        public Task<ActiveFlashSaleRuleSqlRow?> QueryActiveRuleAsync(
            string sql,
            Guid skuId,
            DateTimeOffset utcNow,
            CancellationToken cancellationToken) =>
            Task.FromResult(_rulesBySku.GetValueOrDefault(skuId));

        public Task<int?> ExecuteBuyerLimitUpsertAsync(
            string sql,
            Guid flashSaleRuleId,
            Guid buyerId,
            int quantity,
            int maxPerBuyer,
            DateTimeOffset updatedAt,
            CancellationToken cancellationToken)
        {
            int current = _buyerUsages.GetValueOrDefault((flashSaleRuleId, buyerId));
            if (current + quantity > maxPerBuyer)
            {
                return Task.FromResult<int?>(null);
            }

            int next = current + quantity;
            _buyerUsages[(flashSaleRuleId, buyerId)] = next;
            return Task.FromResult<int?>(next);
        }

        public Task<ReservedBucketSqlRow?> ExecuteReserveBucketAsync(
            string sql,
            Guid flashSaleRuleId,
            int startBucket,
            int bucketCount,
            int quantity,
            DateTimeOffset updatedAt,
            CancellationToken cancellationToken)
        {
            bool isSkipLocked = sql.Contains("SKIP LOCKED", StringComparison.Ordinal);
            OperationLog.Add(isSkipLocked ? "Reserve:SkipLocked" : "Reserve:Fallback");

            if (isSkipLocked && SimulateTransientSkipLockedMiss)
            {
                return Task.FromResult<ReservedBucketSqlRow?>(null);
            }

            SimulatedBucket? candidate = _buckets
                .Where(b => b.RuleId == flashSaleRuleId && b.Available >= quantity)
                .OrderBy(b => (b.BucketIndex - startBucket + bucketCount) % bucketCount)
                .FirstOrDefault();

            if (candidate is null)
            {
                return Task.FromResult<ReservedBucketSqlRow?>(null);
            }

            candidate.Reserved += quantity;
            return Task.FromResult<ReservedBucketSqlRow?>(new ReservedBucketSqlRow
            {
                BucketId = candidate.BucketId,
                BucketIndex = candidate.BucketIndex,
                Allocated = candidate.Allocated,
                Reserved = candidate.Reserved,
                Committed = candidate.Committed,
            });
        }

        public Task<int> QueryTotalAvailableAsync(
            string sql,
            Guid flashSaleRuleId,
            CancellationToken cancellationToken) =>
            Task.FromResult(_buckets.Where(b => b.RuleId == flashSaleRuleId).Sum(static b => b.Available));

        public Task<int> ExecuteCommitBucketAsync(
            string sql,
            Guid bucketId,
            int quantity,
            DateTimeOffset updatedAt,
            CancellationToken cancellationToken)
        {
            SimulatedBucket? bucket = _buckets.FirstOrDefault(b => b.BucketId == bucketId && b.Reserved >= quantity);
            if (bucket is null)
            {
                return Task.FromResult(0);
            }

            bucket.Reserved -= quantity;
            bucket.Committed += quantity;
            return Task.FromResult(1);
        }

        public Task<int> ExecuteReleaseBucketAsync(
            string sql,
            Guid bucketId,
            int quantity,
            DateTimeOffset updatedAt,
            CancellationToken cancellationToken)
        {
            SimulatedBucket? bucket = _buckets.FirstOrDefault(b => b.BucketId == bucketId && b.Reserved >= quantity);
            if (bucket is null)
            {
                return Task.FromResult(0);
            }

            bucket.Reserved -= quantity;
            return Task.FromResult(1);
        }

        public Task<int> ExecuteReleaseBuyerUsageAsync(
            string sql,
            Guid flashSaleRuleId,
            Guid buyerId,
            int quantity,
            DateTimeOffset updatedAt,
            CancellationToken cancellationToken)
        {
            if (!_buyerUsages.TryGetValue((flashSaleRuleId, buyerId), out int current))
            {
                return Task.FromResult(0);
            }

            _buyerUsages[(flashSaleRuleId, buyerId)] = Math.Max(0, current - quantity);
            return Task.FromResult(1);
        }
    }
}
