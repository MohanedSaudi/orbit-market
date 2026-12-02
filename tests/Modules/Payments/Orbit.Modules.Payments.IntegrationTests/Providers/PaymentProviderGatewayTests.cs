using System.Net;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.Infrastructure.Providers;

namespace Orbit.Modules.Payments.IntegrationTests.Providers;

public sealed class PaymentProviderGatewayTests
{
    [Theory]
    [InlineData(nameof(PaymentMethod.Card), false, nameof(CaptureMode.CaptureAtCheckout))]
    [InlineData(nameof(PaymentMethod.Card), true, nameof(CaptureMode.AuthThenCapture))]
    [InlineData(nameof(PaymentMethod.Meeza), false, nameof(CaptureMode.CaptureAtCheckout))]
    [InlineData(nameof(PaymentMethod.Meeza), true, nameof(CaptureMode.CaptureAtCheckout))]
    [InlineData(nameof(PaymentMethod.MobileWallet), true, nameof(CaptureMode.CaptureAtCheckout))]
    [InlineData(nameof(PaymentMethod.Fawry), true, nameof(CaptureMode.CaptureAtCheckout))]
    public void ResolveCaptureMode_EnforcesAdr0017EgyptRules(
        string methodName,
        bool enableCardAuthThenCapture,
        string expectedModeName)
    {
        PaymentMethod method = Enum.Parse<PaymentMethod>(methodName);
        CaptureMode expectedMode = Enum.Parse<CaptureMode>(expectedModeName);
        using HttpClient httpClient = new();
        PaymentProviderGateway gateway = CreateGateway(httpClient, new PaymentsOptions
        {
            Mode = PaymobProviderMode.Stub,
            EnableCardAuthThenCapture = enableCardAuthThenCapture,
        });

        Assert.Equal(expectedMode, gateway.ResolveCaptureMode(method));
    }

    [Fact]
    public async Task StubMode_AllOperations_AttachIdempotencyKeyAndReturnPaymobReference()
    {
        using HttpClient httpClient = new();
        PaymentProviderGateway gateway = CreateGateway(httpClient, new PaymentsOptions { Mode = PaymobProviderMode.Stub });
        PaymentIntentId intentId = PaymentIntentId.New(TimeProvider.System);
        Money amount = Money.FromMinorUnits(15_000, Currency.Egp).Value;

        Result<ProviderInitiationResult> init = await gateway.InitiatePaymentAsync(
            new ProviderInitiatePaymentRequest(intentId, Guid.NewGuid(), Guid.NewGuid(), amount, PaymentMethod.Meeza, "idem-init-1"),
            CancellationToken.None);

        Assert.True(init.IsSuccess);
        Assert.Equal("paymob", init.Value.ProviderReference.ProviderName);
        Assert.Equal(CaptureMode.CaptureAtCheckout, init.Value.CaptureMode);
        Assert.Equal("idem-init-1", init.Value.ProviderIdempotencyKey);
        Assert.False(string.IsNullOrWhiteSpace(init.Value.ClientToken));
        Assert.False(string.IsNullOrWhiteSpace(init.Value.RedirectUrl));

        Result<ProviderOperationResult> capture = await gateway.CapturePaymentAsync(
            new ProviderCapturePaymentRequest(intentId, init.Value.ProviderReference, amount, "idem-cap-1"),
            CancellationToken.None);
        Assert.True(capture.IsSuccess);
        Assert.Equal("idem-cap-1", capture.Value.ProviderIdempotencyKey);

        Result<ProviderOperationResult> voidRes = await gateway.VoidAuthorizationAsync(
            new ProviderVoidPaymentRequest(intentId, init.Value.ProviderReference, "buyer_cancelled", "idem-void-1"),
            CancellationToken.None);
        Assert.True(voidRes.IsSuccess);
        Assert.Equal("idem-void-1", voidRes.Value.ProviderIdempotencyKey);

        Result<ProviderOperationResult> refund = await gateway.RefundPaymentAsync(
            new ProviderRefundPaymentRequest(intentId, init.Value.ProviderReference, amount, "return_completed", "idem-ref-1"),
            CancellationToken.None);
        Assert.True(refund.IsSuccess);
        Assert.Equal("idem-ref-1", refund.Value.ProviderIdempotencyKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AllOperations_WithMissingIdempotencyKey_FailBeforeCallingProvider(string badKey)
    {
        RecordingHttpHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using HttpClient httpClient = new(handler);
        PaymentProviderGateway gateway = CreateGateway(httpClient, SandboxOptions());
        PaymentIntentId intentId = PaymentIntentId.New(TimeProvider.System);
        Money amount = Money.FromMinorUnits(5_000, Currency.Egp).Value;
        ProviderReference reference = ProviderReference.Create("paymob", "tx-1").Value;

        Assert.Equal(PaymentErrors.InvalidIdempotencyKey, (await gateway.InitiatePaymentAsync(
            new ProviderInitiatePaymentRequest(intentId, Guid.NewGuid(), Guid.NewGuid(), amount, PaymentMethod.Card, badKey),
            CancellationToken.None)).Error);
        Assert.Equal(PaymentErrors.InvalidIdempotencyKey, (await gateway.CapturePaymentAsync(
            new ProviderCapturePaymentRequest(intentId, reference, amount, badKey),
            CancellationToken.None)).Error);
        Assert.Equal(PaymentErrors.InvalidIdempotencyKey, (await gateway.VoidAuthorizationAsync(
            new ProviderVoidPaymentRequest(intentId, reference, "cancel", badKey),
            CancellationToken.None)).Error);
        Assert.Equal(PaymentErrors.InvalidIdempotencyKey, (await gateway.RefundPaymentAsync(
            new ProviderRefundPaymentRequest(intentId, reference, amount, "refund", badKey),
            CancellationToken.None)).Error);

        Assert.Empty(handler.CapturedRequests);
    }

    [Fact]
    public async Task SandboxMode_EveryProviderCall_AttachesIdempotencyKeyAndAuthHeader()
    {
        RecordingHttpHandler handler = new(request =>
        {
            string path = request.RequestUri?.AbsolutePath ?? string.Empty;
            string json = path.Contains("intention", StringComparison.Ordinal)
                ? """{"id":"pm-int-42","client_secret":"cs_test_42","redirect_url":"https://accept.paymob.com/unifiedcheckout/?clientSecret=cs_test_42"}"""
                : """{"id":"pm-tx-88"}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        });

        using HttpClient httpClient = new(handler);
        PaymentProviderGateway gateway = CreateGateway(httpClient, SandboxOptions());
        PaymentIntentId intentId = PaymentIntentId.New(TimeProvider.System);
        Money amount = Money.FromMinorUnits(42_500, Currency.Egp).Value;

        Result<ProviderInitiationResult> init = await gateway.InitiatePaymentAsync(
            new ProviderInitiatePaymentRequest(intentId, Guid.NewGuid(), Guid.NewGuid(), amount, PaymentMethod.Meeza, "key-init"),
            CancellationToken.None);
        Assert.True(init.IsSuccess);
        Assert.Equal("pm-int-42", init.Value.ProviderReference.TransactionId);
        Assert.Equal("cs_test_42", init.Value.ClientToken);

        Assert.True((await gateway.CapturePaymentAsync(
            new ProviderCapturePaymentRequest(intentId, init.Value.ProviderReference, amount, "key-cap"),
            CancellationToken.None)).IsSuccess);
        Assert.True((await gateway.VoidAuthorizationAsync(
            new ProviderVoidPaymentRequest(intentId, init.Value.ProviderReference, "expired", "key-void"),
            CancellationToken.None)).IsSuccess);
        Assert.True((await gateway.RefundPaymentAsync(
            new ProviderRefundPaymentRequest(intentId, init.Value.ProviderReference, amount, "return", "key-refund"),
            CancellationToken.None)).IsSuccess);

        Assert.Equal(4, handler.CapturedRequests.Count);
        Assert.Equal(["key-init", "key-cap", "key-void", "key-refund"], handler.CapturedRequests.Select(r => r.IdempotencyKey));
        Assert.All(handler.CapturedRequests, req => Assert.Equal("Token egy_sk_test_sandbox", req.Authorization));
        Assert.Contains("\"amount\":42500", handler.CapturedRequests[0].Body, StringComparison.Ordinal);
        Assert.Contains("\"currency\":\"EGP\"", handler.CapturedRequests[0].Body, StringComparison.Ordinal);
        Assert.Contains("1002", handler.CapturedRequests[0].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SandboxMode_WhenProviderReturnsServerError_ReturnsFailureResult()
    {
        RecordingHttpHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        using HttpClient httpClient = new(handler);
        PaymentProviderGateway gateway = CreateGateway(httpClient, SandboxOptions());
        PaymentIntentId intentId = PaymentIntentId.New(TimeProvider.System);
        Money amount = Money.FromMinorUnits(1_000, Currency.Egp).Value;

        Result<ProviderInitiationResult> result = await gateway.InitiatePaymentAsync(
            new ProviderInitiatePaymentRequest(intentId, Guid.NewGuid(), Guid.NewGuid(), amount, PaymentMethod.Card, "key-502"),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Failure, result.Error.Type);
        Assert.Single(handler.CapturedRequests);
        Assert.Equal("key-502", handler.CapturedRequests[0].IdempotencyKey);
    }

    private static PaymentsOptions SandboxOptions() => new()
    {
        Mode = PaymobProviderMode.Sandbox,
        BaseUrl = "https://accept.paymob.com",
        SecretKey = "egy_sk_test_sandbox",
        PublicKey = "egy_pk_test_sandbox",
        CardIntegrationId = 1001,
        MeezaIntegrationId = 1002,
    };

    private static PaymentProviderGateway CreateGateway(HttpClient httpClient, PaymentsOptions options) =>
        new(httpClient, Options.Create(options), NullLogger<PaymentProviderGateway>.Instance);

    private sealed record CapturedHttpRequest(string Path, string? IdempotencyKey, string? Authorization, string Body);

    private sealed class RecordingHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<CapturedHttpRequest> CapturedRequests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            string? idempotencyKey = request.Headers.TryGetValues(ProviderModelMapper.IdempotencyKeyHeaderName, out IEnumerable<string>? values)
                ? values.FirstOrDefault()
                : null;
            CapturedRequests.Add(new CapturedHttpRequest(
                request.RequestUri?.AbsolutePath ?? string.Empty,
                idempotencyKey,
                request.Headers.Authorization?.ToString(),
                body));

            return responder(request);
        }
    }
}
