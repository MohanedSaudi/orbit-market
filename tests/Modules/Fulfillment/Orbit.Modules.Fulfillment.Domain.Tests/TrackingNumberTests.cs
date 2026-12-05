using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Domain.Shipments;

namespace Orbit.Modules.Fulfillment.Domain.Tests;

public sealed class TrackingNumberTests
{
    [Theory]
    [InlineData("bosta", " BST-123456 ", "BOSTA", "BST-123456")]
    [InlineData("Aramex_EG", "EG_99887766", "ARAMEX_EG", "EG_99887766")]
    public void Create_WithValidCarrierAndTrackingValue_NormalizesAndSucceeds(
        string carrierCode,
        string trackingValue,
        string expectedCarrier,
        string expectedValue)
    {
        Result<TrackingNumber> result = TrackingNumber.Create(carrierCode, trackingValue);

        Assert.True(result.IsSuccess);
        Assert.Equal(expectedCarrier, result.Value.CarrierCode);
        Assert.Equal(expectedValue, result.Value.Value);
    }

    [Theory]
    [InlineData(null, "BST-123456")]
    [InlineData("", "BST-123456")]
    [InlineData("A", "BST-123456")]
    [InlineData("BOSTA!", "BST-123456")]
    [InlineData("BOSTA", null)]
    [InlineData("BOSTA", "123")]
    [InlineData("BOSTA", "BST 123456")]
    public void Create_WithInvalidCarrierOrValue_FailsWithValidationError(
        string? carrierCode,
        string? trackingValue)
    {
        Result<TrackingNumber> result = TrackingNumber.Create(carrierCode, trackingValue);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal(ShipmentErrors.InvalidTrackingNumber.Code, result.Error.Code);
    }
}
