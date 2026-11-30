using System.Diagnostics;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;

namespace Orbit.Modules.Identity.Infrastructure.Keycloak;

internal sealed class KeycloakSessionClient(
    KeycloakAdminClient adminClient) : IKeycloakSessionClient
{
    public Task<Result> RevokeSessionAsync(string keycloakSessionId, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "revoke_session",
            ct => adminClient.RevokeSessionAsync(keycloakSessionId, ct),
            cancellationToken);

    public Task<Result> LogoutUserAsync(string keycloakSubjectId, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "logout_user",
            ct => adminClient.LogoutUserAsync(keycloakSubjectId, ct),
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
