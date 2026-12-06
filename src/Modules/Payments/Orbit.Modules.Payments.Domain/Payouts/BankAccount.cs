using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Payouts.Events;

namespace Orbit.Modules.Payments.Domain.Payouts;

/// <summary>
/// Vendor payout bank account aggregate. Any change to bank details activates a configurable
/// cooling-off period (default 72 hours) during which payouts to this vendor are blocked (US-IAM-05).
/// </summary>
internal sealed class BankAccount : AggregateRoot<BankAccountId>
{
    public const int MaxAccountHolderNameLength = 200;
    public const int MaxBankNameLength = 150;
    public const int MinIbanLength = 15;
    public const int MaxIbanLength = 34;
    public const int MaxSwiftBicLength = 11;

    private BankAccount(
        BankAccountId id,
        Guid vendorId,
        string accountHolderName,
        string bankName,
        string iban,
        string? swiftBic,
        Currency currency,
        Guid lastChangedByUserId,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset coolingOffUntil)
        : base(id)
    {
        VendorId = vendorId;
        AccountHolderName = accountHolderName;
        BankName = bankName;
        Iban = iban;
        SwiftBic = swiftBic;
        Currency = currency;
        LastChangedByUserId = lastChangedByUserId;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
        CoolingOffUntil = coolingOffUntil;
    }

    private BankAccount()
    {
        AccountHolderName = string.Empty;
        BankName = string.Empty;
        Iban = string.Empty;
        Currency = Currency.Egp;
    }

    public Guid VendorId { get; private set; }

    public string AccountHolderName { get; private set; }

    public string BankName { get; private set; }

    public string Iban { get; private set; }

    public string? SwiftBic { get; private set; }

    public Currency Currency { get; private set; }

    public Guid LastChangedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset CoolingOffUntil { get; private set; }

    public static Result<BankAccount> Register(
        Guid vendorId,
        string accountHolderName,
        string bankName,
        string iban,
        string? swiftBic,
        Currency currency,
        Guid changedByUserId,
        TimeSpan coolingOffPeriod,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (vendorId == Guid.Empty)
        {
            return PayoutErrors.InvalidVendorId;
        }

        Result<NormalizedBankDetails> validated = ValidateAndNormalize(
            accountHolderName,
            bankName,
            iban,
            swiftBic,
            changedByUserId,
            coolingOffPeriod);
        if (validated.IsFailure)
        {
            return validated.Error;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset coolingOffUntil = now.Add(coolingOffPeriod);
        NormalizedBankDetails details = validated.Value;

        BankAccount account = new(
            BankAccountId.New(timeProvider),
            vendorId,
            details.AccountHolderName,
            details.BankName,
            details.Iban,
            details.SwiftBic,
            currency,
            changedByUserId,
            now,
            now,
            coolingOffUntil);

        account.RaiseDomainEvent(new BankDetailsChangedDomainEvent(
            account.Id,
            account.VendorId,
            changedByUserId,
            account.GetMaskedIban(),
            currency.Code,
            coolingOffUntil,
            timeProvider));

        return Result.Success(account);
    }

    public Result UpdateDetails(
        string accountHolderName,
        string bankName,
        string iban,
        string? swiftBic,
        Currency currency,
        Guid changedByUserId,
        TimeSpan coolingOffPeriod,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result<NormalizedBankDetails> validated = ValidateAndNormalize(
            accountHolderName,
            bankName,
            iban,
            swiftBic,
            changedByUserId,
            coolingOffPeriod);
        if (validated.IsFailure)
        {
            return validated.Error;
        }

        NormalizedBankDetails details = validated.Value;
        if (string.Equals(AccountHolderName, details.AccountHolderName, StringComparison.Ordinal)
            && string.Equals(BankName, details.BankName, StringComparison.Ordinal)
            && string.Equals(Iban, details.Iban, StringComparison.Ordinal)
            && string.Equals(SwiftBic, details.SwiftBic, StringComparison.Ordinal)
            && Currency == currency)
        {
            return Result.Success();
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        AccountHolderName = details.AccountHolderName;
        BankName = details.BankName;
        Iban = details.Iban;
        SwiftBic = details.SwiftBic;
        Currency = currency;
        LastChangedByUserId = changedByUserId;
        UpdatedAt = now;
        CoolingOffUntil = now.Add(coolingOffPeriod);

        RaiseDomainEvent(new BankDetailsChangedDomainEvent(
            Id,
            VendorId,
            changedByUserId,
            GetMaskedIban(),
            currency.Code,
            CoolingOffUntil,
            timeProvider));

        return Result.Success();
    }

    public bool IsInCoolingOff(DateTimeOffset asOfUtc) => asOfUtc.ToUniversalTime() < CoolingOffUntil;

    public bool IsPayoutEligible(DateTimeOffset asOfUtc) => !IsInCoolingOff(asOfUtc);

    public string GetMaskedIban() =>
        Iban.Length >= 8 ? $"{Iban[..4]}****{Iban[^4..]}" : "****";

    internal static bool IsValidIban(string normalizedIban)
    {
        if (normalizedIban.Length < MinIbanLength || normalizedIban.Length > MaxIbanLength)
        {
            return false;
        }

        if (!char.IsAsciiLetterUpper(normalizedIban[0])
            || !char.IsAsciiLetterUpper(normalizedIban[1])
            || !char.IsAsciiDigit(normalizedIban[2])
            || !char.IsAsciiDigit(normalizedIban[3]))
        {
            return false;
        }

        int remainder = 0;
        for (int i = 0; i < normalizedIban.Length; i++)
        {
            char ch = normalizedIban[(i + 4) % normalizedIban.Length];
            if (char.IsAsciiDigit(ch))
            {
                remainder = ((remainder * 10) + (ch - '0')) % 97;
            }
            else if (char.IsAsciiLetterUpper(ch))
            {
                int value = ch - 'A' + 10;
                remainder = ((remainder * 10) + (value / 10)) % 97;
                remainder = ((remainder * 10) + (value % 10)) % 97;
            }
            else
            {
                return false;
            }
        }

        return remainder == 1;
    }

    private static Result<NormalizedBankDetails> ValidateAndNormalize(
        string accountHolderName,
        string bankName,
        string iban,
        string? swiftBic,
        Guid changedByUserId,
        TimeSpan coolingOffPeriod)
    {
        if (changedByUserId == Guid.Empty)
        {
            return PayoutErrors.InvalidChangedByUserId;
        }

        if (coolingOffPeriod < TimeSpan.Zero)
        {
            return PayoutErrors.InvalidCoolingOffPeriod;
        }

        string normalizedHolder = accountHolderName?.Trim() ?? string.Empty;
        if (normalizedHolder.Length == 0 || normalizedHolder.Length > MaxAccountHolderNameLength)
        {
            return PayoutErrors.InvalidAccountHolderName;
        }

        string normalizedBank = bankName?.Trim() ?? string.Empty;
        if (normalizedBank.Length == 0 || normalizedBank.Length > MaxBankNameLength)
        {
            return PayoutErrors.InvalidBankName;
        }

        string normalizedIban = NormalizeIban(iban);
        if (!IsValidIban(normalizedIban))
        {
            return PayoutErrors.InvalidIban;
        }

        string? normalizedSwift = null;
        if (!string.IsNullOrWhiteSpace(swiftBic))
        {
            normalizedSwift = swiftBic.Trim().ToUpperInvariant();
            if (!IsValidSwiftBic(normalizedSwift))
            {
                return PayoutErrors.InvalidSwiftBic;
            }
        }

        return Result.Success(new NormalizedBankDetails(
            normalizedHolder,
            normalizedBank,
            normalizedIban,
            normalizedSwift));
    }

    private static string NormalizeIban(string? rawIban)
    {
        if (string.IsNullOrWhiteSpace(rawIban))
        {
            return string.Empty;
        }

        Span<char> buffer = stackalloc char[MaxIbanLength + 1];
        int len = 0;
        foreach (char ch in rawIban)
        {
            if (char.IsWhiteSpace(ch) || ch == '-')
            {
                continue;
            }

            if (len > MaxIbanLength)
            {
                return string.Empty;
            }

            buffer[len++] = char.ToUpperInvariant(ch);
        }

        return new string(buffer[..len]);
    }

    private static bool IsValidSwiftBic(string swiftBic)
    {
        if (swiftBic.Length is not (8 or 11))
        {
            return false;
        }

        for (int i = 0; i < swiftBic.Length; i++)
        {
            char ch = swiftBic[i];
            if (i < 6)
            {
                if (!char.IsAsciiLetterUpper(ch))
                {
                    return false;
                }
            }
            else if (!char.IsAsciiLetterUpper(ch) && !char.IsAsciiDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    private readonly record struct NormalizedBankDetails(
        string AccountHolderName,
        string BankName,
        string Iban,
        string? SwiftBic);
}
