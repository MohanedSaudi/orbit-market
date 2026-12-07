namespace Orbit.Modules.Payments.Application.Payouts;

internal sealed record VendorPayoutExportCandidate(
    Guid VendorId,
    long AvailableMinorUnits,
    string CurrencyCode,
    string? BankAccountCurrencyCode,
    string? AccountHolderName,
    string? BankName,
    string? Iban,
    string? SwiftBic,
    DateTimeOffset? CoolingOffUntil,
    bool IsPayoutHeld = false);

internal interface IPayoutReadRepository
{
    Task<IReadOnlyList<VendorPayoutExportCandidate>> GetManualPayoutExportCandidatesAsync(
        string currencyCode,
        DateTimeOffset asOfUtc,
        CancellationToken cancellationToken);
}
