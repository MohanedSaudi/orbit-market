using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Wallet.Events;

internal sealed record AdWalletToppedUpDomainEvent : DomainEvent
{
    public AdWalletToppedUpDomainEvent(
        AdWalletId walletId,
        Guid storeId,
        Money amount,
        Money newBalance,
        string reference,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        WalletId = walletId;
        StoreId = storeId;
        Amount = amount;
        NewBalance = newBalance;
        Reference = reference;
    }

    public AdWalletId WalletId { get; }

    public Guid StoreId { get; }

    public Money Amount { get; }

    public Money NewBalance { get; }

    public string Reference { get; }
}
