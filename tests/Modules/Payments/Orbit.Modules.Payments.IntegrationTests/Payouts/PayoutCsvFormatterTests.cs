using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Payouts;
using Orbit.Modules.Payments.Application.Payouts.ExportVendorPayouts;

namespace Orbit.Modules.Payments.IntegrationTests.Payouts;

public sealed class PayoutCsvFormatterTests
{
    private const string ValidEgyptIban = "EG380019000500000000263180002";
    private static readonly DateTimeOffset AsOf = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("=SUM(A1:A5)", "'=SUM(A1:A5)")]
    [InlineData("+cmd|' /C calc'!A0", "'+cmd|' /C calc'!A0")]
    [InlineData("-1+1", "'-1+1")]
    [InlineData("@HYPERLINK(\"http://evil\")", "\"'@HYPERLINK(\"\"http://evil\"\")\"")]
    [InlineData("  =1+1", "'  =1+1")]
    [InlineData("Cairo, \"Nile\" Co.", "\"Cairo, \"\"Nile\"\" Co.\"")]
    [InlineData("Normal Bank", "Normal Bank")]
    public void EscapeCsvField_NeutralizesFormulaInjectionAndQuotesRfc4180(string raw, string expected)
    {
        Assert.Equal(expected, PayoutCsvFormatter.EscapeCsvField(raw));
    }

    [Fact]
    public void Build_FormatsMinorAndMajorUnitsAcrossCurrencyExponentsAndExcludesBlockedVendors()
    {
        Guid eligibleVendor = Guid.CreateVersion7();
        Guid coolingOffVendor = Guid.CreateVersion7();
        Guid missingBankVendor = Guid.CreateVersion7();
        Guid mismatchedCurrencyVendor = Guid.CreateVersion7();

        VendorPayoutExportCandidate[] candidates =
        [
            new(eligibleVendor, 123_450, "KWD", "KWD", "=Evil Holder", "Kuwait, Bank", ValidEgyptIban, "NBOKKWKW", AsOf),
            new(coolingOffVendor, 50_000, "KWD", "KWD", "Blocked Vendor", "CIB", ValidEgyptIban, null, AsOf.AddSeconds(1)),
            new(missingBankVendor, 25_000, "KWD", null, null, null, null, null, null),
            new(mismatchedCurrencyVendor, 10_000, "KWD", "EGP", "Wrong Currency", "CIB", ValidEgyptIban, null, AsOf.AddHours(-10)),
        ];

        ExportVendorPayoutsResponse export = PayoutCsvFormatter.Build(candidates, Currency.Kwd, AsOf);

        Assert.Equal(1, export.EligibleCount);
        Assert.Equal(1, export.BlockedCoolingOffCount);
        Assert.Equal(2, export.MissingBankAccountCount);
        Assert.Equal(123_450, export.TotalEligibleMinorUnits);

        string[] lines = export.CsvContent.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("vendor_id,account_holder_name,bank_name,iban,swift_bic,currency,amount_minor_units,amount_major,as_of_utc", lines[0], StringComparison.Ordinal);
        Assert.Contains("'=Evil Holder,\"Kuwait, Bank\"", lines[1], StringComparison.Ordinal);
        Assert.Contains(",KWD,123450,123.450,", lines[1], StringComparison.Ordinal);
        Assert.DoesNotContain(coolingOffVendor.ToString("D"), export.CsvContent, StringComparison.Ordinal);
        Assert.DoesNotContain(missingBankVendor.ToString("D"), export.CsvContent, StringComparison.Ordinal);
    }
}
