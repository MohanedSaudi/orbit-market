using System.Net;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Tests.TestDoubles;
using Orbit.Modules.Identity.Infrastructure.Keycloak;

namespace Orbit.Modules.Identity.Application.Tests.Keycloak;

public sealed class KeycloakAdminClientAclTests
{
    [Fact]
    public async Task GrantRole_AcquiresAndCachesClientCredentialsToken_AndSendsRoleMapping()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        int tokenRequests = 0;
        int roleMappingsPosted = 0;

        using StubHttpMessageHandler stubHandler = new((request, _) =>
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/protocol/openid-connect/token", StringComparison.Ordinal))
            {
                tokenRequests++;
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"access_token":"tok-1","expires_in":300}"""));
            }

            if (request.Method == HttpMethod.Get && path.EndsWith("/admin/realms/orbit/roles/VendorOwner", StringComparison.Ordinal))
            {
                Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
                Assert.Equal("tok-1", request.Headers.Authorization?.Parameter);
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"id":"role-id-vo","name":"VendorOwner"}"""));
            }

            if (request.Method == HttpMethod.Post && path.EndsWith("/admin/realms/orbit/users/kc-u-1/role-mappings/realm", StringComparison.Ordinal))
            {
                roleMappingsPosted++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using KeycloakAdminTokenCache tokenCache = new();
        using HttpClient httpClient = CreateResilientClient(stubHandler, timeProvider);
        KeycloakAdminClient client = new(
            httpClient,
            CreateOptions(),
            timeProvider,
            tokenCache,
            NullLogger<KeycloakAdminClient>.Instance);

        Result first = await client.GrantRealmRoleAsync("kc-u-1", "VendorOwner", ct);
        Assert.True(first.IsSuccess);

        // Advance within token lifetime: cached token must be reused.
        timeProvider.Advance(TimeSpan.FromSeconds(120));
        Result second = await client.GrantRealmRoleAsync("kc-u-1", "VendorOwner", ct);
        Assert.True(second.IsSuccess);

        Assert.Equal(1, tokenRequests);
        Assert.Equal(2, roleMappingsPosted);

        // Advance past expiry safety buffer: token must refresh.
        timeProvider.Advance(TimeSpan.FromSeconds(200));
        Result third = await client.GrantRealmRoleAsync("kc-u-1", "VendorOwner", ct);
        Assert.True(third.IsSuccess);
        Assert.Equal(2, tokenRequests);
    }

    [Fact]
    public async Task SetUserEnabled_Transient503_RetriesWithBackoff_AndSucceeds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        int putAttempts = 0;

        using StubHttpMessageHandler stubHandler = new((request, _) =>
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/protocol/openid-connect/token", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"access_token":"tok-retry","expires_in":300}"""));
            }

            if (request.Method == HttpMethod.Put && path.EndsWith("/admin/realms/orbit/users/kc-u-503", StringComparison.Ordinal))
            {
                putAttempts++;
                if (putAttempts < 3)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using KeycloakAdminTokenCache tokenCache = new();
        using HttpClient httpClient = CreateResilientClient(stubHandler, timeProvider);
        KeycloakAdminClient client = new(
            httpClient,
            CreateOptions(),
            timeProvider,
            tokenCache,
            NullLogger<KeycloakAdminClient>.Instance);

        Result result = await client.SetUserEnabledAsync("kc-u-503", enabled: false, ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(3, putAttempts);
    }

    [Fact]
    public async Task RevokeRole_MapsNotFoundAndPersistent503ToCleanDomainErrors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));

        using StubHttpMessageHandler stubHandler = new((request, _) =>
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/protocol/openid-connect/token", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"access_token":"tok-err","expires_in":300}"""));
            }

            if (path.EndsWith("/admin/realms/orbit/roles/MissingRole", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            if (path.EndsWith("/admin/realms/orbit/users/kc-u-down", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest));
        });

        using KeycloakAdminTokenCache tokenCache = new();
        using HttpClient httpClient = CreateResilientClient(stubHandler, timeProvider);
        KeycloakAdminClient client = new(
            httpClient,
            CreateOptions(),
            timeProvider,
            tokenCache,
            NullLogger<KeycloakAdminClient>.Instance);

        Result missingRole = await client.RevokeRealmRoleAsync("kc-u-1", "MissingRole", ct);
        Assert.True(missingRole.IsFailure);
        Assert.Equal(ErrorType.NotFound, missingRole.Error.Type);

        Result persistent503 = await client.SetUserEnabledAsync("kc-u-down", enabled: false, ct);
        Assert.True(persistent503.IsFailure);
        Assert.Equal(ErrorType.Failure, persistent503.Error.Type);
    }

    private static IOptions<KeycloakOptions> CreateOptions() =>
        Options.Create(new KeycloakOptions
        {
            BaseUrl = "http://keycloak.test",
            Realm = "orbit",
            AdminClientId = "orbit-admin",
            AdminClientSecret = "super-secret",
            AdminRequestTimeout = TimeSpan.FromSeconds(5),
            AdminRetryCount = 3,
            AdminRetryBaseDelay = TimeSpan.FromMilliseconds(1),
            TokenExpirySafetyBuffer = TimeSpan.FromSeconds(30)
        });

    private static HttpClient CreateResilientClient(HttpMessageHandler inner, TimeProvider timeProvider)
    {
        KeycloakResilienceHandler resilienceHandler = new(
            CreateOptions(),
            timeProvider,
            NullLogger<KeycloakResilienceHandler>.Instance)
        {
            InnerHandler = inner
        };

        return new HttpClient(resilienceHandler, disposeHandler: true);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, string json) =>
        new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
