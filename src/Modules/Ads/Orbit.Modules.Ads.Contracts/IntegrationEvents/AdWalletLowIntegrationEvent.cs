namespace Orbit.Modules.Ads.Contracts.IntegrationEvents;

public sealed record AdWalletLowIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid WalletId,
    Guid StoreId,
    long BalanceMinorUnits,
    long ThresholdMinorUnits,
    string CurrencyCode);
