using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.StoreCopies;

internal static class StoreSummaryErrors
{
    public static readonly Error StoreIdRequired = Error.Validation(
        "Catalog.StoreSummary.StoreIdRequired",
        "Store id is required.");

    public static readonly Error NameRequired = Error.Validation(
        "Catalog.StoreSummary.NameRequired",
        $"Store name is required and cannot exceed {StoreSummary.MaxNameLength} characters.");

    public static readonly Error NameArTooLong = Error.Validation(
        "Catalog.StoreSummary.NameArTooLong",
        $"Arabic store name cannot exceed {StoreSummary.MaxNameLength} characters.");

    public static readonly Error NegativeAggregateVersion = Error.Validation(
        "Catalog.StoreSummary.NegativeAggregateVersion",
        "Source aggregate version cannot be negative.");
}
