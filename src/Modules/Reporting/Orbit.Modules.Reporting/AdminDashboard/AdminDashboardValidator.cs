using FluentValidation;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Reporting.VendorDashboard;

namespace Orbit.Modules.Reporting.AdminDashboard;

internal sealed class AdminDashboardValidator : AbstractValidator<AdminDashboardRequest>
{
    public AdminDashboardValidator()
    {
        RuleFor(x => x.CurrencyCode)
            .Must(code => string.IsNullOrWhiteSpace(code) || Currency.FromCode(code).IsSuccess)
            .WithMessage("Currency code must be a supported ISO-4217 code.");

        RuleFor(x => x.ToDate)
            .Must((req, toDate) => !req.FromDate.HasValue || !toDate.HasValue || toDate.Value >= req.FromDate.Value)
            .WithMessage("ToDate must be on or after FromDate.")
            .Must((req, toDate) => !req.FromDate.HasValue || !toDate.HasValue || (toDate.Value.DayNumber - req.FromDate.Value.DayNumber) <= VendorDashboardValidator.MaxRangeDays)
            .WithMessage($"Date range cannot exceed {VendorDashboardValidator.MaxRangeDays} days.");
    }
}
