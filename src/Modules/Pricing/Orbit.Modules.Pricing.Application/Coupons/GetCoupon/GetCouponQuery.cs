using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Coupons;

namespace Orbit.Modules.Pricing.Application.Coupons.GetCoupon;

internal sealed record GetCouponQuery(Guid CouponId) : IQuery<CouponDto>;

internal sealed class GetCouponQueryValidator : AbstractValidator<GetCouponQuery>
{
    public GetCouponQueryValidator()
    {
        RuleFor(x => x.CouponId).NotEmpty();
    }
}

internal sealed class GetCouponQueryHandler(
    IPricingReadStore readStore) : IQueryHandler<GetCouponQuery, CouponDto>
{
    public async Task<Result<CouponDto>> HandleAsync(
        GetCouponQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        CouponDto? coupon = await readStore
            .GetCouponByIdAsync(request.CouponId, cancellationToken)
            .ConfigureAwait(false);

        return coupon is null ? CouponErrors.NotFound : Result.Success(coupon);
    }
}
