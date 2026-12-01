using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Application.Reservations.GetReservation;

internal sealed record GetReservationQuery(Guid ReservationId) : IQuery<ReservationDto>;
