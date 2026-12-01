using FluentValidation;

namespace Orbit.Modules.Inventory.Application.Reservations.GetReservation;

internal sealed class GetReservationQueryValidator : AbstractValidator<GetReservationQuery>
{
    public GetReservationQueryValidator()
    {
        RuleFor(x => x.ReservationId).NotEmpty();
    }
}
