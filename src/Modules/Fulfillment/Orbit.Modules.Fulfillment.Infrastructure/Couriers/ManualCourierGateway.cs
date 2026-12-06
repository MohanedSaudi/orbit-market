using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Domain.Shipments;

namespace Orbit.Modules.Fulfillment.Infrastructure.Couriers;

internal sealed class ManualCourierGateway(LabelPrinter labelPrinter) : ICourierGateway
{
    public const string Code = "MANUAL";

    public string CarrierCode => Code;

    public Task<Result<CourierBookingResult>> CreateShipmentAsync(
        CourierBookingRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        Result<TrackingNumber> tracking = TrackingNumber.Create(Code, request.ManualTrackingNumber);
        if (tracking.IsFailure)
        {
            return Task.FromResult<Result<CourierBookingResult>>(tracking.Error);
        }

        string labelUrl = labelPrinter.ResolveLabelUrl(Code, tracking.Value.Value);
        return Task.FromResult(Result.Success(new CourierBookingResult(
            Code,
            tracking.Value.Value,
            labelUrl,
            ExternalShipmentId: null,
            IsManualFallback: true)));
    }
}
