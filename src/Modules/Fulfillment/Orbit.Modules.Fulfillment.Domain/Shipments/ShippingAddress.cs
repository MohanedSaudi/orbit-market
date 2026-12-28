using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Domain.Shipments;

internal sealed record ShippingAddress
{
    public const int MaxRecipientNameLength = 120;
    public const int MaxPhoneLength = 32;
    public const int MaxStreetLineLength = 200;
    public const int MaxCityLength = 100;
    public const int MaxGovernorateCodeLength = 16;
    public const int MaxPostalCodeLength = 20;

    private ShippingAddress(
        string recipientName,
        string phone,
        string line1,
        string? line2,
        string city,
        string governorateCode,
        string? postalCode,
        string countryCode)
    {
        RecipientName = recipientName;
        Phone = phone;
        Line1 = line1;
        Line2 = line2;
        City = city;
        GovernorateCode = governorateCode;
        PostalCode = postalCode;
        CountryCode = countryCode;
    }

    private ShippingAddress()
    {
        RecipientName = string.Empty;
        Phone = string.Empty;
        Line1 = string.Empty;
        City = string.Empty;
        GovernorateCode = string.Empty;
        CountryCode = "EG";
    }

    public string RecipientName { get; }

    public string Phone { get; }

    public string Line1 { get; }

    public string? Line2 { get; }

    public string City { get; }

    public string GovernorateCode { get; }

    public string? PostalCode { get; }

    public string CountryCode { get; }

    public static Result<ShippingAddress> Create(
        string recipientName,
        string phone,
        string line1,
        string? line2,
        string city,
        string governorateCode,
        string? postalCode = null,
        string countryCode = "EG")
    {
        if (string.IsNullOrWhiteSpace(recipientName) || recipientName.Trim().Length > MaxRecipientNameLength)
        {
            return ShipmentErrors.InvalidShippingAddress("Recipient name is required and must be at most 120 characters.");
        }

        if (string.IsNullOrWhiteSpace(phone) || phone.Trim().Length > MaxPhoneLength)
        {
            return ShipmentErrors.InvalidShippingAddress("Phone number is required and must be at most 32 characters.");
        }

        if (string.IsNullOrWhiteSpace(line1) || line1.Trim().Length > MaxStreetLineLength)
        {
            return ShipmentErrors.InvalidShippingAddress("Address line 1 is required and must be at most 200 characters.");
        }

        string? normalizedLine2 = string.IsNullOrWhiteSpace(line2) ? null : line2.Trim();
        if (normalizedLine2 is not null && normalizedLine2.Length > MaxStreetLineLength)
        {
            return ShipmentErrors.InvalidShippingAddress("Address line 2 must be at most 200 characters.");
        }

        if (string.IsNullOrWhiteSpace(city) || city.Trim().Length > MaxCityLength)
        {
            return ShipmentErrors.InvalidShippingAddress("City is required and must be at most 100 characters.");
        }

        if (string.IsNullOrWhiteSpace(governorateCode) || governorateCode.Trim().Length > MaxGovernorateCodeLength)
        {
            return ShipmentErrors.InvalidShippingAddress("Governorate code is required and must be at most 16 characters.");
        }

        string? normalizedPostal = string.IsNullOrWhiteSpace(postalCode) ? null : postalCode.Trim();
        if (normalizedPostal is not null && normalizedPostal.Length > MaxPostalCodeLength)
        {
            return ShipmentErrors.InvalidShippingAddress("Postal code must be at most 20 characters.");
        }

        string normalizedCountry = string.IsNullOrWhiteSpace(countryCode)
            ? string.Empty
            : countryCode.Trim().ToUpperInvariant();
        if (normalizedCountry.Length != 2)
        {
            return ShipmentErrors.InvalidShippingAddress("Country code must be a 2-letter ISO code.");
        }

        return Result.Success(new ShippingAddress(
            recipientName.Trim(),
            phone.Trim(),
            line1.Trim(),
            normalizedLine2,
            city.Trim(),
            governorateCode.Trim().ToUpperInvariant(),
            normalizedPostal,
            normalizedCountry));
    }

    public static ShippingAddress Anonymized(string countryCode = "EG")
    {
        string normalizedCountry = string.IsNullOrWhiteSpace(countryCode) || countryCode.Trim().Length != 2
            ? "EG"
            : countryCode.Trim().ToUpperInvariant();

        return new ShippingAddress("ANONYMIZED", "ANONYMIZED", "ANONYMIZED", null, "ANONYMIZED", "ANON", null, normalizedCountry);
    }
}
