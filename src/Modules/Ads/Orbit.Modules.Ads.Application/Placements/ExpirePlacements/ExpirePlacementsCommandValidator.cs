using FluentValidation;

namespace Orbit.Modules.Ads.Application.Placements.ExpirePlacements;

internal sealed class ExpirePlacementsCommandValidator : AbstractValidator<ExpirePlacementsCommand>
{
    public const int MaxBatchSize = 500;

    public ExpirePlacementsCommandValidator()
    {
        RuleFor(x => x.BatchSize).InclusiveBetween(1, MaxBatchSize);
    }
}
