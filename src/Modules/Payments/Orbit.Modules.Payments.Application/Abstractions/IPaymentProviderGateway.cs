using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.Abstractions;

internal sealed record ProviderInitiatePaymentRequest(
    PaymentIntentId PaymentIntentId,
    Guid OrderGroupId,
    Guid BuyerId,
    Money Amount,
    PaymentMethod PaymentMethod,
    string IdempotencyKey);

internal sealed record ProviderInitiationResult(
    ProviderReference ProviderReference,
    CaptureMode CaptureMode,
    string ClientToken,
    string RedirectUrl,
    string ProviderIdempotencyKey);

internal sealed record ProviderCapturePaymentRequest(
    PaymentIntentId PaymentIntentId,
    ProviderReference ProviderReference,
    Money Amount,
    string IdempotencyKey);

internal sealed record ProviderVoidPaymentRequest(
    PaymentIntentId PaymentIntentId,
    ProviderReference ProviderReference,
    string Reason,
    string IdempotencyKey);

internal sealed record ProviderRefundPaymentRequest(
    PaymentIntentId PaymentIntentId,
    ProviderReference ProviderReference,
    Money Amount,
    string Reason,
    string IdempotencyKey);

internal sealed record ProviderOperationResult(
    ProviderReference ProviderReference,
    string ProviderIdempotencyKey);

internal interface IPaymentProviderGateway
{
    string ProviderName { get; }

    CaptureMode ResolveCaptureMode(PaymentMethod paymentMethod);

    Task<Result<ProviderInitiationResult>> InitiatePaymentAsync(
        ProviderInitiatePaymentRequest request,
        CancellationToken cancellationToken);

    Task<Result<ProviderOperationResult>> CapturePaymentAsync(
        ProviderCapturePaymentRequest request,
        CancellationToken cancellationToken);

    Task<Result<ProviderOperationResult>> VoidAuthorizationAsync(
        ProviderVoidPaymentRequest request,
        CancellationToken cancellationToken);

    Task<Result<ProviderOperationResult>> RefundPaymentAsync(
        ProviderRefundPaymentRequest request,
        CancellationToken cancellationToken);
}
