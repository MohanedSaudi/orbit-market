using Orbit.Modules.Identity.Contracts.Dtos;

namespace Orbit.Modules.Identity.Application.Abstractions;

internal interface ISessionReadRepository
{
    Task<IReadOnlyList<UserSessionDto>> GetActiveSessionsByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken);
}
