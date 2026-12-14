using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Application.Tiers.RecalculateTiers;

internal sealed record RecalculateTiersCommand(int BatchSize = 100) : ICommand<RecalculateTiersResultDto>;
