using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Options;

using Orbit.Bff.Security;

using StackExchange.Redis;

using Testcontainers.Redis;

namespace Orbit.SecurityTests;

public sealed class WebhookSpoofingAndRateLimitTests
{
    [Theory]
    [InlineData(null, "fresh", "missing signature")]
    [InlineData("sha512=not-valid-hex!!!", "fresh", "malformed hex")]
    [InlineData("sha512=0000000000000000", "fresh", "forged signature")]
    [InlineData("wrong-secret", "fresh", "wrong HMAC secret")]
    [InlineData("valid-secret", "stale", "expired replay timestamp")]
    public async Task PaymobWebhook_WithForgedOrStaleHmac_Returns401Unauthorized(
        string? signatureMode,
        string timestampMode,
        string scenario)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        await using SecurityApiHost host = await SecurityApiHost.CreateAsync(now, cancellationToken: ct);

        string payload = "{\"id\":\"evt-paymob-1\",\"type\":\"TRANSACTION\",\"obj\":{\"id\":12345,\"success\":true,\"amount_cents\":10000,\"currency\":\"EGP\"}}";
        string timestamp = (timestampMode == "stale" ? now.AddMinutes(-10) : now).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

        string? signature = signatureMode switch
        {
            "wrong-secret" => "sha512=" + ComputeHmacSha512Hex("wrong-secret", $"{timestamp}.{payload}"),
            "valid-secret" => "sha512=" + ComputeHmacSha512Hex(SecurityApiHost.PaymobSecret, $"{timestamp}.{payload}"),
            _ => signatureMode,
        };

        using HttpRequestMessage request = new(HttpMethod.Post, new Uri("/api/v1/payments/webhooks/provider", UriKind.Relative))
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Paymob-Timestamp", timestamp);
        if (signature is not null)
        {
            request.Headers.Add("X-Paymob-Signature", signature);
        }

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"Expected 401 for Paymob scenario '{scenario}', got {(int)response.StatusCode}.");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("BOSTA", "X-Bosta-Signature", "X-Bosta-Timestamp", "wrong-secret", "fresh")]
    [InlineData("BOSTA", "X-Bosta-Signature", "X-Bosta-Timestamp", null, "fresh")]
    [InlineData("BOSTA", "X-Bosta-Signature", "X-Bosta-Timestamp", "valid-bosta", "stale")]
    [InlineData("ARAMEX", "X-Aramex-Signature", "X-Aramex-Timestamp", "wrong-secret", "fresh")]
    [InlineData("ARAMEX", "X-Aramex-Signature", "X-Aramex-Timestamp", "valid-aramex", "stale")]
    [InlineData("UNKNOWN_COURIER", "X-Courier-Signature", "X-Courier-Timestamp", "wrong-secret", "fresh")]
    public async Task CourierWebhook_WithForgedOrStaleHmac_Returns401Unauthorized(
        string carrierCode,
        string sigHeader,
        string tsHeader,
        string? signatureMode,
        string timestampMode)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        await using SecurityApiHost host = await SecurityApiHost.CreateAsync(now, cancellationToken: ct);

        string payload = "{\"eventId\":\"evt-courier-1\",\"trackingNumber\":\"BOSTA-123456\",\"status\":\"DELIVERED\"}";
        string timestamp = (timestampMode == "stale" ? now.AddMinutes(-10) : now).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

        string? signature = signatureMode switch
        {
            "wrong-secret" => "sha256=" + ComputeHmacSha256Hex("attacker-secret", $"{timestamp}.{payload}"),
            "valid-bosta" => "sha256=" + ComputeHmacSha256Hex(SecurityApiHost.BostaSecret, $"{timestamp}.{payload}"),
            "valid-aramex" => "sha256=" + ComputeHmacSha256Hex(SecurityApiHost.AramexSecret, $"{timestamp}.{payload}"),
            _ => signatureMode,
        };

        using HttpRequestMessage request = new(HttpMethod.Post, new Uri($"/api/v1/fulfillment/webhooks/courier/{carrierCode}", UriKind.Relative))
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add(tsHeader, timestamp);
        if (signature is not null)
        {
            request.Headers.Add(sigHeader, signature);
        }

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task KeycloakWebhook_WithForgedHmac_Returns401Unauthorized()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        await using SecurityApiHost host = await SecurityApiHost.CreateAsync(now, cancellationToken: ct);

        string payload = "{\"eventId\":\"01950000-0000-7000-8000-000000000055\",\"type\":\"LOGOUT\",\"userId\":\"u-1\"}";
        string timestamp = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

        using HttpRequestMessage request = new(HttpMethod.Post, new Uri("/api/v1/identity/webhooks/keycloak", UriKind.Relative))
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Keycloak-Timestamp", timestamp);
        request.Headers.Add("X-Keycloak-Signature", "sha256=" + ComputeHmacSha256Hex("wrong-keycloak-secret", $"{timestamp}.{payload}"));

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task WebhookPostViaBff_WithoutCsrfAndOrigin_Returns403Forbidden()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using SecurityBffHost host = new();
        using HttpClient client = host.CreateBffClient();

        using HttpRequestMessage request = new(HttpMethod.Post, new Uri("/api/v1/payments/webhooks/provider", UriKind.Relative))
        {
            Content = new StringContent("{\"forged\":true}", Encoding.UTF8, "application/json"),
        };

        using HttpResponseMessage response = await client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.DownstreamApi.CapturedRequests);
    }

    [Fact]
    public async Task BffLoginRateLimit_Enforces429WithRetryAfter_AndRecoversAfterWindow()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using SecurityBffHost host = new(new Dictionary<string, string?>
        {
            ["Bff:RateLimiting:Login:PermitLimit"] = "3",
            ["Bff:RateLimiting:Login:WindowSeconds"] = "60",
        });
        using HttpClient client = host.CreateBffClient();

        for (int i = 0; i < 3; i++)
        {
            using HttpResponseMessage ok = await client.GetAsync(new Uri("/bff/login?returnUrl=/", UriKind.Relative), ct);
            Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        }

        using HttpResponseMessage throttled = await client.GetAsync(new Uri("/bff/login?returnUrl=/", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
        Assert.Equal("application/problem+json", throttled.Content.Headers.ContentType?.MediaType);
        Assert.True(throttled.Headers.Contains("Retry-After"));
        CsrfOriginAndCookieSecurityTests.AssertAsvsL2SecurityHeaders(throttled, out _);

        host.Clock.Advance(TimeSpan.FromSeconds(61));
        using HttpResponseMessage recovered = await client.GetAsync(new Uri("/bff/login?returnUrl=/", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.Redirect, recovered.StatusCode);
    }

    [Theory]
    [InlineData("/bff/api/identity/otp", "Bff:RateLimiting:Otp:PermitLimit", "Bff:RateLimiting:Otp:WindowSeconds")]
    [InlineData("/bff/api/v1/ordering/checkout", "Bff:RateLimiting:Checkout:PermitLimit", "Bff:RateLimiting:Checkout:WindowSeconds")]
    public async Task BffOtpAndCheckoutRateLimits_Enforce429BeforeProxying(
        string path,
        string permitConfigKey,
        string windowConfigKey)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using SecurityBffHost host = new(new Dictionary<string, string?>
        {
            [permitConfigKey] = "2",
            [windowConfigKey] = "60",
        });
        using HttpClient client = host.CreateBffClient();

        for (int i = 0; i < 2; i++)
        {
            using HttpRequestMessage allowedReq = CreateTrustedPost(path);
            using HttpResponseMessage allowedResp = await client.SendAsync(allowedReq, ct);
            Assert.Equal(HttpStatusCode.OK, allowedResp.StatusCode);
        }

        using HttpRequestMessage blockedReq = CreateTrustedPost(path);
        using HttpResponseMessage blockedResp = await client.SendAsync(blockedReq, ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, blockedResp.StatusCode);
        Assert.Equal("application/problem+json", blockedResp.Content.Headers.ContentType?.MediaType);
        Assert.True(blockedResp.Headers.Contains("Retry-After"));
        Assert.Equal(2, host.DownstreamApi.CapturedRequests.Count);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RedisBffRateLimitStore_EnforcesAtomicLuaFixedWindowAgainstLiveRedisContainer()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using RedisContainer container = new RedisBuilder("redis:7.4-alpine").Build();
        await container.StartAsync(ct);

        await using ConnectionMultiplexer multiplexer = await ConnectionMultiplexer.ConnectAsync(container.GetConnectionString());
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        IOptions<BffOptions> options = Options.Create(new BffOptions());
        RedisBffRateLimitStore store = new(multiplexer, clock, options);

        BffRateLimitDecision first = await store.EvaluateAsync("checkout", "127.0.0.1:sess", 2, TimeSpan.FromSeconds(60), ct);
        BffRateLimitDecision second = await store.EvaluateAsync("checkout", "127.0.0.1:sess", 2, TimeSpan.FromSeconds(60), ct);
        BffRateLimitDecision third = await store.EvaluateAsync("checkout", "127.0.0.1:sess", 2, TimeSpan.FromSeconds(60), ct);

        Assert.True(first.IsAllowed);
        Assert.Equal(1, first.Remaining);
        Assert.True(second.IsAllowed);
        Assert.Equal(0, second.Remaining);
        Assert.False(third.IsAllowed);
        Assert.Equal(0, third.Remaining);
        Assert.True(third.RetryAfterSeconds is >= 1 and <= 60);

        clock.Advance(TimeSpan.FromSeconds(61));
        BffRateLimitDecision nextWindow = await store.EvaluateAsync("checkout", "127.0.0.1:sess", 2, TimeSpan.FromSeconds(60), ct);
        Assert.True(nextWindow.IsAllowed);
        Assert.Equal(1, nextWindow.Remaining);
    }

    private static HttpRequestMessage CreateTrustedPost(string path)
    {
        HttpRequestMessage request = new(HttpMethod.Post, new Uri(path, UriKind.Relative))
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-CSRF", "1");
        request.Headers.Add("Origin", SecurityBffHost.TrustedOrigin);
        return request;
    }

    private static string ComputeHmacSha512Hex(string secret, string payload)
    {
        byte[] hash = HMACSHA512.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexStringLower(hash);
    }

    private static string ComputeHmacSha256Hex(string secret, string payload)
    {
        byte[] hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexStringLower(hash);
    }
}
