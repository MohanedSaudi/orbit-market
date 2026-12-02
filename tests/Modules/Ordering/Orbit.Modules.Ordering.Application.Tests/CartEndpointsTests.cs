using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.Modules.Ordering.Application.Abstractions;
using Orbit.Modules.Ordering.Application.Carts;
using Orbit.Modules.Ordering.Application.Carts.GetCart;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Presentation;
using Orbit.Modules.Ordering.Presentation.Carts;
using Orbit.Modules.Pricing.Contracts;

namespace Orbit.Modules.Ordering.Application.Tests;

public sealed class CartEndpointsTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GuestFlow_SetsHttpOnlyCookie_AndMergeRequiresAuthAndClearsCookie()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid storeId = Guid.CreateVersion7();
        Guid sku1 = Guid.CreateVersion7();
        Guid sku2 = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();

        await using CartEndpointTestHost host = await CartEndpointTestHost.CreateAsync(BaseTime, ct);
        host.PricingApi.SetPrice(sku1, storeId, 10_000, "EGP");
        host.PricingApi.SetPrice(sku2, storeId, 20_000, "EGP");

        // 1. Guest adds first item -> receives HttpOnly guest cart cookie
        using HttpResponseMessage addRes = await host.Client.PostAsJsonAsync(
            "/api/v1/ordering/cart/items",
            new AddCartItemRequest(sku1, storeId, 2),
            ct);

        Assert.Equal(HttpStatusCode.OK, addRes.StatusCode);
        string setCookie = Assert.Single(addRes.Headers.GetValues("Set-Cookie"));
        Assert.Contains($"{GuestCartCookieHelper.CookieName}=", setCookie, StringComparison.Ordinal);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);

        string cookiePair = setCookie.Split(';', 2)[0];

        // 2. Guest adds second item using cookie, then GETs cart
        using var add2Req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ordering/cart/items")
        {
            Content = JsonContent.Create(new AddCartItemRequest(sku2, storeId, 1)),
        };
        add2Req.Headers.Add("Cookie", cookiePair);
        using HttpResponseMessage add2Res = await host.Client.SendAsync(add2Req, ct);
        Assert.Equal(HttpStatusCode.OK, add2Res.StatusCode);

        using var getReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/ordering/cart");
        getReq.Headers.Add("Cookie", cookiePair);
        using HttpResponseMessage getRes = await host.Client.SendAsync(getReq, ct);
        Assert.Equal(HttpStatusCode.OK, getRes.StatusCode);
        CartResponse? guestCart = await getRes.Content.ReadFromJsonAsync<CartResponse>(ct);
        Assert.NotNull(guestCart);
        Assert.True(guestCart.IsGuest);
        Assert.Equal(2, guestCart.Items.Count);
        Assert.Equal(40_000, guestCart.SubtotalMinorUnits);

        // 3. Unauthenticated merge -> 401 Unauthorized
        using var unauthMergeReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ordering/cart/merge");
        unauthMergeReq.Headers.Add("Cookie", cookiePair);
        using HttpResponseMessage unauthMergeRes = await host.Client.SendAsync(unauthMergeReq, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthMergeRes.StatusCode);

        // 4. Price updates before buyer signs in and merges
        host.PricingApi.SetPrice(sku1, storeId, 12_000, "EGP");
        using var mergeReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ordering/cart/merge");
        mergeReq.Headers.Add("Cookie", cookiePair);
        mergeReq.Headers.Add(TestAuthHandler.UserIdHeader, buyerId.ToString());
        using HttpResponseMessage mergeRes = await host.Client.SendAsync(mergeReq, ct);

        Assert.Equal(HttpStatusCode.OK, mergeRes.StatusCode);
        CartResponse? mergedCart = await mergeRes.Content.ReadFromJsonAsync<CartResponse>(ct);
        Assert.NotNull(mergedCart);
        Assert.False(mergedCart.IsGuest);
        Assert.Equal(2, mergedCart.Items.Count);
        Assert.Equal(44_000, mergedCart.SubtotalMinorUnits);

        // Guest cookie is expired/cleared on merge
        string clearedCookie = Assert.Single(mergeRes.Headers.GetValues("Set-Cookie"));
        Assert.Contains($"{GuestCartCookieHelper.CookieName}=", clearedCookie, StringComparison.Ordinal);
        Assert.Contains("expires=", clearedCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Endpoints_ReturnProblemDetailsOnValidationError_AndNeverExposeExpireCartsHttpRoute()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CartEndpointTestHost host = await CartEndpointTestHost.CreateAsync(BaseTime, ct);

        using HttpResponseMessage invalid = await host.Client.PostAsJsonAsync(
            "/api/v1/ordering/cart/items",
            new AddCartItemRequest(Guid.Empty, Guid.CreateVersion7(), 0),
            ct);

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        ProblemDetails? problem = await invalid.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);

        // AR-04: ExpireCarts must never be exposed over HTTP
        EndpointDataSource dataSource = host.Services.GetRequiredService<EndpointDataSource>();
        Assert.DoesNotContain(
            dataSource.Endpoints.OfType<RouteEndpoint>(),
            ep => (ep.RoutePattern.RawText ?? string.Empty).Contains("expire", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class CartEndpointTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private CartEndpointTestHost(WebApplication app, FakePricingApi pricingApi)
        {
            _app = app;
            PricingApi = pricingApi;
            Client = app.GetTestClient();
        }

        public HttpClient Client { get; }

        public FakePricingApi PricingApi { get; }

        public IServiceProvider Services => _app.Services;

        public static async Task<CartEndpointTestHost> CreateAsync(DateTimeOffset now, CancellationToken ct)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();

            var clock = new FakeTimeProvider(now);
            var cartRepo = new FakeCartRepository();
            var readRepo = new FakeCartReadRepository(cartRepo);
            var pricingApi = new FakePricingApi();

            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddSingleton<ICartRepository>(cartRepo);
            builder.Services.AddSingleton<ICartReadRepository>(readRepo);
            builder.Services.AddSingleton<IPricingApi>(pricingApi);
            builder.Services.AddSingleton<IOrderingUnitOfWork, NoOpOrderingUnitOfWork>();
            builder.Services.AddModuleUnitOfWork<IOrderingUnitOfWork, IOrderingUnitOfWork>();
            builder.Services.AddOrbitDispatcher(options =>
                options.RegisterServicesFromAssemblyContaining<IOrderingUnitOfWork>());

            builder.Services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            builder.Services.AddOrderingAuthorization();
            builder.Services.AddProblemDetails();

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapOrderingEndpoints();

            await app.StartAsync(ct).ConfigureAwait(false);
            return new CartEndpointTestHost(app, pricingApi);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class NoOpOrderingUnitOfWork : IOrderingUnitOfWork
    {
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IUnitOfWorkTransaction>(new NoOpTransaction());

        private sealed class NoOpTransaction : IUnitOfWorkTransaction
        {
            public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "TestScheme";
        public const string UserIdHeader = "X-Test-User-Id";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserIdHeader, out var values) ||
                string.IsNullOrWhiteSpace(values.ToString()))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            Claim[] claims = [new("user_id", values.ToString())];
            var identity = new ClaimsIdentity(claims, SchemeName);
            var principal = new ClaimsPrincipal(identity);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
        }
    }
}
