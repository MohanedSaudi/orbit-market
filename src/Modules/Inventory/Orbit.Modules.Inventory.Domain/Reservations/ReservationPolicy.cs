using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.Reservations;

internal sealed record ReservationPolicy
{
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan MaxTtl = TimeSpan.FromHours(24);
    public static readonly ReservationPolicy Default = new(DefaultTtl);

    private ReservationPolicy(TimeSpan ttl)
    {
        Ttl = ttl;
    }

    public TimeSpan Ttl { get; }

    public static Result<ReservationPolicy> Create(TimeSpan ttl) =>
        ttl <= TimeSpan.Zero || ttl > MaxTtl
            ? ReservationErrors.InvalidTtl
            : Result.Success(new ReservationPolicy(ttl));

    public DateTimeOffset ComputeExpiresAt(DateTimeOffset createdAt) => createdAt.Add(Ttl);
}
