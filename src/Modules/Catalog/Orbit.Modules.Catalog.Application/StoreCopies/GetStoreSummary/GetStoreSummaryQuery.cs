using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Catalog.Application.StoreCopies.GetStoreSummary;

internal sealed record GetStoreSummaryQuery(Guid StoreId) : IQuery<GetStoreSummaryResponse>;
