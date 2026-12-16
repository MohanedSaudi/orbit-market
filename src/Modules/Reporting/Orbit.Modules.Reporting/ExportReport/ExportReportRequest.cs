using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Reporting.ExportReport;

internal sealed record ExportReportRequest(
    string Dataset,
    string Format,
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? StoreId = null,
    string CurrencyCode = "EGP") : ICommand<ExportReportResponse>;
