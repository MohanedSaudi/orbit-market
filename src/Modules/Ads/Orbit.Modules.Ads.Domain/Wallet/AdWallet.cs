using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Wallet.Events;

namespace Orbit.Modules.Ads.Domain.Wallet;

internal sealed class AdWallet : AggregateRoot<AdWalletId>
{
    private readonly List<WalletEntry> _entries = [];

    private AdWallet(
        AdWalletId id,
        Guid storeId,
        Money balance,
        Money lowBalanceThreshold,
        DateTimeOffset now)
        : base(id)
    {
        StoreId = storeId;
        Balance = balance;
        LowBalanceThreshold = lowBalanceThreshold;
        CreatedAt = now;
        UpdatedAt = now;
    }

    private AdWallet()
    {
        Balance = null!;
        LowBalanceThreshold = null!;
    }

    public Guid StoreId { get; private init; }

    public Money Balance { get; private set; }

    public Money LowBalanceThreshold { get; private set; }

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<WalletEntry> Entries => _entries.AsReadOnly();

    public static Result<AdWallet> Create(
        Guid storeId,
        Currency currency,
        Money? lowBalanceThreshold,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (storeId == Guid.Empty)
        {
            return WalletErrors.InvalidStoreId;
        }

        Money threshold = lowBalanceThreshold ?? Money.Zero(currency);
        if (threshold.Currency != currency)
        {
            return WalletErrors.CurrencyMismatch;
        }

        return Result.Success(new AdWallet(
            AdWalletId.New(timeProvider),
            storeId,
            Money.Zero(currency),
            threshold,
            timeProvider.GetUtcNow()));
    }

    public Result<WalletEntry> TopUp(
        Money amount,
        string reference,
        WalletEntryKind kind,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result validation = ValidateMutation(amount, reference);
        if (validation.IsFailure)
        {
            return validation.Error;
        }

        Result<Money> nextBalance = Balance.Add(amount);
        if (nextBalance.IsFailure)
        {
            return nextBalance.Error;
        }

        string trimmedRef = reference.Trim();
        Balance = nextBalance.Value;
        UpdatedAt = timeProvider.GetUtcNow();

        WalletEntry entry = WalletEntry.Create(
            Id,
            WalletEntryDirection.Credit,
            kind,
            amount,
            Balance,
            trimmedRef,
            timeProvider);
        _entries.Add(entry);

        RaiseDomainEvent(new AdWalletToppedUpDomainEvent(Id, StoreId, amount, Balance, trimmedRef, timeProvider));

        return Result.Success(entry);
    }

    public Result<WalletEntry> Refund(
        Money amount,
        string reference,
        WalletEntryKind kind,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result validation = ValidateMutation(amount, reference);
        if (validation.IsFailure)
        {
            return validation.Error;
        }

        Result<Money> nextBalance = Balance.Add(amount);
        if (nextBalance.IsFailure)
        {
            return nextBalance.Error;
        }

        string trimmedRef = reference.Trim();
        Balance = nextBalance.Value;
        UpdatedAt = timeProvider.GetUtcNow();

        WalletEntry entry = WalletEntry.Create(
            Id,
            WalletEntryDirection.Credit,
            kind,
            amount,
            Balance,
            trimmedRef,
            timeProvider);
        _entries.Add(entry);

        return Result.Success(entry);
    }

    public Result<WalletEntry> Debit(
        Money amount,
        string reference,
        WalletEntryKind kind,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result validation = ValidateMutation(amount, reference);
        if (validation.IsFailure)
        {
            return validation.Error;
        }

        if (Balance.MinorUnits < amount.MinorUnits)
        {
            return WalletErrors.InsufficientBalance;
        }

        Result<Money> nextBalance = Balance.Subtract(amount);
        if (nextBalance.IsFailure)
        {
            return nextBalance.Error;
        }

        string trimmedRef = reference.Trim();
        Balance = nextBalance.Value;
        UpdatedAt = timeProvider.GetUtcNow();

        WalletEntry entry = WalletEntry.Create(
            Id,
            WalletEntryDirection.Debit,
            kind,
            amount,
            Balance,
            trimmedRef,
            timeProvider);
        _entries.Add(entry);

        if (LowBalanceThreshold.MinorUnits > 0 && Balance.MinorUnits <= LowBalanceThreshold.MinorUnits)
        {
            RaiseDomainEvent(new AdWalletLowDomainEvent(Id, StoreId, Balance, LowBalanceThreshold, timeProvider));
        }

        return Result.Success(entry);
    }

    public Result UpdateLowBalanceThreshold(Money threshold, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(threshold);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (threshold.Currency != Balance.Currency)
        {
            return WalletErrors.CurrencyMismatch;
        }

        LowBalanceThreshold = threshold;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    private Result ValidateMutation(Money amount, string reference)
    {
        if (amount.Currency != Balance.Currency)
        {
            return WalletErrors.CurrencyMismatch;
        }

        if (amount.MinorUnits <= 0)
        {
            return WalletErrors.NonPositiveAmount;
        }

        if (string.IsNullOrWhiteSpace(reference) || reference.Trim().Length > WalletEntry.MaxReferenceLength)
        {
            return WalletErrors.InvalidReference;
        }

        return Result.Success();
    }
}
