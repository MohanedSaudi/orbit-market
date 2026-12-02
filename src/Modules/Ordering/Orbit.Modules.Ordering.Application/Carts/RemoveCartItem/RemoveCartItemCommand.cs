using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Pricing.Contracts;

namespace Orbit.Modules.Ordering.Application.Carts.RemoveCartItem;

internal sealed record RemoveCartItemCommand(
    Guid? BuyerId,
    string? GuestToken,
    Guid SkuId) : ICommand<CartResponse>;

internal sealed class RemoveCartItemCommandValidator : AbstractValidator<RemoveCartItemCommand>
{
    public RemoveCartItemCommandValidator()
    {
        RuleFor(x => x)
            .Must(x => CartOwnerRules.HasValidExclusiveOwner(x.BuyerId, x.GuestToken))
            .WithMessage("Exactly one valid buyer ID or guest token must be provided.");

        RuleFor(x => x.SkuId).NotEmpty();
    }
}

internal sealed class RemoveCartItemCommandHandler(
    ICartRepository cartRepository,
    IPricingApi pricingApi,
    TimeProvider timeProvider,
    ILogger<RemoveCartItemCommandHandler> logger)
    : ICommandHandler<RemoveCartItemCommand, CartResponse>
{
    public async Task<Result<CartResponse>> HandleAsync(
        RemoveCartItemCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CartTelemetry.ActivitySource.StartActivity("ordering.cart.remove_item");
        activity?.SetTag("orbit.ordering.is_guest", request.BuyerId is null);

        Cart? cart = request.BuyerId.HasValue
            ? await cartRepository.GetActiveByBuyerIdAsync(request.BuyerId.Value, cancellationToken).ConfigureAwait(false)
            : await cartRepository.GetActiveByGuestTokenAsync(request.GuestToken!.Trim(), cancellationToken).ConfigureAwait(false);

        if (cart is null)
        {
            return Result.Failure<CartResponse>(CartErrors.ItemNotFound);
        }

        Result removed = cart.RemoveItem(request.SkuId, timeProvider);
        if (removed.IsFailure)
        {
            return Result.Failure<CartResponse>(removed.Error);
        }

        _ = logger;
        CartResponse response = await CartPriceRefresher
            .BuildPricedResponseAsync(cart, pricingApi, timeProvider, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(response);
    }
}
