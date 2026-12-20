using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Wallet;

internal enum WalletEntryDirection
{
    Credit = 1,
    Debit = 2,
}

internal enum WalletEntryKind
{
    TopUp = 1,
    SalesBalanceTransfer = 2,
    PlacementBookingFee = 3,
    ClickCharge = 4,
    PlacementRefund = 5,
}

internal sealed class WalletEntry : Entity<WalletEntryId>
{
    public const int MaxReferenceLength = 128;

    private WalletEntry(
        WalletEntryId id,
        AdWalletId walletId,
        WalletEntryDirection direction,
        WalletEntryKind kind,
        Money amount,
        Money balanceAfter,
        string reference,
        DateTimeOffset occurredAt)
        : base(id)
    {
        WalletId = walletId;
        Direction = direction;
        Kind = kind;
        Amount = amount;
        BalanceAfter = balanceAfter;
        Reference = reference;
        OccurredAt = occurredAt;
    }

    private WalletEntry()
    {
        WalletId = null!;
        Amount = null!;
        BalanceAfter = null!;
        Reference = string.Empty;
    }

    public AdWalletId WalletId { get; private init; }

    public WalletEntryDirection Direction { get; private init; }

    public WalletEntryKind Kind { get; private init; }

    public Money Amount { get; private init; }

    public Money BalanceAfter { get; private init; }

    public string Reference { get; private init; }

    public DateTimeOffset OccurredAt { get; private init; }

    internal static WalletEntry Create(
        AdWalletId walletId,
        WalletEntryDirection direction,
        WalletEntryKind kind,
        Money amount,
        Money balanceAfter,
        string reference,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        return new WalletEntry(
            WalletEntryId.New(timeProvider),
            walletId,
            direction,
            kind,
            amount,
            balanceAfter,
            reference,
            timeProvider.GetUtcNow());
    }
}
