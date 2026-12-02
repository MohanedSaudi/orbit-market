namespace Orbit.Modules.Payments.Domain.PaymentIntents;

internal enum PaymentStatus
{
    Pending = 0,
    Authorized = 1,
    PartiallyCaptured = 2,
    Captured = 3,
    Voided = 4,
    PartiallyRefunded = 5,
    Refunded = 6,
    Failed = 7,
}
