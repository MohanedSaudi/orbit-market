using Orbit.Modules.Ordering.Application.Carts.ExpireCarts;
using Orbit.Modules.Ordering.Application.Carts.GetCart;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Application.Tests;

internal sealed class FakeTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private DateTimeOffset _utcNow = initialUtcNow.ToUniversalTime();

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
}

internal sealed class FakeCartRepository : ICartRepository
{
    public List<Cart> Carts { get; } = [];

    public Task<Cart?> GetByIdAsync(CartId cartId, CancellationToken cancellationToken) =>
        Task.FromResult(Carts.FirstOrDefault(c => c.Id == cartId));

    public Task<Cart?> GetActiveByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken) =>
        Task.FromResult(Carts.FirstOrDefault(c => c.BuyerId == buyerId && c.Status == CartStatus.Active));

    public Task<Cart?> GetActiveByGuestTokenAsync(string guestToken, CancellationToken cancellationToken) =>
        Task.FromResult(Carts.FirstOrDefault(c =>
            string.Equals(c.GuestToken, guestToken, StringComparison.Ordinal) &&
            c.Status == CartStatus.Active));

    public Task AddAsync(Cart cart, CancellationToken cancellationToken)
    {
        Carts.Add(cart);
        return Task.CompletedTask;
    }
}

internal sealed class FakeCartReadRepository(FakeCartRepository writeRepo) : ICartReadRepository
{
    public Task<CartDto?> GetActiveByBuyerIdAsync(
        Guid buyerId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        Cart? cart = writeRepo.Carts.FirstOrDefault(c =>
            c.BuyerId == buyerId &&
            c.Status == CartStatus.Active &&
            c.ExpiresAt > nowUtc);
        return Task.FromResult(cart is null ? null : ToDto(cart));
    }

    public Task<CartDto?> GetActiveByGuestTokenAsync(
        string guestToken,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        Cart? cart = writeRepo.Carts.FirstOrDefault(c =>
            string.Equals(c.GuestToken, guestToken, StringComparison.Ordinal) &&
            c.Status == CartStatus.Active &&
            c.ExpiresAt > nowUtc);
        return Task.FromResult(cart is null ? null : ToDto(cart));
    }

    private static CartDto ToDto(Cart cart) =>
        new(
            cart.Id.Value,
            cart.BuyerId,
            cart.GuestToken,
            cart.Status.ToString(),
            cart.ExpiresAt,
            [.. cart.Items.Select(i => new CartItemDto(i.Id.Value, i.SkuId, i.StoreId, i.Quantity.Value))]);
}

internal sealed class FakeExpiredCartBatchClaimer(FakeCartRepository writeRepo) : IExpiredCartBatchClaimer
{
    public Task<IReadOnlyList<Cart>> ClaimExpiredBatchAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Cart> expired =
        [
            .. writeRepo.Carts
                .Where(c => c.Status == CartStatus.Active && c.ExpiresAt <= asOfUtc)
                .OrderBy(c => c.ExpiresAt)
                .Take(batchSize),
        ];

        return Task.FromResult(expired);
    }
}

internal sealed class FakePricingApi : IPricingApi
{
    public Dictionary<Guid, SkuPriceDto> PricesBySku { get; } = [];

    public int GetSkuPricesCallCount { get; private set; }

    public void SetPrice(
        Guid skuId,
        Guid storeId,
        long unitPriceMinorUnits,
        string currencyCode = "EGP",
        decimal taxRate = 0.14m,
        string? skuCode = null,
        DateTimeOffset? updatedAt = null)
    {
        PricesBySku[skuId] = new SkuPriceDto(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            storeId,
            skuId,
            skuCode ?? $"SKU-{skuId:N}"[..12],
            unitPriceMinorUnits,
            currencyCode,
            taxRate,
            IsPriced: true,
            updatedAt ?? DateTimeOffset.UnixEpoch);
    }

    public Task<PriceCartResultDto> PriceCartAsync(PriceCartRequestDto request, CancellationToken cancellationToken) =>
        Task.FromResult(new PriceCartResultDto(false, null, "NotUsed", "Not configured in fake.", null));

    public Task<SkuPriceDto?> GetSkuPriceAsync(Guid skuId, CancellationToken cancellationToken) =>
        Task.FromResult(PricesBySku.GetValueOrDefault(skuId));

    public Task<IReadOnlyList<SkuPriceDto>> GetSkuPricesAsync(
        IReadOnlyCollection<Guid> skuIds,
        CancellationToken cancellationToken)
    {
        GetSkuPricesCallCount++;
        IReadOnlyList<SkuPriceDto> list =
        [
            .. skuIds
                .Distinct()
                .Where(PricesBySku.ContainsKey)
                .Select(id => PricesBySku[id]),
        ];
        return Task.FromResult(list);
    }
}
