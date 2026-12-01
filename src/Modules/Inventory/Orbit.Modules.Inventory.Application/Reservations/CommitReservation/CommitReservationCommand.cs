using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Inventory.Application.Reservations.CommitReservation;

internal sealed record CommitReservationCommand(Guid ReservationId) : ICommand;
