using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Coupons.GetCoupon;

internal sealed record GetCouponQuery(
    Guid CouponId,
    Guid ActorUserId = default,
    bool IsAdmin = false) : IQuery<CouponDto>;

internal sealed class GetCouponQueryValidator : AbstractValidator<GetCouponQuery>
{
    public GetCouponQueryValidator()
    {
        RuleFor(x => x.CouponId).NotEmpty();
    }
}

internal sealed class GetCouponQueryHandler(
    IPricingReadStore readStore,
    IVendorsApi vendorsApi) : IQueryHandler<GetCouponQuery, CouponDto>
{
    public async Task<Result<CouponDto>> HandleAsync(
        GetCouponQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        CouponDto? coupon = await readStore
            .GetCouponByIdAsync(request.CouponId, cancellationToken)
            .ConfigureAwait(false);

        if (coupon is null)
        {
            return CouponErrors.NotFound;
        }

        Result auth = await CouponMapper
            .EnsureStoreAuthorizationAsync(vendorsApi, coupon.StoreId, request.ActorUserId, request.IsAdmin, cancellationToken)
            .ConfigureAwait(false);

        return auth.IsFailure ? auth.Error : Result.Success(coupon);
    }
}
