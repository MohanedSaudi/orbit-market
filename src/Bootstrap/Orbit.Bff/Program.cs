using System.Collections.Concurrent;
using System.Net;

using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

using Orbit.Bff.Authentication;
using Orbit.Bff.Impersonation;
using Orbit.Bff.Observability;
using Orbit.Bff.Proxy;
using Orbit.Bff.Security;
using Orbit.Bff.Sessions;
using Orbit.ServiceDefaults;

using StackExchange.Redis;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.AddBffObservability();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddProblemDetails();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    IConfigurationSection fwd = builder.Configuration.GetSection("ForwardedHeaders");
    options.ForwardLimit = fwd.GetValue<int?>("ForwardLimit") ?? 1;
    foreach (string proxy in fwd.GetSection("KnownProxies").Get<string[]>() ?? [])
    {
        if (IPAddress.TryParse(proxy, out IPAddress? ip))
        {
            options.KnownProxies.Add(ip);
        }
    }

    foreach (string network in fwd.GetSection("KnownNetworks").Get<string[]>() ?? [])
    {
        if (System.Net.IPNetwork.TryParse(network, out System.Net.IPNetwork parsed))
        {
            options.KnownIPNetworks.Add(parsed);
        }
    }
});

builder.Services.Configure<BffOptions>(builder.Configuration.GetSection(BffOptions.SectionName));
builder.Services.Configure<BffSessionOptions>(builder.Configuration.GetSection($"{BffOptions.SectionName}:Session"));

string? redisConnectionString = builder.Configuration.GetConnectionString("redis");
IDataProtectionBuilder dataProtection = builder.Services
    .AddDataProtection()
    .SetApplicationName("Orbit.Bff");

if (!string.IsNullOrWhiteSpace(redisConnectionString))
{
    ConfigurationOptions redisConfig = ConfigurationOptions.Parse(redisConnectionString);
    redisConfig.AbortOnConnectFail = false;
    ConnectionMultiplexer redisMultiplexer = ConnectionMultiplexer.Connect(redisConfig);

    builder.Services.AddSingleton<IConnectionMultiplexer>(redisMultiplexer);
    builder.Services.AddSingleton<IBffSessionBackend, RedisBffSessionBackend>();
    builder.Services.AddSingleton<IBffRateLimitStore, RedisBffRateLimitStore>();
    builder.Services.AddSingleton<IImpersonationAuditStream, RedisImpersonationAuditStream>();
    dataProtection.PersistKeysToStackExchangeRedis(redisMultiplexer, "orbit:bff:dataprotection-keys");
}
else if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<IBffSessionBackend, DevelopmentInMemorySessionBackend>();
    builder.Services.AddSingleton<IBffRateLimitStore, InMemoryBffRateLimitStore>();
    builder.Services.AddSingleton<IImpersonationAuditStream, InMemoryImpersonationAuditStream>();
}
else
{
    throw new InvalidOperationException("ConnectionStrings:redis is required for Orbit.Bff outside Development.");
}

builder.Services.AddSingleton<RedisTicketStore>();
builder.Services.AddSingleton<ITicketStore>(sp => sp.GetRequiredService<RedisTicketStore>());
builder.Services.AddSingleton<BffTokenRefreshService>();
builder.Services.AddSingleton<ImpersonationTokenService>();
builder.Services.AddSingleton<BffSecurityHeadersMiddleware>();
builder.Services.AddSingleton<BffCsrfMiddleware>();
builder.Services.AddSingleton<BffRateLimitMiddleware>();
builder.Services.AddSingleton<BffImpersonationMiddleware>();
builder.Services.AddSingleton<BffTokenResolutionMiddleware>();
builder.Services.AddSingleton<BffBearerTokenTransform>();

builder.Services.AddHttpClient("BffOidcToken");
builder.Services.AddHttpClient("OrbitApiBackchannel")
    .AddServiceDiscovery();

builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
})
.AddCookie(CookieAuthenticationDefaults.AuthenticationScheme)
.AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, _ => { });

builder.Services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
    .Configure<ITicketStore, TimeProvider, IOptions<BffOptions>>((options, ticketStore, timeProvider, bffOptions) =>
    {
        BffSessionOptions session = bffOptions.Value.Session;

        options.Cookie.Name = session.CookieName;
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.Path = "/";
        options.Cookie.Domain = null;
        options.Cookie.IsEssential = true;
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromMinutes(session.IdleTimeoutMinutes);
        options.SessionStore = ticketStore;
        options.TimeProvider = timeProvider;

        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };

        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });

builder.Services.AddOptions<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme)
    .Configure<IOptions<BffOptions>, TimeProvider>((options, bffOptions, timeProvider) =>
    {
        BffOidcOptions oidc = bffOptions.Value.Oidc;

        options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.Authority = oidc.Authority;
        options.ClientId = oidc.ClientId;
        options.ClientSecret = oidc.ClientSecret;
        options.RequireHttpsMetadata = oidc.RequireHttpsMetadata;
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.ResponseMode = OpenIdConnectResponseMode.Query;
        options.UsePkce = true;
        options.SaveTokens = true;
        options.MapInboundClaims = false;
        options.GetClaimsFromUserInfoEndpoint = false;
        options.TimeProvider = timeProvider;

        options.Scope.Clear();
        foreach (string scope in oidc.Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            options.Scope.Add(scope);
        }

        options.CorrelationCookie.HttpOnly = true;
        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.IsEssential = true;

        options.NonceCookie.HttpOnly = true;
        options.NonceCookie.SecurePolicy = CookieSecurePolicy.Always;
        options.NonceCookie.SameSite = SameSiteMode.Lax;
        options.NonceCookie.IsEssential = true;

        options.TokenValidationParameters.NameClaimType = "name";
        options.TokenValidationParameters.RoleClaimType = "roles";
        options.TokenValidationParameters.LifetimeValidator = (notBefore, expires, _, _) =>
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            TimeSpan skew = TimeSpan.FromMinutes(2);
            bool validNotBefore = notBefore is null || notBefore.Value <= now.Add(skew).UtcDateTime;
            bool validExpires = expires is not null && expires.Value >= now.Subtract(skew).UtcDateTime;
            return validNotBefore && validExpires;
        };

        options.Events.OnRedirectToIdentityProvider = context =>
        {
            if (context.Properties.Items.TryGetValue(BffAuthConstants.AcrValuesItem, out string? acrValues) &&
                !string.IsNullOrWhiteSpace(acrValues))
            {
                context.ProtocolMessage.AcrValues = acrValues;
            }

            if (context.Properties.Items.TryGetValue(BffAuthConstants.MaxAgeItem, out string? maxAge) &&
                !string.IsNullOrWhiteSpace(maxAge))
            {
                context.ProtocolMessage.MaxAge = maxAge;
            }

            return Task.CompletedTask;
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddServiceDiscovery();

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver()
    .AddTransforms(transformBuilderContext =>
    {
        BffBearerTokenTransform bearerTransform =
            transformBuilderContext.Services.GetRequiredService<BffBearerTokenTransform>();
        transformBuilderContext.RequestTransforms.Add(bearerTransform);
    });

WebApplication app = builder.Build();

app.UseForwardedHeaders();
app.UseBffObservability();
app.UseMiddleware<BffSecurityHeadersMiddleware>();
app.UseMiddleware<BffCsrfMiddleware>();
app.UseMiddleware<BffRateLimitMiddleware>();
app.UseAuthentication();
app.UseMiddleware<BffImpersonationMiddleware>();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapBffEndpoints();
app.MapBffImpersonationEndpoints();
app.MapReverseProxy(proxyPipeline =>
{
    proxyPipeline.UseMiddleware<BffTokenResolutionMiddleware>();
});

app.Run();

public partial class Program;

internal sealed class DevelopmentInMemorySessionBackend : IBffSessionBackend
{
    private readonly ConcurrentDictionary<string, byte[]> _tickets = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, HashSet<string>> _sidIndex = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _revokedSids = new(StringComparer.Ordinal);
    private readonly Lock _indexSync = new();

    public Task<byte[]?> GetTicketAsync(string key, CancellationToken cancellationToken)
    {
        _tickets.TryGetValue(key, out byte[]? value);
        return Task.FromResult(value);
    }

    public Task SetTicketAsync(string key, byte[] protectedTicket, TimeSpan ttl, string? oidcSessionId, CancellationToken cancellationToken)
    {
        _tickets[key] = protectedTicket;
        if (!string.IsNullOrWhiteSpace(oidcSessionId))
        {
            lock (_indexSync)
            {
                HashSet<string> keys = _sidIndex.GetOrAdd(oidcSessionId, static _ => new HashSet<string>(StringComparer.Ordinal));
                keys.Add(key);
            }
        }

        return Task.CompletedTask;
    }

    public Task RemoveTicketAsync(string key, CancellationToken cancellationToken)
    {
        _tickets.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> RemoveByOidcSessionIdAsync(string oidcSessionId, CancellationToken cancellationToken)
    {
        List<string> removed = [];
        lock (_indexSync)
        {
            if (_sidIndex.TryRemove(oidcSessionId, out HashSet<string>? keys))
            {
                foreach (string key in keys)
                {
                    if (_tickets.TryRemove(key, out _))
                    {
                        removed.Add(key);
                    }
                }
            }
        }

        return Task.FromResult<IReadOnlyList<string>>(removed);
    }

    public Task MarkOidcSessionRevokedAsync(string oidcSessionId, TimeSpan ttl, CancellationToken cancellationToken)
    {
        _revokedSids[oidcSessionId] = true;
        return Task.CompletedTask;
    }

    public Task<bool> IsOidcSessionRevokedAsync(string oidcSessionId, CancellationToken cancellationToken)
    {
        return Task.FromResult(_revokedSids.ContainsKey(oidcSessionId));
    }

    public Task<IAsyncDisposable?> TryAcquireRefreshLockAsync(string key, TimeSpan ttl, CancellationToken cancellationToken)
    {
        return Task.FromResult<IAsyncDisposable?>(new NoOpDisposable());
    }

    private sealed class NoOpDisposable : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
