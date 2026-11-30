using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.UserProfiles.GetMyProfile;

namespace Orbit.Modules.Identity.Infrastructure.UserProfiles;

internal sealed class DapperUserProfileReadRepository(
    IDbConnectionFactory connectionFactory) : IUserProfileReadRepository
{
    private const string GetBySubjectSql = """
        SELECT id AS UserId,
               keycloak_subject_id AS KeycloakSubjectId,
               email AS Email,
               phone_number AS PhoneNumber,
               display_name AS DisplayName,
               email_verified AS EmailVerified,
               email_verified_at AS EmailVerifiedAt,
               status AS Status,
               created_at AS CreatedAt
        FROM "identity".user_profiles
        WHERE keycloak_subject_id = @KeycloakSubjectId
        LIMIT 1;
        """;

    public async Task<GetMyProfileResponse?> GetByKeycloakSubjectIdAsync(
        string keycloakSubjectId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakSubjectId);

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.QuerySingleOrDefaultAsync<GetMyProfileResponse>(
            new CommandDefinition(
                commandText: GetBySubjectSql,
                parameters: new { KeycloakSubjectId = keycloakSubjectId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }
}
