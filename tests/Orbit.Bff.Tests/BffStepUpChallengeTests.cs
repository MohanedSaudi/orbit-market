using System.Net;
using System.Web;

namespace Orbit.Bff.Tests;

public sealed class BffStepUpChallengeTests
{
    [Fact]
    public async Task Login_ForwardsAcrValuesAndMaxAge_WithPkceS256ToKeycloakAuthorizeUrl()
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        using HttpResponseMessage response = await client.GetAsync(
            new Uri("/bff/login?acr_values=2&max_age=300&returnUrl=/vendor/payouts", UriKind.Relative),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Uri location = response.Headers.Location!;
        Assert.StartsWith($"{BffTestHost.KeycloakAuthority}/protocol/openid-connect/auth", location.ToString(), StringComparison.Ordinal);

        System.Collections.Specialized.NameValueCollection query = HttpUtility.ParseQueryString(location.Query);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("2", query["acr_values"]);
        Assert.Equal("300", query["max_age"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.False(string.IsNullOrWhiteSpace(query["code_challenge"]));
    }

    [Theory]
    [InlineData("https://evil.example/phish")]
    [InlineData("//evil.example/phish")]
    [InlineData("/\\evil.example")]
    public async Task Login_WithExternalReturnUrl_Returns400ProblemDetails(string maliciousReturnUrl)
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        using HttpResponseMessage response = await client.GetAsync(
            new Uri($"/bff/login?returnUrl={Uri.EscapeDataString(maliciousReturnUrl)}", UriKind.Relative),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Login_WithInvalidMaxAge_Returns400ProblemDetails()
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        using HttpResponseMessage response = await client.GetAsync(
            new Uri("/bff/login?max_age=-10", UriKind.Relative),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task BackchannelLogout_WithValidSignedLogoutToken_PurgesSession_RevokesSid_AndForwardsToApi()
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        SignedInSession session = await host.SignInAsync(client, oidcSid: "kc-sid-backchannel-1");
        Assert.Single(host.SessionBackend.StoredTickets);

        string logoutToken = host.Keycloak.CreateSignedLogoutToken(oidcSid: session.OidcSessionId);

        using FormUrlEncodedContent content = new([new KeyValuePair<string, string>("logout_token", logoutToken)]);
        using HttpResponseMessage response = await client.PostAsync(
            new Uri("/bff/backchannel-logout", UriKind.Relative),
            content,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(host.SessionBackend.StoredTickets);
        Assert.Contains(session.OidcSessionId, host.SessionBackend.RevokedSids);

        CapturedDownstreamRequest forwarded = Assert.Single(host.DownstreamApi.CapturedRequests);
        Assert.Equal(HttpMethod.Post, forwarded.Method);
        Assert.EndsWith("/api/v1/identity/backchannel-logout", forwarded.RequestUri.AbsolutePath, StringComparison.Ordinal);
        Assert.Contains("logout_token=", forwarded.Body, StringComparison.Ordinal);

        using HttpResponseMessage userAfterRevoke = await client.GetAsync(new Uri("/bff/user", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, userAfterRevoke.StatusCode);
    }

    [Fact]
    public async Task BackchannelLogout_WithForbiddenNonceClaim_Returns400AndDoesNotForward()
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        string invalidLogoutToken = host.Keycloak.CreateSignedLogoutToken(oidcSid: "kc-sid-invalid", includeNonce: true);
        using FormUrlEncodedContent content = new([new KeyValuePair<string, string>("logout_token", invalidLogoutToken)]);
        using HttpResponseMessage response = await client.PostAsync(
            new Uri("/bff/backchannel-logout", UriKind.Relative),
            content,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.DownstreamApi.CapturedRequests);
    }
}
