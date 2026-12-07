using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Application.Promotions.GetPromotion;

internal sealed record GetPromotionQuery(Guid PromotionId) : IQuery<PromotionDto>;

internal sealed class GetPromotionQueryValidator : AbstractValidator<GetPromotionQuery>
{
    public GetPromotionQueryValidator()
    {
        RuleFor(x => x.PromotionId).NotEmpty();
    }
}

internal sealed class GetPromotionQueryHandler(
    IPricingReadStore readStore) : IQueryHandler<GetPromotionQuery, PromotionDto>
{
    public async Task<Result<PromotionDto>> HandleAsync(
        GetPromotionQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        PromotionDto? promotion = await readStore
            .GetPromotionByIdAsync(request.PromotionId, cancellationToken)
            .ConfigureAwait(false);

        return promotion is null ? PromotionErrors.NotFound : Result.Success(promotion);
    }
}
