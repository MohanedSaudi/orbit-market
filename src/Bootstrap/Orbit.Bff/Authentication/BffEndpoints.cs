using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

using Orbit.Bff.Impersonation;
using Orbit.Bff.Observability;
using Orbit.Bff.Security;
using Orbit.Bff.Sessions;

namespace Orbit.Bff.Authentication;

internal static class BffAuthConstants
{
    public const string AcrValuesItem = "orbit.bff.acr_values";
    public const string MaxAgeItem = "orbit.bff.max_age";
    public const string BackchannelLogoutEventKey = "http://schemas.openid.net/event/backchannel-logout";
}

internal static partial class BffEndpoints
{
    public static IEndpointRouteBuilder MapBffEndpoints(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/bff");

        group.MapGet("/login", HandleLogin).AllowAnonymous();
        group.MapPost("/logout", HandleLogoutAsync).AllowAnonymous();
        group.MapGet("/user", HandleUserAsync).AllowAnonymous();
        group.MapPost("/backchannel-logout", HandleBackchannelLogoutAsync).AllowAnonymous();

        return endpoints;
    }

    private static IResult HandleLogin(
        string? returnUrl,
        [FromQuery(Name = "acr_values")] string? acrValues,
        [FromQuery(Name = "max_age")] string? maxAge)
    {
        string safeReturnUrl = "/";
        if (!string.IsNullOrEmpty(returnUrl))
        {
            if (!IsSafeLocalReturnUrl(returnUrl))
            {
                return Problem400("Invalid returnUrl. Only local relative paths are allowed.");
            }

            safeReturnUrl = returnUrl;
        }

        AuthenticationProperties properties = new()
        {
            RedirectUri = safeReturnUrl,
        };

        if (!string.IsNullOrEmpty(acrValues))
        {
            string trimmedAcr = acrValues.Trim();
            if (!SafeAcrRegex().IsMatch(trimmedAcr))
            {
                return Problem400("Invalid acr_values parameter.");
            }

            properties.Items[BffAuthConstants.AcrValuesItem] = trimmedAcr;
        }

        if (!string.IsNullOrEmpty(maxAge))
        {
            if (!int.TryParse(maxAge, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedMaxAge) || parsedMaxAge < 0)
            {
                return Problem400("Invalid max_age parameter. Expected a non-negative integer.");
            }

            properties.Items[BffAuthConstants.MaxAgeItem] = parsedMaxAge.ToString(CultureInfo.InvariantCulture);
        }

        return Results.Challenge(properties, [OpenIdConnectDefaults.AuthenticationScheme]);
    }

    private static async Task<IResult> HandleLogoutAsync(
        HttpContext context,
        RedisTicketStore ticketStore,
        IImpersonationAuditStream auditStream,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        AuthenticateResult authResult = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (authResult.Succeeded && authResult.Ticket is not null)
        {
            if (ImpersonationTicketSerializer.TryRead(authResult.Ticket, out ImpersonationContext? imp) && imp is not null)
            {
                DateTimeOffset now = clock.GetUtcNow();
                try
                {
                    await auditStream.AppendAsync(
                        new ImpersonationAuditEntry(
                            Guid.CreateVersion7(now),
                            "impersonation.ended",
                            imp.ImpersonationId,
                            imp.ActorSubjectId,
                            imp.SubjectKeycloakId,
                            HttpMethods.Post,
                            context.Request.Path.Value ?? "/bff/logout",
                            StatusCodes.Status204NoContent,
                            "ended",
                            "Logout",
                            now,
                            Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier),
                        cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Never block logout on audit stream degradation.
                }
            }

            authResult.Ticket.Properties.Items.TryGetValue(BffSessionConstants.SessionKeyItem, out string? sessionKey);
            string? oidcSid = authResult.Principal?.FindFirst("sid")?.Value;
            await ticketStore.RevokeSessionAsync(sessionKey, oidcSid, cancellationToken);
        }

        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.NoContent();
    }

    private static async Task<IResult> HandleUserAsync(HttpContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        context.Response.Headers["Cache-Control"] = "no-store";

        AuthenticateResult authResult = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (!authResult.Succeeded || authResult.Principal is null)
        {
            return Results.Unauthorized();
        }

        if (context.Items.TryGetValue(ImpersonationConstants.ContextHttpItemKey, out object? rawImp) &&
            rawImp is ImpersonationContext imp)
        {
            return Results.Ok(new BffUserResponse(
                Sub: imp.SubjectKeycloakId,
                Email: imp.SubjectEmail,
                Name: imp.SubjectDisplayName,
                Sid: authResult.Principal.FindFirst("sid")?.Value,
                Acr: null,
                AuthTime: null,
                Roles: ["Buyer"],
                IsImpersonating: true,
                ActorId: imp.ActorSubjectId,
                SubjectId: imp.SubjectKeycloakId,
                ImpersonationId: imp.ImpersonationId,
                ImpersonationExpiresAt: imp.ExpiresAt));
        }

        ClaimsPrincipal principal = authResult.Principal;
        string[] roles = [.. principal.FindAll("roles").Select(c => c.Value).Distinct(StringComparer.Ordinal)];

        BffUserResponse payload = new(
            Sub: principal.FindFirst("sub")?.Value ?? string.Empty,
            Email: principal.FindFirst("email")?.Value,
            Name: principal.FindFirst("name")?.Value,
            Sid: principal.FindFirst("sid")?.Value,
            Acr: principal.FindFirst("acr")?.Value,
            AuthTime: principal.FindFirst("auth_time")?.Value,
            Roles: roles,
            IsImpersonating: false,
            ActorId: null,
            SubjectId: null,
            ImpersonationId: null,
            ImpersonationExpiresAt: null);

        return Results.Ok(payload);
    }

    private static async Task<IResult> HandleBackchannelLogoutAsync(
        HttpContext context,
        RedisTicketStore ticketStore,
        IOptionsMonitor<OpenIdConnectOptions> oidcOptionsMonitor,
        IOptions<BffOptions> bffOptions,
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        TimeProvider clock,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        using Activity? activity = BffTelemetry.ActivitySource.StartActivity("Bff.BackchannelLogout");
        ILogger logger = loggerFactory.CreateLogger("Orbit.Bff.BackchannelLogout");

        if (!context.Request.HasFormContentType)
        {
            return Problem400("Expected application/x-www-form-urlencoded body.");
        }

        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        string? logoutToken = form["logout_token"];
        if (string.IsNullOrWhiteSpace(logoutToken))
        {
            return Problem400("Missing logout_token.");
        }

        OpenIdConnectOptions oidcOptions = oidcOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme);
        OpenIdConnectConfiguration oidcConfig = await oidcOptions.ConfigurationManager!.GetConfigurationAsync(cancellationToken);

        JsonWebTokenHandler tokenHandler = new();
        TokenValidationParameters validationParameters = new()
        {
            ValidIssuer = oidcConfig.Issuer,
            ValidateIssuer = true,
            ValidAudience = bffOptions.Value.Oidc.ClientId,
            ValidateAudience = true,
            IssuerSigningKeys = oidcConfig.SigningKeys,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            LifetimeValidator = (notBefore, expires, _, _) =>
            {
                DateTimeOffset now = clock.GetUtcNow();
                TimeSpan skew = TimeSpan.FromMinutes(2);
                bool validNotBefore = notBefore is null || notBefore.Value <= now.Add(skew).UtcDateTime;
                bool validExpires = expires is not null && expires.Value >= now.Subtract(skew).UtcDateTime;
                return validNotBefore && validExpires;
            },
        };

        TokenValidationResult validationResult = await tokenHandler.ValidateTokenAsync(logoutToken, validationParameters);
        if (!validationResult.IsValid || validationResult.SecurityToken is not JsonWebToken jwt)
        {
            return Problem400("Invalid logout_token signature or claims.");
        }

        if (jwt.TryGetClaim("nonce", out _))
        {
            return Problem400("logout_token MUST NOT contain a nonce claim.");
        }

        if (!HasBackchannelLogoutEvent(jwt))
        {
            return Problem400("logout_token is missing the required backchannel-logout event claim.");
        }

        string? sid = jwt.TryGetClaim("sid", out Claim? sidClaim) ? sidClaim.Value : null;
        string? sub = jwt.TryGetClaim("sub", out Claim? subClaim) ? subClaim.Value : null;
        if (string.IsNullOrWhiteSpace(sid) && string.IsNullOrWhiteSpace(sub))
        {
            return Problem400("logout_token must contain sid or sub.");
        }

        int purgedCount = 0;
        if (!string.IsNullOrWhiteSpace(sid))
        {
            purgedCount = await ticketStore.RevokeByOidcSessionIdAsync(sid, cancellationToken);
        }

        BffTelemetry.BackchannelLogoutReceived.Add(1);
        BffLog.BackchannelLogoutProcessed(logger, sid ?? "<none>", purgedCount);

        if (bffOptions.Value.BackchannelLogout.ForwardToDownstream)
        {
            await ForwardBackchannelLogoutAsync(
                logoutToken,
                bffOptions.Value.BackchannelLogout.DownstreamPath,
                configuration,
                httpClientFactory,
                logger,
                cancellationToken);
        }

        context.Response.Headers["Cache-Control"] = "no-store";
        return Results.Ok();
    }

    private static async Task ForwardBackchannelLogoutAsync(
        string logoutToken,
        string downstreamPath,
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        string? apiBase = configuration["ReverseProxy:Clusters:orbit-api:Destinations:default:Address"];
        if (string.IsNullOrWhiteSpace(apiBase))
        {
            return;
        }

        Uri targetUri = new(new Uri(apiBase.TrimEnd('/') + "/"), downstreamPath.TrimStart('/'));
        using HttpClient client = httpClientFactory.CreateClient("OrbitApiBackchannel");
        using FormUrlEncodedContent forwardContent = new([new KeyValuePair<string, string>("logout_token", logoutToken)]);
        using HttpResponseMessage response = await client.PostAsync(targetUri, forwardContent, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            BffLog.BackchannelLogoutForwardFailed(logger, (int)response.StatusCode);
        }
    }

    private static bool HasBackchannelLogoutEvent(JsonWebToken jwt)
    {
        if (!jwt.TryGetClaim("events", out Claim? eventsClaim) || string.IsNullOrWhiteSpace(eventsClaim.Value))
        {
            return false;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(eventsClaim.Value);
            return doc.RootElement.ValueKind == JsonValueKind.Object &&
                   doc.RootElement.TryGetProperty(BffAuthConstants.BackchannelLogoutEventKey, out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsSafeLocalReturnUrl(string returnUrl)
    {
        if (!returnUrl.StartsWith('/') ||
            returnUrl.StartsWith("//", StringComparison.Ordinal) ||
            returnUrl.StartsWith("/\\", StringComparison.Ordinal) ||
            returnUrl.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        return Uri.TryCreate(returnUrl, UriKind.Relative, out _);
    }

    private static IResult Problem400(string detail)
    {
        return Results.Problem(
            title: "Invalid BFF request",
            detail: detail,
            statusCode: StatusCodes.Status400BadRequest,
            type: "https://orbit.market/problems/invalid-request");
    }

    [GeneratedRegex(@"^[A-Za-z0-9 _.:/-]{1,128}$")]
    private static partial Regex SafeAcrRegex();

    private sealed record BffUserResponse(
        string Sub,
        string? Email,
        string? Name,
        string? Sid,
        string? Acr,
        string? AuthTime,
        IReadOnlyList<string> Roles,
        bool IsImpersonating,
        string? ActorId,
        string? SubjectId,
        Guid? ImpersonationId,
        DateTimeOffset? ImpersonationExpiresAt);
}
