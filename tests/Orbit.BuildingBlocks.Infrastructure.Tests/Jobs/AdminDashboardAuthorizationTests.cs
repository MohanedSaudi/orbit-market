using System.Security.Claims;

using Hangfire;
using Hangfire.Dashboard;
using Hangfire.Storage;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using Orbit.Worker.Jobs;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Jobs;

public sealed class AdminDashboardAuthorizationTests
{
    [Fact]
    public async Task AuthorizeAsync_WhenUserIsAnonymous_ReturnsFalse()
    {
        var filter = new AdminPolicyDashboardAuthorizationFilter();
        DashboardContext context = CreateContext(
            new ClaimsPrincipal(new ClaimsIdentity()),
            configureServices: services => services.AddAuthorizationBuilder()
                .AddPolicy("Admin", policy => policy.RequireRole("Admin")));

        bool allowed = await filter.AuthorizeAsync(context);

        Assert.False(allowed);
    }

    [Fact]
    public async Task AuthorizeAsync_WhenAuthenticatedButNotAdmin_ReturnsFalse()
    {
        var filter = new AdminPolicyDashboardAuthorizationFilter();
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Role, "Customer")], authenticationType: "TestBearer");
        DashboardContext context = CreateContext(
            new ClaimsPrincipal(identity),
            configureServices: services => services.AddAuthorizationBuilder()
                .AddPolicy("Admin", policy => policy.RequireRole("Admin")));

        bool allowed = await filter.AuthorizeAsync(context);

        Assert.False(allowed);
    }

    [Fact]
    public async Task AuthorizeAsync_WhenAuthenticatedAndAdminPolicySucceeds_ReturnsTrue()
    {
        var filter = new AdminPolicyDashboardAuthorizationFilter();
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], authenticationType: "TestBearer");
        DashboardContext context = CreateContext(
            new ClaimsPrincipal(identity),
            configureServices: services => services.AddAuthorizationBuilder()
                .AddPolicy("Admin", policy => policy.RequireRole("Admin")));

        bool allowed = await filter.AuthorizeAsync(context);

        Assert.True(allowed);
    }

    [Fact]
    public async Task AuthorizeAsync_WhenAuthorizationServiceMissing_FailsClosed()
    {
        var filter = new AdminPolicyDashboardAuthorizationFilter();
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], authenticationType: "TestBearer");
        DashboardContext context = CreateContext(new ClaimsPrincipal(identity), configureServices: null);

        bool allowed = await filter.AuthorizeAsync(context);

        Assert.False(allowed);
    }

    [Fact]
    public async Task AuthorizeAsync_WhenContextIsNotAspNetCoreDashboardContext_FailsClosed()
    {
        var filter = new AdminPolicyDashboardAuthorizationFilter();
        DashboardContext context = new NonAspNetDashboardContext(new StubJobStorage(), new DashboardOptions());

        bool allowed = await filter.AuthorizeAsync(context);

        Assert.False(allowed);
    }

    [Fact]
    public void CreateOrbitDashboardOptions_ClearsLocalRequestsBypass_AndUsesAdminPolicyFilter()
    {
        var jobOptions = new HangfireJobOptions
        {
            ConnectionString = "Host=localhost;Database=orbit_jobs;Username=orbit;Password=orbit"
        };

        DashboardOptions dashboardOptions = HangfireWorkerServiceCollectionExtensions.CreateOrbitDashboardOptions(jobOptions);

        Assert.Empty(dashboardOptions.Authorization);
        IDashboardAsyncAuthorizationFilter asyncFilter = Assert.Single(dashboardOptions.AsyncAuthorization);
        Assert.IsType<AdminPolicyDashboardAuthorizationFilter>(asyncFilter);
        Assert.False(dashboardOptions.DisplayStorageConnectionString);
        Assert.False(dashboardOptions.IgnoreAntiforgeryToken);
    }

    private static AspNetCoreDashboardContext CreateContext(
        ClaimsPrincipal user,
        Action<IServiceCollection>? configureServices)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        configureServices?.Invoke(services);
        ServiceProvider provider = services.BuildServiceProvider();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = provider,
            User = user
        };

        return new AspNetCoreDashboardContext(new StubJobStorage(), new DashboardOptions(), httpContext);
    }

    private sealed class NonAspNetDashboardContext(JobStorage storage, DashboardOptions options)
        : DashboardContext(storage, options);

    private sealed class StubJobStorage : JobStorage
    {
        public override IMonitoringApi GetMonitoringApi() => throw new NotSupportedException();

        public override IStorageConnection GetConnection() => throw new NotSupportedException();
    }
}
