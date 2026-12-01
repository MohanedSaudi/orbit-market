namespace Orbit.Modules.Catalog.Contracts.Dtos;

public sealed record StoreSummaryDto(
    Guid StoreId,
    string Name,
    string? NameAr,
    bool IsActive,
    DateTimeOffset RefreshedAt);
