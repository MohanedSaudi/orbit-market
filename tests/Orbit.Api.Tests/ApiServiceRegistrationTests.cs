using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Orbit.Api.Tests;

public sealed class ApiServiceRegistrationTests
{
    [Fact]
    public void HostStartup_WithOrbitConnectionString_ValidatesAllModuleDiRegistrations()
    {
        using OrbitApiDiValidationFactory factory = new();

        // Accessing Server boots WebApplication with Development ValidateOnBuild/ValidateScopes enabled.
        Assert.NotNull(factory.Server);
    }

    [Fact]
    public void HostStartup_MapsCatalogLoadSuiteEndpoints()
    {
        using OrbitApiDiValidationFactory factory = new();

        EndpointDataSource endpointDataSource = factory.Services.GetRequiredService<EndpointDataSource>();
        HashSet<string> routePatterns =
        [
            .. endpointDataSource.Endpoints
                .OfType<RouteEndpoint>()
                .Select(static e => e.RoutePattern.RawText ?? string.Empty),
        ];

        Assert.Contains("/api/v1/catalog/listings", routePatterns);
        Assert.Contains("/api/v1/catalog/listings/{listingId:guid}", routePatterns);
        Assert.Contains("/api/v1/catalog/categories/tree", routePatterns);
    }

    private sealed class OrbitApiDiValidationFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting(
                "ConnectionStrings:orbit",
                "Host=127.0.0.1;Port=5432;Database=orbit_di_check;Username=orbit;Password=orbit");
            builder.UseSetting(
                "ConnectionStrings:redis",
                "127.0.0.1:6379,abortConnect=false,connectTimeout=100");
        }
    }
}
