using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Coupons.SetCouponStatus;

internal sealed record SetCouponStatusCommand(
    Guid CouponId,
    Guid ActorUserId,
    bool IsAdmin,
    bool Activate) : ICommand<CouponDto>;

internal sealed class SetCouponStatusCommandValidator : AbstractValidator<SetCouponStatusCommand>
{
    public SetCouponStatusCommandValidator()
    {
        RuleFor(x => x.CouponId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
    }
}

internal sealed class SetCouponStatusCommandHandler(
    ICouponRepository couponRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider) : ICommandHandler<SetCouponStatusCommand, CouponDto>
{
    public async Task<Result<CouponDto>> HandleAsync(
        SetCouponStatusCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Coupon? coupon = await couponRepository
            .GetByIdAsync(CouponId.From(request.CouponId), cancellationToken)
            .ConfigureAwait(false);
        if (coupon is null)
        {
            return CouponErrors.NotFound;
        }

        Result auth = await CouponMapper
            .EnsureStoreAuthorizationAsync(vendorsApi, coupon.StoreId, request.ActorUserId, request.IsAdmin, cancellationToken)
            .ConfigureAwait(false);
        if (auth.IsFailure)
        {
            return auth.Error;
        }

        if (request.Activate)
        {
            coupon.Activate(timeProvider);
        }
        else
        {
            coupon.Deactivate(timeProvider);
        }

        return Result.Success(CouponMapper.ToDto(coupon));
    }
}
