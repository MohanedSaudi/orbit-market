using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Pricing.Contracts;

namespace Orbit.Modules.Ordering.Application.Carts.ChangeCartItemQuantity;

internal sealed record ChangeCartItemQuantityCommand(
    Guid? BuyerId,
    string? GuestToken,
    Guid SkuId,
    int Quantity) : ICommand<CartResponse>;

internal sealed class ChangeCartItemQuantityCommandValidator : AbstractValidator<ChangeCartItemQuantityCommand>
{
    public ChangeCartItemQuantityCommandValidator()
    {
        RuleFor(x => x)
            .Must(x => CartOwnerRules.HasValidExclusiveOwner(x.BuyerId, x.GuestToken))
            .WithMessage("Exactly one valid buyer ID or guest token must be provided.");

        RuleFor(x => x.SkuId).NotEmpty();
        RuleFor(x => x.Quantity).InclusiveBetween(0, Cart.MaxQuantityPerLine);
    }
}

internal sealed class ChangeCartItemQuantityCommandHandler(
    ICartRepository cartRepository,
    IPricingApi pricingApi,
    TimeProvider timeProvider,
    ILogger<ChangeCartItemQuantityCommandHandler> logger)
    : ICommandHandler<ChangeCartItemQuantityCommand, CartResponse>
{
    public async Task<Result<CartResponse>> HandleAsync(
        ChangeCartItemQuantityCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CartTelemetry.ActivitySource.StartActivity("ordering.cart.change_quantity");
        activity?.SetTag("orbit.ordering.is_guest", request.BuyerId is null);

        Cart? cart = request.BuyerId.HasValue
            ? await cartRepository.GetActiveByBuyerIdAsync(request.BuyerId.Value, cancellationToken).ConfigureAwait(false)
            : await cartRepository.GetActiveByGuestTokenAsync(request.GuestToken!.Trim(), cancellationToken).ConfigureAwait(false);

        if (cart is null)
        {
            return Result.Failure<CartResponse>(CartErrors.ItemNotFound);
        }

        Result<Quantity> qtyResult = Quantity.Create(request.Quantity);
        if (qtyResult.IsFailure)
        {
            return Result.Failure<CartResponse>(qtyResult.Error);
        }

        Result changed = cart.ChangeItemQuantity(request.SkuId, qtyResult.Value, timeProvider);
        if (changed.IsFailure)
        {
            return Result.Failure<CartResponse>(changed.Error);
        }

        _ = logger;
        CartResponse response = await CartPriceRefresher
            .BuildPricedResponseAsync(cart, pricingApi, timeProvider, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(response);
    }
}
