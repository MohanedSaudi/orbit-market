using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.Api.Admin;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.Modules.Identity.Presentation;

using RabbitMQ.Client;

using Testcontainers.RabbitMq;

namespace Orbit.Api.Tests;

public sealed class DlqReplayEndpointTests
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReplayDlq_RejectsUnauthenticatedAndNonAdminCallers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using DlqTestHost host = await DlqTestHost.CreateAsync(FixedUtcNow, ct);

        using HttpResponseMessage unauth = await host.PostReplayAsync(
            new DlqReplayRequest("ordering.on-vendors", 5, "Retry"),
            role: null,
            actorId: null,
            ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        foreach (string nonAdminRole in new[] { "Buyer", "VendorOwner", "Finance" })
        {
            using HttpResponseMessage forbidden = await host.PostReplayAsync(
                new DlqReplayRequest("ordering.on-vendors", 5, "Retry"),
                role: nonAdminRole,
                actorId: Guid.CreateVersion7().ToString("D"),
                ct);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        Assert.Empty(host.ReplayService.Calls);
    }

    [Fact]
    public async Task ReplayDlq_ValidatesQueueNameAndMaxMessages_ReturningProblemDetails()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using DlqTestHost host = await DlqTestHost.CreateAsync(FixedUtcNow, ct);
        string adminId = Guid.CreateVersion7().ToString("D");

        using HttpResponseMessage emptyQueue = await host.PostReplayAsync(
            new DlqReplayRequest("   ", 5, "Test"),
            role: "Admin",
            actorId: adminId,
            ct);
        Assert.Equal(HttpStatusCode.BadRequest, emptyQueue.StatusCode);
        ProblemDetails? emptyProblem = await emptyQueue.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(emptyProblem);
        Assert.Equal(400, emptyProblem.Status);

        using HttpResponseMessage invalidQueue = await host.PostReplayAsync(
            new DlqReplayRequest("invalid queue/name!", 5, "Test"),
            role: "Admin",
            actorId: adminId,
            ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalidQueue.StatusCode);

        using HttpResponseMessage outOfRangeCount = await host.PostReplayAsync(
            new DlqReplayRequest("ordering.on-vendors", 0, "Test"),
            role: "Admin",
            actorId: adminId,
            ct);
        Assert.Equal(HttpStatusCode.BadRequest, outOfRangeCount.StatusCode);

        Assert.Empty(host.ReplayService.Calls);
    }

    [Fact]
    public async Task ReplayDlq_WhenAdminReplaysMessages_RecordsStructuredAuditLogWithActorIdAndRepublishes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using DlqTestHost host = await DlqTestHost.CreateAsync(FixedUtcNow, ct);
        string adminActorId = Guid.CreateVersion7().ToString("D");
        string msg1Id = Guid.CreateVersion7().ToString("D");
        string msg2Id = Guid.CreateVersion7().ToString("D");

        host.ReplayService.NextResult = Result.Success(new DlqReplayResult(
            QueueName: "ordering.on-vendors",
            DlqQueueName: "ordering.on-vendors.dlq",
            ReplayedMessages:
            [
                new ReplayedDlqMessageDto(msg1Id, "vendors.vendor-suspended", "corr-1"),
                new ReplayedDlqMessageDto(msg2Id, "vendors.vendor-reinstated", "corr-2"),
            ]));

        using HttpResponseMessage response = await host.PostReplayAsync(
            new DlqReplayRequest("ordering.on-vendors", MaxMessages: 10, Reason: "Downstream DB recovered"),
            role: "Admin",
            actorId: adminActorId,
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        DlqReplayResponse? body = await response.Content.ReadFromJsonAsync<DlqReplayResponse>(ct);
        Assert.NotNull(body);
        Assert.Equal("ordering.on-vendors", body.QueueName);
        Assert.Equal("ordering.on-vendors.dlq", body.DlqQueueName);
        Assert.Equal(adminActorId, body.ActorId);
        Assert.Equal(2, body.ReplayedCount);
        Assert.Equal(FixedUtcNow, body.ReplayedAtUtc);
        Assert.Equal(2, body.ReplayedMessages.Count);

        DlqReplayCommand call = Assert.Single(host.ReplayService.Calls);
        Assert.Equal("ordering.on-vendors", call.QueueName);
        Assert.Equal(10, call.MaxMessages);
        Assert.Equal(adminActorId, call.ActorId);
        Assert.Equal("Downstream DB recovered", call.Reason);

        IReadOnlyList<CapturedLogEntry> auditLogs = host.LoggerProvider.Entries
            .Where(e => e.Category.Contains("DlqReplay", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(auditLogs);
        Assert.Contains(auditLogs, e =>
            e.FormattedMessage.Contains(adminActorId, StringComparison.Ordinal)
            && e.FormattedMessage.Contains("ordering.on-vendors", StringComparison.Ordinal));
        Assert.Contains(auditLogs, e =>
            e.FormattedMessage.Contains(adminActorId, StringComparison.Ordinal)
            && e.FormattedMessage.Contains(msg1Id, StringComparison.Ordinal));
        Assert.Contains(auditLogs, e =>
            e.FormattedMessage.Contains(adminActorId, StringComparison.Ordinal)
            && e.FormattedMessage.Contains(msg2Id, StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ReplayDlq_WithRealRabbitMqBroker_MovesMessageFromDlqBackToMainQueueAndResetsRetryCount()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        RabbitMqContainer rabbitMq = new RabbitMqBuilder("rabbitmq:4.0-management-alpine").Build();
        await rabbitMq.StartAsync(ct);

        try
        {
            string connectionString = rabbitMq.GetConnectionString();
            RabbitMqOptions rabbitOptions = new() { ConnectionString = connectionString };
            CapturingLoggerProvider loggerProvider = new();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Logging.AddProvider(loggerProvider);
            builder.Services.AddSingleton<TimeProvider>(new FixedTimeProvider(FixedUtcNow));
            builder.Services.AddOrbitRabbitMqPublisher(rabbitOptions);
            builder.Services.AddAdminDlqReplay();
            builder.Services.AddAuthentication("Test")
                .AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>("Test", _ => { });
            builder.Services.AddAuthorization(options =>
                options.AddPolicy(IdentityPolicies.AdminOnly, policy => policy.RequireRole("Admin")));

            await using WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapAdminEndpoints();
            await app.StartAsync(ct);

            string queueName = $"ordering.on-vendors-dlqtest-{Guid.NewGuid():N}"[..36];
            string dlqName = $"{queueName}.dlq";
            RabbitMqTopologyInitializer topology = app.Services.GetRequiredService<RabbitMqTopologyInitializer>();
            await topology.InitializeAsync(
                ["vendors"],
                [new ConsumerQueueTopology("vendors", queueName, ["vendors.vendor-suspended"])],
                ct);

            IRabbitMqConnectionProvider connProvider = app.Services.GetRequiredService<IRabbitMqConnectionProvider>();
            await using IChannel setupChannel = await connProvider.CreatePublishChannelAsync(ct);

            string msgId = Guid.CreateVersion7().ToString("D");
            byte[] payload = Encoding.UTF8.GetBytes("""{"eventId":"0193a000-0000-7000-8000-000000000001","storeId":"0193a000-0000-7000-8000-000000000002"}""");
            var props = new BasicProperties
            {
                DeliveryMode = DeliveryModes.Persistent,
                MessageId = msgId,
                Type = "vendors.vendor-suspended",
                CorrelationId = "corr-dlq-real",
                ContentType = "application/json",
                Headers = new Dictionary<string, object?>
                {
                    [ConsumerHeaderNames.RetryCount] = 5,
                    [ConsumerHeaderNames.OriginalQueue] = queueName,
                    [ConsumerHeaderNames.FailureReason] = ConsumerFailureReasons.RetriesExhausted,
                },
            };

            // Route message into <queue>.dlq via orbit.dlx.
            await setupChannel.BasicPublishAsync(
                exchange: rabbitOptions.DeadLetterExchangeName,
                routingKey: queueName,
                mandatory: true,
                basicProperties: props,
                body: payload,
                cancellationToken: ct);

            string adminActorId = Guid.CreateVersion7().ToString("D");
            HttpClient client = app.GetTestClient();
            HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/admin/dlq/replay")
            {
                Content = JsonContent.Create(new DlqReplayRequest(queueName, 5, "Real RabbitMQ replay")),
            };
            request.Headers.Add("X-Test-Role", "Admin");
            request.Headers.Add("X-Test-Sub", adminActorId);

            using HttpResponseMessage response = await client.SendAsync(request, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            DlqReplayResponse? replayBody = await response.Content.ReadFromJsonAsync<DlqReplayResponse>(ct);
            Assert.NotNull(replayBody);
            Assert.Equal(1, replayBody.ReplayedCount);
            Assert.Equal(adminActorId, replayBody.ActorId);

            // DLQ should now be empty; main queue should hold the replayed message with retry count reset to 0.
            BasicGetResult? dlqRemaining = await setupChannel.BasicGetAsync(dlqName, autoAck: false, ct);
            Assert.Null(dlqRemaining);

            BasicGetResult? replayedDelivery = await setupChannel.BasicGetAsync(queueName, autoAck: false, ct);
            Assert.NotNull(replayedDelivery);
            Assert.Equal(msgId, replayedDelivery.BasicProperties.MessageId);
            Assert.Equal("vendors.vendor-suspended", replayedDelivery.BasicProperties.Type);
            Assert.NotNull(replayedDelivery.BasicProperties.Headers);
            Assert.Equal(0, Convert.ToInt32(replayedDelivery.BasicProperties.Headers[ConsumerHeaderNames.RetryCount], System.Globalization.CultureInfo.InvariantCulture));
            Assert.True(replayedDelivery.BasicProperties.Headers.ContainsKey(RabbitMqDlqReplayService.ReplayedByHeader));
            await setupChannel.BasicAckAsync(replayedDelivery.DeliveryTag, multiple: false, ct);

            Assert.Contains(loggerProvider.Entries, e =>
                e.FormattedMessage.Contains(adminActorId, StringComparison.Ordinal)
                && e.FormattedMessage.Contains(msgId, StringComparison.Ordinal));
        }
        finally
        {
            await rabbitMq.DisposeAsync();
        }
    }

    private sealed class DlqTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private DlqTestHost(
            WebApplication app,
            HttpClient client,
            FakeDlqReplayService replayService,
            CapturingLoggerProvider loggerProvider)
        {
            _app = app;
            Client = client;
            ReplayService = replayService;
            LoggerProvider = loggerProvider;
        }

        public HttpClient Client { get; }

        public FakeDlqReplayService ReplayService { get; }

        public CapturingLoggerProvider LoggerProvider { get; }

        public static async Task<DlqTestHost> CreateAsync(DateTimeOffset utcNow, CancellationToken ct)
        {
            FakeDlqReplayService replayService = new();
            CapturingLoggerProvider loggerProvider = new();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Logging.AddProvider(loggerProvider);
            builder.Services.AddSingleton<TimeProvider>(new FixedTimeProvider(utcNow));
            builder.Services.AddAdminDlqReplay();
            builder.Services.AddSingleton<IDlqReplayService>(replayService);
            builder.Services.AddAuthentication("Test")
                .AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>("Test", _ => { });
            builder.Services.AddAuthorization(options =>
                options.AddPolicy(IdentityPolicies.AdminOnly, policy => policy.RequireRole("Admin")));

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapAdminEndpoints();
            await app.StartAsync(ct).ConfigureAwait(false);

            return new DlqTestHost(app, app.GetTestClient(), replayService, loggerProvider);
        }

        public Task<HttpResponseMessage> PostReplayAsync(
            DlqReplayRequest body,
            string? role,
            string? actorId,
            CancellationToken ct)
        {
            HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/admin/dlq/replay")
            {
                Content = JsonContent.Create(body),
            };

            if (!string.IsNullOrWhiteSpace(role))
            {
                request.Headers.Add("X-Test-Role", role);
            }

            if (!string.IsNullOrWhiteSpace(actorId))
            {
                request.Headers.Add("X-Test-Sub", actorId);
            }

            return Client.SendAsync(request, ct);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class FakeDlqReplayService : IDlqReplayService
    {
        public List<DlqReplayCommand> Calls { get; } = [];

        public Result<DlqReplayResult> NextResult { get; set; } =
            Result.Success(new DlqReplayResult("ordering.on-vendors", "ordering.on-vendors.dlq", []));

        public Task<Result<DlqReplayResult>> ReplayAsync(
            DlqReplayCommand command,
            CancellationToken cancellationToken)
        {
            Calls.Add(command);
            return Task.FromResult(NextResult);
        }
    }

    private sealed class HeaderAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Role", out Microsoft.Extensions.Primitives.StringValues roleValues))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            string sub = Request.Headers.TryGetValue("X-Test-Sub", out Microsoft.Extensions.Primitives.StringValues subValues)
                ? subValues.ToString()
                : Guid.CreateVersion7().ToString("D");

            Claim[] claims =
            [
                new("sub", sub),
                new(ClaimTypes.Role, roleValues.ToString()),
            ];
            ClaimsIdentity identity = new(claims, "Test");
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), "Test")));
        }
    }

    private sealed record CapturedLogEntry(string Category, LogLevel Level, string FormattedMessage);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<CapturedLogEntry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(string category, ConcurrentQueue<CapturedLogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                entries.Enqueue(new CapturedLogEntry(category, logLevel, formatter(state, exception)));
            }
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
