using System.Security.Cryptography;

using Microsoft.Extensions.Options;

namespace Orbit.Bff.Security;

internal sealed class BffSecurityHeadersMiddleware(IOptions<BffOptions> options) : IMiddleware
{
    public const string CspNonceItemKey = "Orbit.Bff.CspNonce";

    private readonly BffOptions _options = options.Value;

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        string nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        context.Items[CspNonceItemKey] = nonce;

        context.Response.OnStarting(() =>
        {
            IHeaderDictionary headers = context.Response.Headers;

            headers.Remove("Server");
            headers.Remove("X-Powered-By");

            if (context.Request.IsHttps && _options.Security.HstsMaxAgeSeconds > 0)
            {
                headers["Strict-Transport-Security"] =
                    $"max-age={_options.Security.HstsMaxAgeSeconds}; includeSubDomains; preload";
            }

            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["X-Frame-Options"] = "DENY";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            headers["Content-Security-Policy"] = BuildContentSecurityPolicy(nonce);

            if ((context.Request.Path.StartsWithSegments("/bff", StringComparison.OrdinalIgnoreCase) ||
                 context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)) &&
                !headers.ContainsKey("Cache-Control"))
            {
                headers["Cache-Control"] = "no-store";
                headers["Pragma"] = "no-cache";
            }

            return Task.CompletedTask;
        });

        await next(context);
    }

    private string BuildContentSecurityPolicy(string nonce)
    {
        string formAction = "'self'";
        if (Uri.TryCreate(_options.Oidc.Authority, UriKind.Absolute, out Uri? authorityUri))
        {
            string authorityOrigin = authorityUri.GetLeftPart(UriPartial.Authority);
            formAction = $"'self' {authorityOrigin}";
        }

        return $"default-src 'self'; " +
               $"script-src 'self' 'nonce-{nonce}' 'strict-dynamic'; " +
               $"style-src 'self' 'nonce-{nonce}'; " +
               $"img-src 'self' data: https:; " +
               $"font-src 'self'; " +
               $"connect-src 'self'; " +
               $"object-src 'none'; " +
               $"base-uri 'self'; " +
               $"frame-ancestors 'none'; " +
               $"form-action {formAction}; " +
               $"require-trusted-types-for 'script'";
    }
}
