using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Orbit.Bff.Tests;

public sealed class BffRefreshTokenReuseTests
{
    [Fact]
    public async Task RefreshTokenReuseInvalidGrant_RevokesSessionInRedis_Returns401_AndNotifiesIdentityWebhookWithValidHmac()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        SignedInSession session = await host.SignInAsync(
            client,
            subject: "kc-sub-bff-reuse",
            oidcSid: "kc-sid-bff-reuse",
            accessTokenLifespanSeconds: 120);

        // Simulate stolen refresh token already rotated by an attacker so BFF's refresh hits invalid_grant reuse.
        host.Keycloak.MarkRefreshTokenAlreadyRotated(session.RefreshToken);
        host.Clock.Advance(TimeSpan.FromSeconds(70));

        using HttpRequestMessage apiRequest = new(HttpMethod.Get, "/api/v1/orders");
        using HttpResponseMessage response = await client.SendAsync(apiRequest, ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(1, host.Keycloak.RefreshReuseDetections);

        // Entire session is purged and sid is marked revoked synchronously in Redis backend.
        Assert.Empty(host.SessionBackend.StoredTickets);
        Assert.Contains("kc-sid-bff-reuse", host.SessionBackend.RevokedSids);

        // Downstream API receives an HMAC-signed REFRESH_TOKEN_ERROR webhook callback (no proxied /orders call).
        CapturedDownstreamRequest callback = Assert.Single(host.DownstreamApi.CapturedRequests);
        Assert.Equal(HttpMethod.Post, callback.Method);
        Assert.EndsWith("/api/v1/identity/webhooks/keycloak", callback.RequestUri.AbsolutePath, StringComparison.Ordinal);
        Assert.NotNull(callback.Headers);
        Assert.True(callback.Headers!.TryGetValue("X-Keycloak-Signature", out string? signature));
        Assert.True(callback.Headers.TryGetValue("X-Keycloak-Timestamp", out string? timestamp));

        byte[] expectedHash = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(BffTestHost.SecurityCallbackSecret),
            Encoding.UTF8.GetBytes($"{timestamp}.{callback.Body}"));
        Assert.Equal($"sha256={Convert.ToHexStringLower(expectedHash)}", signature);

        using JsonDocument doc = JsonDocument.Parse(callback.Body);
        JsonElement root = doc.RootElement;
        Assert.Equal("REFRESH_TOKEN_ERROR", root.GetProperty("type").GetString());
        Assert.Equal("kc-sub-bff-reuse", root.GetProperty("userId").GetString());
        Assert.Equal("kc-sid-bff-reuse", root.GetProperty("sessionId").GetString());
        Assert.Equal("invalid_grant", root.GetProperty("error").GetString());
    }
}
