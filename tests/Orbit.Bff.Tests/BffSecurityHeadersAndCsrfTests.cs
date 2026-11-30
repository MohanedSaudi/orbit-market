using System.Net;
using System.Text.RegularExpressions;

namespace Orbit.Bff.Tests;

public sealed partial class BffSecurityHeadersAndCsrfTests
{
    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task MutatingRequest_WithoutCsrfHeader_Returns403BeforeProxying(string method)
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        using HttpRequestMessage request = new(new HttpMethod(method), "/api/v1/orders");
        request.Headers.Add("Origin", BffTestHost.TrustedOrigin);

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.DownstreamApi.CapturedRequests);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task MutatingRequest_WithUntrustedOrigin_Returns403BeforeProxying()
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/orders");
        request.Headers.Add("X-CSRF", "1");
        request.Headers.Add("Origin", "https://evil.example");

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.DownstreamApi.CapturedRequests);
    }

    [Fact]
    public async Task MutatingRequest_WithoutOriginOrReferer_Returns403BeforeProxying()
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        using HttpRequestMessage request = new(HttpMethod.Delete, "/api/v1/cart/items/1");
        request.Headers.Add("X-CSRF", "1");

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.DownstreamApi.CapturedRequests);
    }

    [Fact]
    public async Task MutatingRequest_WithCsrfHeaderAndTrustedOrigin_IsProxiedToApi()
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/orders");
        request.Headers.Add("X-CSRF", "1");
        request.Headers.Add("Origin", BffTestHost.TrustedOrigin);

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(host.DownstreamApi.CapturedRequests);
    }

    [Fact]
    public async Task BffApiRoute_RewritesUnversionedBffApiPathToApiV1WithBearerToken()
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();
        SignedInSession session = await host.SignInAsync(client);

        using HttpRequestMessage request = new(HttpMethod.Delete, "/bff/api/identity/sessions/sess-lost-phone");
        request.Headers.Add("X-CSRF", "1");
        request.Headers.Add("Origin", BffTestHost.TrustedOrigin);

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        CapturedDownstreamRequest forwarded = Assert.Single(host.DownstreamApi.CapturedRequests);
        Assert.Equal(HttpMethod.Delete, forwarded.Method);
        Assert.Equal("/api/v1/identity/sessions/sess-lost-phone", forwarded.RequestUri.PathAndQuery);
        Assert.Equal($"Bearer {session.AccessToken}", forwarded.AuthorizationHeader);
    }

    [Fact]
    public async Task BffApiVersionedRoute_PreservesV1PrefixWithoutDoubling()
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();
        _ = await host.SignInAsync(client);

        using HttpResponseMessage response = await client.GetAsync(
            new Uri("/bff/api/v1/identity/profiles/me", UriKind.Relative),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        CapturedDownstreamRequest forwarded = Assert.Single(host.DownstreamApi.CapturedRequests);
        Assert.Equal("/api/v1/identity/profiles/me", forwarded.RequestUri.PathAndQuery);
    }

    [Fact]
    public async Task Logout_WithoutCsrfHeader_Returns403()
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        using HttpRequestMessage request = new(HttpMethod.Post, "/bff/logout");
        request.Headers.Add("Origin", BffTestHost.TrustedOrigin);

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Responses_IncludeHstsSecurityHeadersAndUniquePerRequestCspNonceWithTrustedTypes()
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        using HttpResponseMessage first = await client.GetAsync(new Uri("/bff/user", UriKind.Relative), TestContext.Current.CancellationToken);
        using HttpResponseMessage second = await client.GetAsync(new Uri("/bff/user", UriKind.Relative), TestContext.Current.CancellationToken);

        AssertSecurityHeaders(first, out string firstNonce);
        AssertSecurityHeaders(second, out string secondNonce);
        Assert.NotEqual(firstNonce, secondNonce);
    }

    private static void AssertSecurityHeaders(HttpResponseMessage response, out string nonce)
    {
        Assert.True(response.Headers.TryGetValues("Strict-Transport-Security", out IEnumerable<string>? hsts));
        Assert.Contains("max-age=31536000", string.Join(";", hsts), StringComparison.Ordinal);

        Assert.True(response.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? contentTypeOptions));
        Assert.Contains("nosniff", contentTypeOptions);

        Assert.True(response.Headers.TryGetValues("Referrer-Policy", out IEnumerable<string>? referrerPolicy));
        Assert.Contains("strict-origin-when-cross-origin", referrerPolicy);

        Assert.True(response.Headers.TryGetValues("X-Frame-Options", out IEnumerable<string>? frameOptions));
        Assert.Contains("DENY", frameOptions);

        Assert.True(response.Headers.TryGetValues("Content-Security-Policy", out IEnumerable<string>? cspValues));
        string csp = string.Join("; ", cspValues);
        Assert.Contains("require-trusted-types-for 'script'", csp, StringComparison.Ordinal);
        Assert.Contains("object-src 'none'", csp, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);

        Match match = NonceRegex().Match(csp);
        Assert.True(match.Success, $"Expected per-request CSP nonce in '{csp}'.");
        nonce = match.Groups[1].Value;
        Assert.True(nonce.Length >= 16);
    }

    [GeneratedRegex(@"'nonce-([A-Za-z0-9+/=_-]+)'")]
    private static partial Regex NonceRegex();
}
