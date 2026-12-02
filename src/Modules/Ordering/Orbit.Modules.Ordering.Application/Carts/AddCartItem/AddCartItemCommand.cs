using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Pricing.Contracts;

namespace Orbit.Modules.Ordering.Application.Carts.AddCartItem;

internal sealed record AddCartItemCommand(
    Guid? BuyerId,
    string? GuestToken,
    Guid SkuId,
    Guid StoreId,
    int Quantity) : ICommand<CartResponse>;

internal sealed class AddCartItemCommandValidator : AbstractValidator<AddCartItemCommand>
{
    public AddCartItemCommandValidator()
    {
        RuleFor(x => x)
            .Must(x => CartOwnerRules.HasValidExclusiveOwner(x.BuyerId, x.GuestToken))
            .WithMessage("Exactly one valid buyer ID or guest token must be provided.");

        RuleFor(x => x.SkuId).NotEmpty();
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.Quantity).InclusiveBetween(1, Cart.MaxQuantityPerLine);
    }
}

internal sealed class AddCartItemCommandHandler(
    ICartRepository cartRepository,
    IPricingApi pricingApi,
    TimeProvider timeProvider,
    ILogger<AddCartItemCommandHandler> logger)
    : ICommandHandler<AddCartItemCommand, CartResponse>
{
    public async Task<Result<CartResponse>> HandleAsync(
        AddCartItemCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CartTelemetry.ActivitySource.StartActivity("ordering.cart.add_item");
        activity?.SetTag("orbit.ordering.is_guest", request.BuyerId is null);

        Result<Quantity> qtyResult = Quantity.CreatePositive(request.Quantity);
        if (qtyResult.IsFailure)
        {
            return Result.Failure<CartResponse>(CartErrors.QuantityMustBePositive);
        }

        Cart? cart = request.BuyerId.HasValue
            ? await cartRepository.GetActiveByBuyerIdAsync(request.BuyerId.Value, cancellationToken).ConfigureAwait(false)
            : await cartRepository.GetActiveByGuestTokenAsync(request.GuestToken!.Trim(), cancellationToken).ConfigureAwait(false);

        if (cart is null)
        {
            Result<Cart> created = request.BuyerId.HasValue
                ? Cart.CreateForBuyer(request.BuyerId.Value, timeProvider)
                : Cart.CreateForGuest(request.GuestToken!, timeProvider);

            if (created.IsFailure)
            {
                return Result.Failure<CartResponse>(created.Error);
            }

            cart = created.Value;
            await cartRepository.AddAsync(cart, cancellationToken).ConfigureAwait(false);
        }

        Result addResult = cart.AddItem(request.SkuId, request.StoreId, qtyResult.Value, timeProvider);
        if (addResult.IsFailure)
        {
            return Result.Failure<CartResponse>(addResult.Error);
        }

        CartTelemetry.CartItemsAdded.Add(1, new KeyValuePair<string, object?>("is_guest", cart.IsGuest));
        CartTelemetry.CartItemAdded(logger, cart.Id.Value, request.SkuId, request.Quantity, cart.IsGuest);

        CartResponse response = await CartPriceRefresher
            .BuildPricedResponseAsync(cart, pricingApi, timeProvider, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(response);
    }
}
