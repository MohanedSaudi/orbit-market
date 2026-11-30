using System.Diagnostics;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;

namespace Orbit.Modules.Identity.Infrastructure.Keycloak;

internal sealed class KeycloakRoleSynchronizer(
    KeycloakAdminClient adminClient) : IKeycloakRoleSynchronizer
{
    public Task<Result> GrantRoleAsync(string keycloakSubjectId, string roleName, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "grant_role",
            ct => adminClient.GrantRealmRoleAsync(keycloakSubjectId, roleName, ct),
            cancellationToken);

    public Task<Result> RevokeRoleAsync(string keycloakSubjectId, string roleName, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "revoke_role",
            ct => adminClient.RevokeRealmRoleAsync(keycloakSubjectId, roleName, ct),
            cancellationToken);

    public Task<Result> DisableUserAsync(string keycloakSubjectId, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "disable_user",
            ct => adminClient.SetUserEnabledAsync(keycloakSubjectId, enabled: false, ct),
            cancellationToken);

    public Task<Result> EnableUserAsync(string keycloakSubjectId, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "enable_user",
            ct => adminClient.SetUserEnabledAsync(keycloakSubjectId, enabled: true, ct),
            cancellationToken);

    private static async Task<Result> ExecuteAsync(
        string operation,
        Func<CancellationToken, Task<Result>> action,
        CancellationToken cancellationToken)
    {
        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity($"identity.keycloak.{operation}");
        Result result = await action(cancellationToken).ConfigureAwait(false);

        IdentityTelemetry.KeycloakAdminCalls.Add(
            1,
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("outcome", result.IsSuccess ? "success" : "failure"));

        return result;
    }
}
