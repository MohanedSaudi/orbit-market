using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Ledger;

namespace Orbit.Modules.Payments.Domain.Tests;

public sealed class LedgerAccountAggregateTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_PlatformAccount_NormalizesCodeAndSetsMetadataOnly()
    {
        FakeTimeProvider clock = new(BaseUtc);

        Result<LedgerAccount> result = LedgerAccount.Create(
            "  liability:escrow:egp  ",
            "  Escrow Liability (EGP)  ",
            AccountType.Liability,
            Currency.Egp,
            ownerId: null,
            clock);

        Assert.True(result.IsSuccess);
        LedgerAccount account = result.Value;
        Assert.Equal("LIABILITY:ESCROW:EGP", account.Code);
        Assert.Equal("Escrow Liability (EGP)", account.Name);
        Assert.Equal(AccountType.Liability, account.AccountType);
        Assert.Equal(Currency.Egp, account.Currency);
        Assert.Null(account.OwnerId);
        Assert.Equal(BaseUtc, account.CreatedAt);
    }

    [Fact]
    public void Create_VendorOwnedAccount_StoresOwnerId()
    {
        FakeTimeProvider clock = new(BaseUtc);
        Guid vendorId = Guid.CreateVersion7();

        Result<LedgerAccount> result = LedgerAccount.Create(
            $"LIABILITY:VENDOR:{vendorId:N}:EGP",
            "Vendor Payable",
            AccountType.Liability,
            Currency.Egp,
            ownerId: vendorId,
            clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(vendorId, result.Value.OwnerId);
    }

    [Fact]
    public void Create_WithInvalidCodeOrNameOrEmptyOwnerId_ReturnsValidationError()
    {
        FakeTimeProvider clock = new(BaseUtc);

        Assert.Equal(
            LedgerErrors.InvalidAccountCode,
            LedgerAccount.Create(" ", "Cash", AccountType.Asset, Currency.Egp, null, clock).Error);

        Assert.Equal(
            LedgerErrors.InvalidAccountName,
            LedgerAccount.Create("ASSET:CASH:EGP", " ", AccountType.Asset, Currency.Egp, null, clock).Error);

        Assert.Equal(
            LedgerErrors.InvalidOwnerId,
            LedgerAccount.Create("LIABILITY:VENDOR:EGP", "Vendor", AccountType.Liability, Currency.Egp, Guid.Empty, clock).Error);
    }
}
