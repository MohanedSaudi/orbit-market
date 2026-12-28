using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.Modules.Fulfillment.Contracts;
using Orbit.Modules.Fulfillment.Contracts.Dtos;
using Orbit.Modules.Ordering.Application.Abstractions;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Application.Returns;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns;
using Orbit.Modules.Ordering.Domain.Returns.Events;
using Orbit.Modules.Ordering.Presentation;

namespace Orbit.Modules.Ordering.Application.Tests;

public sealed class ReturnHandlersAndEndpointsTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
    private static readonly string[] EvidencePhotoUrls = ["https://cdn.orbit.test/evidence/1.jpg"];
    private static readonly string[] LabelPhotoUrls = ["https://cdn.orbit.test/returns/label.jpg"];

    [Fact]
    public async Task FullReturnLifecycle_Inside14DayWindow_PublishesEventsAndEnforcesSingleReturnCompleted()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid buyerId = Guid.CreateVersion7();
        Guid otherBuyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorMemberId = Guid.CreateVersion7();
        Guid otherVendorId = Guid.CreateVersion7();

        await using ReturnEndpointTestHost host = await ReturnEndpointTestHost.CreateAsync(BaseTime, ct);
        host.VendorsGateway.AddMember(storeId, vendorMemberId);

        SubOrder subOrder = CreateDeliveredSubOrder(buyerId, storeId, host.Clock);
        host.SubOrders.Items.Add(subOrder);

        // 1. Unauthenticated -> 401
        using HttpResponseMessage unauth = await host.Client.PostAsJsonAsync(
            $"/api/v1/ordering/orders/{subOrder.Id.Value}/returns",
            new { reason = "Defective" },
            ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        // 2. Different buyer -> 403
        using HttpResponseMessage wrongBuyer = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{subOrder.Id.Value}/returns",
            otherBuyerId,
            content: JsonContent.Create(new { reason = "Defective" }),
            ct: ct);
        Assert.Equal(HttpStatusCode.Forbidden, wrongBuyer.StatusCode);

        // 3. Owning buyer requests return on day 13 (inside 14-day window) -> 201 Created
        host.Clock.Advance(TimeSpan.FromDays(13));
        using HttpResponseMessage createdRes = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{subOrder.Id.Value}/returns",
            buyerId,
            content: JsonContent.Create(new
            {
                reason = "Defective",
                details = "Motor stops working",
                photoUrls = EvidencePhotoUrls,
            }),
            ct: ct);
        Assert.Equal(HttpStatusCode.Created, createdRes.StatusCode);
        ReturnRequestResponse? createdBody = await createdRes.Content.ReadFromJsonAsync<ReturnRequestResponse>(ct);
        Assert.NotNull(createdBody);
        Assert.Equal("Requested", createdBody.Status);
        Assert.Equal(SubOrderStatus.ReturnRequested, subOrder.Status);
        Assert.Equal($"/api/v1/ordering/returns/{createdBody.ReturnRequestId:D}", createdRes.Headers.Location?.ToString());

        ReturnRequest saved = Assert.Single(host.Returns.Items);
        Assert.Single(saved.DomainEvents, e => e is ReturnRequestedDomainEvent);

        // 4. Buyer and non-member vendor cannot approve -> 403
        using HttpResponseMessage buyerApprove = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/returns/{createdBody.ReturnRequestId}/approve",
            buyerId,
            ct: ct);
        Assert.Equal(HttpStatusCode.Forbidden, buyerApprove.StatusCode);

        using HttpResponseMessage otherVendorApprove = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/returns/{createdBody.ReturnRequestId}/approve",
            otherVendorId,
            ct: ct);
        Assert.Equal(HttpStatusCode.Forbidden, otherVendorApprove.StatusCode);

        // 5. Vendor store member approves -> 200 OK
        saved.ClearDomainEvents();
        using HttpResponseMessage approveRes = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/returns/{createdBody.ReturnRequestId}/approve",
            vendorMemberId,
            ct: ct);
        Assert.Equal(HttpStatusCode.OK, approveRes.StatusCode);
        ReturnRequestResponse? approvedBody = await approveRes.Content.ReadFromJsonAsync<ReturnRequestResponse>(ct);
        Assert.NotNull(approvedBody);
        Assert.Equal("Approved", approvedBody.Status);
        Assert.Single(saved.DomainEvents, e => e is ReturnApprovedDomainEvent);

        // 6. Vendor store member completes return after ReturnReceived -> 200 OK, SubOrder -> Returned, ReturnCompleted raised once
        host.FulfillmentApi.MarkReturnReceived(subOrder.Id.Value, storeId);
        saved.ClearDomainEvents();
        using HttpResponseMessage completeRes = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/returns/{createdBody.ReturnRequestId}/complete",
            vendorMemberId,
            content: JsonContent.Create(new { resolutionNote = "Inspected and accepted" }),
            ct: ct);
        Assert.Equal(HttpStatusCode.OK, completeRes.StatusCode);
        ReturnRequestResponse? completedBody = await completeRes.Content.ReadFromJsonAsync<ReturnRequestResponse>(ct);
        Assert.NotNull(completedBody);
        Assert.Equal("Completed", completedBody.Status);
        Assert.Equal(subOrder.Total.MinorUnits, completedBody.RefundMinorUnits);
        Assert.Equal(SubOrderStatus.Returned, subOrder.Status);
        Assert.Single(saved.DomainEvents, e => e is ReturnCompletedDomainEvent);

        // 7. Duplicate CompleteReturn -> 409 Conflict and ZERO additional ReturnCompleted events
        saved.ClearDomainEvents();
        using HttpResponseMessage duplicateComplete = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/returns/{createdBody.ReturnRequestId}/complete",
            vendorMemberId,
            content: JsonContent.Create(new { resolutionNote = "Duplicate attempt" }),
            ct: ct);
        Assert.Equal(HttpStatusCode.Conflict, duplicateComplete.StatusCode);
        Assert.Empty(saved.DomainEvents);

        // 8. GetReturn & ListVendorReturns
        using HttpResponseMessage getByBuyer = await host.SendAsAsync(
            HttpMethod.Get,
            $"/api/v1/ordering/returns/{createdBody.ReturnRequestId}",
            buyerId,
            ct: ct);
        Assert.Equal(HttpStatusCode.OK, getByBuyer.StatusCode);

        using HttpResponseMessage getByStranger = await host.SendAsAsync(
            HttpMethod.Get,
            $"/api/v1/ordering/returns/{createdBody.ReturnRequestId}",
            otherBuyerId,
            ct: ct);
        Assert.Equal(HttpStatusCode.Forbidden, getByStranger.StatusCode);

        using HttpResponseMessage vendorList = await host.SendAsAsync(
            HttpMethod.Get,
            $"/api/v1/ordering/stores/{storeId}/returns?status=Completed",
            vendorMemberId,
            ct: ct);
        Assert.Equal(HttpStatusCode.OK, vendorList.StatusCode);
        ListVendorReturnsResponse? listBody = await vendorList.Content.ReadFromJsonAsync<ListVendorReturnsResponse>(ct);
        Assert.NotNull(listBody);
        Assert.Single(listBody.Returns);
    }

    [Fact]
    public async Task RequestReturn_After14DayWindowClosed_ReturnsConflictProblemDetailsExplainingDeadline()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();

        await using ReturnEndpointTestHost host = await ReturnEndpointTestHost.CreateAsync(BaseTime, ct);

        SubOrder deliveredExpired = CreateDeliveredSubOrder(buyerId, storeId, host.Clock);
        SubOrder completedOrder = CreateDeliveredSubOrder(buyerId, storeId, host.Clock);
        host.SubOrders.Items.AddRange([deliveredExpired, completedOrder]);

        DateTimeOffset expectedDeadline = deliveredExpired.ReturnWindowClosesAt!.Value;

        // Advance past 14 days
        host.Clock.Advance(TimeSpan.FromDays(14) + TimeSpan.FromSeconds(1));
        Assert.True(completedOrder.CloseReturnWindow(host.Clock).IsSuccess);

        // Case A: Delivered with elapsed window
        using HttpResponseMessage expiredRes = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{deliveredExpired.Id.Value}/returns",
            buyerId,
            content: JsonContent.Create(new { reason = "Defective" }),
            ct: ct);
        Assert.Equal(HttpStatusCode.Conflict, expiredRes.StatusCode);
        ProblemDetails? expiredProblem = await expiredRes.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(expiredProblem);
        Assert.Equal(409, expiredProblem.Status);
        Assert.Equal(ReturnUseCaseErrors.ReturnWindowClosedErrorCode, expiredProblem.Extensions["code"]?.ToString());
        Assert.Contains(expectedDeadline.ToUniversalTime().ToString("O"), expiredProblem.Detail, StringComparison.Ordinal);
        Assert.Equal(expectedDeadline.ToUniversalTime().ToString("O"), expiredProblem.Extensions["returnWindowClosesAt"]?.ToString());
        Assert.Equal("14", expiredProblem.Extensions["returnWindowDays"]?.ToString());

        // Case B: Already transitioned to Completed by CloseReturnWindowsJob
        using HttpResponseMessage completedRes = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{completedOrder.Id.Value}/returns",
            buyerId,
            content: JsonContent.Create(new { reason = "Defective" }),
            ct: ct);
        Assert.Equal(HttpStatusCode.Conflict, completedRes.StatusCode);
        ProblemDetails? completedProblem = await completedRes.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(completedProblem);
        Assert.Equal(ReturnUseCaseErrors.ReturnWindowClosedErrorCode, completedProblem.Extensions["code"]?.ToString());
        Assert.Contains(expectedDeadline.ToUniversalTime().ToString("O"), completedProblem.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RejectReturn_RevertsSubOrderToDelivered_AndAllowsReRequestWithinWindow()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorMemberId = Guid.CreateVersion7();

        await using ReturnEndpointTestHost host = await ReturnEndpointTestHost.CreateAsync(BaseTime, ct);
        host.VendorsGateway.AddMember(storeId, vendorMemberId);

        SubOrder subOrder = CreateDeliveredSubOrder(buyerId, storeId, host.Clock);
        host.SubOrders.Items.Add(subOrder);

        using HttpResponseMessage req1 = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{subOrder.Id.Value}/returns",
            buyerId,
            content: JsonContent.Create(new { reason = "WrongItem" }),
            ct: ct);
        Assert.Equal(HttpStatusCode.Created, req1.StatusCode);
        ReturnRequestResponse? first = await req1.Content.ReadFromJsonAsync<ReturnRequestResponse>(ct);
        Assert.NotNull(first);
        Assert.Equal(SubOrderStatus.ReturnRequested, subOrder.Status);

        using HttpResponseMessage rejectRes = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/returns/{first.ReturnRequestId}/reject",
            vendorMemberId,
            content: JsonContent.Create(new { rejectionReason = "Photos do not show SKU label" }),
            ct: ct);
        Assert.Equal(HttpStatusCode.OK, rejectRes.StatusCode);
        ReturnRequestResponse? rejectedBody = await rejectRes.Content.ReadFromJsonAsync<ReturnRequestResponse>(ct);
        Assert.NotNull(rejectedBody);
        Assert.Equal("Rejected", rejectedBody.Status);
        Assert.Equal("Photos do not show SKU label", rejectedBody.RejectionReason);
        Assert.Equal(SubOrderStatus.Delivered, subOrder.Status);

        // Buyer can submit a fresh return request with photos while window is still open
        using HttpResponseMessage req2 = await host.SendAsAsync(
            HttpMethod.Post,
            $"/api/v1/ordering/orders/{subOrder.Id.Value}/returns",
            buyerId,
            content: JsonContent.Create(new
            {
                reason = "WrongItem",
                photoUrls = LabelPhotoUrls,
            }),
            ct: ct);
        Assert.Equal(HttpStatusCode.Created, req2.StatusCode);
        Assert.Equal(SubOrderStatus.ReturnRequested, subOrder.Status);
        Assert.Equal(2, host.Returns.Items.Count);
    }

    private static SubOrder CreateDeliveredSubOrder(Guid buyerId, Guid storeId, TimeProvider clock)
    {
        SubOrder subOrder = OrderOperationsHandlerTests.CreatePlacedSubOrder(buyerId, storeId, clock, "SKU-RET-1");
        Assert.True(subOrder.Confirm(clock).IsSuccess);
        Assert.True(subOrder.Pack(clock).IsSuccess);
        Assert.True(subOrder.MarkShipped(Guid.CreateVersion7(), clock).IsSuccess);
        Assert.True(subOrder.MarkDelivered(clock).IsSuccess);
        subOrder.ClearDomainEvents();
        return subOrder;
    }

    private sealed class ReturnEndpointTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private ReturnEndpointTestHost(
            WebApplication app,
            FakeTimeProvider clock,
            FakeSubOrderRepository subOrders,
            FakeReturnRequestRepository returns,
            FakeVendorsStoreGateway vendorsGateway,
            FakeFulfillmentApi fulfillmentApi)
        {
            _app = app;
            Clock = clock;
            SubOrders = subOrders;
            Returns = returns;
            VendorsGateway = vendorsGateway;
            FulfillmentApi = fulfillmentApi;
            Client = app.GetTestClient();
        }

        public HttpClient Client { get; }

        public FakeTimeProvider Clock { get; }

        public FakeSubOrderRepository SubOrders { get; }

        public FakeReturnRequestRepository Returns { get; }

        public FakeVendorsStoreGateway VendorsGateway { get; }

        public FakeFulfillmentApi FulfillmentApi { get; }

        public Task<HttpResponseMessage> SendAsAsync(
            HttpMethod method,
            string uri,
            Guid userId,
            string? role = null,
            HttpContent? content = null,
            CancellationToken ct = default)
        {
            var req = new HttpRequestMessage(method, uri) { Content = content };
            req.Headers.Add(ReturnTestAuthHandler.UserIdHeader, userId.ToString());
            if (!string.IsNullOrWhiteSpace(role))
            {
                req.Headers.Add(ReturnTestAuthHandler.RoleHeader, role);
            }

            return Client.SendAsync(req, ct);
        }

        public static async Task<ReturnEndpointTestHost> CreateAsync(DateTimeOffset now, CancellationToken ct)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();

            var clock = new FakeTimeProvider(now);
            var subOrders = new FakeSubOrderRepository();
            var returns = new FakeReturnRequestRepository();
            var returnReadRepo = new FakeReturnReadRepository(returns);
            var vendorsGateway = new FakeVendorsStoreGateway();
            var fulfillmentApi = new FakeFulfillmentApi();

            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddSingleton<ISubOrderRepository>(subOrders);
            builder.Services.AddSingleton<IReturnRequestRepository>(returns);
            builder.Services.AddSingleton<IReturnReadRepository>(returnReadRepo);
            builder.Services.AddSingleton<IVendorsStoreGateway>(vendorsGateway);
            builder.Services.AddSingleton<IFulfillmentApi>(fulfillmentApi);
            builder.Services.AddSingleton<IOrderingUnitOfWork, NoOpUnitOfWork>();
            builder.Services.AddModuleUnitOfWork<IOrderingUnitOfWork, IOrderingUnitOfWork>();
            builder.Services.AddOrbitDispatcher(options =>
                options.RegisterServicesFromAssemblyContaining<IOrderingUnitOfWork>());

            builder.Services.AddAuthentication(ReturnTestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, ReturnTestAuthHandler>(ReturnTestAuthHandler.SchemeName, _ => { });
            builder.Services.AddOrderingAuthorization();
            builder.Services.AddAuthorizationBuilder()
                .AddPolicy(OrderingPolicies.StoreMember, policy => policy.RequireAuthenticatedUser());
            builder.Services.AddProblemDetails();

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapOrderingEndpoints();

            await app.StartAsync(ct).ConfigureAwait(false);
            return new ReturnEndpointTestHost(app, clock, subOrders, returns, vendorsGateway, fulfillmentApi);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class FakeFulfillmentApi : IFulfillmentApi
    {
        private readonly Dictionary<Guid, ShipmentDto> _returns = [];

        public void MarkReturnReceived(Guid subOrderId, Guid storeId) =>
            _returns[subOrderId] = new ShipmentDto(
                Guid.CreateVersion7(), subOrderId, storeId, "Return", "ReturnReceived", "BOSTA", "RET-1", BaseTime, null, []);

        public Task<ShipmentDto?> GetShipmentBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken)
            => Task.FromResult<ShipmentDto?>(null);

        public Task<ShipmentDto?> GetReturnShipmentBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken)
            => Task.FromResult(_returns.TryGetValue(subOrderId, out ShipmentDto? dto) ? dto : null);

        public Task<PendingShipmentDto?> GetPendingShipmentBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken)
            => Task.FromResult<PendingShipmentDto?>(null);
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

    private sealed class ReturnTestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "ReturnTestScheme";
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
