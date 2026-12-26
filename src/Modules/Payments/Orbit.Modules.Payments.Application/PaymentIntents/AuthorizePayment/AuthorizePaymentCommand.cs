using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Application.PaymentIntents.AuthorizePayment;

internal sealed record AuthorizePaymentCommand(
    Guid OrderGroupId,
    Guid BuyerId,
    long AmountMinorUnits,
    string CurrencyCode,
    string PaymentMethod,
    string IdempotencyKey,
    string? Purpose = null,
    Guid? StoreId = null) : ICommand<InitiatePaymentResultDto>;
