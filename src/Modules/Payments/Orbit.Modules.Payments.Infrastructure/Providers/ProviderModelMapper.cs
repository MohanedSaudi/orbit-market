using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Infrastructure.Providers;

internal static class ProviderModelMapper
{
    public const string PaymobProviderName = "paymob";
    public const string IdempotencyKeyHeaderName = "Idempotency-Key";

    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static CaptureMode ResolveCaptureMode(PaymentMethod paymentMethod, PaymentsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // ADR-0017: Meeza, mobile wallets, and Fawry do not support multi-partial capture;
        // card acquirers default to capture-at-checkout unless explicitly enabled by config.
        return paymentMethod == PaymentMethod.Card && options.EnableCardAuthThenCapture
            ? CaptureMode.AuthThenCapture
            : CaptureMode.CaptureAtCheckout;
    }

    public static int ResolveIntegrationId(PaymentMethod paymentMethod, PaymentsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return paymentMethod switch
        {
            PaymentMethod.Card => options.CardIntegrationId,
            PaymentMethod.Meeza => options.MeezaIntegrationId,
            PaymentMethod.MobileWallet => options.MobileWalletIntegrationId,
            PaymentMethod.Fawry => options.FawryIntegrationId,
            _ => options.CardIntegrationId,
        };
    }

    public static PaymobIntentionPayload BuildIntentionPayload(
        ProviderInitiatePaymentRequest request,
        CaptureMode captureMode,
        PaymentsOptions options,
        string normalizedIdempotencyKey) =>
        new(
            Amount: request.Amount.MinorUnits,
            Currency: request.Amount.Currency.Code,
            PaymentMethods: [ResolveIntegrationId(request.PaymentMethod, options)],
            SpecialReference: request.PaymentIntentId.Value.ToString("D"),
            Extras: new PaymobIntentionExtras(
                OrderGroupId: request.OrderGroupId.ToString("D"),
                BuyerId: request.BuyerId.ToString("D"),
                CaptureMode: captureMode.ToString(),
                IdempotencyKey: normalizedIdempotencyKey));

    public static PaymobCapturePayload BuildCapturePayload(
        ProviderCapturePaymentRequest request,
        string normalizedIdempotencyKey) =>
        new(request.ProviderReference.TransactionId, request.Amount.MinorUnits, normalizedIdempotencyKey);

    public static PaymobVoidPayload BuildVoidPayload(
        ProviderVoidPaymentRequest request,
        string normalizedIdempotencyKey) =>
        new(request.ProviderReference.TransactionId, request.Reason, normalizedIdempotencyKey);

    public static PaymobRefundPayload BuildRefundPayload(
        ProviderRefundPaymentRequest request,
        string normalizedIdempotencyKey) =>
        new(request.ProviderReference.TransactionId, request.Amount.MinorUnits, request.Reason, normalizedIdempotencyKey);

    public static Result<ProviderInitiationResult> MapInitiationResponse(
        string responseJson,
        CaptureMode captureMode,
        string normalizedIdempotencyKey)
    {
        PaymobIntentionResponse? payload;
        try
        {
            payload = JsonSerializer.Deserialize<PaymobIntentionResponse>(responseJson, JsonOptions);
        }
        catch (JsonException)
        {
            return Error.Failure("Payments.ProviderInvalidResponse", "Payment provider returned an unreadable initiation payload.");
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.Id) || string.IsNullOrWhiteSpace(payload.ClientSecret))
        {
            return Error.Failure("Payments.ProviderInvalidResponse", "Payment provider initiation payload was missing required fields.");
        }

        Result<ProviderReference> reference = ProviderReference.Create(PaymobProviderName, payload.Id);
        if (reference.IsFailure)
        {
            return reference.Error;
        }

        string redirectUrl = string.IsNullOrWhiteSpace(payload.RedirectUrl)
            ? $"https://accept.paymob.com/unifiedcheckout/?clientSecret={Uri.EscapeDataString(payload.ClientSecret)}"
            : payload.RedirectUrl.Trim();

        return Result.Success(new ProviderInitiationResult(
            reference.Value,
            captureMode,
            payload.ClientSecret.Trim(),
            redirectUrl,
            normalizedIdempotencyKey));
    }

    public static Result<ProviderOperationResult> MapOperationResponse(
        string responseJson,
        ProviderReference fallbackReference,
        string normalizedIdempotencyKey)
    {
        PaymobTransactionResponse? payload;
        try
        {
            payload = JsonSerializer.Deserialize<PaymobTransactionResponse>(responseJson, JsonOptions);
        }
        catch (JsonException)
        {
            return Error.Failure("Payments.ProviderInvalidResponse", "Payment provider returned an unreadable transaction payload.");
        }

        string txId = string.IsNullOrWhiteSpace(payload?.Id) ? fallbackReference.TransactionId : payload.Id;
        Result<ProviderReference> reference = ProviderReference.Create(PaymobProviderName, txId);
        return reference.IsFailure
            ? reference.Error
            : Result.Success(new ProviderOperationResult(reference.Value, normalizedIdempotencyKey));
    }

    public static Result<VerifiedProviderWebhook> ParseWebhook(string rawBody, DateTimeOffset fallbackOccurredAtUtc)
    {
        PaymobWebhookPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<PaymobWebhookPayload>(rawBody, JsonOptions);
        }
        catch (JsonException)
        {
            return Error.Validation("Payments.InvalidWebhookPayload", "Provider webhook payload is not valid JSON.");
        }

        if (payload?.Obj is null
            || string.IsNullOrWhiteSpace(payload.EventId)
            || string.IsNullOrWhiteSpace(payload.Obj.Id)
            || !Guid.TryParse(payload.Obj.SpecialReference, out Guid paymentIntentId)
            || paymentIntentId == Guid.Empty
            || payload.Obj.AmountCents <= 0
            || string.IsNullOrWhiteSpace(payload.Obj.Currency))
        {
            return Error.Validation("Payments.InvalidWebhookPayload", "Provider webhook payload is missing required fields.");
        }

        if (!TryMapEventType(payload.Type, out ProviderWebhookEventType eventType))
        {
            return Error.Validation("Payments.UnsupportedWebhookEvent", "Provider webhook event type is not supported.");
        }

        DateTimeOffset occurredAt = !string.IsNullOrWhiteSpace(payload.OccurredAt)
            && DateTimeOffset.TryParse(
                payload.OccurredAt,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset parsed)
            ? parsed
            : fallbackOccurredAtUtc;

        Guid? subOrderId = !string.IsNullOrWhiteSpace(payload.Obj.SubOrderId)
            && Guid.TryParse(payload.Obj.SubOrderId, out Guid parsedSubOrderId)
            && parsedSubOrderId != Guid.Empty
            ? parsedSubOrderId
            : null;

        Guid? vendorId = !string.IsNullOrWhiteSpace(payload.Obj.VendorId)
            && Guid.TryParse(payload.Obj.VendorId, out Guid parsedVendorId)
            && parsedVendorId != Guid.Empty
            ? parsedVendorId
            : null;

        DateTimeOffset? evidenceDueAt = !string.IsNullOrWhiteSpace(payload.Obj.EvidenceDueAt)
            && DateTimeOffset.TryParse(
                payload.Obj.EvidenceDueAt,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset parsedDueAt)
            ? parsedDueAt
            : null;

        return Result.Success(new VerifiedProviderWebhook(
            ProviderEventId: payload.EventId.Trim(),
            EventType: eventType,
            PaymentIntentId: paymentIntentId,
            ProviderName: PaymobProviderName,
            ProviderTransactionId: payload.Obj.Id.Trim(),
            AmountMinorUnits: payload.Obj.AmountCents,
            CurrencyCode: payload.Obj.Currency.Trim().ToUpperInvariant(),
            OccurredAtUtc: occurredAt,
            FailureReason: string.IsNullOrWhiteSpace(payload.Obj.FailureReason) ? null : payload.Obj.FailureReason.Trim(),
            SubOrderId: subOrderId,
            VendorId: vendorId,
            ReasonCode: string.IsNullOrWhiteSpace(payload.Obj.ReasonCode) ? null : payload.Obj.ReasonCode.Trim(),
            EvidenceDueAtUtc: evidenceDueAt));
    }

    private static bool TryMapEventType(string? rawType, out ProviderWebhookEventType eventType)
    {
        switch (rawType?.Trim().ToLowerInvariant())
        {
            case "authorized" or "auth":
                eventType = ProviderWebhookEventType.Authorized;
                return true;
            case "captured" or "sale" or "transaction":
                eventType = ProviderWebhookEventType.Captured;
                return true;
            case "failed" or "declined":
                eventType = ProviderWebhookEventType.Failed;
                return true;
            case "voided" or "void":
                eventType = ProviderWebhookEventType.Voided;
                return true;
            case "refunded" or "refund":
                eventType = ProviderWebhookEventType.Refunded;
                return true;
            case "chargeback" or "chargeback_opened" or "dispute.opened":
                eventType = ProviderWebhookEventType.ChargebackOpened;
                return true;
            default:
                eventType = default;
                return false;
        }
    }

    internal sealed record PaymobIntentionPayload(
        [property: JsonPropertyName("amount")] long Amount,
        [property: JsonPropertyName("currency")] string Currency,
        [property: JsonPropertyName("payment_methods")] int[] PaymentMethods,
        [property: JsonPropertyName("special_reference")] string SpecialReference,
        [property: JsonPropertyName("extras")] PaymobIntentionExtras Extras);

    internal sealed record PaymobIntentionExtras(
        [property: JsonPropertyName("order_group_id")] string OrderGroupId,
        [property: JsonPropertyName("buyer_id")] string BuyerId,
        [property: JsonPropertyName("capture_mode")] string CaptureMode,
        [property: JsonPropertyName("idempotency_key")] string IdempotencyKey);

    internal sealed record PaymobCapturePayload(
        [property: JsonPropertyName("transaction_id")] string TransactionId,
        [property: JsonPropertyName("amount_cents")] long AmountCents,
        [property: JsonPropertyName("idempotency_key")] string IdempotencyKey);

    internal sealed record PaymobVoidPayload(
        [property: JsonPropertyName("transaction_id")] string TransactionId,
        [property: JsonPropertyName("reason")] string Reason,
        [property: JsonPropertyName("idempotency_key")] string IdempotencyKey);

    internal sealed record PaymobRefundPayload(
        [property: JsonPropertyName("transaction_id")] string TransactionId,
        [property: JsonPropertyName("amount_cents")] long AmountCents,
        [property: JsonPropertyName("reason")] string Reason,
        [property: JsonPropertyName("idempotency_key")] string IdempotencyKey);

    internal sealed record PaymobIntentionResponse(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("client_secret")] string? ClientSecret,
        [property: JsonPropertyName("redirect_url")] string? RedirectUrl);

    internal sealed record PaymobTransactionResponse(
        [property: JsonPropertyName("id")] string? Id);

    internal sealed record PaymobWebhookPayload(
        [property: JsonPropertyName("event_id")] string? EventId,
        [property: JsonPropertyName("type")] string? Type,
        [property: JsonPropertyName("occurred_at")] string? OccurredAt,
        [property: JsonPropertyName("obj")] PaymobWebhookTransaction? Obj);

    internal sealed record PaymobWebhookTransaction(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("special_reference")] string? SpecialReference,
        [property: JsonPropertyName("amount_cents")] long AmountCents,
        [property: JsonPropertyName("currency")] string? Currency,
        [property: JsonPropertyName("failure_reason")] string? FailureReason,
        [property: JsonPropertyName("sub_order_id")] string? SubOrderId = null,
        [property: JsonPropertyName("vendor_id")] string? VendorId = null,
        [property: JsonPropertyName("reason_code")] string? ReasonCode = null,
        [property: JsonPropertyName("evidence_due_at")] string? EvidenceDueAt = null);
}
