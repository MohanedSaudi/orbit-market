using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Ads.Application.Clicks;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Infrastructure;
using Orbit.Modules.Ads.Infrastructure.Fraud;
using Orbit.Modules.Ads.Presentation;

namespace Orbit.Modules.Ads.Application.Tests.Endpoints;

public sealed class AdsWalletFailClosedMetadataTests
{
    private const string DummyConn = "Host=localhost;Database=orbit_ads_test;Username=orbit;Password=orbit";

    [Fact]
    public void FinancialEndpoints_CarryFailClosedRevocationStoreFailureAttribute()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddAdsAuthorization();
        builder.Services.AddOrbitDispatcher(_ => { });
        builder.Services.AddSingleton<IClickTelemetryHasher>(new HmacClickTelemetryHasher("orbit-ads-metadata-test-key-32b!"u8));
        WebApplication app = builder.Build();
        app.MapAdsEndpoints();

        IReadOnlyList<Endpoint> endpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(static ds => ds.Endpoints)
            .ToArray();

        foreach (string name in new[] { "TopUpAdWallet", "TransferFromSalesBalance", "BookPlacement" })
        {
            Endpoint ep = Assert.Single(endpoints, e => e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == name);
            Assert.NotNull(ep.Metadata.GetMetadata<FailClosedOnRevocationStoreFailureAttribute>());
        }

        Endpoint clickEp = Assert.Single(endpoints, e => e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == "RecordAdClick");
        Assert.Null(clickEp.Metadata.GetMetadata<FailClosedOnRevocationStoreFailureAttribute>());
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void AddAdsModule_MissingSigningKeyOutsideDevOrTesting_ThrowsInvalidOperationException(string envName)
    {
        ServiceCollection services = [];
        services.AddSingleton<IHostEnvironment>(new StubHostEnvironment(envName));
        IConfiguration config = new ConfigurationBuilder().Build();

        Assert.Throws<InvalidOperationException>(() =>
        {
            services.AddAdsModule(DummyConn, config);
            using ServiceProvider sp = services.BuildServiceProvider();
            _ = sp.GetRequiredService<IClickTokenSigner>();
        });
    }

    [Theory]
    [InlineData("Development", null)]
    [InlineData("Testing", null)]
    [InlineData("Production", "orbit-ads-production-signing-key-32bytes!")]
    public void AddAdsModule_AllowsDevTestingOrConfiguredProductionKey(string envName, string? signingKey)
    {
        ServiceCollection services = [];
        services.AddSingleton<IHostEnvironment>(new StubHostEnvironment(envName));
        Dictionary<string, string?> values = signingKey is null ? [] : new() { ["Ads:ClickTokenSigningKey"] = signingKey };
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        services.AddAdsModule(DummyConn, config);
        using ServiceProvider sp = services.BuildServiceProvider();
        Assert.NotNull(sp.GetRequiredService<IClickTokenSigner>());
        Assert.NotNull(sp.GetRequiredService<IClickTelemetryHasher>());
    }

    [Fact]
    public async Task AuthorizeStoreAccessAsync_WhenVendorsApiMissing_FailsClosedWithInvalidOperationException()
    {
        DefaultHttpContext ctx = new() { RequestServices = new ServiceCollection().BuildServiceProvider() };
        ClaimsPrincipal user = new(new ClaimsIdentity([new Claim("sub", Guid.CreateVersion7().ToString("D"))], "Test"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AdsClaimsHelper.AuthorizeStoreAccessAsync(Guid.CreateVersion7(), user, ctx, TestContext.Current.CancellationToken));
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Orbit.Tests";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
