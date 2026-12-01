using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Inventory.Application.Reservations.ReleaseReservation;

internal sealed record ReleaseReservationCommand(Guid ReservationId, string Reason) : ICommand;
