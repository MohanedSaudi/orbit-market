using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Application.Carts;

internal sealed record CartItemResponse(
    Guid CartItemId,
    Guid SkuId,
    Guid StoreId,
    string? SkuCode,
    int Quantity,
    long? UnitPriceMinorUnits,
    long? LineTotalMinorUnits,
    decimal? TaxRate,
    string? CurrencyCode,
    bool IsPriceAvailable);

internal sealed record CartResponse(
    Guid? CartId,
    bool IsGuest,
    string Status,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset PricedAt,
    string? CurrencyCode,
    long SubtotalMinorUnits,
    IReadOnlyList<CartItemResponse> Items);

internal static class CartOwnerRules
{
    public const int MaxGuestTokenLength = 128;

    public static bool HasValidExclusiveOwner(Guid? buyerId, string? guestToken)
    {
        bool hasBuyer = buyerId.HasValue && buyerId.Value != Guid.Empty;
        bool hasGuest = !string.IsNullOrWhiteSpace(guestToken);
        if (hasBuyer == hasGuest)
        {
            return false;
        }

        return !hasGuest || guestToken!.Trim().Length <= MaxGuestTokenLength;
    }
}

internal static class CartPriceRefresher
{
    public static CartResponse CreateEmpty(bool isGuest, TimeProvider timeProvider) =>
        new(
            CartId: null,
            IsGuest: isGuest,
            Status: "Empty",
            ExpiresAt: null,
            PricedAt: timeProvider.GetUtcNow(),
            CurrencyCode: null,
            SubtotalMinorUnits: 0,
            Items: []);

    public static Task<CartResponse> BuildPricedResponseAsync(
        Cart cart,
        IPricingApi pricingApi,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var dto = new CartDto(
            cart.Id.Value,
            cart.BuyerId,
            cart.GuestToken,
            cart.Status.ToString(),
            cart.ExpiresAt,
            [.. cart.Items.Select(i => new CartItemDto(i.Id.Value, i.SkuId, i.StoreId, i.Quantity.Value))]);

        return BuildPricedResponseAsync(dto, pricingApi, timeProvider, cancellationToken);
    }

    public static async Task<CartResponse> BuildPricedResponseAsync(
        CartDto cart,
        IPricingApi pricingApi,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        DateTimeOffset pricedAt = timeProvider.GetUtcNow();
        if (cart.Items.Count == 0)
        {
            return new CartResponse(
                cart.CartId,
                cart.BuyerId is null,
                cart.Status,
                cart.ExpiresAt,
                pricedAt,
                CurrencyCode: null,
                SubtotalMinorUnits: 0,
                Items: []);
        }

        Guid[] skuIds = [.. cart.Items.Select(static i => i.SkuId).Distinct()];
        IReadOnlyList<SkuPriceDto> prices = await pricingApi
            .GetSkuPricesAsync(skuIds, cancellationToken)
            .ConfigureAwait(false);

        Dictionary<Guid, SkuPriceDto> bySku = [];
        foreach (SkuPriceDto price in prices)
        {
            bySku[price.SkuId] = price;
        }

        List<CartItemResponse> items = new(cart.Items.Count);
        long subtotal = 0;
        string? currencyCode = null;

        foreach (CartItemDto item in cart.Items)
        {
            if (bySku.TryGetValue(item.SkuId, out SkuPriceDto? price) && price.IsPriced)
            {
                long lineTotal = checked(price.UnitPriceMinorUnits * item.Quantity);
                subtotal = checked(subtotal + lineTotal);
                currencyCode ??= price.CurrencyCode;

                items.Add(new CartItemResponse(
                    item.CartItemId,
                    item.SkuId,
                    item.StoreId,
                    price.SkuCode,
                    item.Quantity,
                    price.UnitPriceMinorUnits,
                    lineTotal,
                    price.TaxRate,
                    price.CurrencyCode,
                    IsPriceAvailable: true));
            }
            else
            {
                items.Add(new CartItemResponse(
                    item.CartItemId,
                    item.SkuId,
                    item.StoreId,
                    SkuCode: null,
                    item.Quantity,
                    UnitPriceMinorUnits: null,
                    LineTotalMinorUnits: null,
                    TaxRate: null,
                    CurrencyCode: null,
                    IsPriceAvailable: false));
            }
        }

        return new CartResponse(
            cart.CartId,
            cart.BuyerId is null,
            cart.Status,
            cart.ExpiresAt,
            pricedAt,
            currencyCode,
            subtotal,
            items);
    }
}
