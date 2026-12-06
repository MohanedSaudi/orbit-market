using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Domain.Shipments;

namespace Orbit.Modules.Fulfillment.Application.Shipments.ProcessCourierWebhook;

internal sealed record ProcessCourierWebhookCommand(
    VerifiedCourierWebhook Webhook,
    string RawPayload) : ICommand<ProcessCourierWebhookResult>;

internal sealed record ProcessCourierWebhookResult(
    bool WasDuplicate,
    string Outcome,
    string CarrierCode,
    string ExternalEventId,
    Guid? ShipmentId,
    string? ShipmentStatus);

internal sealed class ProcessCourierWebhookCommandValidator : AbstractValidator<ProcessCourierWebhookCommand>
{
    public ProcessCourierWebhookCommandValidator()
    {
        RuleFor(x => x.Webhook).NotNull();
        RuleFor(x => x.RawPayload).NotEmpty();
        When(x => x.Webhook is not null, () =>
        {
            RuleFor(x => x.Webhook.CarrierCode).NotEmpty().MaximumLength(TrackingNumber.MaxCarrierCodeLength);
            RuleFor(x => x.Webhook.ExternalEventId).NotEmpty().MaximumLength(ShipmentTrackingEvent.MaxExternalEventIdLength);
            RuleFor(x => x.Webhook.TrackingNumber).NotEmpty().MaximumLength(TrackingNumber.MaxValueLength);
        });
    }
}

internal sealed class ProcessCourierWebhookCommandHandler(
    ICourierWebhookInbox webhookInbox,
    IShipmentRepository shipmentRepository,
    TimeProvider timeProvider,
    ILogger<ProcessCourierWebhookCommandHandler> logger)
    : ICommandHandler<ProcessCourierWebhookCommand, ProcessCourierWebhookResult>
{
    private static readonly Error ShipmentNotFound =
        Error.NotFound("Fulfillment.ShipmentNotFound", "Shipment was not found for the supplied courier tracking number.");

    public async Task<Result<ProcessCourierWebhookResult>> HandleAsync(
        ProcessCourierWebhookCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        VerifiedCourierWebhook webhook = request.Webhook;
        string statusTag = webhook.Status.ToString();

        using Activity? activity = FulfillmentApplicationTelemetry.ActivitySource.StartActivity("fulfillment.webhook.process");
        activity?.SetTag("orbit.fulfillment.carrier", webhook.CarrierCode);
        activity?.SetTag("orbit.fulfillment.webhook.status", statusTag);

        // Step 1: Atomic transactional inbox gate inside IFulfillmentUnitOfWork transaction.
        CourierWebhookInboxOutcome inboxOutcome = await webhookInbox
            .TryAcquireAsync(webhook, request.RawPayload, cancellationToken)
            .ConfigureAwait(false);

        if (inboxOutcome == CourierWebhookInboxOutcome.Duplicate)
        {
            RecordOutcome(webhook, statusTag, "duplicate", shipmentId: null);
            return Result.Success(new ProcessCourierWebhookResult(
                WasDuplicate: true,
                Outcome: "duplicate",
                CarrierCode: webhook.CarrierCode,
                ExternalEventId: webhook.ExternalEventId,
                ShipmentId: null,
                ShipmentStatus: null));
        }

        // Step 2: Load aggregate by (carrierCode, trackingNumber); failure rolls back inbox insert atomically.
        Result<TrackingNumber> trackingResult = TrackingNumber.Create(webhook.CarrierCode, webhook.TrackingNumber);
        if (trackingResult.IsFailure)
        {
            return Fail(webhook, statusTag, trackingResult.Error);
        }

        Shipment? shipment = await shipmentRepository
            .GetByTrackingNumberAsync(trackingResult.Value, cancellationToken)
            .ConfigureAwait(false);
        if (shipment is null)
        {
            return Fail(webhook, statusTag, ShipmentNotFound);
        }

        activity?.SetTag("orbit.fulfillment.shipment_id", shipment.Id.Value);

        // Step 3: Forward-only domain transition + outbox staging on commit.
        ShipmentStatus reportedStatus = MapStatus(webhook.Status);
        Result<TrackingUpdateOutcome> updateResult = shipment.RecordTrackingUpdate(
            webhook.ExternalEventId,
            reportedStatus,
            webhook.Location,
            webhook.Description,
            webhook.OccurredAtUtc,
            timeProvider);
        if (updateResult.IsFailure)
        {
            return Fail(webhook, statusTag, updateResult.Error);
        }

        (bool wasDuplicate, string outcome) = updateResult.Value switch
        {
            TrackingUpdateOutcome.Duplicate => (true, "duplicate"),
            TrackingUpdateOutcome.IgnoredOutOfOrder => (false, "ignored_out_of_order"),
            _ => (false, "processed"),
        };

        RecordOutcome(webhook, statusTag, outcome, shipment.Id.Value);
        return Result.Success(new ProcessCourierWebhookResult(
            WasDuplicate: wasDuplicate,
            Outcome: outcome,
            CarrierCode: webhook.CarrierCode,
            ExternalEventId: webhook.ExternalEventId,
            ShipmentId: shipment.Id.Value,
            ShipmentStatus: shipment.Status.ToString()));
    }

    private static ShipmentStatus MapStatus(CourierWebhookStatus status) =>
        status switch
        {
            CourierWebhookStatus.InTransit => ShipmentStatus.InTransit,
            CourierWebhookStatus.OutForDelivery => ShipmentStatus.OutForDelivery,
            CourierWebhookStatus.Delivered => ShipmentStatus.Delivered,
            CourierWebhookStatus.DeliveryFailed => ShipmentStatus.DeliveryFailed,
            CourierWebhookStatus.ReturnInTransit => ShipmentStatus.ReturnInTransit,
            CourierWebhookStatus.ReturnReceived => ShipmentStatus.ReturnReceived,
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported courier webhook status."),
        };

    private void RecordOutcome(VerifiedCourierWebhook webhook, string statusTag, string outcome, Guid? shipmentId)
    {
        FulfillmentApplicationTelemetry.Operations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "courier_webhook"),
            new KeyValuePair<string, object?>("carrier", webhook.CarrierCode),
            new KeyValuePair<string, object?>("outcome", outcome));
        FulfillmentApplicationTelemetry.CourierWebhookProcessed(logger, webhook.CarrierCode, statusTag, outcome, shipmentId);
    }

    private Result<ProcessCourierWebhookResult> Fail(VerifiedCourierWebhook webhook, string statusTag, Error error)
    {
        FulfillmentApplicationTelemetry.Operations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "courier_webhook"),
            new KeyValuePair<string, object?>("carrier", webhook.CarrierCode),
            new KeyValuePair<string, object?>("outcome", "failed"));
        FulfillmentApplicationTelemetry.CourierWebhookFailed(logger, webhook.CarrierCode, statusTag, error.Code);
        return Result.Failure<ProcessCourierWebhookResult>(error);
    }
}
