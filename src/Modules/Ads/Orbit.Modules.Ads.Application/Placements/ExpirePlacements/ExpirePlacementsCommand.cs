using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Ads.Application.Placements.ExpirePlacements;

internal sealed record ExpirePlacementsCommand(int BatchSize) : ICommand<ExpirePlacementsResult>;

internal sealed record ExpirePlacementsResult(int ExpiredCount);
