namespace Orbit.Modules.Reporting.FinanceTrialBalance;

internal sealed record FinanceTrialBalanceLine(
    Guid LedgerAccountId,
    string AccountCode,
    string AccountName,
    string AccountType,
    long TotalDebitsMinorUnits,
    long TotalCreditsMinorUnits);

internal sealed record FinanceTrialBalanceResponse(
    DateTimeOffset AsOfUtc,
    string CurrencyCode,
    long TotalDebitsMinorUnits,
    long TotalCreditsMinorUnits,
    bool IsBalanced,
    IReadOnlyList<FinanceTrialBalanceLine> Lines);
