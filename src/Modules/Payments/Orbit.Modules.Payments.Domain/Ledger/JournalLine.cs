using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Ledger;

internal sealed class JournalLine : Entity<JournalLineId>
{
    public const int MaxMemoLength = 256;

    private JournalLine(
        JournalLineId id,
        JournalEntryId journalEntryId,
        LedgerAccountId ledgerAccountId,
        long debitMinorUnits,
        long creditMinorUnits,
        Currency currency,
        string? memo)
        : base(id)
    {
        JournalEntryId = journalEntryId;
        LedgerAccountId = ledgerAccountId;
        DebitMinorUnits = debitMinorUnits;
        CreditMinorUnits = creditMinorUnits;
        Currency = currency;
        Memo = memo;
    }

    private JournalLine()
    {
        JournalEntryId = null!;
        LedgerAccountId = null!;
        Currency = Currency.Egp;
    }

    public JournalEntryId JournalEntryId { get; private set; }

    public LedgerAccountId LedgerAccountId { get; private set; }

    public long DebitMinorUnits { get; private set; }

    public long CreditMinorUnits { get; private set; }

    public Currency Currency { get; private set; }

    public string? Memo { get; private set; }

    public Money Debit => Money.FromMinorUnits(DebitMinorUnits, Currency).Value;

    public Money Credit => Money.FromMinorUnits(CreditMinorUnits, Currency).Value;

    internal static JournalLine Create(
        JournalLineId id,
        JournalEntryId journalEntryId,
        LedgerAccountId ledgerAccountId,
        JournalLineSide side,
        Money amount,
        string? memo)
    {
        long debit = side == JournalLineSide.Debit ? amount.MinorUnits : 0;
        long credit = side == JournalLineSide.Credit ? amount.MinorUnits : 0;
        return new JournalLine(id, journalEntryId, ledgerAccountId, debit, credit, amount.Currency, memo);
    }
}
