using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Application.StoreCopies;

internal static class StoreSummaryUseCaseErrors
{
    public static readonly Error StoreNotFound = Error.NotFound(
        "Catalog.StoreSummary.NotFound",
        "Store summary was not found in Catalog.");
}
