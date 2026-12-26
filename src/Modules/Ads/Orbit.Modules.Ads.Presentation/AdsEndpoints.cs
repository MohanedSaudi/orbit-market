using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Presentation.Auction;
using Orbit.Modules.Ads.Presentation.Campaigns;
using Orbit.Modules.Ads.Presentation.Clicks;
using Orbit.Modules.Ads.Presentation.Placements;
using Orbit.Modules.Ads.Presentation.Wallet;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Ads.Presentation;

public static class AdsPolicies
{
    public const string Authenticated = "Ads.Authenticated";
    public const string StoreMember = "Vendors.StoreMember";
    public const string AdminOnly = "Admin";
}

public static class AdsAuthorizationExtensions
{
    public static IServiceCollection AddAdsAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorizationBuilder()
            .AddPolicy(AdsPolicies.Authenticated, policy => policy.RequireAuthenticatedUser());

        return services;
    }
}

public static class AdsEndpoints
{
    public const string RoutePrefix = "/api/v1/ads";

    public static IEndpointRouteBuilder MapAdsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints
            .MapGroup(RoutePrefix)
            .WithTags("Ads");

        group.MapClickEndpoints();
        group.MapAuctionEndpoints();
        group.MapPlacementEndpoints();
        group.MapWalletEndpoints();
        group.MapCampaignEndpoints();

        return endpoints;
    }
}

internal static class AdsClaimsHelper
{
    private static readonly Error UnauthenticatedError =
        Error.Unauthorized("Ads.Unauthenticated", "Authenticated user identifier claim is missing or invalid.");

    private static readonly Error StoreForbiddenError =
        Error.Forbidden("Ads.StoreForbidden", "Actor is not a member of the requested store.");

    public static bool TryGetUserId(ClaimsPrincipal user, out Guid userId)
    {
        ArgumentNullException.ThrowIfNull(user);

        string? raw = user.FindFirst("user_id")?.Value
            ?? user.FindFirst("sub")?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out userId) && userId != Guid.Empty;
    }

    public static bool IsAdmin(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.IsInRole("Admin");
    }

    public static IResult UnauthenticatedProblem(HttpContext httpContext) =>
        ToProblemResult(UnauthenticatedError, httpContext);

    public static async Task<IResult?> AuthorizeStoreAccessAsync(
        Guid storeId,
        ClaimsPrincipal user,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(httpContext);

        if (!TryGetUserId(user, out Guid actorUserId))
        {
            return UnauthenticatedProblem(httpContext);
        }

        if (IsAdmin(user))
        {
            return null;
        }

        IVendorsApi? vendorsApi = httpContext.RequestServices.GetService<IVendorsApi>();
        if (vendorsApi is null)
        {
            return null;
        }

        bool isMember = await vendorsApi
            .IsStoreMemberAsync(storeId, actorUserId, cancellationToken)
            .ConfigureAwait(false);

        return isMember ? null : ToProblemResult(StoreForbiddenError, httpContext);
    }

    public static IResult ToProblemResult(Error error, HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(httpContext);

        return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
            error,
            traceId: httpContext.TraceIdentifier,
            instance: httpContext.Request.Path));
    }
}
