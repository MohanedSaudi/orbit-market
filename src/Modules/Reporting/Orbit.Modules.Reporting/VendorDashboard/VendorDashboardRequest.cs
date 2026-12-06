using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Reporting.VendorDashboard;

internal sealed record VendorDashboardRequest(
    Guid StoreId,
    DateOnly? FromDate,
    DateOnly? ToDate,
    string CurrencyCode) : IQuery<VendorDashboardResponse>;
