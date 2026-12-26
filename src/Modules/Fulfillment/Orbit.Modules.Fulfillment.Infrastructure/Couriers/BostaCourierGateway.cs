using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Domain.Shipments;

namespace Orbit.Modules.Fulfillment.Infrastructure.Couriers;

internal sealed class BostaCourierGateway(
    HttpClient httpClient,
    IOptions<FulfillmentOptions> options,
    LabelPrinter labelPrinter,
    ILogger<BostaCourierGateway> logger) : ICourierGateway
{
    public const string Code = "BOSTA";
    private const string CreateDeliveryPath = "/api/v2/deliveries";

    public string CarrierCode => Code;

    public async Task<Result<CourierBookingResult>> CreateShipmentAsync(
        CourierBookingRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<string> keyCheck = CourierHttpTransport.ValidateIdempotencyKey(request.IdempotencyKey);
        if (keyCheck.IsFailure)
        {
            return keyCheck.Error;
        }

        FulfillmentOptions cfg = options.Value;
        object payload = new
        {
            type = request.IsReturn ? 25 : 10,
            businessReference = request.SubOrderId.ToString("N"),
            receiver = new
            {
                firstName = request.Destination.RecipientName,
                phone = request.Destination.Phone,
            },
            dropOffAddress = new
            {
                firstLine = request.Destination.Line1,
                secondLine = request.Destination.Line2,
                city = request.Destination.City,
                zone = request.Destination.GovernorateCode,
                postalCode = request.Destination.PostalCode,
                country = request.Destination.CountryCode,
            },
        };

        Result<string?> response = await CourierHttpTransport.PostJsonAsync(
                httpClient,
                Code,
                cfg.Mode,
                cfg.Bosta,
                CreateDeliveryPath,
                payload,
                keyCheck.Value,
                logger,
                cancellationToken)
            .ConfigureAwait(false);

        if (response.IsFailure)
        {
            return response.Error;
        }

        if (response.Value is null)
        {
            string suffix = request.SubOrderId.ToString("N")[^12..].ToUpperInvariant();
            string stubTracking = request.IsReturn ? $"BST-RET-{suffix}" : $"BST-{suffix}";
            string externalId = request.IsReturn
                ? $"bosta_stub_ret_{request.SubOrderId:N}"
                : $"bosta_stub_{request.SubOrderId:N}";
            return Result.Success(new CourierBookingResult(
                Code,
                stubTracking,
                labelPrinter.ResolveLabelUrl(Code, stubTracking),
                externalId,
                IsManualFallback: false));
        }

        return ParseSandboxResponse(response.Value, cfg.Mode);
    }

    private Result<CourierBookingResult> ParseSandboxResponse(string json, CourierGatewayMode mode)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            string? rawTracking = root.TryGetProperty("trackingNumber", out JsonElement tn) ? tn.GetString() : null;
            string? externalId = root.TryGetProperty("_id", out JsonElement id) ? id.GetString() : null;
            string? rawLabel = root.TryGetProperty("labelUrl", out JsonElement lbl) ? lbl.GetString() : null;

            Result<TrackingNumber> tracking = TrackingNumber.Create(Code, rawTracking);
            if (tracking.IsFailure)
            {
                return CourierHttpTransport.Fail(logger, Code, mode, "invalid_tracking_response", "Bosta returned an invalid tracking number.");
            }

            return Result.Success(new CourierBookingResult(
                Code,
                tracking.Value.Value,
                labelPrinter.ResolveLabelUrl(Code, tracking.Value.Value, rawLabel),
                externalId,
                IsManualFallback: false));
        }
        catch (JsonException)
        {
            return CourierHttpTransport.Fail(logger, Code, mode, "invalid_json", "Bosta returned malformed JSON.");
        }
    }
}
