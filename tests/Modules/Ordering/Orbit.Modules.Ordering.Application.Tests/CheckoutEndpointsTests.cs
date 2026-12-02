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

using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Idempotency;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Ordering.Application.Abstractions;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Application.Checkout.StartCheckout;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Presentation;
using Orbit.Modules.Ordering.Presentation.Checkout;

namespace Orbit.Modules.Ordering.Application.Tests;

public sealed class CheckoutEndpointsTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private static readonly StartCheckoutRequest ValidRequest = new(
        "Card",
        new StartCheckoutAddressInput("Omar Ali", "+201001112233", "9 Zamalek St", null, "Cairo", "EG-C", "11211", "EG"),
        CouponCode: null);

    [Fact]
    public async Task StartCheckout_Returns202AcceptedWithLocationAnd3DsToken_AndEnforcesIdempotencyAndEmailVerified()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid buyerId = Guid.CreateVersion7();
        Guid storeA = Guid.CreateVersion7();
        Guid storeB = Guid.CreateVersion7();
        Guid skuA = Guid.CreateVersion7();
        Guid skuB = Guid.CreateVersion7();

        await using CheckoutEndpointTestHost host = await CheckoutEndpointTestHost.CreateAsync(BaseTime, ct);
        host.SeedMultiVendorCart(buyerId, storeA, skuA, storeB, skuB);

        // 1. Missing Idempotency-Key -> 400 ProblemDetails
        using var missingKeyReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ordering/checkout")
        {
            Content = JsonContent.Create(ValidRequest),
        };
        missingKeyReq.Headers.Add(CheckoutTestAuthHandler.UserIdHeader, buyerId.ToString());
        missingKeyReq.Headers.Add(CheckoutTestAuthHandler.EmailVerifiedHeader, "true");
        using HttpResponseMessage missingKeyRes = await host.Client.SendAsync(missingKeyReq, ct);
        Assert.Equal(HttpStatusCode.BadRequest, missingKeyRes.StatusCode);

        // 2. Unverified email -> 403 Forbidden ProblemDetails
        host.IdentityGateway.IsVerified = false;
        using var unverifiedReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ordering/checkout")
        {
            Content = JsonContent.Create(ValidRequest),
        };
        unverifiedReq.Headers.Add(CheckoutTestAuthHandler.UserIdHeader, buyerId.ToString());
        unverifiedReq.Headers.Add(CheckoutTestAuthHandler.EmailVerifiedHeader, "false");
        unverifiedReq.Headers.Add(IdempotencyHttpHeaders.HeaderName, "idem-unverified");
        using HttpResponseMessage unverifiedRes = await host.Client.SendAsync(unverifiedReq, ct);
        Assert.Equal(HttpStatusCode.Forbidden, unverifiedRes.StatusCode);
        ProblemDetails? forbiddenProblem = await unverifiedRes.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(forbiddenProblem);
        Assert.Equal(403, forbiddenProblem.Status);

        // 3. Valid request with verified JWT claim -> 202 Accepted + Location + 3DS token
        using var okReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ordering/checkout")
        {
            Content = JsonContent.Create(ValidRequest),
        };
        okReq.Headers.Add(CheckoutTestAuthHandler.UserIdHeader, buyerId.ToString());
        okReq.Headers.Add(CheckoutTestAuthHandler.EmailVerifiedHeader, "true");
        okReq.Headers.Add(IdempotencyHttpHeaders.HeaderName, "idem-valid-1");
        using HttpResponseMessage okRes = await host.Client.SendAsync(okReq, ct);

        Assert.Equal(HttpStatusCode.Accepted, okRes.StatusCode);
        StartCheckoutResponse? started = await okRes.Content.ReadFromJsonAsync<StartCheckoutResponse>(ct);
        Assert.NotNull(started);
        Assert.Equal($"/api/v1/ordering/checkout/{started.OrderGroupId}", okRes.Headers.Location?.ToString());
        Assert.Equal("3ds-client-token", started.ClientToken);

        // 4. Double-click replay with same Idempotency-Key -> same OrderGroupId, Idempotency-Replayed header
        using var replayReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ordering/checkout")
        {
            Content = JsonContent.Create(ValidRequest),
        };
        replayReq.Headers.Add(CheckoutTestAuthHandler.UserIdHeader, buyerId.ToString());
        replayReq.Headers.Add(CheckoutTestAuthHandler.EmailVerifiedHeader, "true");
        replayReq.Headers.Add(IdempotencyHttpHeaders.HeaderName, "idem-valid-1");
        using HttpResponseMessage replayRes = await host.Client.SendAsync(replayReq, ct);

        Assert.Equal(HttpStatusCode.Accepted, replayRes.StatusCode);
        Assert.Equal("true", Assert.Single(replayRes.Headers.GetValues(IdempotencyHttpHeaders.ReplayedHeaderName)));
        StartCheckoutResponse? replayed = await replayRes.Content.ReadFromJsonAsync<StartCheckoutResponse>(ct);
        Assert.NotNull(replayed);
        Assert.Equal(started.OrderGroupId, replayed.OrderGroupId);
        Assert.Single(host.OrderGroups.Items);

        // 5. GET status returns 200 for owner
        using var getReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/ordering/checkout/{started.OrderGroupId}");
        getReq.Headers.Add(CheckoutTestAuthHandler.UserIdHeader, buyerId.ToString());
        using HttpResponseMessage getRes = await host.Client.SendAsync(getReq, ct);
        Assert.Equal(HttpStatusCode.OK, getRes.StatusCode);
        CheckoutStatusDto? status = await getRes.Content.ReadFromJsonAsync<CheckoutStatusDto>(ct);
        Assert.NotNull(status);
        Assert.Equal(started.OrderGroupId, status.OrderGroupId);

        // 6. AR-04: AdvanceCheckout and CompensateCheckout must NEVER be exposed over HTTP; StartCheckout has fail-closed revocation metadata
        EndpointDataSource dataSource = host.Services.GetRequiredService<EndpointDataSource>();
        RouteEndpoint[] routes = [.. dataSource.Endpoints.OfType<RouteEndpoint>()];
        Assert.DoesNotContain(routes, ep => (ep.RoutePattern.RawText ?? string.Empty).Contains("advance", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(routes, ep => (ep.RoutePattern.RawText ?? string.Empty).Contains("compensate", StringComparison.OrdinalIgnoreCase));
        RouteEndpoint startEndpoint = Assert.Single(routes, ep =>
            string.Equals(ep.Metadata.GetMetadata<EndpointNameMetadata>()?.EndpointName, "StartCheckout", StringComparison.Ordinal));
        Assert.NotNull(startEndpoint.Metadata.GetMetadata<FailClosedOnRevocationStoreFailureAttribute>());
    }

    private sealed class CheckoutEndpointTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly FakeTimeProvider _clock;
        private readonly FakeCartRepository _carts;
        private readonly FakePricingCheckoutGateway _pricingGateway;

        private CheckoutEndpointTestHost(
            WebApplication app,
            FakeTimeProvider clock,
            FakeCartRepository carts,
            FakeOrderGroupRepository orderGroups,
            FakeIdentityCheckoutGateway identityGateway,
            FakePricingCheckoutGateway pricingGateway)
        {
            _app = app;
            _clock = clock;
            _carts = carts;
            OrderGroups = orderGroups;
            IdentityGateway = identityGateway;
            _pricingGateway = pricingGateway;
            Client = app.GetTestClient();
        }

        public HttpClient Client { get; }

        public FakeOrderGroupRepository OrderGroups { get; }

        public FakeIdentityCheckoutGateway IdentityGateway { get; }

        public IServiceProvider Services => _app.Services;

        public void SeedMultiVendorCart(Guid buyerId, Guid storeA, Guid skuA, Guid storeB, Guid skuB)
        {
            Cart cart = Cart.CreateForBuyer(buyerId, _clock).Value;
            Assert.True(cart.AddItem(skuA, storeA, Quantity.CreatePositive(2).Value, _clock).IsSuccess);
            Assert.True(cart.AddItem(skuB, storeB, Quantity.CreatePositive(1).Value, _clock).IsSuccess);
            _carts.Carts.Add(cart);
            _pricingGateway.StoreBySku[skuA] = (storeA, "SKU-A", 10_000);
            _pricingGateway.StoreBySku[skuB] = (storeB, "SKU-B", 15_000);
        }

        public static async Task<CheckoutEndpointTestHost> CreateAsync(DateTimeOffset now, CancellationToken ct)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();

            var clock = new FakeTimeProvider(now);
            var carts = new FakeCartRepository();
            var orderGroups = new FakeOrderGroupRepository();
            var subOrders = new FakeSubOrderRepository();
            var calls = new List<string>();
            var identityGateway = new FakeIdentityCheckoutGateway();
            var pricingGateway = new FakePricingCheckoutGateway(calls, clock);
            var inventoryGateway = new FakeInventoryCheckoutGateway(calls, clock);
            var paymentsGateway = new FakePaymentsCheckoutGateway(calls);
            var idempotencyStore = new InMemoryTestIdempotencyStore();

            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddSingleton<ICartRepository>(carts);
            builder.Services.AddSingleton<IOrderGroupRepository>(orderGroups);
            builder.Services.AddSingleton<ISubOrderRepository>(subOrders);
            builder.Services.AddSingleton<IIdentityCheckoutGateway>(identityGateway);
            builder.Services.AddSingleton<IPricingCheckoutGateway>(pricingGateway);
            builder.Services.AddSingleton<IInventoryCheckoutGateway>(inventoryGateway);
            builder.Services.AddSingleton<IPaymentsCheckoutGateway>(paymentsGateway);
            builder.Services.AddSingleton<IOrderingUnitOfWork, NoOpUnitOfWork>();
            builder.Services.AddModuleUnitOfWork<IOrderingUnitOfWork, IOrderingUnitOfWork>();
            builder.Services.AddSingleton<IIdempotencyStore>(idempotencyStore);
            builder.Services.AddOrbitIdempotency();
            builder.Services.AddOrbitDispatcher(options =>
                options.RegisterServicesFromAssemblyContaining<IOrderingUnitOfWork>());

            builder.Services.AddAuthentication(CheckoutTestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, CheckoutTestAuthHandler>(CheckoutTestAuthHandler.SchemeName, _ => { });
            builder.Services.AddOrderingAuthorization();
            builder.Services.AddProblemDetails();

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapOrderingEndpoints();

            await app.StartAsync(ct).ConfigureAwait(false);
            return new CheckoutEndpointTestHost(app, clock, carts, orderGroups, identityGateway, pricingGateway);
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

    private sealed class InMemoryTestIdempotencyStore : IIdempotencyStore
    {
        private readonly Dictionary<(string Scope, string Key), (string Hash, bool Completed, SerializedIdempotencyResult? Result)> _entries = [];

        public Task<IdempotencyEntry<TResponse>> TryBeginAsync<TResponse>(IdempotencyRequest request, CancellationToken cancellationToken)
            where TResponse : Result
        {
            var composite = (request.Scope, request.Key);
            if (_entries.TryGetValue(composite, out var existing))
            {
                if (!string.Equals(existing.Hash, request.RequestHash, StringComparison.Ordinal))
                {
                    return Task.FromResult(IdempotencyEntry.PayloadMismatch<TResponse>());
                }

                if (!existing.Completed)
                {
                    return Task.FromResult(IdempotencyEntry.InProgress<TResponse>());
                }

                return Task.FromResult(IdempotencyEntry.Completed(IdempotencyResultSerializer.Deserialize<TResponse>(existing.Result!)));
            }

            _entries[composite] = (request.RequestHash, false, null);
            return Task.FromResult(IdempotencyEntry.Started<TResponse>(Guid.CreateVersion7()));
        }

        public Task CompleteAsync<TResponse>(IdempotencyRequest request, Guid reservationId, TResponse response, CancellationToken cancellationToken)
            where TResponse : Result
        {
            _entries[(request.Scope, request.Key)] = (request.RequestHash, true, IdempotencyResultSerializer.Serialize(response));
            return Task.CompletedTask;
        }

        public Task ReleaseAsync(IdempotencyRequest request, Guid reservationId, CancellationToken cancellationToken)
        {
            _entries.Remove((request.Scope, request.Key));
            return Task.CompletedTask;
        }
    }

    private sealed class CheckoutTestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "CheckoutTestScheme";
        public const string UserIdHeader = "X-Test-User-Id";
        public const string EmailVerifiedHeader = "X-Test-Email-Verified";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserIdHeader, out var values) ||
                string.IsNullOrWhiteSpace(values.ToString()))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new("user_id", values.ToString())];
            if (Request.Headers.TryGetValue(EmailVerifiedHeader, out var verified) &&
                !string.IsNullOrWhiteSpace(verified.ToString()))
            {
                claims.Add(new Claim("email_verified", verified.ToString()));
            }

            var identity = new ClaimsIdentity(claims, SchemeName);
            var principal = new ClaimsPrincipal(identity);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
        }
    }
}
