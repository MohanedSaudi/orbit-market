using System.Net.Http.Headers;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

using Orbit.Bff.Authentication;
using Orbit.Bff.Impersonation;
using Orbit.Bff.Sessions;

using Yarp.ReverseProxy.Transforms;

namespace Orbit.Bff.Proxy;

internal static class BffProxyConstants
{
    public const string BearerTokenItem = "orbit.bff.proxy.bearer_token";
}

internal sealed class BffTokenResolutionMiddleware(BffTokenRefreshService tokenRefreshService) : IMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        AuthenticateResult authResult = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (authResult.Succeeded &&
            authResult.Ticket is not null &&
            authResult.Ticket.Properties.Items.TryGetValue(BffSessionConstants.SessionKeyItem, out string? sessionKey) &&
            !string.IsNullOrWhiteSpace(sessionKey))
        {
            BffAccessTokenResult tokenResult = await tokenRefreshService.GetValidAccessTokenAsync(
                sessionKey,
                authResult.Ticket,
                context.RequestAborted);

            if (tokenResult.IsRevoked)
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            if (!string.IsNullOrWhiteSpace(tokenResult.AccessToken))
            {
                context.Items[BffProxyConstants.BearerTokenItem] = tokenResult.AccessToken;
            }
        }

        await next(context);
    }
}

internal sealed class BffBearerTokenTransform : RequestTransform
{
    public override ValueTask ApplyAsync(RequestTransformContext context)
    {
        context.ProxyRequest.Headers.Remove("Cookie");
        context.ProxyRequest.Headers.Remove("Authorization");

        foreach (string spoofableHeader in ImpersonationConstants.SpoofableHeaders)
        {
            context.ProxyRequest.Headers.Remove(spoofableHeader);
        }

        if (context.HttpContext.Items.TryGetValue(BffProxyConstants.BearerTokenItem, out object? rawToken) &&
            rawToken is string accessToken &&
            !string.IsNullOrWhiteSpace(accessToken))
        {
            context.ProxyRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        if (context.HttpContext.Items.TryGetValue(ImpersonationConstants.TokenHttpItemKey, out object? rawImpToken) &&
            rawImpToken is string impersonationToken &&
            !string.IsNullOrWhiteSpace(impersonationToken))
        {
            context.ProxyRequest.Headers.TryAddWithoutValidation(
                ImpersonationConstants.TokenHeaderName,
                impersonationToken);
        }

        return ValueTask.CompletedTask;
    }
}
