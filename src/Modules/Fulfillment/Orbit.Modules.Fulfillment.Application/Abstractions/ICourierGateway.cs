using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Application.Abstractions;

internal sealed record CourierAddress(
    string RecipientName,
    string Phone,
    string Line1,
    string? Line2,
    string City,
    string GovernorateCode,
    string? PostalCode,
    string CountryCode);

internal sealed record CourierBookingRequest(
    Guid SubOrderId,
    Guid StoreId,
    string? CarrierCode,
    CourierAddress Destination,
    string IdempotencyKey,
    string? ManualTrackingNumber = null,
    bool IsReturn = false);

internal sealed record CourierBookingResult(
    string CarrierCode,
    string TrackingNumber,
    string LabelUrl,
    string? ExternalShipmentId,
    bool IsManualFallback);

internal interface ICourierGateway
{
    string CarrierCode { get; }

    Task<Result<CourierBookingResult>> CreateShipmentAsync(
        CourierBookingRequest request,
        CancellationToken cancellationToken);
}

internal interface ICourierGatewayFactory
{
    Result<ICourierGateway> Resolve(string? carrierCode);

    Task<Result<CourierBookingResult>> CreateShipmentAsync(
        CourierBookingRequest request,
        CancellationToken cancellationToken);
}
