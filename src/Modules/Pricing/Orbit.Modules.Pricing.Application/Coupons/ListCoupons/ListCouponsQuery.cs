using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Coupons.ListCoupons;

internal sealed record ListCouponsQuery(
    Guid? StoreId,
    bool ActiveOnly = true,
    int Limit = 50,
    Guid ActorUserId = default,
    bool IsAdmin = false) : IQuery<IReadOnlyList<CouponDto>>;

internal sealed class ListCouponsQueryValidator : AbstractValidator<ListCouponsQuery>
{
    public ListCouponsQueryValidator()
    {
        RuleFor(x => x.Limit).InclusiveBetween(1, 200);
    }
}

internal sealed class ListCouponsQueryHandler(
    IPricingReadStore readStore,
    IVendorsApi vendorsApi) : IQueryHandler<ListCouponsQuery, IReadOnlyList<CouponDto>>
{
    public async Task<Result<IReadOnlyList<CouponDto>>> HandleAsync(
        ListCouponsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!request.ActiveOnly && !request.IsAdmin)
        {
            if (!request.StoreId.HasValue || request.StoreId.Value == Guid.Empty)
            {
                return CouponErrors.UnauthorizedStoreAction;
            }

            Result auth = await CouponMapper
                .EnsureStoreAuthorizationAsync(vendorsApi, request.StoreId.Value, request.ActorUserId, isAdmin: false, cancellationToken)
                .ConfigureAwait(false);
            if (auth.IsFailure)
            {
                return auth.Error;
            }
        }

        IReadOnlyList<CouponDto> coupons = await readStore
            .ListCouponsAsync(request.StoreId, request.ActiveOnly, request.Limit, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(coupons);
    }
}
