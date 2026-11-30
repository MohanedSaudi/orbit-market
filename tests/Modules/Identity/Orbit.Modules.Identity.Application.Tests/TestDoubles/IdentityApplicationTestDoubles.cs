using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.UserProfiles.GetMyProfile;
using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Identity.Infrastructure.Keycloak;
using Orbit.Modules.Identity.Presentation;

namespace Orbit.Modules.Identity.Application.Tests.TestDoubles;

internal sealed class FakeTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private DateTimeOffset _utcNow = initialUtcNow.ToUniversalTime();

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
}

internal sealed record CapturedOutboxEvent(
    Guid EventId,
    string EventType,
    int Version,
    DateTimeOffset OccurredAt,
    string AggregateId,
    long AggregateVersion,
    object Payload);

internal sealed class InMemoryIdentityOutbox : IIdentityOutbox
{
    private readonly List<CapturedOutboxEvent> _events = [];

    public IReadOnlyList<CapturedOutboxEvent> Events => _events;

    public Task EnqueueAsync<TEvent>(
        Guid eventId,
        string eventType,
        int version,
        DateTimeOffset occurredAt,
        string aggregateId,
        long aggregateVersion,
        TEvent payload,
        CancellationToken cancellationToken)
        where TEvent : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        _events.Add(new CapturedOutboxEvent(eventId, eventType, version, occurredAt, aggregateId, aggregateVersion, payload));
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryIdentityInbox : IIdentityInbox
{
    private readonly HashSet<Guid> _acquired = [];

    public int AcquiredCount => _acquired.Count;

    public Task<bool> TryAcquireAsync(
        Guid eventId,
        string eventType,
        DateTimeOffset occurredAt,
        string aggregateId,
        string payloadJson,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_acquired.Add(eventId));
    }
}

internal sealed class InMemoryUserProfileRepository : IUserProfileRepository, IUserProfileReadRepository
{
    private readonly List<UserProfile> _profiles = [];

    public IReadOnlyList<UserProfile> Profiles => _profiles;

    public Task<UserProfile?> GetByIdAsync(UserId id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_profiles.FirstOrDefault(p => p.Id == id));
    }

    public Task<UserProfile?> GetByKeycloakSubjectIdAsync(string keycloakSubjectId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_profiles.FirstOrDefault(p =>
            string.Equals(p.KeycloakSubjectId, keycloakSubjectId, StringComparison.Ordinal)));
    }

    public Task<UserProfile?> GetByEmailAsync(Email email, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_profiles.FirstOrDefault(p => p.Email is not null && p.Email == email));
    }

    public Task AddAsync(UserProfile profile, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _profiles.Add(profile);
        return Task.CompletedTask;
    }

    Task<GetMyProfileResponse?> IUserProfileReadRepository.GetByKeycloakSubjectIdAsync(
        string keycloakSubjectId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        UserProfile? profile = _profiles.FirstOrDefault(p =>
            string.Equals(p.KeycloakSubjectId, keycloakSubjectId, StringComparison.Ordinal));

        if (profile is null)
        {
            return Task.FromResult<GetMyProfileResponse?>(null);
        }

        return Task.FromResult<GetMyProfileResponse?>(new GetMyProfileResponse(
            profile.Id.Value,
            profile.KeycloakSubjectId,
            profile.Email?.Value,
            profile.PhoneNumber?.Value,
            profile.DisplayName,
            profile.EmailVerified,
            profile.EmailVerifiedAt,
            profile.Status.ToString(),
            profile.CreatedAt));
    }
}

internal sealed class FakeKeycloakUserProvisioner : IKeycloakUserProvisioner
{
    private int _sequence;

    public int CallCount { get; private set; }

    public Func<string, Result<string>>? OnCreate { get; set; }

    public Task<Result<string>> CreateUnverifiedUserAsync(
        string email,
        string password,
        string? displayName,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CallCount++;

        if (OnCreate is not null)
        {
            return Task.FromResult(OnCreate(email));
        }

        string subjectId = $"kc-user-{++_sequence}";
        return Task.FromResult(Result.Success(subjectId));
    }
}

/// <summary>
/// Test <see cref="IIdentityUnitOfWork"/> mirroring production commit semantics: dispatches domain events
/// via <see cref="IDispatcher"/> and clears them on commit, rolling back (no dispatch) if not committed.
/// </summary>
internal sealed class FakeIdentityUnitOfWork(
    InMemoryUserProfileRepository repository,
    IDispatcher dispatcher) : IIdentityUnitOfWork
{
    public int CommitCount { get; private set; }

    public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IUnitOfWorkTransaction>(new FakeTransaction(this, repository, dispatcher));
    }

    private sealed class FakeTransaction(
        FakeIdentityUnitOfWork owner,
        InMemoryUserProfileRepository repository,
        IDispatcher dispatcher) : IUnitOfWorkTransaction
    {
        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            List<IDomainEvent> pending = [];
            foreach (UserProfile profile in repository.Profiles)
            {
                if (profile.DomainEvents.Count > 0)
                {
                    pending.AddRange(profile.DomainEvents);
                    profile.ClearDomainEvents();
                }
            }

            foreach (IDomainEvent domainEvent in pending)
            {
                Type notificationType = typeof(DomainEventNotification<>).MakeGenericType(domainEvent.GetType());
                object notification = Activator.CreateInstance(notificationType, domainEvent)!;
                await dispatcher.PublishAsync(notification, cancellationToken);
            }

            owner.CommitCount++;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

internal static class WebhookSigningHelper
{
    public const string TestSecret = "test-keycloak-webhook-signing-secret-2026";

    public static (string Signature, string Timestamp) Sign(string rawBody, DateTimeOffset timestamp, string secret = TestSecret)
    {
        string unixTs = timestamp.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        byte[] keyBytes = Encoding.UTF8.GetBytes(secret);
        byte[] payloadBytes = Encoding.UTF8.GetBytes($"{unixTs}.{rawBody}");
        byte[] hash = HMACSHA256.HashData(keyBytes, payloadBytes);
        return ($"sha256={Convert.ToHexStringLower(hash)}", unixTs);
    }
}

internal sealed class TestHeaderAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "TestAuth";
    public const string SubjectHeader = "X-Test-Sub";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(SubjectHeader, out var values) || string.IsNullOrWhiteSpace(values.ToString()))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        Claim[] claims = [new Claim("sub", values.ToString())];
        ClaimsIdentity identity = new(claims, SchemeName);
        ClaimsPrincipal principal = new(identity);
        AuthenticationTicket ticket = new(principal, SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

internal sealed class IdentityEndpointTestHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    private IdentityEndpointTestHost(
        WebApplication app,
        HttpClient client,
        FakeTimeProvider timeProvider,
        InMemoryUserProfileRepository profiles,
        InMemoryIdentityOutbox outbox,
        InMemoryIdentityInbox inbox,
        FakeKeycloakUserProvisioner keycloakProvisioner)
    {
        _app = app;
        Client = client;
        TimeProvider = timeProvider;
        Profiles = profiles;
        Outbox = outbox;
        Inbox = inbox;
        KeycloakProvisioner = keycloakProvisioner;
    }

    public HttpClient Client { get; }

    public FakeTimeProvider TimeProvider { get; }

    public InMemoryUserProfileRepository Profiles { get; }

    public InMemoryIdentityOutbox Outbox { get; }

    public InMemoryIdentityInbox Inbox { get; }

    public FakeKeycloakUserProvisioner KeycloakProvisioner { get; }

    public IServiceProvider Services => _app.Services;

    public static async Task<IdentityEndpointTestHost> CreateAsync(
        DateTimeOffset? initialTime = null,
        string webhookSecret = WebhookSigningHelper.TestSecret,
        CancellationToken cancellationToken = default)
    {
        FakeTimeProvider timeProvider = new(initialTime ?? new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        InMemoryUserProfileRepository profiles = new();
        InMemoryIdentityOutbox outbox = new();
        InMemoryIdentityInbox inbox = new();
        FakeKeycloakUserProvisioner keycloakProvisioner = new();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();

        builder.Services.AddSingleton<TimeProvider>(timeProvider);
        builder.Services.AddSingleton(profiles);
        builder.Services.AddSingleton<IUserProfileRepository>(profiles);
        builder.Services.AddSingleton<IUserProfileReadRepository>(profiles);
        builder.Services.AddSingleton<IIdentityOutbox>(outbox);
        builder.Services.AddSingleton<IIdentityInbox>(inbox);
        builder.Services.AddSingleton<IKeycloakUserProvisioner>(keycloakProvisioner);
        builder.Services.AddScoped<FakeIdentityUnitOfWork>();
        builder.Services.AddScoped<IIdentityUnitOfWork>(sp => sp.GetRequiredService<FakeIdentityUnitOfWork>());
        builder.Services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<FakeIdentityUnitOfWork>());

        builder.Services.Configure<KeycloakOptions>(options =>
        {
            options.BaseUrl = "http://localhost:8080";
            options.Realm = "orbit";
            options.WebhookSigningSecret = webhookSecret;
            options.WebhookMaxSkew = TimeSpan.FromMinutes(5);
        });

        builder.Services.AddScoped<IKeycloakWebhookValidator, KeycloakWebhookValidator>();
        builder.Services.AddSingleton<IKeycloakEventMapper, KeycloakEventMapper>();

        builder.Services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IIdentityUnitOfWork>());

        builder.Services.AddAuthentication(TestHeaderAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, TestHeaderAuthHandler>(TestHeaderAuthHandler.SchemeName, _ => { });
        builder.Services.AddAuthorization();

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddFixedWindowLimiter(IdentityPolicies.RegistrationRateLimit, limiter =>
            {
                limiter.PermitLimit = 100;
                limiter.Window = TimeSpan.FromMinutes(1);
                limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
                limiter.QueueLimit = 0;
            });
        });

        WebApplication app = builder.Build();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapIdentityEndpoints();

        await app.StartAsync(cancellationToken);

        return new IdentityEndpointTestHost(
            app,
            app.GetTestClient(),
            timeProvider,
            profiles,
            outbox,
            inbox,
            keycloakProvisioner);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
