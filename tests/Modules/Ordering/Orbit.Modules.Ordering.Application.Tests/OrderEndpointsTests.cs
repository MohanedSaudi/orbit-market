using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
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
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Application.Orders.CancelOrder;
using Orbit.Modules.Ordering.Application.Orders.CancelOrderLine;
using Orbit.Modules.Ordering.Application.Orders.GetOrderTimeline;
using Orbit.Modules.Ordering.Application.Orders.ListBuyerOrders;
using Orbit.Modules.Ordering.Application.Orders.ListVendorPickList;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Presentation;

namespace Orbit.Modules.Ordering.Application.Tests;

public sealed class OrderEndpointsTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task VendorConfirmPackPickList_AndBuyerOrdersTimeline_EnforceAuthAndAr04()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid buyerA = Guid.CreateVersion7();
        Guid buyerB = Guid.CreateVersion7();
        Guid storeA = Guid.CreateVersion7();
        Guid storeB = Guid.CreateVersion7();
        Guid packerA = Guid.CreateVersion7();
        Guid packerB = Guid.CreateVersion7();

        await using OrderEndpointTestHost host = await OrderEndpointTestHost.CreateAsync(BaseTime, ct);
        host.VendorsGateway.AddMember(storeA, packerA);
        host.VendorsGateway.AddMember(storeB, packerB);

        SubOrder orderA = OrderOperationsHandlerTests.CreatePlacedSubOrder(buyerA, storeA, host.Clock, "SKU-A");
        SubOrder orderB = OrderOperationsHandlerTests.CreatePlacedSubOrder(buyerB, storeB, host.Clock, "SKU-B");
        host.SubOrders.Items.AddRange([orderA, orderB]);

        // 1. Unauthenticated -> 401
        using HttpResponseMessage unauth = await host.Client.PostAsync($"/api/v1/ordering/orders/{orderA.Id.Value}/confirm", null, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        // 2. Cross-store vendor cannot confirm Store A's sub-order -> 403 ProblemDetails
        using HttpResponseMessage crossStoreConfirm = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{orderA.Id.Value}/confirm",
            packerB,
            ct: ct);
        Assert.Equal(HttpStatusCode.Forbidden, crossStoreConfirm.StatusCode);
        ProblemDetails? forbiddenProblem = await crossStoreConfirm.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(forbiddenProblem);
        Assert.Equal(403, forbiddenProblem.Status);

        // 3. Store A member confirms -> 200 OK
        host.Clock.Advance(TimeSpan.FromMinutes(5));
        using HttpResponseMessage confirmedRes = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{orderA.Id.Value}/confirm",
            packerA,
            ct: ct);
        Assert.Equal(HttpStatusCode.OK, confirmedRes.StatusCode);
        SubOrderTransitionResponse? confirmedBody = await confirmedRes.Content.ReadFromJsonAsync<SubOrderTransitionResponse>(ct);
        Assert.NotNull(confirmedBody);
        Assert.Equal("Confirmed", confirmedBody.Status);

        // 4. Store A pick-list returns only Store A's confirmed line; Store B packer gets 403
        using HttpResponseMessage wrongPackerPick = await host.SendAsAsync(
            HttpMethod.Get,
            $"/api/v1/ordering/stores/{storeA}/pick-list",
            packerB,
            ct: ct);
        Assert.Equal(HttpStatusCode.Forbidden, wrongPackerPick.StatusCode);

        using HttpResponseMessage storeAPick = await host.SendAsAsync(
            HttpMethod.Get,
            $"/api/v1/ordering/stores/{storeA}/pick-list",
            packerA,
            ct: ct);
        Assert.Equal(HttpStatusCode.OK, storeAPick.StatusCode);
        ListVendorPickListResponse? pickList = await storeAPick.Content.ReadFromJsonAsync<ListVendorPickListResponse>(ct);
        Assert.NotNull(pickList);
        VendorPickListLine line = Assert.Single(pickList.Lines);
        Assert.Equal(orderA.Id.Value, line.SubOrderId);
        Assert.Equal("SKU-A", line.SkuCode);

        // 5. Store A member packs -> 200 OK
        host.Clock.Advance(TimeSpan.FromMinutes(5));
        using HttpResponseMessage packRes = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{orderA.Id.Value}/pack",
            packerA,
            ct: ct);
        Assert.Equal(HttpStatusCode.OK, packRes.StatusCode);

        // 6. Buyer A lists orders -> only Buyer A's order; invalid status -> 400
        using HttpResponseMessage buyerOrdersRes = await host.SendAsAsync(
            HttpMethod.Get,
            "/api/v1/ordering/orders",
            buyerA,
            ct: ct);
        Assert.Equal(HttpStatusCode.OK, buyerOrdersRes.StatusCode);
        ListBuyerOrdersResponse? buyerOrders = await buyerOrdersRes.Content.ReadFromJsonAsync<ListBuyerOrdersResponse>(ct);
        Assert.NotNull(buyerOrders);
        BuyerOrderSummary onlyA = Assert.Single(buyerOrders.Orders);
        Assert.Equal(orderA.Id.Value, onlyA.SubOrderId);

        using HttpResponseMessage invalidStatusRes = await host.SendAsAsync(
            HttpMethod.Get,
            "/api/v1/ordering/orders?status=NotAStatus",
            buyerA,
            ct: ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalidStatusRes.StatusCode);

        // 7. Timeline accessible by buyer A, forbidden for buyer B
        using HttpResponseMessage buyerATimeline = await host.SendAsAsync(
            HttpMethod.Get,
            $"/api/v1/ordering/orders/{orderA.Id.Value}/timeline",
            buyerA,
            ct: ct);
        Assert.Equal(HttpStatusCode.OK, buyerATimeline.StatusCode);
        GetOrderTimelineResponse? timeline = await buyerATimeline.Content.ReadFromJsonAsync<GetOrderTimelineResponse>(ct);
        Assert.NotNull(timeline);
        Assert.Equal(["Placed", "Confirmed", "Packed"], timeline.Entries.Select(e => e.Milestone).ToArray());

        using HttpResponseMessage buyerBTimeline = await host.SendAsAsync(
            HttpMethod.Get,
            $"/api/v1/ordering/orders/{orderA.Id.Value}/timeline",
            buyerB,
            ct: ct);
        Assert.Equal(HttpStatusCode.Forbidden, buyerBTimeline.StatusCode);

        // 8. AR-04: internal order commands must NEVER be exposed over HTTP; pick-list requires StoreMember policy
        EndpointDataSource dataSource = host.Services.GetRequiredService<EndpointDataSource>();
        RouteEndpoint[] routes = [.. dataSource.Endpoints.OfType<RouteEndpoint>()];
        Assert.DoesNotContain(routes, ep => (ep.RoutePattern.RawText ?? string.Empty).Contains("shipped", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(routes, ep => (ep.RoutePattern.RawText ?? string.Empty).Contains("delivered", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(routes, ep => (ep.RoutePattern.RawText ?? string.Empty).Contains("return-window", StringComparison.OrdinalIgnoreCase));
        RouteEndpoint pickEndpoint = Assert.Single(routes, ep =>
            string.Equals(ep.Metadata.GetMetadata<EndpointNameMetadata>()?.EndpointName, "ListVendorPickList", StringComparison.Ordinal));
        Assert.Contains(
            pickEndpoint.Metadata.GetOrderedMetadata<IAuthorizeData>(),
            a => string.Equals(a.Policy, OrderingPolicies.StoreMember, StringComparison.Ordinal));
    }

    [Fact]
    public async Task CancelOrderEndpoint_CancelsConfirmedOrder_AndReturns409WithReturnFlowPointerWhenShipped()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid buyerA = Guid.CreateVersion7();
        Guid buyerB = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();

        await using OrderEndpointTestHost host = await OrderEndpointTestHost.CreateAsync(BaseTime, ct);

        SubOrder confirmedOrder = OrderOperationsHandlerTests.CreatePlacedSubOrder(buyerA, storeId, host.Clock, "SKU-C1");
        Assert.True(confirmedOrder.Confirm(host.Clock).IsSuccess);

        SubOrder shippedOrder = OrderOperationsHandlerTests.CreatePlacedSubOrder(buyerA, storeId, host.Clock, "SKU-S1");
        Assert.True(shippedOrder.Confirm(host.Clock).IsSuccess);
        Assert.True(shippedOrder.Pack(host.Clock).IsSuccess);
        Assert.True(shippedOrder.MarkShipped(Guid.CreateVersion7(), host.Clock).IsSuccess);

        host.SubOrders.Items.AddRange([confirmedOrder, shippedOrder]);

        // 1. Unauthenticated -> 401
        using HttpResponseMessage unauth = await host.Client.PostAsJsonAsync(
            $"/api/v1/ordering/orders/{confirmedOrder.Id.Value}/cancel",
            new { reason = "Changed my mind" },
            ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        // 2. Unrelated buyer -> 403 ProblemDetails
        using HttpResponseMessage forbidden = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{confirmedOrder.Id.Value}/cancel",
            buyerB,
            content: JsonContent.Create(new { reason = "Not mine" }),
            ct: ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        // 3. Owning buyer cancels Confirmed order -> 200 OK
        host.Clock.Advance(TimeSpan.FromMinutes(3));
        using HttpResponseMessage okRes = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{confirmedOrder.Id.Value}/cancel",
            buyerA,
            content: JsonContent.Create(new { reason = "Ordered wrong size" }),
            ct: ct);
        Assert.Equal(HttpStatusCode.OK, okRes.StatusCode);
        CancelOrderResponse? cancelled = await okRes.Content.ReadFromJsonAsync<CancelOrderResponse>(ct);
        Assert.NotNull(cancelled);
        Assert.Equal("Cancelled", cancelled.Status);
        Assert.Equal(confirmedOrder.Total.MinorUnits, cancelled.RefundableMinorUnits);

        // 4. Owning buyer tries to cancel Shipped order -> 409 ProblemDetails pointing to return flow
        using HttpResponseMessage shippedRes = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{shippedOrder.Id.Value}/cancel",
            buyerA,
            content: JsonContent.Create(new { reason = "Too late" }),
            ct: ct);
        Assert.Equal(HttpStatusCode.Conflict, shippedRes.StatusCode);
        ProblemDetails? conflict = await shippedRes.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(conflict);
        Assert.Equal(409, conflict.Status);
        Assert.Contains("return flow", conflict.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            OrderUseCaseErrors.CannotCancelAfterShipmentErrorCode,
            conflict.Extensions["code"]?.ToString());
        Assert.Equal(
            $"/api/v1/ordering/orders/{shippedOrder.Id.Value:D}/returns",
            conflict.Extensions["returnFlowUrl"]?.ToString());
    }

    [Fact]
    public async Task CancelOrderLineEndpoint_AllowsStoreMember_DeniesBuyer_AndReturns409WithReturnFlowWhenShipped()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorMemberId = Guid.CreateVersion7();

        await using OrderEndpointTestHost host = await OrderEndpointTestHost.CreateAsync(BaseTime, ct);
        host.VendorsGateway.AddMember(storeId, vendorMemberId);

        SubOrder confirmedOrder = OrderOperationsHandlerTests.CreatePlacedSubOrder(buyerId, storeId, host.Clock, "SKU-1", "SKU-2", "SKU-3");
        Assert.True(confirmedOrder.Confirm(host.Clock).IsSuccess);

        SubOrder shippedOrder = OrderOperationsHandlerTests.CreatePlacedSubOrder(buyerId, storeId, host.Clock, "SKU-S1", "SKU-S2");
        Assert.True(shippedOrder.Confirm(host.Clock).IsSuccess);
        Assert.True(shippedOrder.Pack(host.Clock).IsSuccess);
        Assert.True(shippedOrder.MarkShipped(Guid.CreateVersion7(), host.Clock).IsSuccess);

        host.SubOrders.Items.AddRange([confirmedOrder, shippedOrder]);
        Guid lineToCancel = confirmedOrder.Lines[0].Id.Value;

        // 1. Unauthenticated -> 401
        using HttpResponseMessage unauth = await host.Client.PostAsJsonAsync(
            $"/api/v1/ordering/orders/{confirmedOrder.Id.Value}/lines/{lineToCancel}/cancel",
            new { reason = "Stock-out" },
            ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        // 2. Buyer -> 403 Forbidden
        using HttpResponseMessage buyerForbidden = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{confirmedOrder.Id.Value}/lines/{lineToCancel}/cancel",
            buyerId,
            content: JsonContent.Create(new { reason = "Want partial cancel" }),
            ct: ct);
        Assert.Equal(HttpStatusCode.Forbidden, buyerForbidden.StatusCode);

        // 3. Store member cancels 1 line -> 200 OK; other 2 remain active
        host.Clock.Advance(TimeSpan.FromMinutes(4));
        using HttpResponseMessage okRes = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{confirmedOrder.Id.Value}/lines/{lineToCancel}/cancel",
            vendorMemberId,
            content: JsonContent.Create(new { reason = "Stock-out on SKU-1" }),
            ct: ct);
        Assert.Equal(HttpStatusCode.OK, okRes.StatusCode);
        CancelOrderLineResponse? body = await okRes.Content.ReadFromJsonAsync<CancelOrderLineResponse>(ct);
        Assert.NotNull(body);
        Assert.Equal(lineToCancel, body.OrderLineId);
        Assert.Equal("Confirmed", body.SubOrderStatus);
        Assert.Equal(10_000, body.CancelledLineMinorUnits);
        Assert.Equal(25_000, body.RemainingTotalMinorUnits);

        // 4. Shipped order line cancel -> 409 Conflict with returnFlowUrl
        using HttpResponseMessage shippedRes = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{shippedOrder.Id.Value}/lines/{shippedOrder.Lines[0].Id.Value}/cancel",
            vendorMemberId,
            content: JsonContent.Create(new { reason = "Too late" }),
            ct: ct);
        Assert.Equal(HttpStatusCode.Conflict, shippedRes.StatusCode);
        ProblemDetails? conflict = await shippedRes.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(conflict);
        Assert.Equal(
            $"/api/v1/ordering/orders/{shippedOrder.Id.Value:D}/returns",
            conflict.Extensions["returnFlowUrl"]?.ToString());
    }

    private sealed class OrderEndpointTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private OrderEndpointTestHost(
            WebApplication app,
            FakeTimeProvider clock,
            FakeSubOrderRepository subOrders,
            FakeVendorsStoreGateway vendorsGateway)
        {
            _app = app;
            Clock = clock;
            SubOrders = subOrders;
            VendorsGateway = vendorsGateway;
            Client = app.GetTestClient();
        }

        public HttpClient Client { get; }

        public FakeTimeProvider Clock { get; }

        public FakeSubOrderRepository SubOrders { get; }

        public FakeVendorsStoreGateway VendorsGateway { get; }

        public IServiceProvider Services => _app.Services;

        public Task<HttpResponseMessage> SendAsAsync(
            HttpMethod method,
            string uri,
            Guid userId,
            string? role = null,
            HttpContent? content = null,
            CancellationToken ct = default)
        {
            var req = new HttpRequestMessage(method, uri) { Content = content };
            req.Headers.Add(OrderTestAuthHandler.UserIdHeader, userId.ToString());
            if (!string.IsNullOrWhiteSpace(role))
            {
                req.Headers.Add(OrderTestAuthHandler.RoleHeader, role);
            }

            return Client.SendAsync(req, ct);
        }

        public static async Task<OrderEndpointTestHost> CreateAsync(DateTimeOffset now, CancellationToken ct)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();

            var clock = new FakeTimeProvider(now);
            var subOrders = new FakeSubOrderRepository();
            var readRepo = new FakeOrderReadRepository(subOrders);
            var vendorsGateway = new FakeVendorsStoreGateway();

            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddSingleton<ISubOrderRepository>(subOrders);
            builder.Services.AddSingleton<IOrderReadRepository>(readRepo);
            builder.Services.AddSingleton<IVendorsStoreGateway>(vendorsGateway);
            builder.Services.AddSingleton<IOrderingUnitOfWork, NoOpUnitOfWork>();
            builder.Services.AddModuleUnitOfWork<IOrderingUnitOfWork, IOrderingUnitOfWork>();
            builder.Services.AddOrbitDispatcher(options =>
                options.RegisterServicesFromAssemblyContaining<IOrderingUnitOfWork>());

            builder.Services.AddAuthentication(OrderTestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, OrderTestAuthHandler>(OrderTestAuthHandler.SchemeName, _ => { });
            builder.Services.AddOrderingAuthorization();
            builder.Services.AddAuthorizationBuilder()
                .AddPolicy(OrderingPolicies.StoreMember, policy => policy.RequireAuthenticatedUser());
            builder.Services.AddProblemDetails();

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapOrderingEndpoints();

            await app.StartAsync(ct).ConfigureAwait(false);
            return new OrderEndpointTestHost(app, clock, subOrders, vendorsGateway);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class NoOpUnitOfWork : IOrderingUnitOfWork
    {
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IUnitOfWorkTransaction>(new Tx());

        private sealed class Tx : IUnitOfWorkTransaction
        {
            public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class OrderTestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "OrderTestScheme";
        public const string UserIdHeader = "X-Test-User-Id";
        public const string RoleHeader = "X-Test-Role";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserIdHeader, out var values) ||
                string.IsNullOrWhiteSpace(values.ToString()))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new("user_id", values.ToString())];
            if (Request.Headers.TryGetValue(RoleHeader, out var role) &&
                !string.IsNullOrWhiteSpace(role.ToString()))
            {
                claims.Add(new Claim(ClaimTypes.Role, role.ToString()));
            }

            var identity = new ClaimsIdentity(claims, SchemeName);
            var principal = new ClaimsPrincipal(identity);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
        }
    }
}
