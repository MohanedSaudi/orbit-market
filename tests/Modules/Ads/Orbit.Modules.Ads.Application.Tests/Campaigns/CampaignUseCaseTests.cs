using FluentValidation.Results;

using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Campaigns.CreateCampaign;
using Orbit.Modules.Ads.Application.Campaigns.SetCampaignStatus;
using Orbit.Modules.Ads.Application.Campaigns.UpdateCampaignControls;
using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Application.Tests.Campaigns;

public sealed class CampaignUseCaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CreateCampaign_WhenStoreActiveAndInputValid_PersistsDraftCampaign()
    {
        Guid storeId = Guid.CreateVersion7();
        Guid productId = Guid.CreateVersion7();
        FakeVendorsApi vendors = new();
        vendors.MarkActive(storeId);
        InMemoryCampaignRepository repo = new();
        FakeAdsUnitOfWork uow = new();
        CreateCampaignCommandHandler handler = new(
            vendors,
            repo,
            uow,
            new FakeTimeProvider(Now),
            NullLogger<CreateCampaignCommandHandler>.Instance);

        CreateCampaignCommand command = new(
            storeId,
            "Ramadan Deals",
            MaxCpcMinorUnits: 250,
            DailyBudgetLimitMinorUnits: 5_000,
            CurrencyCode: "EGP",
            TargetProductId: productId,
            ScheduleStartsAt: Now.AddHours(1),
            ScheduleEndsAt: Now.AddDays(7));

        Result<CampaignDto> result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("Ramadan Deals", result.Value.Name);
        Assert.Equal("Draft", result.Value.Status);
        Assert.Equal(250, result.Value.MaxCpcMinorUnits);
        Assert.Equal(5_000, result.Value.DailyBudgetLimitMinorUnits);
        Assert.Equal(0, result.Value.DailyBudgetSpentMinorUnits);
        Assert.Equal("EGP", result.Value.CurrencyCode);
        Assert.Equal(DateOnly.FromDateTime(Now.UtcDateTime), result.Value.BudgetDate);
        Assert.Equal(1, uow.FlushCalls);
        Assert.Single(repo.Campaigns);
    }

    [Fact]
    public async Task CreateCampaign_WhenStoreInactive_ReturnsStoreNotActive()
    {
        CreateCampaignCommandHandler handler = new(
            new FakeVendorsApi(),
            new InMemoryCampaignRepository(),
            new FakeAdsUnitOfWork(),
            new FakeTimeProvider(Now),
            NullLogger<CreateCampaignCommandHandler>.Instance);

        Result<CampaignDto> result = await handler.HandleAsync(
            new CreateCampaignCommand(Guid.CreateVersion7(), "Promo", 100, 1_000, "EGP", Guid.CreateVersion7(), null, null),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(CampaignErrors.StoreNotActive, result.Error);
    }

    [Fact]
    public async Task CreateCampaign_WhenNoTargetingProvided_ReturnsInvalidTargeting()
    {
        Guid storeId = Guid.CreateVersion7();
        FakeVendorsApi vendors = new();
        vendors.MarkActive(storeId);
        CreateCampaignCommandHandler handler = new(
            vendors,
            new InMemoryCampaignRepository(),
            new FakeAdsUnitOfWork(),
            new FakeTimeProvider(Now),
            NullLogger<CreateCampaignCommandHandler>.Instance);

        Result<CampaignDto> result = await handler.HandleAsync(
            new CreateCampaignCommand(storeId, "Empty Target", 100, 1_000, "EGP", null, null, null),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(CampaignErrors.InvalidTargeting, result.Error);
    }

    [Fact]
    public void CreateCampaignValidator_RejectsInvalidBudgetAndPartialSchedule()
    {
        CreateCampaignCommandValidator validator = new();

        ValidationResult result = validator.Validate(new CreateCampaignCommand(
            Guid.CreateVersion7(),
            "Bad",
            MaxCpcMinorUnits: 500,
            DailyBudgetLimitMinorUnits: 300,
            CurrencyCode: "EG",
            TargetProductId: Guid.Empty,
            ScheduleStartsAt: Now,
            ScheduleEndsAt: null));

        Assert.False(result.IsValid);
        Assert.True(result.Errors.Count >= 4);
    }

    [Fact]
    public async Task UpdateCampaignControls_RaisesAndLowersBothValuesWithoutMidStepConflict()
    {
        Guid storeId = Guid.CreateVersion7();
        FakeTimeProvider clock = new(Now);
        Campaign campaign = CreateDraftCampaign(storeId, 500, 1_000, clock);
        InMemoryCampaignRepository repo = new();
        await repo.AddAsync(campaign, CancellationToken.None);
        FakeAdsUnitOfWork uow = new();
        UpdateCampaignControlsCommandHandler handler = new(
            repo,
            uow,
            clock,
            NullLogger<UpdateCampaignControlsCommandHandler>.Instance);

        Result<CampaignDto> raised = await handler.HandleAsync(
            new UpdateCampaignControlsCommand(storeId, campaign.Id.Value, MaxCpcMinorUnits: 1_500, DailyBudgetLimitMinorUnits: 3_000),
            CancellationToken.None);
        Assert.True(raised.IsSuccess);
        Assert.Equal(1_500, raised.Value.MaxCpcMinorUnits);
        Assert.Equal(3_000, raised.Value.DailyBudgetLimitMinorUnits);

        Result<CampaignDto> lowered = await handler.HandleAsync(
            new UpdateCampaignControlsCommand(storeId, campaign.Id.Value, MaxCpcMinorUnits: 200, DailyBudgetLimitMinorUnits: 400),
            CancellationToken.None);
        Assert.True(lowered.IsSuccess);
        Assert.Equal(200, lowered.Value.MaxCpcMinorUnits);
        Assert.Equal(400, lowered.Value.DailyBudgetLimitMinorUnits);
        Assert.Equal(2, uow.FlushCalls);
    }

    [Fact]
    public async Task UpdateCampaignControls_WhenWrongStoreOrBelowSpent_ReturnsExpectedError()
    {
        Guid storeId = Guid.CreateVersion7();
        FakeTimeProvider clock = new(Now);
        Campaign campaign = CreateDraftCampaign(storeId, 200, 1_000, clock);
        Assert.True(campaign.Activate(clock).IsSuccess);
        Assert.True(campaign.RecordClickSpend(Money.FromMinorUnits(350, Currency.FromCode("EGP").Value).Value, clock).IsSuccess);

        InMemoryCampaignRepository repo = new();
        await repo.AddAsync(campaign, CancellationToken.None);
        UpdateCampaignControlsCommandHandler handler = new(
            repo,
            new FakeAdsUnitOfWork(),
            clock,
            NullLogger<UpdateCampaignControlsCommandHandler>.Instance);

        Result<CampaignDto> wrongStore = await handler.HandleAsync(
            new UpdateCampaignControlsCommand(Guid.CreateVersion7(), campaign.Id.Value, 100, 1_000),
            CancellationToken.None);
        Assert.Equal(CampaignErrors.NotFound, wrongStore.Error);

        Result<CampaignDto> belowSpent = await handler.HandleAsync(
            new UpdateCampaignControlsCommand(storeId, campaign.Id.Value, 100, 300),
            CancellationToken.None);
        Assert.Equal(CampaignErrors.DailyBudgetExceeded, belowSpent.Error);
    }

    [Fact]
    public async Task SetCampaignStatus_ActivatesPausesAndResumesCampaign()
    {
        Guid storeId = Guid.CreateVersion7();
        FakeTimeProvider clock = new(Now);
        Campaign campaign = CreateDraftCampaign(storeId, 200, 1_000, clock);
        InMemoryCampaignRepository repo = new();
        await repo.AddAsync(campaign, CancellationToken.None);
        FakeAdsUnitOfWork uow = new();
        SetCampaignStatusCommandHandler handler = new(
            repo,
            uow,
            clock,
            NullLogger<SetCampaignStatusCommandHandler>.Instance);

        Result<CampaignDto> activated = await handler.HandleAsync(
            new SetCampaignStatusCommand(storeId, campaign.Id.Value, "Active"),
            CancellationToken.None);
        Assert.True(activated.IsSuccess);
        Assert.Equal("Active", activated.Value.Status);

        Result<CampaignDto> paused = await handler.HandleAsync(
            new SetCampaignStatusCommand(storeId, campaign.Id.Value, "Paused", "Budget review"),
            CancellationToken.None);
        Assert.True(paused.IsSuccess);
        Assert.Equal("Paused", paused.Value.Status);

        Result<CampaignDto> resumed = await handler.HandleAsync(
            new SetCampaignStatusCommand(storeId, campaign.Id.Value, "Active"),
            CancellationToken.None);
        Assert.True(resumed.IsSuccess);
        Assert.Equal("Active", resumed.Value.Status);
        Assert.Equal(3, uow.FlushCalls);
    }

    [Fact]
    public async Task SetCampaignStatus_RejectsWrongStoreAndInvalidTargetStatus()
    {
        Guid storeId = Guid.CreateVersion7();
        FakeTimeProvider clock = new(Now);
        Campaign campaign = CreateDraftCampaign(storeId, 200, 1_000, clock);
        InMemoryCampaignRepository repo = new();
        await repo.AddAsync(campaign, CancellationToken.None);
        SetCampaignStatusCommandHandler handler = new(
            repo,
            new FakeAdsUnitOfWork(),
            clock,
            NullLogger<SetCampaignStatusCommandHandler>.Instance);

        Assert.Equal(
            CampaignErrors.NotFound,
            (await handler.HandleAsync(new SetCampaignStatusCommand(Guid.CreateVersion7(), campaign.Id.Value, "Active"), CancellationToken.None)).Error);
        Assert.Equal(
            CampaignErrors.InvalidStatusTransition,
            (await handler.HandleAsync(new SetCampaignStatusCommand(storeId, campaign.Id.Value, "Ended"), CancellationToken.None)).Error);

        SetCampaignStatusCommandValidator validator = new();
        Assert.False(validator.Validate(new SetCampaignStatusCommand(storeId, campaign.Id.Value, "Ended")).IsValid);
    }

    private static Campaign CreateDraftCampaign(Guid storeId, long maxCpc, long dailyLimit, FakeTimeProvider clock)
    {
        Currency egp = Currency.FromCode("EGP").Value;
        Bid bid = Bid.Create(Money.FromMinorUnits(maxCpc, egp).Value).Value;
        DailyBudget budget = DailyBudget.Create(Money.FromMinorUnits(dailyLimit, egp).Value, DateOnly.FromDateTime(Now.UtcDateTime)).Value;
        TargetingRule targeting = TargetingRule.Create([Guid.CreateVersion7()], [], []).Value;
        return Campaign.Create(storeId, "Test Campaign", bid, budget, targeting, null, clock).Value;
    }
}
