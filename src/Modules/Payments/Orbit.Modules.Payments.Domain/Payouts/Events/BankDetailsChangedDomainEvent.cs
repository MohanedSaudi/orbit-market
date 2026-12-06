using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Payouts.Events;

internal sealed record BankDetailsChangedDomainEvent(
    BankAccountId BankAccountId,
    Guid VendorId,
    Guid ChangedByUserId,
    string MaskedIban,
    string CurrencyCode,
    DateTimeOffset CoolingOffUntil,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
