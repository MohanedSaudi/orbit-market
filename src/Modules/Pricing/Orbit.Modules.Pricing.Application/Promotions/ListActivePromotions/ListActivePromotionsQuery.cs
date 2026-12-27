using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Promotions.ListActivePromotions;

internal sealed record ListActivePromotionsQuery(
    Guid? StoreId,
    bool ActiveOnly = true,
    int Limit = 50,
    Guid ActorUserId = default,
    bool IsAdmin = false) : IQuery<IReadOnlyList<PromotionDto>>;

internal sealed class ListActivePromotionsQueryValidator : AbstractValidator<ListActivePromotionsQuery>
{
    public ListActivePromotionsQueryValidator()
    {
        RuleFor(x => x.Limit).InclusiveBetween(1, 200);
    }
}

internal sealed class ListActivePromotionsQueryHandler(
    IPricingReadStore readStore,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider) : IQueryHandler<ListActivePromotionsQuery, IReadOnlyList<PromotionDto>>
{
    public async Task<Result<IReadOnlyList<PromotionDto>>> HandleAsync(
        ListActivePromotionsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!request.ActiveOnly && !request.IsAdmin)
        {
            if (!request.StoreId.HasValue || request.StoreId.Value == Guid.Empty)
            {
                return PromotionErrors.UnauthorizedStoreAction;
            }

            Result auth = await PromotionMapper
                .EnsureStoreAuthorizationAsync(vendorsApi, request.StoreId.Value, request.ActorUserId, isAdmin: false, cancellationToken)
                .ConfigureAwait(false);
            if (auth.IsFailure)
            {
                return auth.Error;
            }
        }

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
