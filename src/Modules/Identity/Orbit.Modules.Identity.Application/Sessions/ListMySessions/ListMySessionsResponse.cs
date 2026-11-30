using Orbit.Modules.Identity.Contracts.Dtos;

namespace Orbit.Modules.Identity.Application.Sessions.ListMySessions;

internal sealed record ListMySessionsResponse(IReadOnlyList<UserSessionDto> Sessions);
