using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Reconciliation.Events;

namespace Orbit.Modules.Payments.Domain.Reconciliation;

internal sealed record ReconciliationRunId : StronglyTypedId
{
    private ReconciliationRunId(Guid value)
        : base(value)
    {
    }

    public static ReconciliationRunId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static ReconciliationRunId From(Guid value) => new(value);
}

internal enum ReconciliationStatus
{
    Matched = 0,
    DiscrepanciesFound = 1,
}

internal sealed record LedgerSettlementItem(
    string ProviderTransactionId,
    Guid PaymentIntentId,
    SettlementOperationType OperationType,
    Money Amount);

internal sealed record ProviderSettlementItem(
    string ProviderTransactionId,
    SettlementOperationType OperationType,
    Money Amount);

/// <summary>
/// Daily provider-to-ledger reconciliation aggregate (US-PAY-03). Compares exact ledger cash movements
/// against provider settlement lines and raises <see cref="ReconciliationDiscrepancyFoundDomainEvent"/>
/// when any difference is detected.
/// </summary>
internal sealed class ReconciliationRun : AggregateRoot<ReconciliationRunId>
{
    public const int MaxProviderNameLength = 64;

    private readonly List<Discrepancy> _discrepancies = [];

    private ReconciliationRun(
        ReconciliationRunId id,
        DateOnly reportDate,
        string providerName,
        Currency currency,
        ReconciliationStatus status,
        int ledgerItemCount,
        int providerItemCount,
        long ledgerNetMinorUnits,
        long providerNetMinorUnits,
        DateTimeOffset executedAt,
        IReadOnlyList<Discrepancy> discrepancies)
        : base(id)
    {
        ReportDate = reportDate;
        ProviderName = providerName;
        Currency = currency;
        Status = status;
        LedgerItemCount = ledgerItemCount;
        ProviderItemCount = providerItemCount;
        LedgerNetMinorUnits = ledgerNetMinorUnits;
        ProviderNetMinorUnits = providerNetMinorUnits;
        ExecutedAt = executedAt;
        _discrepancies.AddRange(discrepancies);
    }

    private ReconciliationRun()
    {
        ProviderName = string.Empty;
        Currency = Currency.Egp;
    }

    public DateOnly ReportDate { get; private set; }

    public string ProviderName { get; private set; }

    public Currency Currency { get; private set; }

    public ReconciliationStatus Status { get; private set; }

    public int LedgerItemCount { get; private set; }

    public int ProviderItemCount { get; private set; }

    public long LedgerNetMinorUnits { get; private set; }

    public long ProviderNetMinorUnits { get; private set; }

    public DateTimeOffset ExecutedAt { get; private set; }

    public IReadOnlyList<Discrepancy> Discrepancies => _discrepancies.AsReadOnly();

    public static Result<ReconciliationRun> Reconcile(
        DateOnly reportDate,
        string providerName,
        Currency currency,
        IReadOnlyList<LedgerSettlementItem> ledgerItems,
        IReadOnlyList<ProviderSettlementItem> providerItems,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(ledgerItems);
        ArgumentNullException.ThrowIfNull(providerItems);
        ArgumentNullException.ThrowIfNull(timeProvider);

        string normalizedProvider = providerName?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalizedProvider.Length == 0 || normalizedProvider.Length > MaxProviderNameLength)
        {
            return ReconciliationErrors.InvalidProviderName;
        }

        Dictionary<SettlementKey, AggregatedLedgerItem> ledgerByKey = [];
        long ledgerNet = 0;
        foreach (LedgerSettlementItem item in ledgerItems)
        {
            Result<string> txCheck = ValidateTransactionId(item.ProviderTransactionId);
            if (txCheck.IsFailure)
            {
                return txCheck.Error;
            }

            if (item.Amount.Currency != currency)
            {
                return ReconciliationErrors.CurrencyMismatch;
            }

            if (item.Amount.MinorUnits <= 0)
            {
                return ReconciliationErrors.InvalidAmount;
            }

            SettlementKey key = new(txCheck.Value.ToUpperInvariant(), item.OperationType);
            if (ledgerByKey.TryGetValue(key, out AggregatedLedgerItem? existing))
            {
                existing.TotalMinorUnits = checked(existing.TotalMinorUnits + item.Amount.MinorUnits);
            }
            else
            {
                ledgerByKey[key] = new AggregatedLedgerItem(txCheck.Value, item.PaymentIntentId, item.Amount.MinorUnits);
            }

            ledgerNet = checked(ledgerNet + SignedDelta(item.OperationType, item.Amount.MinorUnits));
        }

        Dictionary<SettlementKey, AggregatedProviderItem> providerByKey = [];
        long providerNet = 0;
        foreach (ProviderSettlementItem item in providerItems)
        {
            Result<string> txCheck = ValidateTransactionId(item.ProviderTransactionId);
            if (txCheck.IsFailure)
            {
                return txCheck.Error;
            }

            if (item.Amount.Currency != currency)
            {
                return ReconciliationErrors.CurrencyMismatch;
            }

            if (item.Amount.MinorUnits <= 0)
            {
                return ReconciliationErrors.InvalidAmount;
            }

            SettlementKey key = new(txCheck.Value.ToUpperInvariant(), item.OperationType);
            if (providerByKey.TryGetValue(key, out AggregatedProviderItem? existing))
            {
                existing.TotalMinorUnits = checked(existing.TotalMinorUnits + item.Amount.MinorUnits);
            }
            else
            {
                providerByKey[key] = new AggregatedProviderItem(txCheck.Value, item.Amount.MinorUnits);
            }

            providerNet = checked(providerNet + SignedDelta(item.OperationType, item.Amount.MinorUnits));
        }

        ReconciliationRunId runId = ReconciliationRunId.New(timeProvider);
        List<Discrepancy> discrepancies = [];
        long totalAbsoluteVariance = 0;

        SortedSet<SettlementKey> allKeys = new(ledgerByKey.Keys.Concat(providerByKey.Keys), SettlementKeyComparer.Instance);
        foreach (SettlementKey key in allKeys)
        {
            bool hasLedger = ledgerByKey.TryGetValue(key, out AggregatedLedgerItem? ledgerEntry);
            bool hasProvider = providerByKey.TryGetValue(key, out AggregatedProviderItem? providerEntry);

            if (hasLedger && hasProvider)
            {
                if (ledgerEntry!.TotalMinorUnits == providerEntry!.TotalMinorUnits)
                {
                    continue;
                }

                Money expected = Money.FromMinorUnits(ledgerEntry.TotalMinorUnits, currency).Value;
                Money reported = Money.FromMinorUnits(providerEntry.TotalMinorUnits, currency).Value;
                Discrepancy d = Discrepancy.Create(
                    runId,
                    DiscrepancyType.AmountMismatch,
                    ledgerEntry.DisplayTransactionId,
                    ledgerEntry.PaymentIntentId,
                    key.OperationType,
                    expected,
                    reported,
                    $"Ledger {key.OperationType} amount ({expected.MinorUnits} {currency.Code}) differs from provider settlement ({reported.MinorUnits} {currency.Code}).",
                    timeProvider);
                discrepancies.Add(d);
                totalAbsoluteVariance = checked(totalAbsoluteVariance + Math.Abs(d.DifferenceMinorUnits));
            }
            else if (hasLedger)
            {
                Money expected = Money.FromMinorUnits(ledgerEntry!.TotalMinorUnits, currency).Value;
                Money reported = Money.Zero(currency);
                Discrepancy d = Discrepancy.Create(
                    runId,
                    DiscrepancyType.MissingInProvider,
                    ledgerEntry.DisplayTransactionId,
                    ledgerEntry.PaymentIntentId,
                    key.OperationType,
                    expected,
                    reported,
                    $"Ledger {key.OperationType} ({expected.MinorUnits} {currency.Code}) missing from {normalizedProvider} settlement report.",
                    timeProvider);
                discrepancies.Add(d);
                totalAbsoluteVariance = checked(totalAbsoluteVariance + Math.Abs(d.DifferenceMinorUnits));
            }
            else
            {
                Money expected = Money.Zero(currency);
                Money reported = Money.FromMinorUnits(providerEntry!.TotalMinorUnits, currency).Value;
                Discrepancy d = Discrepancy.Create(
                    runId,
                    DiscrepancyType.MissingInLedger,
                    providerEntry.DisplayTransactionId,
                    paymentIntentId: null,
                    key.OperationType,
                    expected,
                    reported,
                    $"Provider {key.OperationType} ({reported.MinorUnits} {currency.Code}) missing from Payments ledger.",
                    timeProvider);
                discrepancies.Add(d);
                totalAbsoluteVariance = checked(totalAbsoluteVariance + Math.Abs(d.DifferenceMinorUnits));
            }
        }

        ReconciliationStatus status = discrepancies.Count == 0
            ? ReconciliationStatus.Matched
            : ReconciliationStatus.DiscrepanciesFound;

        ReconciliationRun run = new(
            runId,
            reportDate,
            normalizedProvider,
            currency,
            status,
            ledgerItems.Count,
            providerItems.Count,
            ledgerNet,
            providerNet,
            timeProvider.GetUtcNow(),
            discrepancies);

        if (discrepancies.Count > 0)
        {
            run.RaiseDomainEvent(new ReconciliationDiscrepancyFoundDomainEvent(
                run.Id,
                run.ReportDate,
                run.ProviderName,
                run.Currency,
                discrepancies.Count,
                run.LedgerNetMinorUnits,
                run.ProviderNetMinorUnits,
                totalAbsoluteVariance,
                timeProvider));
        }

        return Result.Success(run);
    }

    private static Result<string> ValidateTransactionId(string? transactionId)
    {
        string normalized = transactionId?.Trim() ?? string.Empty;
        return normalized.Length == 0 || normalized.Length > Discrepancy.MaxProviderTransactionIdLength
            ? ReconciliationErrors.InvalidTransactionId
            : Result.Success(normalized);
    }

    private static long SignedDelta(SettlementOperationType operationType, long amountMinorUnits) =>
        operationType == SettlementOperationType.Capture ? amountMinorUnits : -amountMinorUnits;

    private readonly record struct SettlementKey(string NormalizedTransactionId, SettlementOperationType OperationType);

    private sealed class SettlementKeyComparer : IComparer<SettlementKey>
    {
        public static readonly SettlementKeyComparer Instance = new();

        public int Compare(SettlementKey x, SettlementKey y)
        {
            int cmp = string.CompareOrdinal(x.NormalizedTransactionId, y.NormalizedTransactionId);
            return cmp != 0 ? cmp : x.OperationType.CompareTo(y.OperationType);
        }
    }

    private sealed class AggregatedLedgerItem(string displayTransactionId, Guid paymentIntentId, long totalMinorUnits)
    {
        public string DisplayTransactionId { get; } = displayTransactionId;

        public Guid PaymentIntentId { get; } = paymentIntentId;

        public long TotalMinorUnits { get; set; } = totalMinorUnits;
    }

    private sealed class AggregatedProviderItem(string displayTransactionId, long totalMinorUnits)
    {
        public string DisplayTransactionId { get; } = displayTransactionId;

        public long TotalMinorUnits { get; set; } = totalMinorUnits;
    }
}
