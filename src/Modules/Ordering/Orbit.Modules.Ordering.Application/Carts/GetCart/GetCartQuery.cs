using System.Diagnostics;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Pricing.Contracts;

namespace Orbit.Modules.Ordering.Application.Carts.GetCart;

internal interface ICartReadRepository
{
    Task<CartDto?> GetActiveByBuyerIdAsync(
        Guid buyerId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    Task<CartDto?> GetActiveByGuestTokenAsync(
        string guestToken,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);
}

internal sealed record GetCartQuery(
    Guid? BuyerId,
    string? GuestToken) : IQuery<CartResponse>;

internal sealed class GetCartQueryHandler(
    ICartReadRepository cartReadRepository,
    IPricingApi pricingApi,
    TimeProvider timeProvider)
    : IQueryHandler<GetCartQuery, CartResponse>
{
    public async Task<Result<CartResponse>> HandleAsync(
        GetCartQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CartTelemetry.ActivitySource.StartActivity("ordering.cart.get");
        bool isGuest = !request.BuyerId.HasValue || request.BuyerId.Value == Guid.Empty;
        activity?.SetTag("orbit.ordering.is_guest", isGuest);

        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        CartDto? cart = null;

        if (!isGuest)
        {
            cart = await cartReadRepository
                .GetActiveByBuyerIdAsync(request.BuyerId!.Value, nowUtc, cancellationToken)
                .ConfigureAwait(false);
        }
        else if (!string.IsNullOrWhiteSpace(request.GuestToken))
        {
            cart = await cartReadRepository
                .GetActiveByGuestTokenAsync(request.GuestToken.Trim(), nowUtc, cancellationToken)
                .ConfigureAwait(false);
        }

        if (cart is null)
        {
            return Result.Success(CartPriceRefresher.CreateEmpty(isGuest, timeProvider));
        }

        CartResponse response = await CartPriceRefresher
            .BuildPricedResponseAsync(cart, pricingApi, timeProvider, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(response);
    }
}
