using System.Diagnostics;
using System.Globalization;
using System.Text;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;

namespace Orbit.Modules.Payments.Application.Payouts.ExportVendorPayouts;

internal sealed record ExportVendorPayoutsQuery(
    string CurrencyCode,
    DateTimeOffset? AsOfUtc) : IQuery<ExportVendorPayoutsResponse>;

internal sealed record ExportVendorPayoutsResponse(
    string CsvContent,
    string FileName,
    string CurrencyCode,
    DateTimeOffset AsOfUtc,
    int EligibleCount,
    int BlockedCoolingOffCount,
    int MissingBankAccountCount,
    long TotalEligibleMinorUnits);

internal sealed class ExportVendorPayoutsQueryValidator : AbstractValidator<ExportVendorPayoutsQuery>
{
    public ExportVendorPayoutsQueryValidator()
    {
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
    }
}

internal sealed class ExportVendorPayoutsQueryHandler(
    IPayoutReadRepository payoutReadRepository,
    TimeProvider timeProvider,
    ILogger<ExportVendorPayoutsQueryHandler> logger)
    : IQueryHandler<ExportVendorPayoutsQuery, ExportVendorPayoutsResponse>
{
    public async Task<Result<ExportVendorPayoutsResponse>> HandleAsync(
        ExportVendorPayoutsQuery request,
        CancellationToken cancellationToken)
    {
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.payouts.export_csv");

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        Currency currency = currencyResult.Value;
        DateTimeOffset asOfUtc = (request.AsOfUtc ?? timeProvider.GetUtcNow()).ToUniversalTime();
        activity?.SetTag("orbit.payments.currency", currency.Code);
        activity?.SetTag("orbit.payments.as_of_utc", asOfUtc.ToString("O", CultureInfo.InvariantCulture));

        IReadOnlyList<VendorPayoutExportCandidate> candidates = await payoutReadRepository
            .GetManualPayoutExportCandidatesAsync(currency.Code, asOfUtc, cancellationToken)
            .ConfigureAwait(false);

        ExportVendorPayoutsResponse response = PayoutCsvFormatter.Build(candidates, currency, asOfUtc);

        PaymentsApplicationTelemetry.PayoutExports.Add(
            1,
            new KeyValuePair<string, object?>("currency", currency.Code));
        PaymentsApplicationTelemetry.ManualPayoutCsvExported(
            logger,
            currency.Code,
            asOfUtc,
            response.EligibleCount,
            response.BlockedCoolingOffCount,
            response.MissingBankAccountCount,
            response.TotalEligibleMinorUnits);

        return Result.Success(response);
    }
}

internal static class PayoutCsvFormatter
{
    private const string Header =
        "vendor_id,account_holder_name,bank_name,iban,swift_bic,currency,amount_minor_units,amount_major,as_of_utc";

    public static ExportVendorPayoutsResponse Build(
        IReadOnlyList<VendorPayoutExportCandidate> candidates,
        Currency currency,
        DateTimeOffset asOfUtc)
    {
        StringBuilder csv = new();
        csv.Append(Header).Append("\r\n");

        int eligibleCount = 0;
        int blockedCoolingOffCount = 0;
        int missingBankAccountCount = 0;
        long totalEligibleMinorUnits = 0;
        string asOfFormatted = asOfUtc.ToString("O", CultureInfo.InvariantCulture);

        foreach (VendorPayoutExportCandidate candidate in candidates)
        {
            if (candidate.AvailableMinorUnits <= 0)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(candidate.Iban)
                || string.IsNullOrWhiteSpace(candidate.AccountHolderName)
                || string.IsNullOrWhiteSpace(candidate.BankName)
                || !string.Equals(candidate.BankAccountCurrencyCode, currency.Code, StringComparison.OrdinalIgnoreCase)
                || !candidate.CoolingOffUntil.HasValue)
            {
                missingBankAccountCount++;
                continue;
            }

            if (candidate.IsPayoutHeld)
            {
                continue;
            }

            if (asOfUtc < candidate.CoolingOffUntil.Value.ToUniversalTime())
            {
                blockedCoolingOffCount++;
                continue;
            }

            Result<Money> moneyResult = Money.FromMinorUnits(candidate.AvailableMinorUnits, currency);
            if (moneyResult.IsFailure)
            {
                continue;
            }

            string amountMajor = moneyResult.Value.Amount.ToString(
                $"F{currency.DecimalPlaces}",
                CultureInfo.InvariantCulture);

            csv.Append(candidate.VendorId.ToString("D", CultureInfo.InvariantCulture)).Append(',')
                .Append(EscapeCsvField(candidate.AccountHolderName)).Append(',')
                .Append(EscapeCsvField(candidate.BankName)).Append(',')
                .Append(EscapeCsvField(candidate.Iban)).Append(',')
                .Append(EscapeCsvField(candidate.SwiftBic)).Append(',')
                .Append(currency.Code).Append(',')
                .Append(candidate.AvailableMinorUnits.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(amountMajor).Append(',')
                .Append(asOfFormatted)
                .Append("\r\n");

            eligibleCount++;
            totalEligibleMinorUnits += candidate.AvailableMinorUnits;
        }

        string fileName = $"vendor-payouts-{currency.Code.ToLowerInvariant()}-{asOfUtc:yyyyMMdd-HHmmss}Z.csv";
        return new ExportVendorPayoutsResponse(
            csv.ToString(),
            fileName,
            currency.Code,
            asOfUtc,
            eligibleCount,
            blockedCoolingOffCount,
            missingBankAccountCount,
            totalEligibleMinorUnits);
    }

    internal static string EscapeCsvField(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        string sanitized = NeutralizeFormulaInjection(value);
        bool mustQuote = sanitized.IndexOfAny([',', '"', '\r', '\n']) >= 0;
        if (!mustQuote)
        {
            return sanitized;
        }

        return $"\"{sanitized.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    private static string NeutralizeFormulaInjection(string value)
    {
        ReadOnlySpan<char> span = value.AsSpan();
        int firstNonSpace = 0;
        while (firstNonSpace < span.Length && span[firstNonSpace] == ' ')
        {
            firstNonSpace++;
        }

        char leading = span[0];
        char trimmedLeading = firstNonSpace < span.Length ? span[firstNonSpace] : leading;
        if (IsFormulaPrefix(leading) || IsFormulaPrefix(trimmedLeading))
        {
            return "'" + value;
        }

        return value;
    }

    private static bool IsFormulaPrefix(char ch) =>
        ch is '=' or '+' or '-' or '@' or '\t' or '\r';
}
