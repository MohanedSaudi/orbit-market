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

    private const string GetByUserIdSql = """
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
        WHERE id = @UserId
        LIMIT 1;
        """;

    public async Task<GetMyProfileResponse?> GetByKeycloakSubjectIdAsync(
        string keycloakSubjectId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakSubjectId);

        return await QuerySingleAsync(
            GetBySubjectSql,
            new { KeycloakSubjectId = keycloakSubjectId },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<GetMyProfileResponse?> GetByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            return null;
        }

        return await QuerySingleAsync(
            GetByUserIdSql,
            new { UserId = userId },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<GetMyProfileResponse?> QuerySingleAsync(
        string sql,
        object parameters,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        UserProfileRow? row = await connection.QuerySingleOrDefaultAsync<UserProfileRow>(
            new CommandDefinition(
                commandText: sql,
                parameters: parameters,
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        return new GetMyProfileResponse(
            row.UserId,
            row.KeycloakSubjectId,
            row.Email,
            row.PhoneNumber,
            row.DisplayName,
            row.EmailVerified,
            row.EmailVerifiedAt,
            row.Status,
            row.CreatedAt);
    }

    private sealed class UserProfileRow
    {
        public Guid UserId { get; init; }

        public string KeycloakSubjectId { get; init; } = string.Empty;

        public string? Email { get; init; }

        public string? PhoneNumber { get; init; }

        public string? DisplayName { get; init; }

        public bool EmailVerified { get; init; }

        public DateTimeOffset? EmailVerifiedAt { get; init; }

        public string Status { get; init; } = string.Empty;

        public DateTimeOffset CreatedAt { get; init; }
    }
}
