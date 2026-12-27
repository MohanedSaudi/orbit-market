using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Application.Coupons;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Presentation;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Application.Tests;

public sealed class ReportingExportAndPricingCrossStoreAuthzTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task PricingReads_EnforceStoreMembershipOrAdmin_ForGetAndInactiveList()
    {
        Guid storeA = Guid.CreateVersion7(BaseTime);
        Guid storeB = Guid.CreateVersion7(BaseTime);
        Guid vendorA = Guid.CreateVersion7(BaseTime);
        Guid vendorB = Guid.CreateVersion7(BaseTime);
        Guid admin = Guid.CreateVersion7(BaseTime);

        CouponDto couponB = CreateCoupon(storeB);
        PromotionDto promoB = CreatePromotion(storeB);

        StubReadStore readStore = new(couponB, promoB);
        ConfigurableVendorsApi vendorsApi = new();
        vendorsApi.AddMember(storeA, vendorA);
        vendorsApi.AddMember(storeB, vendorB);

        await using WebApplication app = BuildApp(readStore, vendorsApi);

        // 1. Vendor A requesting GET /api/v1/pricing/coupons?activeOnly=false&storeId=storeB -> 403 Forbidden.
        Assert.Equal(StatusCodes.Status403Forbidden,
            await InvokeAsync(app, "/api/v1/pricing/coupons", $"?activeOnly=false&storeId={storeB:D}", vendorA, "VendorOwner"));

        // 2. Vendor A requesting GET /api/v1/pricing/coupons?activeOnly=false (no storeId) -> 403 Forbidden; Admin -> 200 OK.
        Assert.Equal(StatusCodes.Status403Forbidden,
            await InvokeAsync(app, "/api/v1/pricing/coupons", "?activeOnly=false", vendorA, "VendorOwner"));
        Assert.Equal(StatusCodes.Status200OK,
            await InvokeAsync(app, "/api/v1/pricing/coupons", "?activeOnly=false", admin, "Admin"));

        // 3. Vendor B requesting own store inactive coupons -> 200 OK.
        Assert.Equal(StatusCodes.Status200OK,
            await InvokeAsync(app, "/api/v1/pricing/coupons", $"?activeOnly=false&storeId={storeB:D}", vendorB, "VendorOwner"));

        // 4. GetCoupon by ID: Vendor A -> 403, Vendor B -> 200, Admin -> 200.
        Assert.Equal(StatusCodes.Status403Forbidden,
            await InvokeAsync(app, "/api/v1/pricing/coupons/{couponId:guid}", "", vendorA, "VendorOwner", ("couponId", couponB.CouponId)));
        Assert.Equal(StatusCodes.Status200OK,
            await InvokeAsync(app, "/api/v1/pricing/coupons/{couponId:guid}", "", vendorB, "VendorOwner", ("couponId", couponB.CouponId)));
        Assert.Equal(StatusCodes.Status200OK,
            await InvokeAsync(app, "/api/v1/pricing/coupons/{couponId:guid}", "", admin, "Admin", ("couponId", couponB.CouponId)));

        // 5. ListPromotions activeOnly=false & GetPromotion by ID: Vendor A -> 403, Vendor B -> 200, Admin -> 200.
        Assert.Equal(StatusCodes.Status403Forbidden,
            await InvokeAsync(app, "/api/v1/pricing/promotions", $"?activeOnly=false&storeId={storeB:D}", vendorA, "VendorOwner"));
        Assert.Equal(StatusCodes.Status200OK,
            await InvokeAsync(app, "/api/v1/pricing/promotions", $"?activeOnly=false&storeId={storeB:D}", vendorB, "VendorOwner"));
        Assert.Equal(StatusCodes.Status403Forbidden,
            await InvokeAsync(app, "/api/v1/pricing/promotions/{promotionId:guid}", "", vendorA, "VendorOwner", ("promotionId", promoB.PromotionId)));
        Assert.Equal(StatusCodes.Status200OK,
            await InvokeAsync(app, "/api/v1/pricing/promotions/{promotionId:guid}", "", vendorB, "VendorOwner", ("promotionId", promoB.PromotionId)));
        Assert.Equal(StatusCodes.Status200OK,
            await InvokeAsync(app, "/api/v1/pricing/promotions/{promotionId:guid}", "", admin, "Admin", ("promotionId", promoB.PromotionId)));
    }

    [Fact]
    public async Task SuspendedStore_CannotAuthorizePricingMutations()
    {
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid ownerId = Guid.CreateVersion7(BaseTime);
        ConfigurableVendorsApi vendorsApi = new();
        vendorsApi.AddMember(storeId, ownerId);
        vendorsApi.Suspend(storeId);

        Result result = await CouponMapper.EnsureStoreAuthorizationAsync(
            vendorsApi, storeId, ownerId, isAdmin: false, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Forbidden, result.Error.Type);
    }

    private static WebApplication BuildApp(IPricingReadStore readStore, IVendorsApi vendorsApi)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<TimeProvider>(new FakeTimeProvider(BaseTime));
        builder.Services.AddSingleton(readStore);
        builder.Services.AddSingleton(vendorsApi);
        builder.Services.AddOrbitDispatcher(o => o.RegisterServicesFromAssemblyContaining<IPricingReadStore>());
        builder.Services.AddAuthorization();
        builder.Services.AddPricingAuthorization();
        WebApplication app = builder.Build();
        app.MapPricingEndpoints();
        return app;
    }

    private static async Task<int> InvokeAsync(
        WebApplication app,
        string routePattern,
        string queryString,
        Guid userId,
        string role,
        (string Key, Guid Value)? routeValue = null)
    {
        RouteEndpoint endpoint = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(static ds => ds.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == routePattern &&
                         e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("GET") == true);

        using IServiceScope scope = app.Services.CreateScope();
        await using MemoryStream body = new();
        DefaultHttpContext ctx = new() { RequestServices = scope.ServiceProvider, Response = { Body = body } };
        ctx.Request.Method = "GET";
        ctx.Request.Path = routePattern;
        ctx.Request.QueryString = new QueryString(queryString);
        if (routeValue is { } rv)
        {
            ctx.Request.RouteValues[rv.Key] = rv.Value.ToString("D");
        }

        ctx.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("user_id", userId.ToString("D")), new Claim(ClaimTypes.Role, role)],
            "Test"));

        await endpoint.RequestDelegate!(ctx);
        return ctx.Response.StatusCode;
    }

    private static CouponDto CreateCoupon(Guid storeId) =>
        new(Guid.CreateVersion7(BaseTime), storeId, "SAVE10", "Percentage", 10m, null, null, null, "EGP", 100, 1, 0,
            BaseTime.AddHours(-1), BaseTime.AddDays(5), false, false, false, BaseTime, BaseTime);

    private static PromotionDto CreatePromotion(Guid storeId) =>
        new(Guid.CreateVersion7(BaseTime), storeId, null, "Draft Promo", "Cart", "Store", 10,
            BaseTime.AddHours(-1), BaseTime.AddDays(5), null, 0, "EGP", true, false, null,
            new PromotionRuleDto("Percentage", 10m, null, null, null, null, null, "EGP", "Vendor", []),
            BaseTime, BaseTime);

    private sealed class ConfigurableVendorsApi : IVendorsApi
    {
        private readonly HashSet<(Guid StoreId, Guid UserId)> _members = [];
        private readonly HashSet<Guid> _suspended = [];
        public void AddMember(Guid storeId, Guid userId) => _members.Add((storeId, userId));
        public void Suspend(Guid storeId) => _suspended.Add(storeId);
        public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken ct) => Task.FromResult<StoreDto?>(null);
        public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken ct) => Task.FromResult(!_suspended.Contains(storeId));
        public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken ct) =>
            Task.FromResult(!_suspended.Contains(storeId) && _members.Contains((storeId, userId)));
    }

    private sealed class StubReadStore(CouponDto coupon, PromotionDto promo) : IPricingReadStore
    {
        public Task<CouponDto?> GetCouponByIdAsync(Guid couponId, CancellationToken ct) =>
            Task.FromResult(couponId == coupon.CouponId ? coupon : null);
        public Task<IReadOnlyList<CouponDto>> ListCouponsAsync(Guid? storeId, bool activeOnly, int limit, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<CouponDto>>([coupon]);
        public Task<PromotionDto?> GetPromotionByIdAsync(Guid promotionId, CancellationToken ct) =>
            Task.FromResult(promotionId == promo.PromotionId ? promo : null);
        public Task<IReadOnlyList<PromotionDto>> ListPromotionsAsync(Guid? storeId, bool activeOnly, DateTimeOffset asOfUtc, int limit, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PromotionDto>>([promo]);
        public Task<IReadOnlyList<PlatformCampaignDto>> ListPlatformCampaignsAsync(bool activeOnly, int limit, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PlatformCampaignDto>>([]);
    }
}
