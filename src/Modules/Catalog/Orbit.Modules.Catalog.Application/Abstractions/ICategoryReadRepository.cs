using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.Abstractions;

internal interface ICategoryReadRepository
{
    Task<IReadOnlyList<CategoryDto>> ListAllAsync(bool includeInactive, CancellationToken cancellationToken);
}
