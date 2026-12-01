using FluentValidation;

using Orbit.Modules.Inventory.Domain.Reservations;

namespace Orbit.Modules.Inventory.Application.Reservations.ReleaseReservation;

internal sealed class ReleaseReservationCommandValidator : AbstractValidator<ReleaseReservationCommand>
{
    public ReleaseReservationCommandValidator()
    {
        RuleFor(x => x.ReservationId).NotEmpty();
        RuleFor(x => x.Reason)
            .NotEmpty()
            .MaximumLength(Reservation.MaxReleaseReasonLength);
    }
}
