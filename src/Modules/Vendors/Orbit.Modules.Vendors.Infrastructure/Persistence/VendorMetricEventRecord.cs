using Orbit.Modules.Vendors.Application.Tiers;

namespace Orbit.Modules.Vendors.Infrastructure.Persistence;

internal sealed class VendorMetricEventRecord
{
    public Guid EventId { get; set; }

    public Guid StoreId { get; set; }

    public VendorMetricKind Kind { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public Guid? SubOrderId { get; set; }

    public int? Rating { get; set; }
}
