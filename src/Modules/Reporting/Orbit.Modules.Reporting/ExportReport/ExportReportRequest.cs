using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Reporting.ExportReport;

internal sealed record ExportReportHttpRequest(
    string Dataset,
    string Format,
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? StoreId = null,
    string CurrencyCode = "EGP");

internal sealed record ExportReportRequest(
    string Dataset,
    string Format,
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? StoreId = null,
    string CurrencyCode = "EGP",
    Guid ActorUserId = default,
    bool IsAdmin = false,
    bool IsFinance = false,
    bool IsVendor = false) : ICommand<ExportReportResponse>;
