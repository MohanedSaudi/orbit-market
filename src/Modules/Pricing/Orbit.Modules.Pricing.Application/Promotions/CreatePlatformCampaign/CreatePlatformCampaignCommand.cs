using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Discounts;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Application.Promotions.CreatePlatformCampaign;

internal sealed record CreatePlatformCampaignCommand(
    string Name,
    string? Description,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    string Funding = "Vendor") : ICommand<PlatformCampaignDto>;

internal sealed class CreatePlatformCampaignCommandValidator : AbstractValidator<CreatePlatformCampaignCommand>
{
    public CreatePlatformCampaignCommandValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(PlatformCampaign.MaxNameLength);
        RuleFor(x => x.Description).MaximumLength(PlatformCampaign.MaxDescriptionLength);
        RuleFor(x => x.EndsAt).GreaterThan(x => x.StartsAt);
        RuleFor(x => x.Funding).NotEmpty();
    }
}

internal sealed class CreatePlatformCampaignCommandHandler(
    IPromotionRepository promotionRepository,
    TimeProvider timeProvider,
    ILogger<CreatePlatformCampaignCommandHandler> logger) : ICommandHandler<CreatePlatformCampaignCommand, PlatformCampaignDto>
{
    public Task<Result<PlatformCampaignDto>> HandleAsync(
        CreatePlatformCampaignCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.create_platform_campaign");

        Result<DiscountFunding> fundingResult = PromotionMapper.ParseFunding(request.Funding);
        if (fundingResult.IsFailure)
        {
            return Task.FromResult(Result.Failure<PlatformCampaignDto>(fundingResult.Error));
        }

        Result<DateRange> windowResult = DateRange.Create(request.StartsAt, request.EndsAt);
        if (windowResult.IsFailure)
        {
            return Task.FromResult(Result.Failure<PlatformCampaignDto>(windowResult.Error));
        }

        Result<PlatformCampaign> created = PlatformCampaign.Create(
            request.Name,
            request.Description,
            windowResult.Value,
            fundingResult.Value,
            timeProvider);
        if (created.IsFailure)
        {
            return Task.FromResult(Result.Failure<PlatformCampaignDto>(created.Error));
        }

        promotionRepository.AddPlatformCampaign(created.Value);
        activity?.SetTag("orbit.pricing.campaign_id", created.Value.Id.Value);
        PricingTelemetry.PlatformCampaignCreated(logger, created.Value.Id.Value, created.Value.Name);

        return Task.FromResult(Result.Success(PromotionMapper.ToDto(created.Value)));
    }
}
