using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Wallet.Events;

internal sealed record AdWalletLowDomainEvent : DomainEvent
{
    public AdWalletLowDomainEvent(
        AdWalletId walletId,
        Guid storeId,
        Money balance,
        Money threshold,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        WalletId = walletId;
        StoreId = storeId;
        Balance = balance;
        Threshold = threshold;
    }

    public AdWalletId WalletId { get; }

    public Guid StoreId { get; }

    public Money Balance { get; }

    public Money Threshold { get; }
}
