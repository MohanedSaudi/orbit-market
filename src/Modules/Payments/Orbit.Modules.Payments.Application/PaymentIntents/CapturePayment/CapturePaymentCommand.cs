using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Application.PaymentIntents.CapturePayment;

internal sealed record CapturePaymentCommand(
    Guid PaymentIntentId,
    long AmountMinorUnits,
    string CurrencyCode,
    string IdempotencyKey) : ICommand<PaymentOperationResultDto>;
