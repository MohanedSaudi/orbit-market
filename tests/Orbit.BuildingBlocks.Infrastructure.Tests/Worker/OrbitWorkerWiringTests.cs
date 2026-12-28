using System.Text.Json;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence.Partitioning;
using Orbit.Modules.Ads.Contracts;
using Orbit.Modules.Ads.Infrastructure.Jobs;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Fulfillment.Contracts;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Infrastructure.Jobs;
using Orbit.Modules.Notifications.Contracts;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Infrastructure.Jobs;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Reporting.Contracts;
using Orbit.Modules.Reviews.Contracts;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Worker;
using Orbit.Worker.Jobs;
using Orbit.Worker.Messaging;
using Orbit.Worker.Outbox;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Worker;

public sealed class OrbitWorkerWiringTests
{
    [Fact]
    public async Task WorkerServiceRegistration_WiresAll12Modules_10OutboxSchemas_ValidConsumers_AndJobs()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:orbit"] = "Host=127.0.0.1;Port=5432;Database=orbit_worker_test;Username=orbit;Password=orbit",
                ["ConnectionStrings:orbit-jobs"] = "Host=127.0.0.1;Port=5432;Database=orbit_jobs_test;Username=orbit;Password=orbit",
                ["ConnectionStrings:rabbitmq"] = "amqp://guest:guest@127.0.0.1:5672/",
                ["ConnectionStrings:redis"] = "127.0.0.1:6379,abortConnect=false,connectTimeout=100",
            })
            .Build();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddOrbitWorkerServices(configuration, new FakeHostEnvironment("Development"));

        await using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });

        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider scoped = scope.ServiceProvider;

        // Verify all 12 module registrations are present in DI.
        Assert.NotNull(scoped.GetRequiredService<IIdentityApi>());
        Assert.NotNull(scoped.GetRequiredService<IVendorsApi>());
        Assert.Contains(
            services,
            static d => string.Equals(
                d.ServiceType.FullName,
                "Orbit.Modules.Catalog.Infrastructure.Persistence.CatalogDbContext",
                StringComparison.Ordinal));
        Assert.NotNull(scoped.GetRequiredService<IInventoryApi>());
        Assert.NotNull(scoped.GetRequiredService<IPricingApi>());
        Assert.NotNull(scoped.GetRequiredService<IPaymentsApi>());
        Assert.NotNull(scoped.GetRequiredService<IOrderingApi>());
        Assert.NotNull(scoped.GetRequiredService<IFulfillmentApi>());
        Assert.NotNull(scoped.GetRequiredService<IAdsApi>());
        Assert.NotNull(scoped.GetRequiredService<INotificationsApi>());
        Assert.NotNull(scoped.GetRequiredService<IReportingApi>());
        Assert.NotNull(scoped.GetRequiredService<IReviewsApi>());

        // Verify all 10 publishing outbox schemas are registered.
        HashSet<string> outboxSchemas =
        [
            .. provider.GetServices<OutboxSchemaRegistration>().Select(static r => r.Schema),
        ];
        string[] expectedOutboxSchemas =
        [
            "identity",
            "ordering",
            "payments",
            "pricing",
            "vendors",
            "reviews",
            "catalog",
            "inventory",
            "fulfillment",
            "ads",
        ];
        Assert.Equal(expectedOutboxSchemas.Length, outboxSchemas.Count);
        foreach (string schema in expectedOutboxSchemas)
        {
            Assert.Contains(schema, outboxSchemas);
        }

        // Verify consumer queue registrations pass validator with zero duplicates and zero schema/inbox conflicts.
        RabbitMqConsumerOptions consumerOptions = provider.GetRequiredService<RabbitMqConsumerOptions>();
        List<ConsumerQueueRegistration> consumerQueues = [.. provider.GetServices<ConsumerQueueRegistration>()];
        ConsumerRegistrationValidator.Validate(consumerOptions, consumerQueues);
        Assert.Equal(consumerQueues.Count, consumerQueues.Select(static q => q.QueueName).Distinct(StringComparer.Ordinal).Count());

        // Verify IntegrationEventTypeRegistry is shared across concrete and interface registrations and populated.
        IntegrationEventTypeRegistry concreteRegistry = provider.GetRequiredService<IntegrationEventTypeRegistry>();
        IIntegrationEventTypeRegistry ifaceRegistry = provider.GetRequiredService<IIntegrationEventTypeRegistry>();
        Assert.Same(concreteRegistry, ifaceRegistry);
        Assert.True(ifaceRegistry.TryResolve(CatalogEventTypes.ProductPublished, 1, out _));
        Assert.True(ifaceRegistry.TryResolve("vendors.vendor-approved", 1, out _));
        Assert.True(ifaceRegistry.TryResolve("reviews.review-published", 1, out _));
        Assert.True(ifaceRegistry.TryResolve("ads.campaign-activated", 1, out _));
        Assert.True(ifaceRegistry.TryResolve("fulfillment.shipment-delivered", 1, out _));

        // Verify every registered event matching a queue routing key has at least one DI handler owned by the queue's module.
        foreach (ConsumerQueueRegistration queue in consumerQueues)
        {
            foreach ((IntegrationEventTypeKey key, Type payloadType) in ifaceRegistry.Registrations)
            {
                if (!queue.RoutingKeys.Any(pattern => AmqpTopicPatternMatcher.PatternsOverlap(pattern, key.EventType)))
                {
                    continue;
                }

                Type handlerType = typeof(IIntegrationEventHandler<>).MakeGenericType(payloadType);
                bool hasHandler = scoped.GetServices(handlerType).Any(h =>
                    h is not null && RabbitMqConsumerHost.IsHandlerOwnedByModule(h.GetType(), queue.ConsumerModule));

                Assert.True(
                    hasHandler,
                    $"Queue '{queue.QueueName}' (module '{queue.ConsumerModule}') has no DI handler for matching event '{key.EventType}' v{key.Version} ({payloadType.Name}).");
            }
        }

        // Verify RabbitMqOptions.Mandatory is false in Orbit.Worker and consumer/topology hosted services are ordered correctly.
        RabbitMqOptions rabbitOptions = provider.GetRequiredService<RabbitMqOptions>();
        Assert.False(rabbitOptions.Mandatory);

        List<IHostedService> hostedServices = [.. provider.GetServices<IHostedService>()];
        int topologyIndex = hostedServices.FindIndex(static s => s is RabbitMqTopologyStartupHostedService);
        int consumerIndex = hostedServices.FindIndex(static s => s is RabbitMqConsumerHost);
        Assert.True(topologyIndex >= 0, "RabbitMqTopologyStartupHostedService must be registered.");
        Assert.True(consumerIndex >= 0, "RabbitMqConsumerHost must be registered.");
        Assert.True(topologyIndex < consumerIndex, "Topology initializer must start before RabbitMqConsumerHost.");

        // Verify Hangfire connection string prefers orbit-jobs and falls back to hangfire.
        HangfireJobOptions hangfireOptions = provider.GetRequiredService<HangfireJobOptions>();
        Assert.Contains("orbit_jobs_test", hangfireOptions.ConnectionString, StringComparison.Ordinal);

        // Verify partitioning and new recurring jobs are registered.
        HashSet<string> jobIds =
        [
            .. provider.GetServices<RecurringJobRegistration>()
                .Where(static j => j.Enabled)
                .Select(static j => j.JobId),
        ];
        Assert.Contains(ExpireReservationsJob.JobId, jobIds);
        Assert.Contains(BuildPayoutBatchJob.JobId, jobIds);
        Assert.Contains(ExpirePlacementsJob.JobId, jobIds);
        Assert.Contains(DailyBudgetResetJob.JobId, jobIds);
        Assert.Contains(AdSpendSettlementJob.JobId, jobIds);
        Assert.Contains(QualityScoreRefreshJob.JobId, jobIds);
        Assert.Contains(PartitionPreCreationJob.JobId, jobIds);

        List<PartitionedTableSpec> partitionedTables = [.. provider.GetServices<PartitionedTableSpec>()];
        Assert.Equal(12, partitionedTables.Count);
        Assert.NotNull(provider.GetRequiredService<PartitionPreCreationJob>());
        Assert.NotNull(provider.GetRequiredService<QualityScoreRefreshJob>());
    }

    [Fact]
    public void ResolveHangfireConnectionString_PrefersOrbitJobsAndFallsBackToHangfire()
    {
        IConfiguration both = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:orbit-jobs"] = "Host=jobs-primary",
                ["ConnectionStrings:hangfire"] = "Host=jobs-legacy",
            })
            .Build();
        Assert.Equal("Host=jobs-primary", WorkerServiceRegistration.ResolveHangfireConnectionString(both));

        IConfiguration legacyOnly = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:hangfire"] = "Host=jobs-legacy",
            })
            .Build();
        Assert.Equal("Host=jobs-legacy", WorkerServiceRegistration.ResolveHangfireConnectionString(legacyOnly));
    }

    [Fact]
    public void OrbitRealmJson_ContainsRequiredRoles_ProtocolMappers_BackchannelUrl_AndAdminApiClient()
    {
        string repoRoot = FindRepoRoot();
        string realmPath = Path.Combine(repoRoot, "infra", "keycloak", "orbit-realm.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(realmPath));
        JsonElement root = doc.RootElement;

        HashSet<string> roles =
        [
            .. root.GetProperty("roles").GetProperty("realm")
                .EnumerateArray()
                .Select(static r => r.GetProperty("name").GetString() ?? string.Empty),
        ];
        Assert.Contains("Moderator", roles);
        Assert.Contains("SeniorSupport", roles);
        Assert.Contains("SupportAgent", roles);

        JsonElement[] clients = [.. root.GetProperty("clients").EnumerateArray()];
        JsonElement bffClient = clients.Single(static c => c.GetProperty("clientId").GetString() == "orbit-bff");
        Assert.Equal(
            "${env.ORBIT_BFF_BACKCHANNEL_LOGOUT_URL:http://host.docker.internal:5000/bff/backchannel-logout}",
            bffClient.GetProperty("attributes").GetProperty("backchannel.logout.url").GetString());

        JsonElement[] mappers = [.. bffClient.GetProperty("protocolMappers").EnumerateArray()];
        JsonElement rolesMapper = mappers.Single(static m =>
            m.GetProperty("protocolMapper").GetString() == "oidc-usermodel-realm-role-mapper"
            && m.GetProperty("config").GetProperty("claim.name").GetString() == "roles");
        Assert.Equal("true", rolesMapper.GetProperty("config").GetProperty("multivalued").GetString());
        Assert.Equal("true", rolesMapper.GetProperty("config").GetProperty("id.token.claim").GetString());
        Assert.Equal("true", rolesMapper.GetProperty("config").GetProperty("access.token.claim").GetString());

        JsonElement authTimeMapper = mappers.Single(static m =>
            m.GetProperty("protocolMapper").GetString() == "oidc-usersessionmodel-note-mapper"
            && m.GetProperty("config").GetProperty("claim.name").GetString() == "auth_time");
        Assert.Equal("AUTH_TIME", authTimeMapper.GetProperty("config").GetProperty("user.session.note").GetString());
        Assert.Equal("true", authTimeMapper.GetProperty("config").GetProperty("id.token.claim").GetString());
        Assert.Equal("true", authTimeMapper.GetProperty("config").GetProperty("access.token.claim").GetString());

        JsonElement adminClient = clients.Single(static c => c.GetProperty("clientId").GetString() == "orbit-admin-api");
        Assert.False(adminClient.GetProperty("publicClient").GetBoolean());
        Assert.True(adminClient.GetProperty("serviceAccountsEnabled").GetBoolean());
        Assert.False(adminClient.GetProperty("standardFlowEnabled").GetBoolean());
        Assert.False(adminClient.GetProperty("directAccessGrantsEnabled").GetBoolean());

        JsonElement[] users = [.. root.GetProperty("users").EnumerateArray()];
        JsonElement serviceAccountUser = users.Single(static u =>
            u.TryGetProperty("serviceAccountClientId", out JsonElement clientId)
            && clientId.GetString() == "orbit-admin-api");
        HashSet<string> realmMgmtRoles =
        [
            .. serviceAccountUser.GetProperty("clientRoles").GetProperty("realm-management")
                .EnumerateArray()
                .Select(static r => r.GetString() ?? string.Empty),
        ];
        Assert.Contains("manage-users", realmMgmtRoles);
        Assert.Contains("view-users", realmMgmtRoles);
        Assert.Contains("manage-realm", realmMgmtRoles);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Orbit.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Orbit.Worker.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
