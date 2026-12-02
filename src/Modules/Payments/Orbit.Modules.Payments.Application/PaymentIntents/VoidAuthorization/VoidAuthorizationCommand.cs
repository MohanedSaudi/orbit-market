using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Application.PaymentIntents.VoidAuthorization;

internal sealed record VoidAuthorizationCommand(
    Guid PaymentIntentId,
    string Reason,
    string IdempotencyKey) : ICommand<PaymentOperationResultDto>;
