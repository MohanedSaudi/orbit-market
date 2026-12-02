using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Ledger;

/// <summary>
/// Metadata-only ledger account. Balances are always derived from append-only <see cref="JournalLine"/> rows
/// so hot platform accounts (EscrowLiability, PlatformCash, CommissionRevenue) receive zero UPDATE locks.
/// </summary>
internal sealed class LedgerAccount : AggregateRoot<LedgerAccountId>
{
    public const int MaxCodeLength = 128;
    public const int MaxNameLength = 200;

    private LedgerAccount(
        LedgerAccountId id,
        string code,
        string name,
        AccountType accountType,
        Currency currency,
        Guid? ownerId,
        DateTimeOffset createdAt)
        : base(id)
    {
        Code = code;
        Name = name;
        AccountType = accountType;
        Currency = currency;
        OwnerId = ownerId;
        CreatedAt = createdAt;
    }

    private LedgerAccount()
    {
        Code = string.Empty;
        Name = string.Empty;
        Currency = Currency.Egp;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public AccountType AccountType { get; private set; }

    public Currency Currency { get; private set; }

    public Guid? OwnerId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static Result<LedgerAccount> Create(
        string code,
        string name,
        AccountType accountType,
        Currency currency,
        Guid? ownerId,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(timeProvider);

        string normalizedCode = code?.Trim().ToUpperInvariant() ?? string.Empty;
        if (normalizedCode.Length == 0 || normalizedCode.Length > MaxCodeLength)
        {
            return LedgerErrors.InvalidAccountCode;
        }

        string normalizedName = name?.Trim() ?? string.Empty;
        if (normalizedName.Length == 0 || normalizedName.Length > MaxNameLength)
        {
            return LedgerErrors.InvalidAccountName;
        }

        if (ownerId.HasValue && ownerId.Value == Guid.Empty)
        {
            return LedgerErrors.InvalidOwnerId;
        }

        LedgerAccount account = new(
            LedgerAccountId.New(timeProvider),
            normalizedCode,
            normalizedName,
            accountType,
            currency,
            ownerId,
            timeProvider.GetUtcNow());

        return Result.Success(account);
    }
}
