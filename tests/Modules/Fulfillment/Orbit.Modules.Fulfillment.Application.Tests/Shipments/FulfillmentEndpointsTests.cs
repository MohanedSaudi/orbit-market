using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Fulfillment.Infrastructure;
using Orbit.Modules.Fulfillment.Infrastructure.Couriers;
using Orbit.Modules.Fulfillment.Infrastructure.Messaging;
using Orbit.Modules.Fulfillment.Presentation;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;

namespace Orbit.Modules.Fulfillment.Application.Tests.Shipments;

public sealed class FulfillmentEndpointsTests
{
    private const string BostaSecret = "bosta_endpoint_test_secret_32bytes";
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CreateShipmentAndCourierWebhookEndpoints_EnforceOwnershipHmacAndInboxDedup()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid subOrderId = Guid.CreateVersion7(Now);
        Guid storeId = Guid.CreateVersion7(Now);
        Guid vendorUserId = Guid.CreateVersion7(Now);
        Guid otherVendorId = Guid.CreateVersion7(Now);
        Guid buyerId = Guid.CreateVersion7(Now);

        await using FulfillmentEndpointTestHost host = await FulfillmentEndpointTestHost.StartAsync(
            subOrderId,
            storeId,
            vendorUserId,
            buyerId,
            ct);

        // 1. Non-owner vendor gets 403 Forbidden on CreateShipment.
        using (HttpRequestMessage forbiddenReq = BuildAuthedRequest(
            HttpMethod.Post,
            "/api/v1/fulfillment/shipments",
            otherVendorId,
            new { subOrderId, carrierCode = "BOSTA" }))
        using (HttpResponseMessage forbiddenRes = await host.Client.SendAsync(forbiddenReq, ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenRes.StatusCode);
        }

        // 2. Store member books shipment -> 201 Created.
        Guid shipmentId;
        string trackingNumber;
        using (HttpRequestMessage createReq = BuildAuthedRequest(
            HttpMethod.Post,
            "/api/v1/fulfillment/shipments",
            vendorUserId,
            new { subOrderId, carrierCode = "BOSTA" }))
        using (HttpResponseMessage createRes = await host.Client.SendAsync(createReq, ct))
        {
            Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
            CreatedShipmentPayload? body = await createRes.Content.ReadFromJsonAsync<CreatedShipmentPayload>(cancellationToken: ct);
            Assert.NotNull(body);
            shipmentId = body.ShipmentId;
            trackingNumber = body.TrackingNumber;
        }

        // 3. Forged courier webhook returns 401 Unauthorized.
        string deliveredBody = $$$"""{"eventId":"evt-deliv-900","trackingNumber":"{{{trackingNumber}}}","state":45,"location":"Cairo"}""";
        using (HttpResponseMessage forgedRes = await host.PostCourierWebhookAsync("bosta", deliveredBody, "wrong_secret", ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, forgedRes.StatusCode);
        }

        // 4. Valid Delivered webhook -> 200 processed; duplicate -> 200 duplicate (event raised once).
        using (HttpResponseMessage firstWh = await host.PostCourierWebhookAsync("bosta", deliveredBody, BostaSecret, ct))
        using (HttpResponseMessage dupWh = await host.PostCourierWebhookAsync("bosta", deliveredBody, BostaSecret, ct))
        {
            Assert.Equal(HttpStatusCode.OK, firstWh.StatusCode);
            Assert.Equal(HttpStatusCode.OK, dupWh.StatusCode);
            Assert.Contains("processed", await firstWh.Content.ReadAsStringAsync(ct), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("duplicate", await dupWh.Content.ReadAsStringAsync(ct), StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(1, host.DeliveredEventCount);

        // 5. TrackShipment allows owning buyer, denies unrelated user.
        using (HttpRequestMessage buyerTrack = BuildAuthedRequest(HttpMethod.Get, $"/api/v1/fulfillment/shipments/{shipmentId:D}/tracking", buyerId))
        using (HttpResponseMessage buyerTrackRes = await host.Client.SendAsync(buyerTrack, ct))
        {
            Assert.Equal(HttpStatusCode.OK, buyerTrackRes.StatusCode);
        }

        using (HttpRequestMessage intruderTrack = BuildAuthedRequest(HttpMethod.Get, $"/api/v1/fulfillment/shipments/{shipmentId:D}/tracking", otherVendorId))
        using (HttpResponseMessage intruderTrackRes = await host.Client.SendAsync(intruderTrack, ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, intruderTrackRes.StatusCode);
        }

        // 6. ListVendorShipments allows store member, denies non-member.
        using (HttpRequestMessage listOk = BuildAuthedRequest(HttpMethod.Get, $"/api/v1/fulfillment/stores/{storeId:D}/shipments?status=Delivered", vendorUserId))
        using (HttpResponseMessage listOkRes = await host.Client.SendAsync(listOk, ct))
        {
            Assert.Equal(HttpStatusCode.OK, listOkRes.StatusCode);
        }

        using (HttpRequestMessage listDenied = BuildAuthedRequest(HttpMethod.Get, $"/api/v1/fulfillment/stores/{storeId:D}/shipments", otherVendorId))
        using (HttpResponseMessage listDeniedRes = await host.Client.SendAsync(listDenied, ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, listDeniedRes.StatusCode);
        }
    }

    [Fact]
    public async Task ReturnShipmentEndpoints_CreateReturnAndReceiveReturn_EnforceOwnershipAndIdempotency()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid subOrderId = Guid.CreateVersion7(Now);
        Guid storeId = Guid.CreateVersion7(Now);
        Guid vendorUserId = Guid.CreateVersion7(Now);
        Guid otherVendorId = Guid.CreateVersion7(Now);
        Guid buyerId = Guid.CreateVersion7(Now);

        await using FulfillmentEndpointTestHost host = await FulfillmentEndpointTestHost.StartAsync(
            subOrderId,
            storeId,
            vendorUserId,
            buyerId,
            ct);

        using (HttpRequestMessage forbiddenReq = BuildAuthedRequest(
            HttpMethod.Post,
            "/api/v1/fulfillment/shipments/returns",
            otherVendorId,
            new { subOrderId, carrierCode = "BOSTA" }))
        using (HttpResponseMessage forbiddenRes = await host.Client.SendAsync(forbiddenReq, ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenRes.StatusCode);
        }

        Guid returnShipmentId;
        using (HttpRequestMessage createReq = BuildAuthedRequest(
            HttpMethod.Post,
            "/api/v1/fulfillment/shipments/returns",
            vendorUserId,
            new { subOrderId, carrierCode = "BOSTA" }))
        using (HttpResponseMessage createRes = await host.Client.SendAsync(createReq, ct))
        {
            Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
            CreatedShipmentPayload? body = await createRes.Content.ReadFromJsonAsync<CreatedShipmentPayload>(cancellationToken: ct);
            Assert.NotNull(body);
            returnShipmentId = body.ShipmentId;
        }

        using (HttpRequestMessage receiveFirst = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/fulfillment/shipments/{returnShipmentId:D}/receive-return",
            vendorUserId,
            new { scanEventId = "wh-scan-1", warehouseLocation = "Cairo Hub" }))
        using (HttpRequestMessage receiveDup = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/fulfillment/shipments/{returnShipmentId:D}/receive-return",
            vendorUserId,
            new { scanEventId = "wh-scan-1", warehouseLocation = "Cairo Hub" }))
        using (HttpResponseMessage firstRes = await host.Client.SendAsync(receiveFirst, ct))
        using (HttpResponseMessage dupRes = await host.Client.SendAsync(receiveDup, ct))
        {
            Assert.Equal(HttpStatusCode.OK, firstRes.StatusCode);
            Assert.Equal(HttpStatusCode.OK, dupRes.StatusCode);
            Assert.Contains("applied", await firstRes.Content.ReadAsStringAsync(ct), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("duplicate", await dupRes.Content.ReadAsStringAsync(ct), StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(1, host.ReturnReceivedEventCount);
    }

    private static HttpRequestMessage BuildAuthedRequest(
        HttpMethod method,
        string url,
        Guid userId,
        object? jsonBody = null)
    {
        HttpRequestMessage req = new(method, url);
        req.Headers.Add("X-Test-UserId", userId.ToString("D"));
        if (jsonBody is not null)
        {
            req.Content = JsonContent.Create(jsonBody);
        }

        return req;
    }

    private sealed record CreatedShipmentPayload(Guid ShipmentId, string TrackingNumber);

    private sealed class FulfillmentEndpointTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly InMemoryState _state;

        private FulfillmentEndpointTestHost(WebApplication app, HttpClient client, InMemoryState state)
        {
            _app = app;
            Client = client;
            _state = state;
        }

        public HttpClient Client { get; }

        public int DeliveredEventCount => _state.Shipments.Values
            .SelectMany(s => s.DomainEvents)
            .Count(e => e.GetType().Name == "ShipmentDeliveredDomainEvent");

        public int ReturnReceivedEventCount => _state.Shipments.Values
            .SelectMany(s => s.DomainEvents)
            .Count(e => e.GetType().Name == "ReturnReceivedDomainEvent");

        public static async Task<FulfillmentEndpointTestHost> StartAsync(
            Guid subOrderId,
            Guid storeId,
            Guid vendorUserId,
            Guid buyerId,
            CancellationToken ct)
        {
            FixedClock clock = new(Now);
            InMemoryState state = new(subOrderId, storeId, vendorUserId, buyerId, clock);

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddLogging();
            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.Configure<FulfillmentOptions>(o => o.Bosta.WebhookHmacSecret = BostaSecret);
            builder.Services.AddAuthentication("Test")
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", null);
            builder.Services.AddFulfillmentAuthorization();

            builder.Services.AddSingleton(state);
            builder.Services.AddSingleton<IPendingShipmentRepository>(state);
            builder.Services.AddSingleton<IShipmentRepository>(state);
            builder.Services.AddSingleton<IShipmentReadRepository>(state);
            builder.Services.AddSingleton<ICourierWebhookInbox>(state);
            builder.Services.AddSingleton<IFulfillmentStoreAccessGateway>(state);
            builder.Services.AddSingleton<IOrderingApi>(state);
            builder.Services.AddSingleton<ICourierGatewayFactory>(state);
            builder.Services.AddSingleton<ICourierWebhookVerifier, CourierWebhookVerifier>();
            builder.Services.AddScoped<IFulfillmentUnitOfWork, NoOpFulfillmentUnitOfWork>();
            builder.Services.AddModuleUnitOfWork<IFulfillmentUnitOfWork, IFulfillmentUnitOfWork>();
            builder.Services.AddOrbitDispatcher(opts =>
                opts.RegisterServicesFromAssemblyContaining<IFulfillmentUnitOfWork>());

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapFulfillmentEndpoints();
            await app.StartAsync(ct).ConfigureAwait(false);

            HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };
            return new FulfillmentEndpointTestHost(app, client, state);
        }

        public Task<HttpResponseMessage> PostCourierWebhookAsync(
            string carrierCode,
            string rawBody,
            string secret,
            CancellationToken ct)
        {
            string timestamp = Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            byte[] hash = HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(secret),
                Encoding.UTF8.GetBytes($"{timestamp}.{rawBody}"));
            string signature = "sha256=" + Convert.ToHexStringLower(hash);

            HttpRequestMessage req = new(HttpMethod.Post, $"/api/v1/fulfillment/webhooks/courier/{carrierCode}")
            {
                Content = new StringContent(rawBody, Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("X-Bosta-Timestamp", timestamp);
            req.Headers.Add("X-Bosta-Signature", signature);
            return Client.SendAsync(req, ct);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync(CancellationToken.None).ConfigureAwait(false);
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class NoOpFulfillmentUnitOfWork : IFulfillmentUnitOfWork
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
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-UserId", out var values) || string.IsNullOrWhiteSpace(values.ToString()))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            Claim[] claims = [new Claim("sub", values.ToString())];
            ClaimsPrincipal principal = new(new ClaimsIdentity(claims, "Test"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, "Test")));
        }
    }

    private sealed class InMemoryState
        : IPendingShipmentRepository,
          IShipmentRepository,
          IShipmentReadRepository,
          ICourierWebhookInbox,
          IFulfillmentStoreAccessGateway,
          IOrderingApi,
          ICourierGatewayFactory
    {
        private readonly Guid _storeId;
        private readonly Guid _vendorUserId;
        private readonly Guid _buyerId;
        private readonly Dictionary<Guid, PendingShipment> _pending = [];
        private readonly HashSet<Guid> _inbox = [];

        public InMemoryState(Guid subOrderId, Guid storeId, Guid vendorUserId, Guid buyerId, TimeProvider clock)
        {
            _storeId = storeId;
            _vendorUserId = vendorUserId;
            _buyerId = buyerId;
            ShippingAddress address = ShippingAddress.Create("Sara Ali", "+201001112233", "10 Nile St", null, "Cairo", "EG-C", null, "EG").Value;
            PendingShipment pending = PendingShipment.Materialize(
                subOrderId,
                Guid.CreateVersion7(Now),
                buyerId,
                storeId,
                address,
                Guid.CreateVersion7(Now),
                1,
                Now,
                clock).Value;
            _pending[subOrderId] = pending;
        }

        public Dictionary<Guid, Shipment> Shipments { get; } = [];

        public Task<PendingShipment?> GetBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken) =>
            Task.FromResult(_pending.GetValueOrDefault(subOrderId));

        public Task<IReadOnlyList<PendingShipment>> GetByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PendingShipment>>([.. _pending.Values.Where(p => p.BuyerId == buyerId)]);

        public Task AddAsync(PendingShipment pendingShipment, CancellationToken cancellationToken)
        {
            _pending[pendingShipment.SubOrderId] = pendingShipment;
            return Task.CompletedTask;
        }

        public Task<Shipment?> GetByIdAsync(ShipmentId id, CancellationToken cancellationToken) =>
            Task.FromResult(Shipments.GetValueOrDefault(id.Value));

        public Task<Shipment?> GetBySubOrderIdAsync(Guid subOrderId, ShipmentDirection direction, CancellationToken cancellationToken) =>
            Task.FromResult(Shipments.Values.SingleOrDefault(s => s.SubOrderId == subOrderId && s.Direction == direction));

        public Task<Shipment?> GetByTrackingNumberAsync(TrackingNumber trackingNumber, CancellationToken cancellationToken) =>
            Task.FromResult(Shipments.Values.SingleOrDefault(s => s.TrackingNumber == trackingNumber));

        public Task AddAsync(Shipment shipment, CancellationToken cancellationToken)
        {
            Shipments[shipment.Id.Value] = shipment;
            return Task.CompletedTask;
        }

        public Task<CourierWebhookInboxOutcome> TryAcquireAsync(
            VerifiedCourierWebhook webhook,
            string rawPayload,
            CancellationToken cancellationToken)
        {
            Guid id = CourierWebhookInbox.ComputeDeterministicEventId(webhook.CarrierCode, webhook.ExternalEventId);
            return Task.FromResult(_inbox.Add(id) ? CourierWebhookInboxOutcome.Acquired : CourierWebhookInboxOutcome.Duplicate);
        }

        public Task<Result<bool>> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(storeId == _storeId && userId == _vendorUserId));

        public Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(Guid subOrderId, CancellationToken cancellationToken) =>
            Task.FromResult<SubOrderSummaryDto?>(new SubOrderSummaryDto(
                subOrderId,
                Guid.CreateVersion7(Now),
                _buyerId,
                _storeId,
                "Packed",
                10_000,
                500,
                10_500,
                "EGP",
                new OrderAddressDto("Sara Ali", "+201001112233", "10 Nile St", null, "Cairo", "EG-C", null, "EG"),
                Now,
                null,
                []));

        public Task<bool> HasBuyerDeliveredSkuAsync(Guid buyerId, Guid skuId, CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Result<ICourierGateway> Resolve(string? carrierCode) =>
            Error.Validation("Stub.NotImplemented", "Not used.");

        public Task<Result<CourierBookingResult>> CreateShipmentAsync(CourierBookingRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new CourierBookingResult(
                "BOSTA",
                "BOSTA-EG-998877",
                "https://labels.orbit.local/shipments/bosta-998877.pdf",
                "ext-998877",
                IsManualFallback: false)));

        public Task<ShipmentTrackingRecord?> GetTrackingAsync(Guid shipmentId, CancellationToken cancellationToken)
        {
            if (!Shipments.TryGetValue(shipmentId, out Shipment? s))
            {
                return Task.FromResult<ShipmentTrackingRecord?>(null);
            }

            return Task.FromResult<ShipmentTrackingRecord?>(new ShipmentTrackingRecord(
                s.Id.Value,
                s.SubOrderId,
                s.StoreId,
                _buyerId,
                s.Direction.ToString(),
                s.Status.ToString(),
                s.TrackingNumber.CarrierCode,
                s.TrackingNumber.Value,
                s.CreatedAt,
                s.UpdatedAt,
                s.DeliveredAt,
                s.FailedAt,
                [.. s.TrackingEvents.Select(e => new ShipmentTrackingEventRecord(
                    e.ExternalEventId,
                    e.ReportedStatus.ToString(),
                    e.Location,
                    e.Description,
                    e.OccurredAt,
                    e.RecordedAt))]));
        }

        public Task<IReadOnlyList<VendorShipmentSummary>> ListVendorShipmentsAsync(
            Guid storeId,
            string? statusFilter,
            int limit,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VendorShipmentSummary>>(
                [.. Shipments.Values
                    .Where(s => s.StoreId == storeId && (statusFilter is null || string.Equals(s.Status.ToString(), statusFilter, StringComparison.OrdinalIgnoreCase)))
                    .Take(limit)
                    .Select(s => new VendorShipmentSummary(
                        s.Id.Value,
                        s.SubOrderId,
                        s.StoreId,
                        s.Direction.ToString(),
                        s.Status.ToString(),
                        s.TrackingNumber.CarrierCode,
                        s.TrackingNumber.Value,
                        s.CreatedAt,
                        s.UpdatedAt,
                        s.DeliveredAt,
                        s.FailedAt))]);
    }
}
