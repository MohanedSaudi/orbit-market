using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Identity.Contracts.Dtos;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Application.Plans;
using Orbit.Modules.Vendors.Application.PublicApi;
using Orbit.Modules.Vendors.Application.Tiers;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Plans;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Domain.Tiers;
using Orbit.Modules.Vendors.Presentation;
using Orbit.Modules.Vendors.Presentation.Stores;

namespace Orbit.Modules.Vendors.Application.Tests.TestDoubles;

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

internal sealed class InMemoryVendorsOutbox : IVendorsOutbox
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

internal sealed class InMemoryVendorApplicationRepository : IVendorApplicationRepository, IVendorApplicationReadRepository
{
    private readonly Dictionary<Guid, VendorApplication> _applications = [];

    public IReadOnlyCollection<VendorApplication> All => _applications.Values;

    public Task<VendorApplication?> GetByIdAsync(VendorApplicationId id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_applications.GetValueOrDefault(id.Value));
    }

    public Task<bool> HasActiveApplicationForApplicantAsync(Guid applicantUserId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool exists = _applications.Values.Any(a =>
            a.ApplicantUserId == applicantUserId &&
            a.Status is ApplicationStatus.Draft or ApplicationStatus.Pending or ApplicationStatus.Approved);
        return Task.FromResult(exists);
    }

    public Task AddAsync(VendorApplication application, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _applications[application.Id.Value] = application;
        return Task.CompletedTask;
    }

    public Task<VendorApplicationDto?> GetByIdAsync(Guid applicationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_applications.TryGetValue(applicationId, out VendorApplication? app) ? ToDto(app) : null);
    }

    public Task<IReadOnlyList<VendorApplicationDto>> ListPendingAsync(
        int limit,
        DateTimeOffset? cursorCreatedAt,
        Guid? cursorId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IEnumerable<VendorApplication> query = _applications.Values
            .Where(a => a.Status == ApplicationStatus.Pending)
            .OrderBy(a => a.CreatedAt)
            .ThenBy(a => a.Id.Value);

        if (cursorCreatedAt.HasValue && cursorId.HasValue)
        {
            query = query.Where(a =>
                a.CreatedAt > cursorCreatedAt.Value ||
                (a.CreatedAt == cursorCreatedAt.Value && a.Id.Value.CompareTo(cursorId.Value) > 0));
        }

        IReadOnlyList<VendorApplicationDto> items = [.. query.Take(limit).Select(ToDto)];
        return Task.FromResult(items);
    }

    private static VendorApplicationDto ToDto(VendorApplication app) =>
        new(
            app.Id.Value,
            app.ApplicantUserId,
            app.BusinessName,
            app.BusinessNameAr,
            app.Status.ToString(),
            [.. app.Documents.Select(d => new ApplicationDocumentDto(
                d.Type.ToString(),
                d.FileName,
                d.StorageKey,
                d.ContentType,
                d.UploadedAt))],
            app.SubmittedAt,
            app.ReviewedAt,
            app.ReviewedByUserId,
            app.RejectionReason,
            app.ApprovedStoreId?.Value);
}

internal sealed class InMemoryStoreRepository : IStoreRepository, IStoreReadRepository
{
    private readonly Dictionary<Guid, Store> _stores = [];

    public IReadOnlyCollection<Store> All => _stores.Values;

    public int IsStoreActiveReadCount { get; private set; }

    public Task<Store?> GetByIdAsync(StoreId id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_stores.GetValueOrDefault(id.Value));
    }

    public Task<Store?> GetByApplicationIdAsync(VendorApplicationId applicationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_stores.Values.FirstOrDefault(s => s.ApplicationId == applicationId));
    }

    public Task AddAsync(Store store, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _stores[store.Id.Value] = store;
        return Task.CompletedTask;
    }

    public Task<StoreDto?> GetByIdAsync(Guid storeId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_stores.TryGetValue(storeId, out Store? store))
        {
            return Task.FromResult<StoreDto?>(null);
        }

        return Task.FromResult<StoreDto?>(new StoreDto(
            store.Id.Value,
            store.ApplicationId.Value,
            store.Name,
            store.NameAr,
            store.Status.ToString(),
            store.Settings.ReturnPolicy,
            store.Settings.ShippingPolicy,
            store.Settings.SupportEmail,
            store.Settings.SupportPhone,
            store.CreatedAt));
    }

    public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IsStoreActiveReadCount++;
        return Task.FromResult(_stores.TryGetValue(storeId, out Store? store) && store.IsActive);
    }

    public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_stores.TryGetValue(storeId, out Store? store) && store.IsActiveMember(userId));
    }
}

internal sealed class FakeIdentityApi : IIdentityApi
{
    private readonly Dictionary<Guid, UserProfileDto> _profiles = [];

    public void SeedProfile(Guid userId, string? email, string? displayName = "Applicant") =>
        _profiles[userId] = new UserProfileDto(
            userId,
            $"kc-{userId:N}",
            email,
            null,
            displayName,
            EmailVerified: true,
            Status: "Active",
            DateTimeOffset.UtcNow);

    public Task<UserProfileDto?> GetUserProfileAsync(Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_profiles.GetValueOrDefault(userId));
    }

    public Task<bool> IsEmailVerifiedAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(_profiles.TryGetValue(userId, out UserProfileDto? profile) && profile.EmailVerified);

    public Task<bool> IsUserSuspendedAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    public Task<IReadOnlyList<string>> GetUserRolesAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);
}

internal sealed class InMemoryVendorMetricsRepository : IVendorMetricsRepository
{
    private readonly Dictionary<Guid, VendorMetrics> _metrics = [];

    public IReadOnlyCollection<VendorMetrics> All => _metrics.Values;

    public Task<VendorMetrics?> GetByStoreIdAsync(StoreId storeId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_metrics.GetValueOrDefault(storeId.Value));
    }

    public Task AddAsync(VendorMetrics metrics, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _metrics[metrics.Id.Value] = metrics;
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryPlanSubscriptionRepository : IPlanSubscriptionRepository
{
    private readonly Dictionary<Guid, PlanSubscription> _subscriptions = [];

    public IReadOnlyCollection<PlanSubscription> All => _subscriptions.Values;

    public Task<PlanSubscription?> GetByStoreIdAsync(StoreId storeId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_subscriptions.GetValueOrDefault(storeId.Value));
    }

    public Task AddAsync(PlanSubscription subscription, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _subscriptions[subscription.Id.Value] = subscription;
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryVendorTierPlanReadRepository(
    InMemoryStoreRepository stores,
    InMemoryVendorMetricsRepository metricsRepository,
    InMemoryPlanSubscriptionRepository planRepository) : IVendorTierPlanReadRepository
{
    public async Task<VendorTierPlanState?> GetByStoreIdAsync(Guid storeId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Store? store = await stores.GetByIdAsync(StoreId.From(storeId), cancellationToken).ConfigureAwait(false);
        if (store is null)
        {
            return null;
        }

        VendorMetrics? metrics = await metricsRepository.GetByStoreIdAsync(store.Id, cancellationToken).ConfigureAwait(false);
        PlanSubscription? plan = await planRepository.GetByStoreIdAsync(store.Id, cancellationToken).ConfigureAwait(false);
        RollingMetricsSnapshot? snap = metrics?.LatestMetrics;

        return new VendorTierPlanState(
            store.Id.Value,
            metrics?.CurrentTier.ToString(),
            metrics?.PendingDowngradeTier?.ToString(),
            metrics?.GraceWarningIssuedAt,
            metrics?.GraceEndsAt,
            snap?.WindowEnd,
            snap?.WindowDays,
            snap?.CompletedOrders,
            snap?.CancelledOrders,
            snap?.LateShipments,
            snap?.FaultyReturns,
            snap?.AverageRating,
            plan?.Plan.ToString(),
            plan?.MonthlyFee?.MinorUnits,
            plan?.MonthlyFee?.Currency.Code,
            plan?.CommissionReductionRate,
            plan?.StartedAt,
            plan?.CurrentPeriodEndsAt);
    }
}

internal sealed class InMemoryVendorMetricEventStore(
    InMemoryStoreRepository stores,
    InMemoryVendorMetricsRepository metricsRepository) : IVendorMetricEventStore
{
    private readonly Dictionary<Guid, VendorMetricEvent> _events = [];

    public IReadOnlyCollection<VendorMetricEvent> All => _events.Values;

    public Task<bool> RecordAsync(VendorMetricEvent metricEvent, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_events.TryAdd(metricEvent.EventId, metricEvent));
    }

    public Task<IReadOnlyList<StoreId>> GetPendingEvaluationStoreIdsAsync(
        DateTimeOffset monthStartUtc,
        int batchSize,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Dictionary<Guid, VendorMetrics> byStore = metricsRepository.All.ToDictionary(m => m.Id.Value);
        IReadOnlyList<StoreId> pending =
        [
            .. stores.All
                .Where(s => s.IsActive)
                .Where(s => !byStore.TryGetValue(s.Id.Value, out VendorMetrics? existing)
                            || !existing.LastEvaluatedAt.HasValue
                            || existing.LastEvaluatedAt.Value < monthStartUtc)
                .OrderBy(s => s.Id.Value)
                .Take(batchSize)
                .Select(s => s.Id)
        ];

        return Task.FromResult(pending);
    }

    public Task<IReadOnlyDictionary<StoreId, RollingMetricCounts>> GetRollingMetricsAsync(
        IReadOnlyCollection<StoreId> storeIds,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        HashSet<Guid> targetIds = [.. storeIds.Select(s => s.Value)];
        Dictionary<StoreId, RollingMetricCounts> result = new(storeIds.Count);

        foreach (StoreId storeId in storeIds)
        {
            List<VendorMetricEvent> windowEvents =
            [
                .. _events.Values.Where(e =>
                    targetIds.Contains(e.StoreId.Value) &&
                    e.StoreId == storeId &&
                    e.OccurredAt > windowStartUtc &&
                    e.OccurredAt <= windowEndUtc)
            ];

            int completed = windowEvents.Count(e => e.Kind == VendorMetricKind.OrderCompleted);
            int cancelled = windowEvents.Count(e => e.Kind == VendorMetricKind.LineCancelled);
            int faultyReturns = windowEvents
                .Where(e => e.Kind is VendorMetricKind.ReturnCompleted or VendorMetricKind.ItemMarkedDamaged)
                .Select(e => e.SubOrderId ?? e.EventId)
                .Distinct()
                .Count();

            List<int> ratings =
            [
                .. windowEvents
                    .Where(e => e.Kind == VendorMetricKind.ReviewPublished && e.Rating.HasValue)
                    .Select(e => e.Rating!.Value)
            ];

            decimal avgRating = ratings.Count == 0 ? 0m : Math.Round((decimal)ratings.Average(), 4, MidpointRounding.AwayFromZero);
            result[storeId] = new RollingMetricCounts(completed, cancelled, LateShipments: 0, faultyReturns, avgRating);
        }

        return Task.FromResult<IReadOnlyDictionary<StoreId, RollingMetricCounts>>(result);
    }
}

internal sealed class InMemoryVendorsUnitOfWork(
    InMemoryVendorApplicationRepository applications,
    InMemoryStoreRepository stores,
    InMemoryVendorMetricsRepository vendorMetrics,
    InMemoryPlanSubscriptionRepository planSubscriptions,
    IDispatcher dispatcher) : IVendorsUnitOfWork
{
    public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IUnitOfWorkTransaction>(new Transaction(applications, stores, vendorMetrics, planSubscriptions, dispatcher));

    private sealed class Transaction(
        InMemoryVendorApplicationRepository applications,
        InMemoryStoreRepository stores,
        InMemoryVendorMetricsRepository vendorMetrics,
        InMemoryPlanSubscriptionRepository planSubscriptions,
        IDispatcher dispatcher) : IUnitOfWorkTransaction
    {
        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            List<IDomainEvent> events = [];
            IEnumerable<IHasDomainEvents> aggregates = applications.All
                .Cast<IHasDomainEvents>()
                .Concat(stores.All)
                .Concat(vendorMetrics.All)
                .Concat(planSubscriptions.All);
            foreach (IHasDomainEvents aggregate in aggregates)
            {
                if (aggregate.DomainEvents.Count == 0)
                {
                    continue;
                }

                events.AddRange(aggregate.DomainEvents);
                aggregate.ClearDomainEvents();
            }

            foreach (IDomainEvent domainEvent in events)
            {
                Type notificationType = typeof(DomainEventNotification<>).MakeGenericType(domainEvent.GetType());
                object notification = Activator.CreateInstance(notificationType, domainEvent)!;
                await dispatcher.PublishAsync(notification, cancellationToken).ConfigureAwait(false);
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

internal sealed class TestHeaderAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "TestHeader";
    public const string UserIdHeader = "X-Test-User-Id";
    public const string RolesHeader = "X-Test-Roles";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(UserIdHeader, out var userIds) || string.IsNullOrWhiteSpace(userIds))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        List<Claim> claims = [new Claim("sub", userIds.ToString())];
        if (Request.Headers.TryGetValue(RolesHeader, out var roles) && !string.IsNullOrWhiteSpace(roles))
        {
            foreach (string role in roles.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
            }
        }

        ClaimsIdentity identity = new(claims, SchemeName);
        AuthenticationTicket ticket = new(new ClaimsPrincipal(identity), SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

internal sealed class VendorsEndpointTestHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    private VendorsEndpointTestHost(
        WebApplication app,
        FakeTimeProvider timeProvider,
        InMemoryVendorApplicationRepository applications,
        InMemoryStoreRepository stores,
        InMemoryVendorMetricsRepository vendorMetrics,
        InMemoryPlanSubscriptionRepository planSubscriptions,
        InMemoryVendorMetricEventStore metricEvents,
        InMemoryVendorsOutbox outbox,
        FakeIdentityApi identityApi,
        IStoreActiveCache storeActiveCache)
    {
        _app = app;
        TimeProvider = timeProvider;
        Applications = applications;
        Stores = stores;
        VendorMetrics = vendorMetrics;
        PlanSubscriptions = planSubscriptions;
        MetricEvents = metricEvents;
        Outbox = outbox;
        IdentityApi = identityApi;
        StoreActiveCache = storeActiveCache;
        Client = app.GetTestClient();
    }

    public FakeTimeProvider TimeProvider { get; }

    public InMemoryVendorApplicationRepository Applications { get; }

    public InMemoryStoreRepository Stores { get; }

    public InMemoryVendorMetricsRepository VendorMetrics { get; }

    public InMemoryPlanSubscriptionRepository PlanSubscriptions { get; }

    public InMemoryVendorMetricEventStore MetricEvents { get; }

    public InMemoryVendorsOutbox Outbox { get; }

    public FakeIdentityApi IdentityApi { get; }

    public IStoreActiveCache StoreActiveCache { get; }

    public HttpClient Client { get; }

    public IServiceProvider Services => _app.Services;

    public static async Task<VendorsEndpointTestHost> CreateAsync(
        DateTimeOffset? initialUtcNow = null,
        TimeSpan? storeActiveCacheTtl = null,
        CancellationToken cancellationToken = default)
    {
        FakeTimeProvider timeProvider = new(initialUtcNow ?? new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        InMemoryVendorApplicationRepository applications = new();
        InMemoryStoreRepository stores = new();
        InMemoryVendorMetricsRepository vendorMetrics = new();
        InMemoryPlanSubscriptionRepository planSubscriptions = new();
        InMemoryVendorMetricEventStore metricEvents = new(stores, vendorMetrics);
        InMemoryVendorsOutbox outbox = new();
        FakeIdentityApi identityApi = new();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        builder.Services.AddSingleton<TimeProvider>(timeProvider);
        builder.Services.AddSingleton(applications);
        builder.Services.AddSingleton<IVendorApplicationRepository>(applications);
        builder.Services.AddSingleton<IVendorApplicationReadRepository>(applications);
        builder.Services.AddSingleton(stores);
        builder.Services.AddSingleton<IStoreRepository>(stores);
        builder.Services.AddSingleton<IStoreReadRepository>(stores);
        builder.Services.AddSingleton(vendorMetrics);
        builder.Services.AddSingleton<IVendorMetricsRepository>(vendorMetrics);
        builder.Services.AddSingleton(planSubscriptions);
        builder.Services.AddSingleton<IPlanSubscriptionRepository>(planSubscriptions);
        builder.Services.AddSingleton<IVendorTierPlanReadRepository>(
            new InMemoryVendorTierPlanReadRepository(stores, vendorMetrics, planSubscriptions));
        builder.Services.AddSingleton(metricEvents);
        builder.Services.AddSingleton<IVendorMetricEventStore>(metricEvents);
        builder.Services.AddSingleton<IVendorsOutbox>(outbox);
        builder.Services.AddSingleton<IIdentityApi>(identityApi);
        builder.Services.AddOptions<VendorsPlanOptions>();
        builder.Services.Configure<VendorsCacheOptions>(options =>
        {
            if (storeActiveCacheTtl.HasValue)
            {
                options.StoreActiveTtl = storeActiveCacheTtl.Value;
            }
        });
        builder.Services.AddSingleton<IStoreActiveCache, InMemoryStoreActiveCache>();
        builder.Services.AddScoped<IVendorsApi, VendorsApi>();
        builder.Services.AddScoped<InMemoryVendorsUnitOfWork>();
        builder.Services.AddScoped<IVendorsUnitOfWork>(sp => sp.GetRequiredService<InMemoryVendorsUnitOfWork>());
        builder.Services.AddModuleUnitOfWork<IVendorsUnitOfWork, IVendorsUnitOfWork>();

        builder.Services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IVendorsUnitOfWork>());

        builder.Services.AddAuthentication(TestHeaderAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, TestHeaderAuthHandler>(TestHeaderAuthHandler.SchemeName, _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddVendorsAuthorization();

        WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapVendorsEndpoints();

        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        IStoreActiveCache cache = app.Services.GetRequiredService<IStoreActiveCache>();
        return new VendorsEndpointTestHost(app, timeProvider, applications, stores, vendorMetrics, planSubscriptions, metricEvents, outbox, identityApi, cache);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }
}
