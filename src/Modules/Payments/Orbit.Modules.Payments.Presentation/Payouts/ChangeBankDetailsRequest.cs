namespace Orbit.Modules.Payments.Presentation.Payouts;

internal sealed record ChangeBankDetailsRequest(
    string AccountHolderName,
    string BankName,
    string Iban,
    string? SwiftBic,
    string CurrencyCode);
