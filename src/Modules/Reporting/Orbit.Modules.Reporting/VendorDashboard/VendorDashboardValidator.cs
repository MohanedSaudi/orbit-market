using FluentValidation;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reporting.VendorDashboard;

internal sealed class VendorDashboardValidator : AbstractValidator<VendorDashboardRequest>
{
    public const int MaxRangeDays = 366;

    public VendorDashboardValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();

        RuleFor(x => x.CurrencyCode)
            .NotEmpty()
            .Must(code => Currency.FromCode(code).IsSuccess)
            .WithMessage("Currency code must be a supported ISO-4217 code.");

        RuleFor(x => x.ToDate)
            .Must((req, toDate) => !req.FromDate.HasValue || !toDate.HasValue || toDate.Value >= req.FromDate.Value)
            .WithMessage("ToDate must be on or after FromDate.")
            .Must((req, toDate) => !req.FromDate.HasValue || !toDate.HasValue || (toDate.Value.DayNumber - req.FromDate.Value.DayNumber) <= MaxRangeDays)
            .WithMessage($"Date range cannot exceed {MaxRangeDays} days.");
    }
}
