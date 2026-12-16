using FluentValidation;

namespace Orbit.Modules.Reporting.ExportReport;

internal sealed class ExportReportValidator : AbstractValidator<ExportReportRequest>
{
    private static readonly string[] AllowedDatasets =
        ["vendor_sales", "admin_gmv", "finance_trial_balance", "promo_redemptions", "review_summary"];

    private static readonly string[] AllowedFormats = ["csv", "xlsx", "pdf"];

    public ExportReportValidator()
    {
        RuleFor(x => x.Dataset)
            .NotEmpty()
            .Must(d => AllowedDatasets.Contains(d.Trim().ToLowerInvariant(), StringComparer.Ordinal))
            .WithMessage("Unsupported reporting export dataset.");

        RuleFor(x => x.Format)
            .NotEmpty()
            .Must(f => AllowedFormats.Contains(f.Trim().ToLowerInvariant(), StringComparer.Ordinal))
            .WithMessage("Export format must be csv, xlsx, or pdf.");

        RuleFor(x => x.ToDate)
            .GreaterThanOrEqualTo(x => x.FromDate)
            .WithMessage("ToDate must be on or after FromDate.");

        RuleFor(x => x.CurrencyCode)
            .NotEmpty()
            .Length(3);
    }
}
