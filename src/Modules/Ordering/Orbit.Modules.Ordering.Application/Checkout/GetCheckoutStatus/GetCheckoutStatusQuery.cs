using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Domain.Checkout;

namespace Orbit.Modules.Ordering.Application.Checkout.GetCheckoutStatus;

internal sealed record GetCheckoutStatusQuery(Guid BuyerId, Guid OrderGroupId) : IQuery<CheckoutStatusDto>;

internal sealed class GetCheckoutStatusQueryValidator : AbstractValidator<GetCheckoutStatusQuery>
{
    public GetCheckoutStatusQueryValidator()
    {
        RuleFor(x => x.BuyerId).NotEmpty();
        RuleFor(x => x.OrderGroupId).NotEmpty();
    }
}

internal sealed class GetCheckoutStatusQueryHandler(IOrderGroupRepository orderGroupRepository)
    : IQueryHandler<GetCheckoutStatusQuery, CheckoutStatusDto>
{
    public async Task<Result<CheckoutStatusDto>> HandleAsync(
        GetCheckoutStatusQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        OrderGroup? orderGroup = await orderGroupRepository
            .GetByIdAsync(OrderGroupId.From(request.OrderGroupId), cancellationToken)
            .ConfigureAwait(false);

        if (orderGroup is null || orderGroup.BuyerId != request.BuyerId)
        {
            return Result.Failure<CheckoutStatusDto>(CheckoutErrors.OrderGroupNotFound);
        }

        return Result.Success(new CheckoutStatusDto(
            orderGroup.Id.Value,
            orderGroup.BuyerId,
            orderGroup.Step.ToString(),
            orderGroup.GrandTotal.MinorUnits,
            orderGroup.Currency.Code,
            orderGroup.PaymentIntentId,
            orderGroup.ExpiresAt,
            [.. orderGroup.SubOrderIds.Select(id => id.Value)],
            orderGroup.FailureReason));
    }
}
