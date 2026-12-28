using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Testing;
using Orbit.Modules.Payments.Application.IntegrationEventHandlers;
using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Payments.Application.Tests;

public sealed class OnVendorSuspendedHandlerTests
{
    [Fact]
    public async Task HandleAsync_CreatesHoldIgnoresStaleAndRejectsEmptyStoreId()
    {
        DateTimeOffset t0 = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        FakeTimeProvider clock = new(t0);
        InMemoryHoldRepo repo = new();
        OnVendorSuspendedHandler handler = new(repo, clock, NullLogger<OnVendorSuspendedHandler>.Instance);
        (Guid storeId, CancellationToken ct) = (Guid.CreateVersion7(), TestContext.Current.CancellationToken);
        await handler.HandleAsync(Ctx(storeId, "Fraud review", 3, t0), ct);
        VendorPayoutHold held = Assert.IsType<VendorPayoutHold>(await repo.GetByVendorIdAsync(storeId, ct));
        Assert.Equal((true, "Fraud review", t0), (held.IsHeld, held.Reason, held.HeldAt));
        clock.Advance(TimeSpan.FromMinutes(5));
        await handler.HandleAsync(Ctx(storeId, "Stale", 2, clock.GetUtcNow()), ct);
        Assert.Equal("Fraud review", held.Reason);
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() => handler.HandleAsync(Ctx(Guid.Empty, "Bad", 1, clock.GetUtcNow()), ct));
    }

    private static ConsumeContext<VendorSuspendedIntegrationEvent> Ctx(Guid storeId, string reason, long ver, DateTimeOffset at) =>
        new(new(Guid.CreateVersion7(), at, storeId, reason), Guid.CreateVersion7(), VendorEventTypes.VendorSuspended, 1, at, storeId.ToString("D"), ver, null, null, null, 1, 0);

    private sealed class InMemoryHoldRepo : IVendorPayoutHoldRepository
    {
        private readonly Dictionary<Guid, VendorPayoutHold> _holds = [];
        public Task<VendorPayoutHold?> GetByVendorIdAsync(Guid vendorId, CancellationToken ct) => Task.FromResult(_holds.GetValueOrDefault(vendorId));
        public Task<IReadOnlyDictionary<Guid, VendorPayoutHold>> GetByVendorIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) => Task.FromResult<IReadOnlyDictionary<Guid, VendorPayoutHold>>(_holds.Where(kv => ids.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value));
        public Task<bool> IsPayoutHeldAsync(Guid vendorId, CancellationToken ct) => Task.FromResult(_holds.TryGetValue(vendorId, out VendorPayoutHold? h) && h.IsHeld);
        public Task AddAsync(VendorPayoutHold hold, CancellationToken ct) { _holds[hold.VendorId] = hold; return Task.CompletedTask; }
    }
}
