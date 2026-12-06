using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;

namespace Orbit.Modules.Fulfillment.Infrastructure.Couriers;

internal sealed class CourierGatewayFactory : ICourierGatewayFactory
{
    private readonly Dictionary<string, ICourierGateway> _gateways;
    private readonly ManualCourierGateway _manualGateway;
    private readonly IOptions<FulfillmentOptions> _options;
    private readonly ILogger<CourierGatewayFactory> _logger;

    public CourierGatewayFactory(
        IEnumerable<ICourierGateway> gateways,
        ManualCourierGateway manualGateway,
        IOptions<FulfillmentOptions> options,
        ILogger<CourierGatewayFactory> logger)
    {
        ArgumentNullException.ThrowIfNull(gateways);
        ArgumentNullException.ThrowIfNull(manualGateway);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _gateways = gateways.ToDictionary(g => g.CarrierCode, StringComparer.OrdinalIgnoreCase);
        _manualGateway = manualGateway;
        _options = options;
        _logger = logger;
    }

    public Result<ICourierGateway> Resolve(string? carrierCode)
    {
        string normalized = string.IsNullOrWhiteSpace(carrierCode)
            ? _options.Value.DefaultCarrierCode.Trim().ToUpperInvariant()
            : carrierCode.Trim().ToUpperInvariant();

        if (_gateways.TryGetValue(normalized, out ICourierGateway? gateway))
        {
            return Result.Success(gateway);
        }

        return Error.Validation("Fulfillment.UnsupportedCarrier", $"Carrier '{normalized}' is not supported.");
    }

    public async Task<Result<CourierBookingResult>> CreateShipmentAsync(
        CourierBookingRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<ICourierGateway> resolved = Resolve(request.CarrierCode);
        if (resolved.IsFailure)
        {
            return resolved.Error;
        }

        ICourierGateway gateway = resolved.Value;
        FulfillmentOptions cfg = _options.Value;

        using Activity? activity = FulfillmentApplicationTelemetry.ActivitySource.StartActivity("fulfillment.courier.create_shipment");
        activity?.SetTag("fulfillment.carrier", gateway.CarrierCode);
        activity?.SetTag("fulfillment.courier.mode", cfg.Mode.ToString());

        Result<CourierBookingResult> primary = await gateway.CreateShipmentAsync(request, cancellationToken).ConfigureAwait(false);
        if (primary.IsSuccess)
        {
            RecordMetric(gateway.CarrierCode, cfg.Mode, "ok");
            return primary;
        }

        if (primary.Error.Type == ErrorType.Failure
            && !string.Equals(gateway.CarrierCode, ManualCourierGateway.Code, StringComparison.OrdinalIgnoreCase)
            && cfg.AllowManualFallback
            && !string.IsNullOrWhiteSpace(request.ManualTrackingNumber))
        {
            Result<CourierBookingResult> fallback = await _manualGateway.CreateShipmentAsync(request, cancellationToken).ConfigureAwait(false);
            if (fallback.IsSuccess)
            {
                FulfillmentCourierTelemetry.ManualFallbackApplied(_logger, gateway.CarrierCode, request.SubOrderId);
                RecordMetric(gateway.CarrierCode, cfg.Mode, "manual_fallback");
                return fallback;
            }
        }

        RecordMetric(gateway.CarrierCode, cfg.Mode, "error");
        return primary.Error;
    }

    private static void RecordMetric(string carrierCode, CourierGatewayMode mode, string outcome) =>
        FulfillmentCourierTelemetry.CourierCalls.Add(
            1,
            new KeyValuePair<string, object?>("carrier", carrierCode),
            new KeyValuePair<string, object?>("mode", mode.ToString()),
            new KeyValuePair<string, object?>("outcome", outcome));
}
