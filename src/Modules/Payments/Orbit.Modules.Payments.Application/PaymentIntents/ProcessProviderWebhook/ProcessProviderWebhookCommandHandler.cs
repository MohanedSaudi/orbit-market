using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Disputes.OpenChargeback;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.PaymentIntents.ProcessProviderWebhook;

internal sealed class ProcessProviderWebhookCommandHandler(
    IProviderWebhookInbox webhookInbox,
    IPaymentIntentRepository paymentIntentRepository,
    PaymentLedgerPoster ledgerPoster,
    Func<IRequestHandler<OpenChargebackCommand, Result<OpenChargebackResponse>>> openChargebackHandlerFactory,
    TimeProvider timeProvider,
    ILogger<ProcessProviderWebhookCommandHandler> logger)
    : ICommandHandler<ProcessProviderWebhookCommand, ProcessProviderWebhookResult>
{
    public async Task<Result<ProcessProviderWebhookResult>> HandleAsync(
        ProcessProviderWebhookCommand request,
        CancellationToken cancellationToken)
    {
        VerifiedProviderWebhook webhook = request.Webhook;
        string eventTypeTag = webhook.EventType.ToString();

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.webhook.process");
        activity?.SetTag("payments.provider", webhook.ProviderName);
        activity?.SetTag("payments.webhook.event_type", eventTypeTag);

        // Step 1: Atomic transactional inbox gate inside IPaymentsUnitOfWork transaction.
        WebhookInboxAcquireOutcome acquireOutcome = await webhookInbox
            .TryAcquireAsync(webhook, request.RawPayload, cancellationToken)
            .ConfigureAwait(false);

        if (acquireOutcome == WebhookInboxAcquireOutcome.Duplicate)
        {
            RecordOutcome(webhook, eventTypeTag, "duplicate");
            return Result.Success(new ProcessProviderWebhookResult(
                WasDuplicate: true,
                ProviderEventId: webhook.ProviderEventId,
                PaymentIntentId: webhook.PaymentIntentId));
        }

        // Step 2: Load aggregate; failure rolls back the inbox insert atomically.
        PaymentIntent? intent = await paymentIntentRepository
            .GetByIdAsync(PaymentIntentId.From(webhook.PaymentIntentId), cancellationToken)
            .ConfigureAwait(false);
        if (intent is null)
        {
            Error notFound = Error.NotFound(
                "Payments.PaymentIntentNotFound",
                $"Payment intent '{webhook.PaymentIntentId}' was not found.");
            return Fail(webhook, eventTypeTag, notFound);
        }

        Result<Currency> currencyResult = Currency.FromCode(webhook.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return Fail(webhook, eventTypeTag, currencyResult.Error);
        }

        Result<Money> moneyResult = Money.FromMinorUnits(webhook.AmountMinorUnits, currencyResult.Value);
        if (moneyResult.IsFailure)
        {
            return Fail(webhook, eventTypeTag, moneyResult.Error);
        }

        Result<ProviderReference> referenceResult = ProviderReference.Create(
            webhook.ProviderName,
            webhook.ProviderTransactionId);
        if (referenceResult.IsFailure)
        {
            return Fail(webhook, eventTypeTag, referenceResult.Error);
        }

        // Step 3: Apply PaymentIntent state transition + double-entry ledger posting in the same transaction.
        string ledgerKey = $"{webhook.ProviderName}:{webhook.ProviderEventId}";
        Result transition = await ApplyEventAsync(
            intent,
            webhook,
            moneyResult.Value,
            referenceResult.Value,
            ledgerKey,
            cancellationToken).ConfigureAwait(false);

        if (transition.IsFailure)
        {
            return Fail(webhook, eventTypeTag, transition.Error);
        }

        RecordOutcome(webhook, eventTypeTag, "processed");
        return Result.Success(new ProcessProviderWebhookResult(
            WasDuplicate: false,
            ProviderEventId: webhook.ProviderEventId,
            PaymentIntentId: webhook.PaymentIntentId));
    }

    private async Task<Result> ApplyEventAsync(
        PaymentIntent intent,
        VerifiedProviderWebhook webhook,
        Money amount,
        ProviderReference reference,
        string ledgerKey,
        CancellationToken cancellationToken)
    {
        switch (webhook.EventType)
        {
            case ProviderWebhookEventType.Authorized:
                return intent.Authorize(reference, timeProvider);

            case ProviderWebhookEventType.Captured:
                {
                    Result capture = intent.Capture(amount, reference, timeProvider);
                    if (capture.IsFailure)
                    {
                        return capture;
                    }

                    return await ledgerPoster.PostCaptureAsync(
                        intent,
                        amount,
                        ledgerKey,
                        $"Provider webhook capture ({webhook.ProviderEventId})",
                        cancellationToken).ConfigureAwait(false);
                }

            case ProviderWebhookEventType.Failed:
                return intent.Fail(
                    webhook.FailureReason ?? "Payment declined by provider.",
                    reference,
                    timeProvider);

            case ProviderWebhookEventType.Voided:
                return intent.Void(
                    webhook.FailureReason ?? "Authorization voided by provider.",
                    timeProvider);

            case ProviderWebhookEventType.Refunded:
                {
                    string reason = webhook.FailureReason ?? $"Refunded by provider ({webhook.ProviderEventId})";
                    Result refund = intent.Refund(amount, reason, reference, timeProvider);
                    if (refund.IsFailure)
                    {
                        return refund;
                    }

                    return await ledgerPoster.PostRefundAsync(
                        intent,
                        amount,
                        ledgerKey,
                        reason,
                        cancellationToken).ConfigureAwait(false);
                }

            case ProviderWebhookEventType.ChargebackOpened:
                {
                    if (!webhook.SubOrderId.HasValue || webhook.SubOrderId.Value == Guid.Empty)
                    {
                        return DisputeErrors.InvalidSubOrderId;
                    }

                    if (!webhook.VendorId.HasValue || webhook.VendorId.Value == Guid.Empty)
                    {
                        return DisputeErrors.InvalidVendorId;
                    }

                    string reasonCode = string.IsNullOrWhiteSpace(webhook.ReasonCode)
                        ? "provider_chargeback"
                        : webhook.ReasonCode.Trim();
                    string reason = webhook.FailureReason ?? $"Chargeback opened by provider ({webhook.ProviderEventId})";

                    Result<OpenChargebackResponse> opened = await openChargebackHandlerFactory()
                        .HandleAsync(
                            new OpenChargebackCommand(
                                intent.Id.Value,
                                webhook.SubOrderId.Value,
                                webhook.VendorId.Value,
                                webhook.ProviderName,
                                webhook.ProviderTransactionId,
                                amount.MinorUnits,
                                amount.Currency.Code,
                                reasonCode,
                                reason,
                                webhook.EvidenceDueAtUtc),
                            cancellationToken)
                        .ConfigureAwait(false);
                    return opened.IsFailure ? opened.Error : Result.Success();
                }

            default:
                return Error.Validation("Payments.UnsupportedWebhookEvent", "Provider webhook event type is not supported.");
        }
    }

    private void RecordOutcome(VerifiedProviderWebhook webhook, string eventTypeTag, string outcome)
    {
        PaymentsApplicationTelemetry.WebhookProcessing.Add(
            1,
            new KeyValuePair<string, object?>("provider", webhook.ProviderName),
            new KeyValuePair<string, object?>("event_type", eventTypeTag),
            new KeyValuePair<string, object?>("outcome", outcome));
        PaymentsApplicationTelemetry.WebhookProcessed(logger, webhook.ProviderName, eventTypeTag, webhook.PaymentIntentId, outcome);
    }

    private Result<ProcessProviderWebhookResult> Fail(VerifiedProviderWebhook webhook, string eventTypeTag, Error error)
    {
        PaymentsApplicationTelemetry.WebhookProcessing.Add(
            1,
            new KeyValuePair<string, object?>("provider", webhook.ProviderName),
            new KeyValuePair<string, object?>("event_type", eventTypeTag),
            new KeyValuePair<string, object?>("outcome", "failed"));
        PaymentsApplicationTelemetry.WebhookProcessingFailed(logger, webhook.ProviderName, eventTypeTag, webhook.PaymentIntentId, error.Code);
        return error;
    }
}
