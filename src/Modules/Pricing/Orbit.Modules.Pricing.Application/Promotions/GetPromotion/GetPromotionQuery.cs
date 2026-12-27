using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Promotions.GetPromotion;

internal sealed record GetPromotionQuery(
    Guid PromotionId,
    Guid ActorUserId = default,
    bool IsAdmin = false) : IQuery<PromotionDto>;

internal sealed class GetPromotionQueryValidator : AbstractValidator<GetPromotionQuery>
{
    public GetPromotionQueryValidator()
    {
        RuleFor(x => x.PromotionId).NotEmpty();
    }
}

internal sealed class GetPromotionQueryHandler(
    IPricingReadStore readStore,
    IVendorsApi vendorsApi) : IQueryHandler<GetPromotionQuery, PromotionDto>
{
    public async Task<Result<PromotionDto>> HandleAsync(
        GetPromotionQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        PromotionDto? promotion = await readStore
            .GetPromotionByIdAsync(request.PromotionId, cancellationToken)
            .ConfigureAwait(false);

        if (promotion is null)
        {
            return PromotionErrors.NotFound;
        }

        Result auth = await PromotionMapper
            .EnsureStoreAuthorizationAsync(vendorsApi, promotion.StoreId, request.ActorUserId, request.IsAdmin, cancellationToken)
            .ConfigureAwait(false);

        return auth.IsFailure ? auth.Error : Result.Success(promotion);
    }
}
