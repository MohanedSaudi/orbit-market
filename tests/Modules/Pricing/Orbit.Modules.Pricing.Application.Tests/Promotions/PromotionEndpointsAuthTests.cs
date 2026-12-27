using System.Security.Claims;
using System.Text.Json;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Presentation;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Tests.Promotions;

public sealed class PromotionEndpointsAuthTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task ListPromotions_EndpointPolicy_AllowsAnonymousPublicRead()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StubPricingReadStore readStore = new();
        await using WebApplication app = BuildApp(readStore);
        RouteEndpoint endpoint = GetListPromotionsEndpoint(app);

        IAuthorizeData? authData = endpoint.Metadata.GetMetadata<IAuthorizeData>();
        Assert.NotNull(authData);
        Assert.Equal(PricingPolicies.PublicRead, authData.Policy);

        using IServiceScope scope = app.Services.CreateScope();
        IAuthorizationService authService = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        AuthorizationResult anonymousAuth = await authService.AuthorizeAsync(new ClaimsPrincipal(new ClaimsIdentity()), resource: null, PricingPolicies.PublicRead);
        Assert.True(anonymousAuth.Succeeded);
        Assert.True(ct.CanBeCanceled);
    }

    [Fact]
    public async Task ListPromotions_AnonymousWithActiveOnlyTrueOrDefault_ReturnsOkAndForcesActiveOnly()
    {
        StubPricingReadStore readStore = new();
        await using WebApplication app = BuildApp(readStore);
        RouteEndpoint endpoint = GetListPromotionsEndpoint(app);

        (int explicitStatus, string explicitBody) = await InvokeAsync(app, endpoint, "?activeOnly=true", authenticated: false);
        Assert.Equal(StatusCodes.Status200OK, explicitStatus);
        Assert.True(readStore.LastActiveOnly);
        PromotionDto[]? activeItems = JsonSerializer.Deserialize<PromotionDto[]>(explicitBody, WebJson);
        Assert.NotNull(activeItems);
        Assert.Single(activeItems);

        (int defaultStatus, _) = await InvokeAsync(app, endpoint, string.Empty, authenticated: false);
        Assert.Equal(StatusCodes.Status200OK, defaultStatus);
        Assert.True(readStore.LastActiveOnly);
    }

    [Fact]
    public async Task ListPromotions_AnonymousWithActiveOnlyFalse_ReturnsUnauthorized()
    {
        StubPricingReadStore readStore = new();
        await using WebApplication app = BuildApp(readStore);
        RouteEndpoint endpoint = GetListPromotionsEndpoint(app);

        (int status, _) = await InvokeAsync(app, endpoint, "?activeOnly=false", authenticated: false);
        Assert.Equal(StatusCodes.Status401Unauthorized, status);
        Assert.Equal(0, readStore.ListCalls);
    }

    [Fact]
    public async Task ListPromotions_AuthenticatedWithActiveOnlyFalse_ReturnsOkForAdmin_AndForbiddenForNonMember()
    {
        StubPricingReadStore readStore = new();
        await using WebApplication app = BuildApp(readStore);
        RouteEndpoint endpoint = GetListPromotionsEndpoint(app);

        (int nonMemberStatus, _) = await InvokeAsync(app, endpoint, "?activeOnly=false", authenticated: true, role: "Buyer");
        Assert.Equal(StatusCodes.Status403Forbidden, nonMemberStatus);
        Assert.Equal(0, readStore.ListCalls);

        (int status, string body) = await InvokeAsync(app, endpoint, "?activeOnly=false", authenticated: true, role: "Admin");
        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.False(readStore.LastActiveOnly);
        PromotionDto[]? items = JsonSerializer.Deserialize<PromotionDto[]>(body, WebJson);
        Assert.NotNull(items);
        Assert.Equal(2, items.Length);
    }

    private static WebApplication BuildApp(StubPricingReadStore readStore)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<TimeProvider>(new FixedTimeProvider(BaseTime));
        builder.Services.AddSingleton<IPricingReadStore>(readStore);
        builder.Services.AddSingleton<IVendorsApi>(new StubVendorsApi());
        builder.Services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IPricingReadStore>());
        builder.Services.AddAuthorization();
        builder.Services.AddPricingAuthorization();

        WebApplication app = builder.Build();
        app.MapPricingEndpoints();
        return app;
    }

    private static RouteEndpoint GetListPromotionsEndpoint(WebApplication app) =>
        ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(static ds => ds.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(static e =>
                e.RoutePattern.RawText == "/api/v1/pricing/promotions" &&
                e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("GET") == true);

    private static async Task<(int StatusCode, string Body)> InvokeAsync(
        WebApplication app,
        RouteEndpoint endpoint,
        string queryString,
        bool authenticated,
        string? role = null)
    {
        using IServiceScope scope = app.Services.CreateScope();
        await using MemoryStream bodyStream = new();
        DefaultHttpContext context = new()
        {
            RequestServices = scope.ServiceProvider,
            Response = { Body = bodyStream },
        };
        context.Request.Method = "GET";
        context.Request.Path = "/api/v1/pricing/promotions";
        context.Request.QueryString = new QueryString(queryString);
        if (authenticated)
        {
            List<Claim> claims = [new Claim("sub", Guid.CreateVersion7(BaseTime).ToString("D"))];
            if (!string.IsNullOrWhiteSpace(role))
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
            }

            context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
        }
        else
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity());
        }

        await endpoint.RequestDelegate!(context);
        bodyStream.Position = 0;
        using StreamReader reader = new(bodyStream);
        return (context.Response.StatusCode, await reader.ReadToEndAsync());
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StubPricingReadStore : IPricingReadStore
    {
        private readonly PromotionDto[] _items =
        [
            CreatePromotion("Active Deal", isActive: true),
            CreatePromotion("Draft Deal", isActive: false),
        ];

        public int ListCalls { get; private set; }

        public bool? LastActiveOnly { get; private set; }

        public Task<IReadOnlyList<PromotionDto>> ListPromotionsAsync(
            Guid? storeId,
            bool activeOnly,
            DateTimeOffset asOfUtc,
            int limit,
            CancellationToken cancellationToken)
        {
            ListCalls++;
            LastActiveOnly = activeOnly;
            IReadOnlyList<PromotionDto> filtered = activeOnly
                ? [.. _items.Where(p => p.IsActive)]
                : _items;
            return Task.FromResult(filtered);
        }

        public Task<PromotionDto?> GetPromotionByIdAsync(Guid promotionId, CancellationToken cancellationToken) =>
            Task.FromResult<PromotionDto?>(null);

        public Task<IReadOnlyList<PlatformCampaignDto>> ListPlatformCampaignsAsync(bool activeOnly, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PlatformCampaignDto>>([]);

        public Task<CouponDto?> GetCouponByIdAsync(Guid couponId, CancellationToken cancellationToken) =>
            Task.FromResult<CouponDto?>(null);

        public Task<IReadOnlyList<CouponDto>> ListCouponsAsync(Guid? storeId, bool activeOnly, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CouponDto>>([]);

        private static PromotionDto CreatePromotion(string name, bool isActive) =>
            new(
                Guid.CreateVersion7(BaseTime),
                Guid.CreateVersion7(BaseTime),
                CampaignId: null,
                name,
                Stage: "Cart",
                StackingGroup: "Store",
                Priority: 10,
                StartsAt: BaseTime.AddHours(-1),
                EndsAt: BaseTime.AddDays(1),
                TotalBudgetMinorUnits: null,
                SpentBudgetMinorUnits: 0,
                BudgetCurrencyCode: "EGP",
                AllowsCouponStacking: true,
                IsActive: isActive,
                ExpiredAt: null,
                Rule: new PromotionRuleDto("Percentage", 10m, null, null, null, null, null, "EGP", "Vendor", []),
                CreatedAt: BaseTime,
                UpdatedAt: BaseTime);
    }
}
