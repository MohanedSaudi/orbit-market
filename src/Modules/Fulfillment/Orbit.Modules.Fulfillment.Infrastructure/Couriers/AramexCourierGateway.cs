using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Domain.Shipments;

namespace Orbit.Modules.Fulfillment.Infrastructure.Couriers;

internal sealed class AramexCourierGateway(
    HttpClient httpClient,
    IOptions<FulfillmentOptions> options,
    LabelPrinter labelPrinter,
    ILogger<AramexCourierGateway> logger) : ICourierGateway
{
    public const string Code = "ARAMEX";
    private const string CreateShipmentsPath = "/ShippingAPI.V2/Shipping/Service_1_0.svc/json/CreateShipments";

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
            Shipments = new[]
            {
                new
                {
                    Reference1 = request.SubOrderId.ToString("N"),
                    Consignee = new
                    {
                        Contact = new
                        {
                            PersonName = request.Destination.RecipientName,
                            PhoneNumber1 = request.Destination.Phone,
                        },
                        PartyAddress = new
                        {
                            Line1 = request.Destination.Line1,
                            Line2 = request.Destination.Line2,
                            City = request.Destination.City,
                            StateOrProvinceCode = request.Destination.GovernorateCode,
                            PostCode = request.Destination.PostalCode,
                            CountryCode = request.Destination.CountryCode,
                        },
                    },
                    Details = new
                    {
                        ProductGroup = "DOM",
                        ProductType = request.IsReturn ? "RTN" : "ONP",
                    },
                },
            },
            LabelInfo = new { ReportID = 9201, ReportType = "URL" },
        };

        Result<string?> response = await CourierHttpTransport.PostJsonAsync(
                httpClient,
                Code,
                cfg.Mode,
                cfg.Aramex,
                CreateShipmentsPath,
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
            string stubTracking = request.IsReturn ? $"ARX-RET-{suffix}" : $"ARX-{suffix}";
            string externalId = request.IsReturn
                ? $"aramex_stub_ret_{request.SubOrderId:N}"
                : $"aramex_stub_{request.SubOrderId:N}";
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
            if (!doc.RootElement.TryGetProperty("Shipments", out JsonElement shipments)
                || shipments.ValueKind != JsonValueKind.Array
                || shipments.GetArrayLength() == 0)
            {
                return CourierHttpTransport.Fail(logger, Code, mode, "missing_shipments", "Aramex returned no shipments.");
            }

            JsonElement first = shipments[0];
            string? rawTracking = first.TryGetProperty("ID", out JsonElement id) ? id.GetString() : null;
            string? rawLabel = first.TryGetProperty("ShipmentLabel", out JsonElement label)
                && label.ValueKind == JsonValueKind.Object
                && label.TryGetProperty("LabelURL", out JsonElement url)
                ? url.GetString()
                : null;

            Result<TrackingNumber> tracking = TrackingNumber.Create(Code, rawTracking);
            if (tracking.IsFailure)
            {
                return CourierHttpTransport.Fail(logger, Code, mode, "invalid_tracking_response", "Aramex returned an invalid tracking number.");
            }

            return Result.Success(new CourierBookingResult(
                Code,
                tracking.Value.Value,
                labelPrinter.ResolveLabelUrl(Code, tracking.Value.Value, rawLabel),
                tracking.Value.Value,
                IsManualFallback: false));
        }
        catch (JsonException)
        {
            return CourierHttpTransport.Fail(logger, Code, mode, "invalid_json", "Aramex returned malformed JSON.");
        }
    }
}
