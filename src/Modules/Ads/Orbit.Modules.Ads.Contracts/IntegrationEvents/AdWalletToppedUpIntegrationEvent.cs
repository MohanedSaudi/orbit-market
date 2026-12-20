namespace Orbit.Modules.Ads.Contracts.IntegrationEvents;

public sealed record AdWalletToppedUpIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid WalletId,
    Guid StoreId,
    long AmountMinorUnits,
    long NewBalanceMinorUnits,
    string CurrencyCode,
    string Reference);
