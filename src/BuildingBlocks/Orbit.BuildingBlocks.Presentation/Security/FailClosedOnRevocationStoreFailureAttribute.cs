using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Orbit.BuildingBlocks.Presentation.Security;

/// <summary>
/// Marks an endpoint or route group as requiring fail-closed (<c>503 Service Unavailable</c>) enforcement
/// when the session revocation store (Redis) is unreachable. Apply to payment, payout, and high-risk endpoints.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class FailClosedOnRevocationStoreFailureAttribute : Attribute;

/// <summary>Endpoint metadata helpers for fail-closed session revocation enforcement.</summary>
public static class RevocationMetadataEndpointExtensions
{
    public static RouteHandlerBuilder RequireFailClosedRevocationCheck(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new FailClosedOnRevocationStoreFailureAttribute());
    }

    public static RouteGroupBuilder RequireFailClosedRevocationCheck(this RouteGroupBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new FailClosedOnRevocationStoreFailureAttribute());
    }
}
