using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Pricing.Contracts;

namespace Orbit.Modules.Ordering.Application.Carts.MergeCart;

internal sealed record MergeCartCommand(
    Guid BuyerId,
    string? GuestToken) : ICommand<CartResponse>;

internal sealed class MergeCartCommandValidator : AbstractValidator<MergeCartCommand>
{
    public MergeCartCommandValidator()
    {
        RuleFor(x => x.BuyerId).NotEmpty();
        RuleFor(x => x.GuestToken)
            .MaximumLength(CartOwnerRules.MaxGuestTokenLength)
            .When(x => !string.IsNullOrWhiteSpace(x.GuestToken));
    }
}

internal sealed class MergeCartCommandHandler(
    ICartRepository cartRepository,
    IPricingApi pricingApi,
    TimeProvider timeProvider,
    ILogger<MergeCartCommandHandler> logger)
    : ICommandHandler<MergeCartCommand, CartResponse>
{
    public async Task<Result<CartResponse>> HandleAsync(
        MergeCartCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CartTelemetry.ActivitySource.StartActivity("ordering.cart.merge");

        Cart? buyerCart = await cartRepository
            .GetActiveByBuyerIdAsync(request.BuyerId, cancellationToken)
            .ConfigureAwait(false);

        Cart? guestCart = string.IsNullOrWhiteSpace(request.GuestToken)
            ? null
            : await cartRepository
                .GetActiveByGuestTokenAsync(request.GuestToken.Trim(), cancellationToken)
                .ConfigureAwait(false);

        if (guestCart is not null)
        {
            if (buyerCart is null)
            {
                Result<Cart> createdBuyer = Cart.CreateForBuyer(request.BuyerId, timeProvider);
                if (createdBuyer.IsFailure)
                {
                    return Result.Failure<CartResponse>(createdBuyer.Error);
                }

                buyerCart = createdBuyer.Value;
                await cartRepository.AddAsync(buyerCart, cancellationToken).ConfigureAwait(false);
            }

            Result merged = buyerCart.MergeFrom(guestCart, timeProvider);
            if (merged.IsFailure)
            {
                return Result.Failure<CartResponse>(merged.Error);
            }

            activity?.SetTag("orbit.ordering.merged_items", buyerCart.Items.Count);
            CartTelemetry.CartsMerged.Add(1);
            CartTelemetry.CartMerged(logger, guestCart.Id.Value, buyerCart.Id.Value, buyerCart.Items.Count);
        }

        if (buyerCart is null)
        {
            return Result.Success(CartPriceRefresher.CreateEmpty(isGuest: false, timeProvider));
        }

        CartResponse response = await CartPriceRefresher
            .BuildPricedResponseAsync(buyerCart, pricingApi, timeProvider, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(response);
    }
}
