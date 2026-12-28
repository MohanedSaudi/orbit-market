using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.IntegrationEventHandlers;
using Orbit.Modules.Identity.Application.PublicApi;
using Orbit.Modules.Identity.Application.Roles.GetUserRoles;
using Orbit.Modules.Identity.Application.UserProfiles.GetMyProfile;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Identity.Contracts.Dtos;
using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Identity.Infrastructure.Keycloak;
using Orbit.Modules.Identity.Infrastructure.Messaging;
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

        return Task.FromResult<GetMyProfileResponse?>(ToResponse(profile));
    }

    public Task<GetMyProfileResponse?> GetByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        UserProfile? profile = _profiles.FirstOrDefault(p => p.Id.Value == userId);
        return Task.FromResult(profile is null ? null : ToResponse(profile));
    }

    private static GetMyProfileResponse ToResponse(UserProfile profile) =>
        new(
            profile.Id.Value,
            profile.KeycloakSubjectId,
            profile.Email?.Value,
            profile.PhoneNumber?.Value,
            profile.DisplayName,
            profile.EmailVerified,
            profile.EmailVerifiedAt,
            profile.Status.ToString(),
            profile.CreatedAt);
}

internal sealed class InMemoryRoleAssignmentRepository(
    InMemoryUserProfileRepository profiles) : IRoleAssignmentRepository, IRoleAssignmentReadRepository
{
    private readonly List<RoleAssignment> _assignments = [];

    public IReadOnlyList<RoleAssignment> Assignments => _assignments;

    public Task<RoleAssignment?> GetByUserIdAsync(UserId userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_assignments.FirstOrDefault(x => x.UserId == userId));
    }

    public Task AddAsync(RoleAssignment assignment, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _assignments.Add(assignment);
        return Task.CompletedTask;
    }

    Task<GetUserRolesResponse?> IRoleAssignmentReadRepository.GetByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        UserProfile? profile = profiles.Profiles.FirstOrDefault(p => p.Id.Value == userId);
        if (profile is null)
        {
            return Task.FromResult<GetUserRolesResponse?>(null);
        }

        RoleAssignment? assignment = _assignments.FirstOrDefault(a => a.UserId.Value == userId);
        if (assignment is null)
        {
            return Task.FromResult<GetUserRolesResponse?>(new GetUserRolesResponse(
                userId,
                [],
                IsSuspended: false,
                SuspendedAt: null,
                SuspensionReason: null));
        }

        return Task.FromResult<GetUserRolesResponse?>(new GetUserRolesResponse(
            userId,
            assignment.Roles.Select(r => r.Value).ToArray(),
            assignment.IsSuspended,
            assignment.SuspendedAt,
            assignment.SuspensionReason));
    }
}

internal sealed class InMemorySecurityIncidentRepository : ISecurityIncidentRepository, ISecurityEventReadRepository
{
    private readonly List<SecurityIncident> _incidents = [];

    public IReadOnlyList<SecurityIncident> Incidents => _incidents;

    public Task<SecurityIncident?> GetByIdAsync(SecurityIncidentId id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_incidents.FirstOrDefault(i => i.Id == id));
    }

    public Task<IReadOnlyList<SecurityIncident>> GetByUserIdAsync(UserId userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<SecurityIncident> result =
        [
            .. _incidents
                .Where(i => i.UserId == userId)
                .OrderByDescending(i => i.OccurredAt)
                .ThenByDescending(i => i.Id.Value),
        ];
        return Task.FromResult(result);
    }

    public Task AddAsync(SecurityIncident incident, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _incidents.Add(incident);
        return Task.CompletedTask;
    }

    public Task<SecurityEventPage> ListAsync(
        Guid? userId,
        string? eventType,
        int pageSize,
        DateTimeOffset? cursorOccurredAt,
        Guid? cursorId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IEnumerable<SecurityIncident> query = _incidents;
        if (userId.HasValue)
        {
            query = query.Where(i => i.UserId.Value == userId.Value);
        }

        if (!string.IsNullOrWhiteSpace(eventType))
        {
            query = query.Where(i => string.Equals(i.Event.EventType, eventType, StringComparison.Ordinal));
        }

        if (cursorOccurredAt.HasValue && cursorId.HasValue)
        {
            query = query.Where(i =>
                i.OccurredAt < cursorOccurredAt.Value ||
                (i.OccurredAt == cursorOccurredAt.Value && i.Id.Value.CompareTo(cursorId.Value) < 0));
        }

        List<SecurityIncident> ordered =
        [
            .. query
                .OrderByDescending(i => i.OccurredAt)
                .ThenByDescending(i => i.Id.Value)
                .Take(pageSize + 1),
        ];

        bool hasMore = ordered.Count > pageSize;
        if (hasMore)
        {
            ordered.RemoveAt(ordered.Count - 1);
        }

        List<SecurityIncidentDto> items =
        [
            .. ordered.Select(static i => new SecurityIncidentDto(
                i.Id.Value,
                i.UserId.Value,
                i.SessionId?.Value,
                i.Severity.ToString(),
                new SecurityEventDto(
                    i.Event.EventType,
                    i.Event.Summary,
                    i.Event.IpAddress,
                    i.Event.UserAgent,
                    i.Event.OccurredAt),
                i.OccurredAt,
                i.ResolvedAt,
                i.ResolutionNote)),
        ];

        SecurityIncidentDto? last = hasMore && items.Count > 0 ? items[^1] : null;
        return Task.FromResult(new SecurityEventPage(items, last?.OccurredAt, last?.IncidentId, hasMore));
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

internal sealed class FakeKeycloakRoleSynchronizer : IKeycloakRoleSynchronizer
{
    public List<(string SubjectId, string RoleName)> GrantedRoles { get; } = [];

    public List<(string SubjectId, string RoleName)> RevokedRoles { get; } = [];

    public List<string> DisabledSubjects { get; } = [];

    public List<string> EnabledSubjects { get; } = [];

    public Error? NextFailure { get; set; }

    public Task<Result> GrantRoleAsync(string keycloakSubjectId, string roleName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ConsumeFailure() is { } error)
        {
            return Task.FromResult(Result.Failure(error));
        }

        GrantedRoles.Add((keycloakSubjectId, roleName));
        return Task.FromResult(Result.Success());
    }

    public Task<Result> RevokeRoleAsync(string keycloakSubjectId, string roleName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ConsumeFailure() is { } error)
        {
            return Task.FromResult(Result.Failure(error));
        }

        RevokedRoles.Add((keycloakSubjectId, roleName));
        return Task.FromResult(Result.Success());
    }

    public Task<Result> DisableUserAsync(string keycloakSubjectId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ConsumeFailure() is { } error)
        {
            return Task.FromResult(Result.Failure(error));
        }

        DisabledSubjects.Add(keycloakSubjectId);
        return Task.FromResult(Result.Success());
    }

    public Task<Result> EnableUserAsync(string keycloakSubjectId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ConsumeFailure() is { } error)
        {
            return Task.FromResult(Result.Failure(error));
        }

        EnabledSubjects.Add(keycloakSubjectId);
        return Task.FromResult(Result.Success());
    }

    private Error? ConsumeFailure()
    {
        Error? error = NextFailure;
        NextFailure = null;
        return error;
    }
}

internal sealed class InMemoryNotBeforeStore : INotBeforeStore
{
    private readonly Dictionary<string, DateTimeOffset> _entries = new(StringComparer.Ordinal);

    public Task SetNotBeforeAsync(
        string keycloakSubjectId,
        DateTimeOffset notBeforeUtc,
        TimeSpan ttl,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _entries[keycloakSubjectId] = notBeforeUtc;
        return Task.CompletedTask;
    }

    public Task<DateTimeOffset?> GetNotBeforeAsync(
        string keycloakSubjectId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_entries.TryGetValue(keycloakSubjectId, out DateTimeOffset value)
            ? (DateTimeOffset?)value
            : null);
    }
}

internal sealed class InMemoryUserSessionRepository(
    TimeProvider timeProvider) : IUserSessionRepository, ISessionReadRepository
{
    private readonly List<UserSession> _sessions = [];

    public IReadOnlyList<UserSession> Sessions => _sessions;

    public Task<UserSession?> GetByIdAsync(UserSessionId id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_sessions.FirstOrDefault(s => s.Id == id));
    }

    public Task<UserSession?> GetByKeycloakSessionIdAsync(string keycloakSessionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_sessions.FirstOrDefault(s =>
            string.Equals(s.KeycloakSessionId, keycloakSessionId, StringComparison.Ordinal)));
    }

    public Task<IReadOnlyList<UserSession>> GetActiveByUserIdAsync(UserId userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<UserSession> active =
        [
            .. _sessions.Where(s => s.UserId == userId && s.Status == SessionStatus.Active)
        ];
        return Task.FromResult(active);
    }

    public Task<IReadOnlyList<UserSession>> GetAllByUserIdAsync(UserId userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<UserSession> all = [.. _sessions.Where(s => s.UserId == userId)];
        return Task.FromResult(all);
    }

    public Task AddAsync(UserSession session, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _sessions.Add(session);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<UserSessionDto>> GetActiveSessionsByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DateTimeOffset now = timeProvider.GetUtcNow();
        IReadOnlyList<UserSessionDto> result =
        [
            .. _sessions
                .Where(s => s.UserId.Value == userId && s.Status == SessionStatus.Active && s.ExpiresAt > now)
                .OrderByDescending(s => s.StartedAt)
                .Select(s => new UserSessionDto(
                    s.Id.Value,
                    s.UserId.Value,
                    s.KeycloakSessionId,
                    s.Status.ToString(),
                    s.DeviceInfo,
                    s.IpAddress,
                    s.StartedAt,
                    s.LastRotatedAt,
                    s.ExpiresAt,
                    s.RevokedAt))
        ];
        return Task.FromResult(result);
    }
}

internal sealed class InMemorySessionRevocationStore : ISessionRevocationStore
{
    private readonly Dictionary<string, TimeSpan> _revokedSids = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, TimeSpan> RevokedSids => _revokedSids;

    public List<string> WriteOrderLog { get; } = [];

    public Task RevokeSessionAsync(string keycloakSessionId, TimeSpan ttl, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _revokedSids[keycloakSessionId] = ttl;
        WriteOrderLog.Add($"sid:{keycloakSessionId}");
        return Task.CompletedTask;
    }

    public Task RevokeSessionsAsync(
        IReadOnlyCollection<string> keycloakSessionIds,
        TimeSpan ttl,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (string sid in keycloakSessionIds)
        {
            _revokedSids[sid] = ttl;
            WriteOrderLog.Add($"sid:{sid}");
        }

        return Task.CompletedTask;
    }

    public Task<bool> IsSessionRevokedAsync(string keycloakSessionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_revokedSids.ContainsKey(keycloakSessionId));
    }
}

internal sealed class FakeKeycloakSessionClient : IKeycloakSessionClient
{
    public List<string> RevokedSessionIds { get; } = [];

    public List<string> LoggedOutSubjects { get; } = [];

    public Error? NextFailure { get; set; }

    public Task<Result> RevokeSessionAsync(string keycloakSessionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (NextFailure is { } error)
        {
            NextFailure = null;
            return Task.FromResult(Result.Failure(error));
        }

        RevokedSessionIds.Add(keycloakSessionId);
        return Task.CompletedTask.ContinueWith(_ => Result.Success(), cancellationToken, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    public Task<Result> LogoutUserAsync(string keycloakSubjectId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (NextFailure is { } error)
        {
            NextFailure = null;
            return Task.FromResult(Result.Failure(error));
        }

        LoggedOutSubjects.Add(keycloakSubjectId);
        return Task.FromResult(Result.Success());
    }
}

/// <summary>
/// Test <see cref="IIdentityUnitOfWork"/> mirroring production commit semantics: dispatches domain events
/// via <see cref="IDispatcher"/> and clears them on commit, rolling back (no dispatch) if not committed.
/// </summary>
internal sealed class FakeIdentityUnitOfWork(
    InMemoryUserProfileRepository profileRepository,
    InMemoryRoleAssignmentRepository roleAssignmentRepository,
    InMemoryUserSessionRepository sessionRepository,
    InMemorySecurityIncidentRepository securityIncidentRepository,
    IDispatcher dispatcher) : IIdentityUnitOfWork
{
    public int CommitCount { get; private set; }

    public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IUnitOfWorkTransaction>(
            new FakeTransaction(this, profileRepository, roleAssignmentRepository, sessionRepository, securityIncidentRepository, dispatcher));
    }

    private sealed class FakeTransaction(
        FakeIdentityUnitOfWork owner,
        InMemoryUserProfileRepository profileRepository,
        InMemoryRoleAssignmentRepository roleAssignmentRepository,
        InMemoryUserSessionRepository sessionRepository,
        InMemorySecurityIncidentRepository securityIncidentRepository,
        IDispatcher dispatcher) : IUnitOfWorkTransaction
    {
        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            List<IDomainEvent> pending = [];
            CollectDomainEvents(profileRepository.Profiles, pending);
            CollectDomainEvents(roleAssignmentRepository.Assignments, pending);
            CollectDomainEvents(sessionRepository.Sessions, pending);
            CollectDomainEvents(securityIncidentRepository.Incidents, pending);

            foreach (IDomainEvent domainEvent in pending)
            {
                Type notificationType = typeof(DomainEventNotification<>).MakeGenericType(domainEvent.GetType());
                object notification = Activator.CreateInstance(notificationType, domainEvent)!;
                await dispatcher.PublishAsync(notification, cancellationToken);
            }

            owner.CommitCount++;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private static void CollectDomainEvents(IEnumerable<IHasDomainEvents> aggregates, List<IDomainEvent> pending)
        {
            foreach (IHasDomainEvents aggregate in aggregates)
            {
                if (aggregate.DomainEvents.Count > 0)
                {
                    pending.AddRange(aggregate.DomainEvents);
                    aggregate.ClearDomainEvents();
                }
            }
        }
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
    public const string RolesHeader = "X-Test-Roles";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(SubjectHeader, out var values) || string.IsNullOrWhiteSpace(values.ToString()))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        List<Claim> claims = [new Claim("sub", values.ToString())];
        if (Request.Headers.TryGetValue(RolesHeader, out var rolesHeader) && !string.IsNullOrWhiteSpace(rolesHeader.ToString()))
        {
            foreach (string role in rolesHeader.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
            }
        }

        ClaimsIdentity identity = new(claims, SchemeName);
        ClaimsPrincipal principal = new(identity);
        AuthenticationTicket ticket = new(principal, SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

internal sealed class FakeKeycloakOidcBackchannelHandler : HttpMessageHandler
{
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly RsaSecurityKey _signingKey;

    public FakeKeycloakOidcBackchannelHandler(string authority)
    {
        Authority = authority.TrimEnd('/');
        _signingKey = new RsaSecurityKey(_rsa) { KeyId = "orbit-kc-test-kid-1" };
    }

    public string Authority { get; }

    public SigningCredentials SigningCredentials => new(_signingKey, SecurityAlgorithms.RsaSha256);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string path = request.RequestUri!.AbsolutePath;
        if (path.EndsWith("/.well-known/openid-configuration", StringComparison.Ordinal))
        {
            string discovery = JsonSerializer.Serialize(new
            {
                issuer = Authority,
                jwks_uri = $"{Authority}/protocol/openid-connect/certs",
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(discovery, Encoding.UTF8, "application/json")
            });
        }

        if (path.EndsWith("/protocol/openid-connect/certs", StringComparison.Ordinal))
        {
            RSAParameters parameters = _rsa.ExportParameters(includePrivateParameters: false);
            string jwks = JsonSerializer.Serialize(new
            {
                keys = new[]
                {
                    new
                    {
                        kty = "RSA",
                        use = "sig",
                        kid = _signingKey.KeyId,
                        alg = "RS256",
                        n = Base64UrlEncoder.Encode(parameters.Modulus!),
                        e = Base64UrlEncoder.Encode(parameters.Exponent!),
                    }
                }
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(jwks, Encoding.UTF8, "application/json")
            });
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _rsa.Dispose();
        }

        base.Dispose(disposing);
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
        InMemoryRoleAssignmentRepository roleAssignments,
        InMemoryUserSessionRepository sessions,
        InMemorySecurityIncidentRepository securityIncidents,
        InMemoryIdentityOutbox outbox,
        InMemoryIdentityInbox inbox,
        FakeKeycloakUserProvisioner keycloakProvisioner,
        FakeKeycloakRoleSynchronizer keycloakRoleSynchronizer,
        FakeKeycloakSessionClient keycloakSessionClient,
        InMemoryNotBeforeStore notBeforeStore,
        InMemorySessionRevocationStore sessionRevocationStore,
        FakeKeycloakOidcBackchannelHandler oidcBackchannelHandler)
    {
        _app = app;
        Client = client;
        TimeProvider = timeProvider;
        Profiles = profiles;
        RoleAssignments = roleAssignments;
        Sessions = sessions;
        SecurityIncidents = securityIncidents;
        Outbox = outbox;
        Inbox = inbox;
        KeycloakProvisioner = keycloakProvisioner;
        KeycloakRoleSynchronizer = keycloakRoleSynchronizer;
        KeycloakSessionClient = keycloakSessionClient;
        NotBeforeStore = notBeforeStore;
        SessionRevocationStore = sessionRevocationStore;
        OidcBackchannelHandler = oidcBackchannelHandler;
    }

    public HttpClient Client { get; }

    public FakeTimeProvider TimeProvider { get; }

    public InMemoryUserProfileRepository Profiles { get; }

    public InMemoryRoleAssignmentRepository RoleAssignments { get; }

    public InMemoryUserSessionRepository Sessions { get; }

    public InMemorySecurityIncidentRepository SecurityIncidents { get; }

    public InMemoryIdentityOutbox Outbox { get; }

    public InMemoryIdentityInbox Inbox { get; }

    public FakeKeycloakUserProvisioner KeycloakProvisioner { get; }

    public FakeKeycloakRoleSynchronizer KeycloakRoleSynchronizer { get; }

    public FakeKeycloakSessionClient KeycloakSessionClient { get; }

    public InMemoryNotBeforeStore NotBeforeStore { get; }

    public InMemorySessionRevocationStore SessionRevocationStore { get; }

    public FakeKeycloakOidcBackchannelHandler OidcBackchannelHandler { get; }

    public IServiceProvider Services => _app.Services;

    public static async Task<IdentityEndpointTestHost> CreateAsync(
        DateTimeOffset? initialTime = null,
        string webhookSecret = WebhookSigningHelper.TestSecret,
        CancellationToken cancellationToken = default)
    {
        FakeTimeProvider timeProvider = new(initialTime ?? new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        InMemoryUserProfileRepository profiles = new();
        InMemoryRoleAssignmentRepository roleAssignments = new(profiles);
        InMemoryUserSessionRepository sessions = new(timeProvider);
        InMemorySecurityIncidentRepository securityIncidents = new();
        InMemoryIdentityOutbox outbox = new();
        InMemoryIdentityInbox inbox = new();
        FakeKeycloakUserProvisioner keycloakProvisioner = new();
        FakeKeycloakRoleSynchronizer keycloakRoleSynchronizer = new();
        FakeKeycloakSessionClient keycloakSessionClient = new();
        InMemoryNotBeforeStore notBeforeStore = new();
        InMemorySessionRevocationStore sessionRevocationStore = new();
        FakeKeycloakOidcBackchannelHandler oidcBackchannelHandler = new("http://localhost:8080/realms/orbit");

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();

        builder.Services.AddSingleton<TimeProvider>(timeProvider);
        builder.Services.AddSingleton(profiles);
        builder.Services.AddSingleton<IUserProfileRepository>(profiles);
        builder.Services.AddSingleton<IUserProfileReadRepository>(profiles);
        builder.Services.AddSingleton(roleAssignments);
        builder.Services.AddSingleton<IRoleAssignmentRepository>(roleAssignments);
        builder.Services.AddSingleton<IRoleAssignmentReadRepository>(roleAssignments);
        builder.Services.AddSingleton(sessions);
        builder.Services.AddSingleton<IUserSessionRepository>(sessions);
        builder.Services.AddSingleton<ISessionReadRepository>(sessions);
        builder.Services.AddSingleton(securityIncidents);
        builder.Services.AddSingleton<ISecurityIncidentRepository>(securityIncidents);
        builder.Services.AddSingleton<ISecurityEventReadRepository>(securityIncidents);
        builder.Services.AddSingleton<IIdentityOutbox>(outbox);
        builder.Services.AddSingleton<IIdentityInbox>(inbox);
        builder.Services.AddSingleton<IKeycloakUserProvisioner>(keycloakProvisioner);
        builder.Services.AddSingleton<IKeycloakRoleSynchronizer>(keycloakRoleSynchronizer);
        builder.Services.AddSingleton<IKeycloakSessionClient>(keycloakSessionClient);
        builder.Services.AddSingleton<INotBeforeStore>(notBeforeStore);
        builder.Services.AddSingleton<ISessionRevocationStore>(sessionRevocationStore);
        builder.Services.AddScoped<FakeIdentityUnitOfWork>();
        builder.Services.AddScoped<IIdentityUnitOfWork>(sp => sp.GetRequiredService<FakeIdentityUnitOfWork>());
        builder.Services.AddModuleUnitOfWork<IIdentityUnitOfWork, IIdentityUnitOfWork>();
        builder.Services.AddScoped<IIdentityApi, IdentityApi>();

        builder.Services.Configure<KeycloakOptions>(options =>
        {
            options.BaseUrl = "http://localhost:8080";
            options.Realm = "orbit";
            options.WebhookSigningSecret = webhookSecret;
            options.WebhookMaxSkew = TimeSpan.FromMinutes(5);
            options.RequireHttpsMetadata = false;
            options.BackChannelLogoutAudiences = ["orbit-bff"];
        });

        builder.Services.AddHttpClient(BackChannelLogoutTokenValidator.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => oidcBackchannelHandler);

        builder.Services.AddSingleton<IBackChannelLogoutTokenValidator, BackChannelLogoutTokenValidator>();
        builder.Services.AddScoped<IKeycloakWebhookValidator, KeycloakWebhookValidator>();
        builder.Services.AddSingleton<IKeycloakEventMapper, KeycloakEventMapper>();
        builder.Services.AddIdentityConsumers();

        builder.Services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IIdentityUnitOfWork>());

        builder.Services.AddAuthentication(TestHeaderAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, TestHeaderAuthHandler>(TestHeaderAuthHandler.SchemeName, _ => { });
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy(IdentityPolicies.AdminOnly, policy => policy.RequireRole("Admin"));
            options.AddPolicy(
                IdentityPolicies.SupportImpersonator,
                policy => policy.RequireRole("Support", "SupportAgent", "SeniorSupport", "Admin"));
        });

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
            roleAssignments,
            sessions,
            securityIncidents,
            outbox,
            inbox,
            keycloakProvisioner,
            keycloakRoleSynchronizer,
            keycloakSessionClient,
            notBeforeStore,
            sessionRevocationStore,
            oidcBackchannelHandler);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        OidcBackchannelHandler.Dispose();
    }
}
