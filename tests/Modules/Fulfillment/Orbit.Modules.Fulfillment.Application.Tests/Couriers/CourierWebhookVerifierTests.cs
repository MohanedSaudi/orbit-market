using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Infrastructure;
using Orbit.Modules.Fulfillment.Infrastructure.Couriers;

namespace Orbit.Modules.Fulfillment.Application.Tests.Couriers;

public sealed class CourierWebhookVerifierTests
{
    private const string BostaSecret = "bosta_test_webhook_secret_32bytes";
    private const string AramexSecret = "aramex_test_webhook_secret_32bytes";
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Verify_ValidBostaHmacSignature_ReturnsVerifiedWebhook()
    {
        CourierWebhookVerifier verifier = CreateVerifier();
        string timestamp = Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        const string body =
            """{"eventId":"evt_bosta_1001","trackingNumber":"BOSTA-EG-994411","state":45,"location":"Cairo Hub","description":"Delivered to recipient"}""";
        string signature = "sha256=" + ComputeSignature(BostaSecret, timestamp, body);

        Assert.Equal("X-Bosta-Signature", verifier.GetSignatureHeaderName("BOSTA"));
        Assert.Equal("X-Bosta-Timestamp", verifier.GetTimestampHeaderName("BOSTA"));

        Result<VerifiedCourierWebhook> result = verifier.Verify("bosta", body, signature, timestamp);

        Assert.True(result.IsSuccess);
        Assert.Equal("BOSTA", result.Value.CarrierCode);
        Assert.Equal("evt_bosta_1001", result.Value.ExternalEventId);
        Assert.Equal("BOSTA-EG-994411", result.Value.TrackingNumber);
        Assert.Equal(CourierWebhookStatus.Delivered, result.Value.Status);
        Assert.Equal("Cairo Hub", result.Value.Location);
        Assert.Equal("Delivered to recipient", result.Value.Description);
        Assert.Equal(Now, result.Value.OccurredAtUtc);
    }

    [Fact]
    public void Verify_ValidAramexRawHexSignature_ReturnsVerifiedWebhook()
    {
        CourierWebhookVerifier verifier = CreateVerifier();
        string timestamp = Now.AddMinutes(-2).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        const string body =
            """{"eventId":"evt_arx_2002","trackingNumber":"ARX-EG-882211","status":"InTransit","location":"Alexandria"}""";
        string signature = ComputeSignature(AramexSecret, timestamp, body);

        Result<VerifiedCourierWebhook> result = verifier.Verify("ARAMEX", body, signature, timestamp);

        Assert.True(result.IsSuccess);
        Assert.Equal("ARAMEX", result.Value.CarrierCode);
        Assert.Equal("evt_arx_2002", result.Value.ExternalEventId);
        Assert.Equal("ARX-EG-882211", result.Value.TrackingNumber);
        Assert.Equal(CourierWebhookStatus.InTransit, result.Value.Status);
        Assert.Equal("Alexandria", result.Value.Location);
    }

    [Fact]
    public void Verify_ForgedSignature_ReturnsUnauthorizedMappingToHttp401()
    {
        CourierWebhookVerifier verifier = CreateVerifier();
        string timestamp = Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        const string body =
            """{"eventId":"evt_bosta_1001","trackingNumber":"BOSTA-EG-994411","state":45}""";
        string forged = "sha256=" + ComputeSignature("wrong_secret", timestamp, body);

        Result<VerifiedCourierWebhook> result = verifier.Verify("BOSTA", body, forged, timestamp);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Unauthorized, result.Error.Type);
        Assert.Equal("Fulfillment.InvalidWebhookSignature", result.Error.Code);

        ProblemDetails problem = ProblemDetailsMapper.ToProblemDetails(result.Error);
        Assert.Equal(StatusCodes.Status401Unauthorized, problem.Status);
    }

    [Theory]
    [InlineData(null, "1781517600")]
    [InlineData("not-hex", "1781517600")]
    [InlineData("sha256=deadbeef", null)]
    [InlineData("sha256=deadbeef", "not-a-timestamp")]
    public void Verify_MissingOrMalformedHeaders_ReturnsUnauthorized401(string? signature, string? timestamp)
    {
        CourierWebhookVerifier verifier = CreateVerifier();
        const string body = """{"eventId":"evt_1","trackingNumber":"BOSTA-EG-994411","status":"Delivered"}""";

        Result<VerifiedCourierWebhook> result = verifier.Verify("BOSTA", body, signature, timestamp);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Unauthorized, result.Error.Type);
        Assert.Equal(StatusCodes.Status401Unauthorized, ProblemDetailsMapper.ToProblemDetails(result.Error).Status);
    }

    [Theory]
    [InlineData(-6)]
    [InlineData(6)]
    public void Verify_TimestampOutsideReplayWindow_ReturnsUnauthorized401(int offsetMinutes)
    {
        CourierWebhookVerifier verifier = CreateVerifier();
        string timestamp = Now.AddMinutes(offsetMinutes).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        const string body = """{"eventId":"evt_stale","trackingNumber":"BOSTA-EG-994411","status":"Delivered"}""";
        string signature = "sha256=" + ComputeSignature(BostaSecret, timestamp, body);

        Result<VerifiedCourierWebhook> result = verifier.Verify("BOSTA", body, signature, timestamp);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Unauthorized, result.Error.Type);
        Assert.Equal("Fulfillment.WebhookTimestampExpired", result.Error.Code);
        Assert.Equal(StatusCodes.Status401Unauthorized, ProblemDetailsMapper.ToProblemDetails(result.Error).Status);
    }

    [Fact]
    public void Verify_UnconfiguredSecretOrUnknownCarrier_FailsClosedWith401()
    {
        CourierWebhookVerifier verifier = CreateVerifier(bostaSecret: string.Empty);
        string timestamp = Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        const string body = """{"eventId":"evt_1","trackingNumber":"BOSTA-EG-994411","status":"Delivered"}""";
        string signature = "sha256=" + ComputeSignature(BostaSecret, timestamp, body);

        Result<VerifiedCourierWebhook> unconfigured = verifier.Verify("BOSTA", body, signature, timestamp);
        Assert.True(unconfigured.IsFailure);
        Assert.Equal(StatusCodes.Status401Unauthorized, ProblemDetailsMapper.ToProblemDetails(unconfigured.Error).Status);

        Result<VerifiedCourierWebhook> unknownCarrier = verifier.Verify("UNKNOWN", body, signature, timestamp);
        Assert.True(unknownCarrier.IsFailure);
        Assert.Equal(StatusCodes.Status401Unauthorized, ProblemDetailsMapper.ToProblemDetails(unknownCarrier.Error).Status);
    }

    [Fact]
    public void Verify_ValidSignatureWithMalformedPayload_ReturnsValidation400()
    {
        CourierWebhookVerifier verifier = CreateVerifier();
        string timestamp = Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        const string body = """{"eventId":"","trackingNumber":"BOSTA-EG-994411","status":"UnknownState"}""";
        string signature = "sha256=" + ComputeSignature(BostaSecret, timestamp, body);

        Result<VerifiedCourierWebhook> result = verifier.Verify("BOSTA", body, signature, timestamp);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal(StatusCodes.Status400BadRequest, ProblemDetailsMapper.ToProblemDetails(result.Error).Status);
    }

    private static CourierWebhookVerifier CreateVerifier(
        string bostaSecret = BostaSecret,
        string aramexSecret = AramexSecret)
    {
        FulfillmentOptions options = new();
        options.Bosta.WebhookHmacSecret = bostaSecret;
        options.Aramex.WebhookHmacSecret = aramexSecret;

        return new CourierWebhookVerifier(
            Options.Create(options),
            new FixedTimeProvider(Now),
            NullLogger<CourierWebhookVerifier>.Instance);
    }

    private static string ComputeSignature(string secret, string timestamp, string rawBody)
    {
        byte[] key = Encoding.UTF8.GetBytes(secret);
        byte[] payload = Encoding.UTF8.GetBytes($"{timestamp}.{rawBody}");
        return Convert.ToHexStringLower(HMACSHA256.HashData(key, payload));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
