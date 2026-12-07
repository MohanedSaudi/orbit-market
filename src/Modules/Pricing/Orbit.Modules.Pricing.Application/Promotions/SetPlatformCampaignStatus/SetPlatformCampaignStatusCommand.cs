using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Application.Promotions.SetPlatformCampaignStatus;

internal sealed record SetPlatformCampaignStatusCommand(
    Guid CampaignId,
    bool Activate) : ICommand<PlatformCampaignDto>;

internal sealed class SetPlatformCampaignStatusCommandValidator : AbstractValidator<SetPlatformCampaignStatusCommand>
{
    public SetPlatformCampaignStatusCommandValidator()
    {
        RuleFor(x => x.CampaignId).NotEmpty();
    }
}

internal sealed class SetPlatformCampaignStatusCommandHandler(
    IPromotionRepository promotionRepository,
    TimeProvider timeProvider) : ICommandHandler<SetPlatformCampaignStatusCommand, PlatformCampaignDto>
{
    public async Task<Result<PlatformCampaignDto>> HandleAsync(
        SetPlatformCampaignStatusCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        PlatformCampaign? campaign = await promotionRepository
            .GetPlatformCampaignByIdAsync(PlatformCampaignId.From(request.CampaignId), cancellationToken)
            .ConfigureAwait(false);
        if (campaign is null)
        {
            return PromotionErrors.CampaignNotFound;
        }

        if (request.Activate)
        {
            campaign.Activate(timeProvider);
        }
        else
        {
            campaign.Deactivate(timeProvider);
        }

        return Result.Success(PromotionMapper.ToDto(campaign));
    }
}
