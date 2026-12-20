using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Wallet;

internal sealed record AdWalletId : StronglyTypedId
{
    private AdWalletId(Guid value)
        : base(value)
    {
    }

    public static AdWalletId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static AdWalletId From(Guid value) => new(value);
}

internal sealed record WalletEntryId : StronglyTypedId
{
    private WalletEntryId(Guid value)
        : base(value)
    {
    }

    public static WalletEntryId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static WalletEntryId From(Guid value) => new(value);
}
