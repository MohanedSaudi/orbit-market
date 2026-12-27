using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Orbit.Api.Middleware;
using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Idempotency;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Identity.Presentation;

namespace Orbit.Api.Tests;

public sealed class ForwardedHeadersAndPerIpRateLimitTests
{
    private const string ImpersonationSecret = "orbit-api-impersonation-hmac-test-secret-2026!";

    [Fact]
    public async Task OrbitApi_HonorsForwardedHeadersFromTrustedProxy_AndPartitionsRegistrationRateLimitPerIp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ApiEdgeSecurityFactory factory = new(trustedProxyIp: "10.0.0.10");

        string body = JsonSerializer.Serialize(new
        {
            email = "buyer@orbit.eg",
            password = "StrongPassword!123",
            displayName = "Orbit Buyer",
        });

        // Client A behind trusted proxy exhausts the 10/min registration limit.
        for (int i = 0; i < 10; i++)
        {
            HttpContext ctx = await SendRegistrationAsync(factory.Server, "10.0.0.10", "198.51.100.10", "https", body, ct);
            Assert.Equal(StatusCodes.Status202Accepted, ctx.Response.StatusCode);
            Assert.Equal("https", ctx.Request.Scheme);
            Assert.Equal("198.51.100.10", ctx.Connection.RemoteIpAddress?.ToString());
        }

        // 11th request from Client A is rate limited (429).
        HttpContext throttled = await SendRegistrationAsync(factory.Server, "10.0.0.10", "198.51.100.10", "https", body, ct);
        Assert.Equal(StatusCodes.Status429TooManyRequests, throttled.Response.StatusCode);

        // Client B from another forwarded IP succeeds independently.
        HttpContext clientB = await SendRegistrationAsync(factory.Server, "10.0.0.10", "198.51.100.20", "https", body, ct);
        Assert.Equal(StatusCodes.Status202Accepted, clientB.Response.StatusCode);
        Assert.Equal("198.51.100.20", clientB.Connection.RemoteIpAddress?.ToString());

        // Untrusted remote IP cannot spoof X-Forwarded-For to bypass or hijack Client A's bucket.
        HttpContext untrusted = await SendRegistrationAsync(factory.Server, "203.0.113.99", "198.51.100.10", "https", body, ct);
        Assert.Equal(StatusCodes.Status202Accepted, untrusted.Response.StatusCode);
        Assert.Equal("203.0.113.99", untrusted.Connection.RemoteIpAddress?.ToString());
    }

    [Fact]
    public async Task PostgresIdempotencyStore_Uses60sInProgressLease_AndExtendsToTtlOnComplete()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        ManualClock clock = new(now);
        RecordingDbConnectionFactory dbFactory = new();

        IdempotencyOptions options = new();
        Assert.Equal(TimeSpan.FromSeconds(60), options.InProgressTimeout);

        PostgresIdempotencyStore store = new(dbFactory, "ordering", clock, options);
        IdempotencyRequest request = new("ordering:checkout", "idem-lease-1", "hash-abc");

        IdempotencyEntry<Result> begin = await store.TryBeginAsync<Result>(request, ct);
        Assert.Equal(IdempotencyStatus.Started, begin.Status);
        Assert.Equal(now.AddSeconds(60), dbFactory.LastExpiresAt);

        clock.Advance(TimeSpan.FromSeconds(5));
        await store.CompleteAsync(request, begin.ReservationId, Result.Success(), ct);
        Assert.Equal(now.AddSeconds(5).AddHours(24), dbFactory.LastExpiresAt);
    }

    [Fact]
    public async Task ImpersonationMiddleware_PermitsActorAuthorizedStopEndpoint_WithSupportRoleIntact()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        ManualClock clock = new(now);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.Configure<ApiImpersonationOptions>(o => o.SigningSecret = ImpersonationSecret);
        builder.Services.AddSingleton<ImpersonationMiddleware>();
        builder.Services.AddAuthentication(HeaderAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>(HeaderAuthHandler.SchemeName, _ => { });
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(IdentityPolicies.SupportImpersonator, p => p.RequireRole("Support", "SupportAgent", "SeniorSupport", "Admin"));

        await using WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseMiddleware<ImpersonationMiddleware>();
        app.UseAuthorization();
        app.MapPost("/api/v1/identity/impersonation/stop", (ClaimsPrincipal user) =>
            Results.Ok(new { sub = user.FindFirstValue("sub"), isSupport = user.IsInRole("Support") }))
            .RequireAuthorization(IdentityPolicies.SupportImpersonator);

        await app.StartAsync(ct);
        using HttpClient client = app.GetTestClient();

        SymmetricSecurityKey key = new(Encoding.UTF8.GetBytes(ImpersonationSecret));
        string token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = ImpersonationMiddlewareDefaults.Issuer,
            Audience = ImpersonationMiddlewareDefaults.Audience,
            NotBefore = now.UtcDateTime,
            IssuedAt = now.UtcDateTime,
            Expires = now.AddMinutes(10).UtcDateTime,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["sub"] = "kc-buyer-42",
                ["subject_id"] = "kc-buyer-42",
                ["user_id"] = Guid.CreateVersion7(now).ToString("D"),
                ["actor_id"] = "kc-support-1",
                ["jti"] = Guid.CreateVersion7(now).ToString("D"),
            },
        });

        using HttpRequestMessage stopReq = new(HttpMethod.Post, "/api/v1/identity/impersonation/stop");
        stopReq.Headers.Add(HeaderAuthHandler.SubHeader, "kc-support-1");
        stopReq.Headers.Add(HeaderAuthHandler.RoleHeader, "Support");
        stopReq.Headers.Add(ImpersonationMiddlewareDefaults.TokenHeaderName, token);

        using HttpResponseMessage stopResp = await client.SendAsync(stopReq, ct);
        Assert.Equal(HttpStatusCode.OK, stopResp.StatusCode);

        using JsonDocument doc = JsonDocument.Parse(await stopResp.Content.ReadAsStringAsync(ct));
        Assert.Equal("kc-support-1", doc.RootElement.GetProperty("sub").GetString());
        Assert.True(doc.RootElement.GetProperty("isSupport").GetBoolean());
    }

    [Fact]
    public async Task FulfillmentShipmentEndpoint_ResolvesUserIdClaim_WhenSubIsNonGuidKeycloakSubject()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ApiEdgeSecurityFactory factory = new(trustedProxyIp: "10.0.0.10", useStubAuth: true);
        using HttpClient client = factory.CreateClient();

        Guid userId = Guid.CreateVersion7();
        Guid shipmentId = Guid.CreateVersion7();
        using HttpRequestMessage req = new(HttpMethod.Get, $"/api/v1/fulfillment/shipments/{shipmentId:D}/tracking");
        req.Headers.Add(HeaderAuthHandler.SubHeader, "kc-buyer-subject-not-a-guid");
        req.Headers.Add(HeaderAuthHandler.UserIdHeader, userId.ToString("D"));
        req.Headers.Add(HeaderAuthHandler.RoleHeader, "Buyer");

        using HttpResponseMessage resp = await client.SendAsync(req, ct);
        Assert.NotEqual(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    private static Task<HttpContext> SendRegistrationAsync(
        TestServer server,
        string remoteIp,
        string forwardedFor,
        string forwardedProto,
        string jsonBody,
        CancellationToken ct) =>
        server.SendAsync(ctx =>
        {
            ctx.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
            ctx.Features.Set<IHttpRequestBodyDetectionFeature>(new AlwaysHasBodyFeature());
            ctx.Request.Method = HttpMethods.Post;
            ctx.Request.Scheme = "http";
            ctx.Request.Host = new HostString("api.orbit.local");
            ctx.Request.Path = "/api/v1/identity/profiles/register";
            ctx.Request.Headers["X-Forwarded-For"] = forwardedFor;
            ctx.Request.Headers["X-Forwarded-Proto"] = forwardedProto;
            ctx.Request.ContentType = "application/json";
            byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
            ctx.Request.Body = new MemoryStream(bytes);
            ctx.Request.ContentLength = bytes.Length;
        }, ct);

    private sealed class ApiEdgeSecurityFactory(string trustedProxyIp, bool useStubAuth = false)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:orbit", "Host=127.0.0.1;Port=5432;Database=orbit_edge_test;Username=orbit;Password=orbit");
            builder.UseSetting("ConnectionStrings:redis", "127.0.0.1:6379,abortConnect=false,connectTimeout=100");
            builder.UseSetting("ForwardedHeaders:KnownProxies:0", trustedProxyIp);
            builder.UseSetting("ForwardedHeaders:ForwardLimit", "1");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IRevocationCheckStore>();
                services.AddSingleton<IRevocationCheckStore, DevelopmentNoOpRevocationCheckStore>();
                services.RemoveAll<IDispatcher>();
                services.AddScoped<IDispatcher, StubAcceptingDispatcher>();

                if (useStubAuth)
                {
                    services.AddAuthentication(options =>
                    {
                        options.DefaultAuthenticateScheme = HeaderAuthHandler.SchemeName;
                        options.DefaultChallengeScheme = HeaderAuthHandler.SchemeName;
                    }).AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>(HeaderAuthHandler.SchemeName, _ => { });
                }
            });
        }
    }

    private sealed class AlwaysHasBodyFeature : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }

    private sealed class StubAcceptingDispatcher : IDispatcher
    {
        public Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
            where TResponse : Result
        {
            Type responseType = typeof(TResponse);
            if (responseType.IsGenericType && responseType.GetGenericTypeDefinition() == typeof(Result<>))
            {
                Type valueType = responseType.GetGenericArguments()[0];
                object value = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(valueType);
                object result = typeof(Result).GetMethod(nameof(Result.Success), 1, [Type.MakeGenericMethodParameter(0)])!
                    .MakeGenericMethod(valueType)
                    .Invoke(null, [value])!;
                return Task.FromResult((TResponse)result);
            }

            return Task.FromResult((TResponse)(object)Result.Success());
        }

        public Task PublishAsync<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification => Task.CompletedTask;

        public Task<Result> SendAsync(object request, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }

        public Task PublishAsync(object notification, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }
    }

    private sealed class HeaderAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "TestHeaderAuth";
        public const string SubHeader = "X-Test-Sub";
        public const string UserIdHeader = "X-Test-UserId";
        public const string RoleHeader = "X-Test-Role";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(SubHeader, out var sub) || string.IsNullOrWhiteSpace(sub))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new Claim("sub", sub.ToString())];
            if (Request.Headers.TryGetValue(UserIdHeader, out var uid) && !string.IsNullOrWhiteSpace(uid))
            {
                claims.Add(new Claim("user_id", uid.ToString()));
            }

            if (Request.Headers.TryGetValue(RoleHeader, out var role) && !string.IsNullOrWhiteSpace(role))
            {
                claims.Add(new Claim(ClaimTypes.Role, role.ToString()));
            }

            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName)));
        }
    }

    private sealed class ManualClock(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _now = initialUtc;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private sealed class RecordingDbConnectionFactory : IDbConnectionFactory
    {
        public DateTimeOffset? LastExpiresAt { get; private set; }

        public ValueTask<DbConnection> OpenReadConnectionAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<DbConnection>(new RecordingDbConnection(this));

        public ValueTask<DbConnection> OpenWriteConnectionAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<DbConnection>(new RecordingDbConnection(this));

        internal void Capture(DbParameterCollection parameters)
        {
            foreach (DbParameter p in parameters)
            {
                if (string.Equals(p.ParameterName.TrimStart('@'), "ExpiresAt", StringComparison.OrdinalIgnoreCase) &&
                    p.Value is DateTimeOffset dto)
                {
                    LastExpiresAt = dto;
                }
            }
        }

        private sealed class RecordingDbConnection(RecordingDbConnectionFactory owner) : DbConnection
        {
            [AllowNull]
            public override string ConnectionString { get; set; } = string.Empty;
            public override string Database => "orbit";
            public override string DataSource => "fake";
            public override string ServerVersion => "16";
            public override ConnectionState State => ConnectionState.Open;
            public override void ChangeDatabase(string databaseName) { }
            public override void Close() { }
            public override void Open() { }
            protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
            protected override DbCommand CreateDbCommand() => new RecordingDbCommand(owner, this);
        }

        private sealed class RecordingDbCommand(RecordingDbConnectionFactory owner, DbConnection conn) : DbCommand
        {
            private readonly RecordingParameterCollection _parameters = [];
            [AllowNull]
            public override string CommandText { get; set; } = string.Empty;
            public override int CommandTimeout { get; set; }
            public override CommandType CommandType { get; set; }
            public override bool DesignTimeVisible { get; set; }
            public override UpdateRowSource UpdatedRowSource { get; set; }
            protected override DbConnection? DbConnection { get; set; } = conn;
            protected override DbParameterCollection DbParameterCollection => _parameters;
            protected override DbTransaction? DbTransaction { get; set; }
            public override void Cancel() { }
            public override int ExecuteNonQuery() { owner.Capture(_parameters); return 1; }
            public override object? ExecuteScalar() { owner.Capture(_parameters); return Guid.CreateVersion7(); }
            public override void Prepare() { }
            protected override DbParameter CreateDbParameter() => new RecordingParameter();
            protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
            {
                owner.Capture(_parameters);
                Guid id = Guid.CreateVersion7();
                foreach (DbParameter p in _parameters)
                {
                    if (string.Equals(p.ParameterName.TrimStart('@'), "Id", StringComparison.OrdinalIgnoreCase) && p.Value is Guid g)
                    {
                        id = g;
                    }
                }

                DataTable table = new();
                table.Columns.Add("id", typeof(Guid));
                table.Rows.Add(id);
                return table.CreateDataReader();
            }
        }

        private sealed class RecordingParameter : DbParameter
        {
            public override DbType DbType { get; set; }
            public override ParameterDirection Direction { get; set; }
            public override bool IsNullable { get; set; }
            [AllowNull]
            public override string ParameterName { get; set; } = string.Empty;
            public override int Size { get; set; }
            [AllowNull]
            public override string SourceColumn { get; set; } = string.Empty;
            public override bool SourceColumnNullMapping { get; set; }
            public override object? Value { get; set; }
            public override void ResetDbType() { }
        }

        private sealed class RecordingParameterCollection : DbParameterCollection
        {
            private readonly List<DbParameter> _items = [];
            public override int Count => _items.Count;
            public override object SyncRoot => _items;
            public override int Add(object value) { _items.Add((DbParameter)value); return _items.Count - 1; }
            public override void AddRange(Array values) { foreach (object v in values) _items.Add((DbParameter)v); }
            public override void Clear() => _items.Clear();
            public override bool Contains(object value) => _items.Contains((DbParameter)value);
            public override bool Contains(string value) => IndexOf(value) >= 0;
            public override void CopyTo(Array array, int index) => ((System.Collections.ICollection)_items).CopyTo(array, index);
            public override System.Collections.IEnumerator GetEnumerator() => _items.GetEnumerator();
            public override int IndexOf(object value) => _items.IndexOf((DbParameter)value);
            public override int IndexOf(string parameterName) => _items.FindIndex(p => p.ParameterName == parameterName);
            public override void Insert(int index, object value) => _items.Insert(index, (DbParameter)value);
            public override void Remove(object value) => _items.Remove((DbParameter)value);
            public override void RemoveAt(int index) => _items.RemoveAt(index);
            public override void RemoveAt(string parameterName) { int i = IndexOf(parameterName); if (i >= 0) _items.RemoveAt(i); }
            protected override DbParameter GetParameter(int index) => _items[index];
            protected override DbParameter GetParameter(string parameterName) => _items[IndexOf(parameterName)];
            protected override void SetParameter(int index, DbParameter value) => _items[index] = value;
            protected override void SetParameter(string parameterName, DbParameter value) => _items[IndexOf(parameterName)] = value;
        }
    }
}
