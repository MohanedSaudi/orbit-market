using System.Collections.Frozen;

namespace Orbit.BuildingBlocks.Domain;

public sealed record Currency
{
    public static readonly Currency Egp = new("EGP", 2);
    public static readonly Currency Sar = new("SAR", 2);
    public static readonly Currency Aed = new("AED", 2);
    public static readonly Currency Kwd = new("KWD", 3);
    public static readonly Currency Bhd = new("BHD", 3);
    public static readonly Currency Omr = new("OMR", 3);
    public static readonly Currency Usd = new("USD", 2);
    public static readonly Currency Eur = new("EUR", 2);

    private static readonly FrozenDictionary<string, Currency> SupportedByCode =
        new Dictionary<string, Currency>(StringComparer.Ordinal)
        {
            [Egp.Code] = Egp,
            [Sar.Code] = Sar,
            [Aed.Code] = Aed,
            [Kwd.Code] = Kwd,
            [Bhd.Code] = Bhd,
            [Omr.Code] = Omr,
            [Usd.Code] = Usd,
            [Eur.Code] = Eur
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private Currency(string code, int decimalPlaces)
    {
        Code = code;
        DecimalPlaces = decimalPlaces;
        MinorUnitFactor = (long)Math.Pow(10, decimalPlaces);
    }

    public string Code { get; }

    public int DecimalPlaces { get; }

    public long MinorUnitFactor { get; }

    public static Result<Currency> FromCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Error.Validation("Currency.Empty", "Currency code is required.");
        }

        string normalized = code.Trim().ToUpperInvariant();
        return SupportedByCode.TryGetValue(normalized, out Currency? currency)
            ? Result.Success(currency)
            : Error.Validation("Currency.Unsupported", $"Currency '{normalized}' is not supported.");
    }

    public override string ToString() => Code;
}
