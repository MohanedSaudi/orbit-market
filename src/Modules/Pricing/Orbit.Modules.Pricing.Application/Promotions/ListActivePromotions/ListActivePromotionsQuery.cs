using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Application.Promotions.ListActivePromotions;

internal sealed record ListActivePromotionsQuery(
    Guid? StoreId,
    bool ActiveOnly = true,
    int Limit = 50) : IQuery<IReadOnlyList<PromotionDto>>;

internal sealed class ListActivePromotionsQueryValidator : AbstractValidator<ListActivePromotionsQuery>
{
    public ListActivePromotionsQueryValidator()
    {
        RuleFor(x => x.Limit).InclusiveBetween(1, 200);
    }
}

internal sealed class ListActivePromotionsQueryHandler(
    IPricingReadStore readStore,
    TimeProvider timeProvider) : IQueryHandler<ListActivePromotionsQuery, IReadOnlyList<PromotionDto>>
{
    public async Task<Result<IReadOnlyList<PromotionDto>>> HandleAsync(
        ListActivePromotionsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        IReadOnlyList<PromotionDto> items = await readStore
            .ListPromotionsAsync(
                request.StoreId,
                request.ActiveOnly,
                timeProvider.GetUtcNow(),
                request.Limit,
                cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(items);
    }
}
