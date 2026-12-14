using FluentValidation;

namespace Orbit.Modules.Vendors.Application.Tiers.RecalculateTiers;

internal sealed class RecalculateTiersCommandValidator : AbstractValidator<RecalculateTiersCommand>
{
    public const int MaxBatchSize = 500;

    public RecalculateTiersCommandValidator()
    {
        RuleFor(x => x.BatchSize).InclusiveBetween(1, MaxBatchSize);
    }
}
