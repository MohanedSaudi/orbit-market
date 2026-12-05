using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Domain.Shipments;

internal sealed record TrackingNumber
{
    public const int MinCarrierCodeLength = 2;
    public const int MaxCarrierCodeLength = 32;
    public const int MinValueLength = 4;
    public const int MaxValueLength = 64;

    private TrackingNumber(string carrierCode, string value)
    {
        CarrierCode = carrierCode;
        Value = value;
    }

    private TrackingNumber()
    {
        CarrierCode = string.Empty;
        Value = string.Empty;
    }

    public string CarrierCode { get; }

    public string Value { get; }

    public static Result<TrackingNumber> Create(string? carrierCode, string? value)
    {
        string normalizedCarrier = string.IsNullOrWhiteSpace(carrierCode)
            ? string.Empty
            : carrierCode.Trim().ToUpperInvariant();
        string normalizedValue = string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim();

        if (normalizedCarrier.Length < MinCarrierCodeLength
            || normalizedCarrier.Length > MaxCarrierCodeLength
            || !IsAllowedToken(normalizedCarrier)
            || normalizedValue.Length < MinValueLength
            || normalizedValue.Length > MaxValueLength
            || !IsAllowedToken(normalizedValue))
        {
            return ShipmentErrors.InvalidTrackingNumber;
        }

        return Result.Success(new TrackingNumber(normalizedCarrier, normalizedValue));
    }

    private static bool IsAllowedToken(string input)
    {
        foreach (char c in input)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')
            {
                return false;
            }
        }

        return true;
    }
}
