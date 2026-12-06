using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Reconciliation;

internal sealed record DiscrepancyId : StronglyTypedId
{
    private DiscrepancyId(Guid value)
        : base(value)
    {
    }

    public static DiscrepancyId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static DiscrepancyId From(Guid value) => new(value);
}

internal enum DiscrepancyType
{
    MissingInLedger = 0,
    MissingInProvider = 1,
    AmountMismatch = 2,
}

internal enum SettlementOperationType
{
    Capture = 0,
    Refund = 1,
}

internal sealed class Discrepancy : Entity<DiscrepancyId>
{
    public const int MaxProviderTransactionIdLength = 128;
    public const int MaxDescriptionLength = 500;

    private Discrepancy(
        DiscrepancyId id,
        ReconciliationRunId reconciliationRunId,
        DiscrepancyType type,
        string providerTransactionId,
        Guid? paymentIntentId,
        SettlementOperationType operationType,
        Money expectedLedgerAmount,
        Money providerReportedAmount,
        string description)
        : base(id)
    {
        ReconciliationRunId = reconciliationRunId;
        Type = type;
        ProviderTransactionId = providerTransactionId;
        PaymentIntentId = paymentIntentId;
        OperationType = operationType;
        ExpectedLedgerAmount = expectedLedgerAmount;
        ProviderReportedAmount = providerReportedAmount;
        DifferenceMinorUnits = checked(providerReportedAmount.MinorUnits - expectedLedgerAmount.MinorUnits);
        Description = description;
    }

    private Discrepancy()
    {
        ProviderTransactionId = string.Empty;
        ExpectedLedgerAmount = Money.Zero(Currency.Egp);
        ProviderReportedAmount = Money.Zero(Currency.Egp);
        Description = string.Empty;
    }

    public ReconciliationRunId ReconciliationRunId { get; private set; } = default!;

    public DiscrepancyType Type { get; private set; }

    public string ProviderTransactionId { get; private set; }

    public Guid? PaymentIntentId { get; private set; }

    public SettlementOperationType OperationType { get; private set; }

    public Money ExpectedLedgerAmount { get; private set; }

    public Money ProviderReportedAmount { get; private set; }

    public long DifferenceMinorUnits { get; private set; }

    public string Description { get; private set; }

    internal static Discrepancy Create(
        ReconciliationRunId reconciliationRunId,
        DiscrepancyType type,
        string providerTransactionId,
        Guid? paymentIntentId,
        SettlementOperationType operationType,
        Money expectedLedgerAmount,
        Money providerReportedAmount,
        string description,
        TimeProvider timeProvider) =>
        new(
            DiscrepancyId.New(timeProvider),
            reconciliationRunId,
            type,
            providerTransactionId,
            paymentIntentId,
            operationType,
            expectedLedgerAmount,
            providerReportedAmount,
            description);
}
