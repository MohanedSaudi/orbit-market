using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Ledger;

internal enum JournalLineSide
{
    Debit = 0,
    Credit = 1,
}

internal sealed record JournalLineInput(
    LedgerAccountId LedgerAccountId,
    JournalLineSide Side,
    Money Amount,
    string? Memo = null)
{
    public static JournalLineInput Debit(LedgerAccountId ledgerAccountId, Money amount, string? memo = null)
    {
        ArgumentNullException.ThrowIfNull(ledgerAccountId);
        ArgumentNullException.ThrowIfNull(amount);
        return new JournalLineInput(ledgerAccountId, JournalLineSide.Debit, amount, memo);
    }

    public static JournalLineInput Credit(LedgerAccountId ledgerAccountId, Money amount, string? memo = null)
    {
        ArgumentNullException.ThrowIfNull(ledgerAccountId);
        ArgumentNullException.ThrowIfNull(amount);
        return new JournalLineInput(ledgerAccountId, JournalLineSide.Credit, amount, memo);
    }
}
