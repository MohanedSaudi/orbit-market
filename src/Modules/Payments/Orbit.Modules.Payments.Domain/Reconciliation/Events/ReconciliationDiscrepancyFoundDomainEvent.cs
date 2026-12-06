using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Reconciliation.Events;

internal sealed record ReconciliationDiscrepancyFoundDomainEvent(
    ReconciliationRunId ReconciliationRunId,
    DateOnly ReportDate,
    string ProviderName,
    Currency Currency,
    int DiscrepancyCount,
    long LedgerNetMinorUnits,
    long ProviderNetMinorUnits,
    long TotalAbsoluteVarianceMinorUnits,
    TimeProvider TimeProvider) : DomainEvent(TimeProvider);
