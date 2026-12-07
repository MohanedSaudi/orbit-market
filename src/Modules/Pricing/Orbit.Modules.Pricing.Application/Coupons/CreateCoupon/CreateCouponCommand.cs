using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Engine;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Coupons.CreateCoupon;

internal sealed record CreateCouponCommand(
    Guid StoreId,
    Guid ActorUserId,
    bool IsAdmin,
    string Code,
    string DiscountKind,
    decimal Percentage,
    long? FixedAmountMinorUnits,
    long? MaxDiscountMinorUnits,
    long? MinimumBasketMinorUnits,
    string CurrencyCode,
    int? GlobalCap,
    int PerUserLimit,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool IsStackable = true,
    bool AllowFlashSaleItems = false) : ICommand<CouponDto>;

internal sealed class CreateCouponCommandValidator : AbstractValidator<CreateCouponCommand>
{
    public CreateCouponCommandValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.Code).NotEmpty().MaximumLength(Coupon.MaxCodeLength);
        RuleFor(x => x.DiscountKind).NotEmpty();
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.PerUserLimit).GreaterThan(0);
        RuleFor(x => x.EndsAt).GreaterThan(x => x.StartsAt);
    }
}

internal sealed class CreateCouponCommandHandler(
    ICouponRepository couponRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider,
    ILogger<CreateCouponCommandHandler> logger) : ICommandHandler<CreateCouponCommand, CouponDto>
{
    public async Task<Result<CouponDto>> HandleAsync(
        CreateCouponCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result auth = await CouponMapper
            .EnsureStoreAuthorizationAsync(vendorsApi, request.StoreId, request.ActorUserId, request.IsAdmin, cancellationToken)
            .ConfigureAwait(false);
        if (auth.IsFailure)
        {
            return auth.Error;
        }

        if (!Enum.TryParse(request.DiscountKind, ignoreCase: true, out CouponDiscountKind kind)
            || !Enum.IsDefined(kind))
        {
            return CouponErrors.InvalidCoupon;
        }

        string normalizedCode = request.Code.Trim().ToUpperInvariant();
        Coupon? existing = await couponRepository
            .GetByCodeAsync(request.StoreId, normalizedCode, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return CouponErrors.DuplicateCode;
        }

        var limitsResult = CouponMapper.ParseLimits(
            request.FixedAmountMinorUnits,
            request.MaxDiscountMinorUnits,
            request.MinimumBasketMinorUnits,
            request.CurrencyCode,
            request.GlobalCap,
            request.PerUserLimit,
            request.StartsAt,
            request.EndsAt);
        if (limitsResult.IsFailure)
        {
            return limitsResult.Error;
        }

        var (fixedAmount, maxDiscount, minBasket, cap, window) = limitsResult.Value;

        Result<Coupon> created = kind == CouponDiscountKind.Percentage
            ? Coupon.CreatePercentage(
                request.StoreId,
                request.Code,
                request.Percentage,
                maxDiscount,
                minBasket,
                cap,
                window,
                timeProvider,
                request.IsStackable,
                request.AllowFlashSaleItems)
            : fixedAmount is null
                ? CouponErrors.InvalidCoupon
                : Coupon.CreateFixedAmount(
                    request.StoreId,
                    request.Code,
                    fixedAmount,
                    minBasket,
                    cap,
                    window,
                    timeProvider,
                    request.IsStackable,
                    request.AllowFlashSaleItems);

        if (created.IsFailure)
        {
            return created.Error;
        }

        couponRepository.Add(created.Value);
        PricingTelemetry.CouponCreated(logger, created.Value.Id.Value, created.Value.Code, request.StoreId);

        return Result.Success(CouponMapper.ToDto(created.Value));
    }
}
