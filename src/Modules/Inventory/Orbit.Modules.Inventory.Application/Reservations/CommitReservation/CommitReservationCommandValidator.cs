using FluentValidation;

namespace Orbit.Modules.Inventory.Application.Reservations.CommitReservation;

internal sealed class CommitReservationCommandValidator : AbstractValidator<CommitReservationCommand>
{
    public CommitReservationCommandValidator()
    {
        RuleFor(x => x.ReservationId).NotEmpty();
    }
}
