using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Application.Coupons.ListCoupons;

internal sealed record ListCouponsQuery(
    Guid? StoreId,
    bool ActiveOnly = true,
    int Limit = 50) : IQuery<IReadOnlyList<CouponDto>>;

internal sealed class ListCouponsQueryValidator : AbstractValidator<ListCouponsQuery>
{
    public ListCouponsQueryValidator()
    {
        RuleFor(x => x.Limit).InclusiveBetween(1, 200);
    }
}

internal sealed class ListCouponsQueryHandler(
    IPricingReadStore readStore) : IQueryHandler<ListCouponsQuery, IReadOnlyList<CouponDto>>
{
    public async Task<Result<IReadOnlyList<CouponDto>>> HandleAsync(
        ListCouponsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        IReadOnlyList<CouponDto> coupons = await readStore
            .ListCouponsAsync(request.StoreId, request.ActiveOnly, request.Limit, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(coupons);
    }
}
