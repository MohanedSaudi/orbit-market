using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Inventory.Application.Reservations.ExpireReservations;

internal sealed record ExpireReservationsCommand(int BatchSize = 100) : ICommand<ExpireReservationsResult>;

internal sealed record ExpireReservationsResult(int ExpiredCount, int UnitsReleased);
