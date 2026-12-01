using FluentValidation;

namespace Orbit.Modules.Inventory.Application.Reservations.ExpireReservations;

internal sealed class ExpireReservationsCommandValidator : AbstractValidator<ExpireReservationsCommand>
{
    public const int MaxBatchSize = 1000;

    public ExpireReservationsCommandValidator()
    {
        RuleFor(x => x.BatchSize).InclusiveBetween(1, MaxBatchSize);
    }
}
