namespace Orbit.Modules.Reporting.ExportReport;

internal sealed record ExportReportResponse(
    Guid ExportId,
    string JobId,
    string Dataset,
    string Format,
    string Status,
    DateTimeOffset ScheduledAtUtc);
