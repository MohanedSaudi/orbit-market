using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Promotions.SetPromotionStatus;

internal sealed record SetPromotionStatusCommand(
    Guid PromotionId,
    Guid ActorUserId,
    bool IsAdmin,
    bool Activate) : ICommand<PromotionDto>;

internal sealed class SetPromotionStatusCommandValidator : AbstractValidator<SetPromotionStatusCommand>
{
    public SetPromotionStatusCommandValidator()
    {
        RuleFor(x => x.PromotionId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
    }
}

internal sealed class SetPromotionStatusCommandHandler(
    IPromotionRepository promotionRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider) : ICommandHandler<SetPromotionStatusCommand, PromotionDto>
{
    public async Task<Result<PromotionDto>> HandleAsync(
        SetPromotionStatusCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Promotion? promotion = await promotionRepository
            .GetByIdAsync(PromotionId.From(request.PromotionId), cancellationToken)
            .ConfigureAwait(false);
        if (promotion is null)
        {
            return PromotionErrors.NotFound;
        }

        Result auth = await PromotionMapper
            .EnsureStoreAuthorizationAsync(vendorsApi, promotion.StoreId, request.ActorUserId, request.IsAdmin, cancellationToken)
            .ConfigureAwait(false);
        if (auth.IsFailure)
        {
            return auth.Error;
        }

        if (request.Activate)
        {
            if (promotion.EffectiveWindow.End <= timeProvider.GetUtcNow())
            {
                return PromotionErrors.NotInEffectiveWindow;
            }

            promotion.Activate(timeProvider);
        }
        else
        {
            promotion.Deactivate(timeProvider);
        }

        return Result.Success(PromotionMapper.ToDto(promotion));
    }
}
