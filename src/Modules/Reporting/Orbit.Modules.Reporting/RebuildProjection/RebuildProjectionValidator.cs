using FluentValidation;

namespace Orbit.Modules.Reporting.RebuildProjection;

internal sealed class RebuildProjectionValidator : AbstractValidator<RebuildProjectionRequest>
{
    public RebuildProjectionValidator()
    {
        RuleFor(x => x.ProjectionName)
            .NotEmpty()
            .Must(ReportingProjectionTargets.IsValid)
            .WithMessage(
                $"ProjectionName must be one of: {string.Join(", ", ReportingProjectionTargets.AllowedTargets)}.");
    }
}
