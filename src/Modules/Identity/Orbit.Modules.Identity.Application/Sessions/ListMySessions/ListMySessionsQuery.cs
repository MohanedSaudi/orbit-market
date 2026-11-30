using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.Sessions.ListMySessions;

internal sealed record ListMySessionsQuery(string KeycloakSubjectId) : IQuery<ListMySessionsResponse>;
