using System.Net;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Fulfillment.Infrastructure;
using Orbit.Modules.Fulfillment.Infrastructure.Couriers;

namespace Orbit.Modules.Fulfillment.Application.Tests.Couriers;

public sealed class CourierGatewayTests
{
    private static readonly Guid SubOrderId = Guid.Parse("0196a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b");
    private static readonly Guid StoreId = Guid.Parse("0196a1b2-c3d4-7e5f-8a9b-111111111111");

    [Theory]
    [InlineData("BOSTA", "BST-")]
    [InlineData("ARAMEX", "ARX-")]
    [InlineData(null, "BST-")]
    public async Task CreateShipmentAsync_StubMode_ReturnsValidTrackingNumberAndLabelUrl(
        string? requestedCarrier,
        string expectedPrefix)
    {
        CourierGatewayFactory factory = CreateFactory(new FulfillmentOptions { Mode = CourierGatewayMode.Stub });

        Result<CourierBookingResult> result = await factory.CreateShipmentAsync(
            BuildRequest(carrierCode: requestedCarrier),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.IsManualFallback);
        Assert.StartsWith(expectedPrefix, result.Value.TrackingNumber, StringComparison.Ordinal);
        Assert.StartsWith("https://labels.orbit.local/shipments/", result.Value.LabelUrl, StringComparison.Ordinal);
        Assert.True(TrackingNumber.Create(result.Value.CarrierCode, result.Value.TrackingNumber).IsSuccess);
    }

    [Theory]
    [InlineData("BOSTA")]
    [InlineData("ARAMEX")]
    public async Task CreateShipmentAsync_StubMode_SameMillisecondUuidV7SubOrders_ProducesDistinctTrackingNumbers(
        string carrierCode)
    {
        CourierGatewayFactory factory = CreateFactory(new FulfillmentOptions { Mode = CourierGatewayMode.Stub });
        DateTimeOffset frozenMs = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        Guid subOrderA = Guid.CreateVersion7(frozenMs);
        Guid subOrderB = Guid.CreateVersion7(frozenMs);

        Result<CourierBookingResult> first = await factory.CreateShipmentAsync(
            BuildRequest(carrierCode: carrierCode, subOrderId: subOrderA, idempotencyKey: "idem-a"),
            CancellationToken.None);
        Result<CourierBookingResult> second = await factory.CreateShipmentAsync(
            BuildRequest(carrierCode: carrierCode, subOrderId: subOrderB, idempotencyKey: "idem-b"),
            CancellationToken.None);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.NotEqual(first.Value.TrackingNumber, second.Value.TrackingNumber);
    }

    [Theory]
    [InlineData("BOSTA", "BST-", "BST-RET-")]
    [InlineData("ARAMEX", "ARX-", "ARX-RET-")]
    public async Task CreateShipmentAsync_StubMode_OutboundAndReturnForSameSubOrder_ProduceDistinctTrackingNumbersAndExternalIds(
        string carrierCode,
        string expectedOutboundPrefix,
        string expectedReturnPrefix)
    {
        CourierGatewayFactory factory = CreateFactory(new FulfillmentOptions { Mode = CourierGatewayMode.Stub });

        Result<CourierBookingResult> outbound = await factory.CreateShipmentAsync(
            BuildRequest(carrierCode: carrierCode, idempotencyKey: "idem-outbound", isReturn: false),
            CancellationToken.None);
        Result<CourierBookingResult> returnShipment = await factory.CreateShipmentAsync(
            BuildRequest(carrierCode: carrierCode, idempotencyKey: "idem-return", isReturn: true),
            CancellationToken.None);

        Assert.True(outbound.IsSuccess);
        Assert.True(returnShipment.IsSuccess);
        Assert.StartsWith(expectedOutboundPrefix, outbound.Value.TrackingNumber, StringComparison.Ordinal);
        Assert.StartsWith(expectedReturnPrefix, returnShipment.Value.TrackingNumber, StringComparison.Ordinal);
        Assert.NotEqual(outbound.Value.TrackingNumber, returnShipment.Value.TrackingNumber);
        Assert.NotEqual(outbound.Value.ExternalShipmentId, returnShipment.Value.ExternalShipmentId);
        Assert.True(TrackingNumber.Create(outbound.Value.CarrierCode, outbound.Value.TrackingNumber).IsSuccess);
        Assert.True(TrackingNumber.Create(returnShipment.Value.CarrierCode, returnShipment.Value.TrackingNumber).IsSuccess);
    }

    [Fact]
    public async Task CreateShipmentAsync_BostaSandbox_SendsAuthAndIdempotencyKeyAndMapsResponse()
    {
        StubHttpMessageHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"_id":"bosta_del_99","trackingNumber":"BOSTA-EG-994411","labelUrl":"https://cdn.bosta.co/labels/994411.pdf"}""",
                Encoding.UTF8,
                "application/json"),
        });

        FulfillmentOptions options = new() { Mode = CourierGatewayMode.Sandbox };
        options.Bosta.ApiKey = "bosta_sandbox_key";

        CourierGatewayFactory factory = CreateFactory(options, bostaHandler: handler);

        Result<CourierBookingResult> result = await factory.CreateShipmentAsync(
            BuildRequest(carrierCode: "bosta"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("BOSTA", result.Value.CarrierCode);
        Assert.Equal("BOSTA-EG-994411", result.Value.TrackingNumber);
        Assert.Equal("https://cdn.bosta.co/labels/994411.pdf", result.Value.LabelUrl);
        Assert.Equal("bosta_del_99", result.Value.ExternalShipmentId);
        Assert.False(result.Value.IsManualFallback);
        Assert.Equal(1, handler.CallCount);
        Assert.Equal("/api/v2/deliveries", handler.LastRequestUri?.AbsolutePath);
        Assert.Equal("bosta_sandbox_key", handler.LastAuthorizationHeader);
        Assert.Equal("idem-suborder-1", handler.LastIdempotencyKey);
    }

    [Fact]
    public async Task CreateShipmentAsync_AramexSandbox_SendsRequestAndParsesLabelUrl()
    {
        StubHttpMessageHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"Shipments":[{"ID":"ARX-EG-882211","ShipmentLabel":{"LabelURL":"https://ws.sbx.aramex.net/labels/882211.pdf"}}]}""",
                Encoding.UTF8,
                "application/json"),
        });

        FulfillmentOptions options = new() { Mode = CourierGatewayMode.Sandbox };
        options.Aramex.ApiKey = "aramex_sandbox_key";

        CourierGatewayFactory factory = CreateFactory(options, aramexHandler: handler);

        Result<CourierBookingResult> result = await factory.CreateShipmentAsync(
            BuildRequest(carrierCode: "ARAMEX"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("ARAMEX", result.Value.CarrierCode);
        Assert.Equal("ARX-EG-882211", result.Value.TrackingNumber);
        Assert.Equal("https://ws.sbx.aramex.net/labels/882211.pdf", result.Value.LabelUrl);
        Assert.False(result.Value.IsManualFallback);
        Assert.Equal(1, handler.CallCount);
        Assert.Equal("/ShippingAPI.V2/Shipping/Service_1_0.svc/json/CreateShipments", handler.LastRequestUri?.AbsolutePath);
    }

    [Fact]
    public async Task CreateShipmentAsync_ManualCarrier_ReturnsManualTrackingAndLabelUrl()
    {
        CourierGatewayFactory factory = CreateFactory(new FulfillmentOptions());

        Result<CourierBookingResult> result = await factory.CreateShipmentAsync(
            BuildRequest(carrierCode: "MANUAL", manualTrackingNumber: "MAN-EG-77123"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("MANUAL", result.Value.CarrierCode);
        Assert.Equal("MAN-EG-77123", result.Value.TrackingNumber);
        Assert.True(result.Value.IsManualFallback);
        Assert.Equal("https://labels.orbit.local/shipments/manual/MAN-EG-77123.pdf", result.Value.LabelUrl);
    }

    [Fact]
    public async Task CreateShipmentAsync_WhenSandboxFailsAndManualTrackingProvided_AppliesManualFallback()
    {
        StubHttpMessageHandler failingHandler = new(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        FulfillmentOptions options = new()
        {
            Mode = CourierGatewayMode.Sandbox,
            AllowManualFallback = true,
        };
        options.Bosta.ApiKey = "bosta_sandbox_key";

        CourierGatewayFactory factory = CreateFactory(options, bostaHandler: failingHandler);

        Result<CourierBookingResult> result = await factory.CreateShipmentAsync(
            BuildRequest(carrierCode: "BOSTA", manualTrackingNumber: "FALLBACK-9001"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("MANUAL", result.Value.CarrierCode);
        Assert.Equal("FALLBACK-9001", result.Value.TrackingNumber);
        Assert.True(result.Value.IsManualFallback);
        Assert.Equal("https://labels.orbit.local/shipments/manual/FALLBACK-9001.pdf", result.Value.LabelUrl);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "FALLBACK-9001")]
    public async Task CreateShipmentAsync_WhenSandboxFailsWithoutEligibleFallback_ReturnsFailure(
        bool allowManualFallback,
        string? manualTrackingNumber)
    {
        StubHttpMessageHandler failingHandler = new(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        FulfillmentOptions options = new()
        {
            Mode = CourierGatewayMode.Sandbox,
            AllowManualFallback = allowManualFallback,
        };
        options.Bosta.ApiKey = "bosta_sandbox_key";

        CourierGatewayFactory factory = CreateFactory(options, bostaHandler: failingHandler);

        Result<CourierBookingResult> result = await factory.CreateShipmentAsync(
            BuildRequest(carrierCode: "BOSTA", manualTrackingNumber: manualTrackingNumber),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Failure, result.Error.Type);
        Assert.Equal("Fulfillment.CourierBookingFailed", result.Error.Code);
    }

    [Fact]
    public async Task CreateShipmentAsync_WhenCarrierUnsupportedOrIdempotencyMissing_ReturnsValidationError()
    {
        CourierGatewayFactory factory = CreateFactory(new FulfillmentOptions());

        Result<CourierBookingResult> unknownCarrier = await factory.CreateShipmentAsync(
            BuildRequest(carrierCode: "UNKNOWN_COURIER"),
            CancellationToken.None);
        Assert.True(unknownCarrier.IsFailure);
        Assert.Equal(ErrorType.Validation, unknownCarrier.Error.Type);
        Assert.Equal("Fulfillment.UnsupportedCarrier", unknownCarrier.Error.Code);

        Result<CourierBookingResult> missingKey = await factory.CreateShipmentAsync(
            BuildRequest(carrierCode: "BOSTA", idempotencyKey: " "),
            CancellationToken.None);
        Assert.True(missingKey.IsFailure);
        Assert.Equal(ErrorType.Validation, missingKey.Error.Type);
        Assert.Equal("Fulfillment.InvalidIdempotencyKey", missingKey.Error.Code);
    }

    [Fact]
    public void LabelPrinter_ResolveLabelUrl_RejectsInsecureUrlsAndBuildsFallback()
    {
        LabelPrinter printer = new(Options.Create(new FulfillmentOptions()));

        Assert.Equal(
            "https://cdn.bosta.co/label.pdf",
            printer.ResolveLabelUrl("BOSTA", "BST-1234", "https://cdn.bosta.co/label.pdf"));

        Assert.Equal(
            "https://labels.orbit.local/shipments/bosta/BST-1234.pdf",
            printer.ResolveLabelUrl("BOSTA", "BST-1234", "http://insecure.example/label.pdf"));

        Assert.Equal(
            "https://labels.orbit.local/shipments/aramex/ARX-9999.pdf",
            printer.ResolveLabelUrl("ARAMEX", "ARX-9999", null));
    }

    private static CourierBookingRequest BuildRequest(
        string? carrierCode = "BOSTA",
        string? manualTrackingNumber = null,
        string idempotencyKey = "idem-suborder-1",
        Guid? subOrderId = null,
        bool isReturn = false) =>
        new(
            subOrderId ?? SubOrderId,
            StoreId,
            carrierCode,
            new CourierAddress("Mona Hassan", "+201001234567", "15 Tahrir St", null, "Cairo", "EG-C", "11511", "EG"),
            idempotencyKey,
            manualTrackingNumber,
            isReturn);

    private static CourierGatewayFactory CreateFactory(
        FulfillmentOptions options,
        HttpMessageHandler? bostaHandler = null,
        HttpMessageHandler? aramexHandler = null)
    {
        IOptions<FulfillmentOptions> wrapped = Options.Create(options);
        LabelPrinter labelPrinter = new(wrapped);
        BostaCourierGateway bosta = new(
            new HttpClient(bostaHandler ?? new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))),
            wrapped,
            labelPrinter,
            NullLogger<BostaCourierGateway>.Instance);
        AramexCourierGateway aramex = new(
            new HttpClient(aramexHandler ?? new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))),
            wrapped,
            labelPrinter,
            NullLogger<AramexCourierGateway>.Instance);
        ManualCourierGateway manual = new(labelPrinter);

        return new CourierGatewayFactory(
            [bosta, aramex, manual],
            manual,
            wrapped,
            NullLogger<CourierGatewayFactory>.Instance);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        public Uri? LastRequestUri { get; private set; }

        public string? LastAuthorizationHeader { get; private set; }

        public string? LastIdempotencyKey { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            LastRequestUri = request.RequestUri;
            LastAuthorizationHeader = request.Headers.TryGetValues("Authorization", out IEnumerable<string>? auth)
                ? string.Join(",", auth)
                : null;
            LastIdempotencyKey = request.Headers.TryGetValues("Idempotency-Key", out IEnumerable<string>? key)
                ? string.Join(",", key)
                : null;
            return Task.FromResult(responder(request));
        }
    }
}
