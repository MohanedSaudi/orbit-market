using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Reporting.AdminDashboard;

internal sealed record AdminDashboardRequest(
    DateOnly? FromDate,
    DateOnly? ToDate,
    string? CurrencyCode) : IQuery<AdminDashboardResponse>;
