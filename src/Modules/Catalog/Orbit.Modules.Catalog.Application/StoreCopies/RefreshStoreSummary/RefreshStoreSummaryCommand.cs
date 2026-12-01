using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.StoreCopies.RefreshStoreSummary;

internal sealed record RefreshStoreSummaryCommand(
    Guid StoreId,
    string Name,
    string? NameAr,
    bool IsActive,
    long SourceAggregateVersion) : ICommand<StoreSummaryDto>;
