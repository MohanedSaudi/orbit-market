using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Application.PaymentIntents.RefundPayment;

internal sealed record RefundPaymentCommand(
    Guid PaymentIntentId,
    long AmountMinorUnits,
    string CurrencyCode,
    string Reason,
    string IdempotencyKey) : ICommand<PaymentOperationResultDto>;
