using System.Net;
using System.Text.RegularExpressions;

namespace Orbit.SecurityTests;

public sealed partial class CsrfOriginAndCookieSecurityTests
{
    [Theory]
    [InlineData("POST", "/api/v1/ordering/checkout")]
    [InlineData("PUT", "/api/v1/vendors/stores/01950000-0000-7000-8000-000000000001/profile")]
    [InlineData("PATCH", "/api/v1/catalog/products/01950000-0000-7000-8000-000000000001")]
    [InlineData("DELETE", "/api/v1/identity/sessions/01950000-0000-7000-8000-000000000001")]
    public async Task MutatingRequests_WithMissingOrWrongCsrfHeader_Return403BeforeProxying(string method, string path)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using SecurityBffHost host = new();
        using HttpClient client = host.CreateBffClient();

        using HttpRequestMessage missingCsrf = new(new HttpMethod(method), new Uri(path, UriKind.Relative));
        missingCsrf.Headers.Add("Origin", SecurityBffHost.TrustedOrigin);
        using HttpResponseMessage missingResponse = await client.SendAsync(missingCsrf, ct);

        Assert.Equal(HttpStatusCode.Forbidden, missingResponse.StatusCode);
        Assert.Equal("application/problem+json", missingResponse.Content.Headers.ContentType?.MediaType);
        AssertAsvsL2SecurityHeaders(missingResponse, out _);

        using HttpRequestMessage wrongCsrf = new(new HttpMethod(method), new Uri(path, UriKind.Relative));
        wrongCsrf.Headers.Add("Origin", SecurityBffHost.TrustedOrigin);
        wrongCsrf.Headers.Add("X-CSRF", "0");
        using HttpResponseMessage wrongResponse = await client.SendAsync(wrongCsrf, ct);

        Assert.Equal(HttpStatusCode.Forbidden, wrongResponse.StatusCode);
        Assert.Empty(host.DownstreamApi.CapturedRequests);
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("https://localhost.evil.example")]
    [InlineData("null")]
    [InlineData("javascript:alert(1)")]
    public async Task MutatingRequest_WithUntrustedOrMalformedOrigin_Returns403(string badOrigin)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using SecurityBffHost host = new();
        using HttpClient client = host.CreateBffClient();

        using HttpRequestMessage request = new(HttpMethod.Post, new Uri("/api/v1/ordering/checkout", UriKind.Relative));
        request.Headers.Add("X-CSRF", "1");
        request.Headers.TryAddWithoutValidation("Origin", badOrigin);

        using HttpResponseMessage response = await client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.DownstreamApi.CapturedRequests);
    }

    [Fact]
    public async Task MutatingRequest_WithDuplicateOriginAndTrustedRefererBypassAttempt_Returns403()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using SecurityBffHost host = new();
        using HttpClient client = host.CreateBffClient();

        using HttpRequestMessage request = new(HttpMethod.Post, new Uri("/api/v1/ordering/checkout", UriKind.Relative));
        request.Headers.Add("X-CSRF", "1");
        request.Headers.Add("Origin", "https://evil-1.example");
        request.Headers.Add("Origin", "https://evil-2.example");
        request.Headers.Add("Referer", $"{SecurityBffHost.TrustedOrigin}/checkout");

        using HttpResponseMessage response = await client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.DownstreamApi.CapturedRequests);
    }

    [Fact]
    public async Task SignIn_IssuesStrictHostPrefixedCookieWithSecurityFlagsAndZeroTokenLeak()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using SecurityBffHost host = new();
        using HttpClient client = host.CreateBffClient();

        SignedInSession session = await host.SignInAsync(client, cancellationToken: ct);

        string sessionCookie = Assert.Single(
            session.SetCookieHeaders,
            header => header.StartsWith("__Host-orbit.sid=", StringComparison.Ordinal));

        Assert.Contains("httponly", sessionCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", sessionCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", sessionCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", sessionCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", sessionCookie, StringComparison.OrdinalIgnoreCase);

        Assert.DoesNotContain(session.AccessToken, sessionCookie, StringComparison.Ordinal);
        Assert.DoesNotContain(session.RefreshToken, sessionCookie, StringComparison.Ordinal);
        Assert.DoesNotContain(session.IdToken, sessionCookie, StringComparison.Ordinal);
        Assert.DoesNotContain("eyJ", sessionCookie, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BffAndProxiedResponses_EmitStrictOwaspAsvsL2HeadersAndUniqueCspNonces()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using SecurityBffHost host = new();
        using HttpClient client = host.CreateBffClient();

        using HttpResponseMessage first = await client.GetAsync(new Uri("/bff/user", UriKind.Relative), ct);
        using HttpResponseMessage second = await client.GetAsync(new Uri("/bff/user", UriKind.Relative), ct);
        using HttpResponseMessage proxied = await client.GetAsync(new Uri("/api/v1/catalog/categories", UriKind.Relative), ct);

        AssertAsvsL2SecurityHeaders(first, out string firstNonce);
        AssertAsvsL2SecurityHeaders(second, out string secondNonce);
        AssertAsvsL2SecurityHeaders(proxied, out string thirdNonce);

        Assert.NotEqual(firstNonce, secondNonce);
        Assert.NotEqual(secondNonce, thirdNonce);
        Assert.NotEqual(firstNonce, thirdNonce);

        Assert.Contains("no-store", first.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no-store", proxied.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    internal static void AssertAsvsL2SecurityHeaders(HttpResponseMessage response, out string nonce)
    {
        Assert.False(response.Headers.Contains("Server"));
        Assert.False(response.Headers.Contains("X-Powered-By"));

        Assert.True(response.Headers.TryGetValues("Strict-Transport-Security", out IEnumerable<string>? hsts));
        string hstsValue = string.Join(";", hsts);
        Assert.Contains("max-age=31536000", hstsValue, StringComparison.Ordinal);
        Assert.Contains("includeSubDomains", hstsValue, StringComparison.OrdinalIgnoreCase);

        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
        Assert.Equal("strict-origin-when-cross-origin", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.Equal("same-origin", Assert.Single(response.Headers.GetValues("Cross-Origin-Opener-Policy")));
        Assert.Equal("same-origin", Assert.Single(response.Headers.GetValues("Cross-Origin-Resource-Policy")));
        Assert.True(response.Headers.Contains("Permissions-Policy"));

        string csp = string.Join("; ", response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("default-src 'self'", csp, StringComparison.Ordinal);
        Assert.Contains("'strict-dynamic'", csp, StringComparison.Ordinal);
        Assert.Contains("object-src 'none'", csp, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
        Assert.Contains("require-trusted-types-for 'script'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("'unsafe-inline'", csp, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("'unsafe-eval'", csp, StringComparison.OrdinalIgnoreCase);

        Match match = NonceRegex().Match(csp);
        Assert.True(match.Success, $"Missing cryptographic CSP nonce in '{csp}'.");
        nonce = match.Groups[1].Value;
        Assert.True(nonce.Length >= 16);
    }

    [GeneratedRegex(@"'nonce-([A-Za-z0-9+/=_-]+)'")]
    private static partial Regex NonceRegex();
}
