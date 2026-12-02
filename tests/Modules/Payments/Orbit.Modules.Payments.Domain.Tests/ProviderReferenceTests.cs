using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Domain.Tests;

public sealed class ProviderReferenceTests
{
    [Fact]
    public void Create_WithValidValues_TrimsAndConstructsReference()
    {
        Result<ProviderReference> result = ProviderReference.Create("  Paymob ", "  tx-98765  ");

        Assert.True(result.IsSuccess);
        Assert.Equal("Paymob", result.Value.ProviderName);
        Assert.Equal("tx-98765", result.Value.TransactionId);
    }

    [Theory]
    [InlineData("", "tx-1")]
    [InlineData("   ", "tx-1")]
    [InlineData("Paymob", "")]
    [InlineData("Paymob", "   ")]
    public void Create_WithBlankFields_ReturnsInvalidProviderReference(string provider, string txId)
    {
        Result<ProviderReference> result = ProviderReference.Create(provider, txId);

        Assert.True(result.IsFailure);
        Assert.Equal(PaymentErrors.InvalidProviderReference, result.Error);
    }
}
