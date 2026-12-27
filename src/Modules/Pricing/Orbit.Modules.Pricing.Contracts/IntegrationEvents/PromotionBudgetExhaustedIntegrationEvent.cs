namespace Orbit.Modules.Pricing.Contracts.IntegrationEvents;

public sealed record PromotionBudgetExhaustedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid PromotionId,
    Guid StoreId,
    long TotalBudgetMinorUnits,
    long SpentBudgetMinorUnits,
    string CurrencyCode);
