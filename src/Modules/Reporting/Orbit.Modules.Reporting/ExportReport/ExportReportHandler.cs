using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Reporting.Exports;

namespace Orbit.Modules.Reporting.ExportReport;

internal sealed class ExportReportHandler(
    IReportExportScheduler scheduler,
    TimeProvider timeProvider,
    ILogger<ExportReportHandler> logger)
    : ICommandHandler<ExportReportRequest, ExportReportResponse>
{
    public async Task<Result<ExportReportResponse>> HandleAsync(
        ExportReportRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryParseDataset(request.Dataset, out ReportExportDataset dataset))
        {
            return Error.Validation("Reporting.InvalidDataset", $"Unsupported dataset '{request.Dataset}'.");
        }

        if (!TryParseFormat(request.Format, out ReportExportFormat format))
        {
            return Error.Validation("Reporting.InvalidFormat", $"Unsupported format '{request.Format}'.");
        }

        if (dataset == ReportExportDataset.VendorSales && (!request.StoreId.HasValue || request.StoreId.Value == Guid.Empty))
        {
            return Error.Validation("Reporting.StoreIdRequired", "StoreId is required for vendor_sales exports.");
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Guid exportId = Guid.CreateVersion7(now);
        ExportJobRequest jobRequest = new(
            exportId,
            dataset,
            format,
            request.FromDate,
            request.ToDate,
            request.StoreId,
            request.CurrencyCode.Trim().ToUpperInvariant());

        string jobId = await scheduler.ScheduleAsync(jobRequest, cancellationToken).ConfigureAwait(false);
        ReportingTelemetry.ExportScheduled(logger, exportId, jobId, dataset, format);

        return Result.Success(new ExportReportResponse(
            exportId,
            jobId,
            request.Dataset.Trim().ToLowerInvariant(),
            request.Format.Trim().ToLowerInvariant(),
            "Scheduled",
            now));
    }

    private static bool TryParseDataset(string value, out ReportExportDataset dataset)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "vendor_sales":
                dataset = ReportExportDataset.VendorSales;
                return true;
            case "admin_gmv":
                dataset = ReportExportDataset.AdminGmv;
                return true;
            case "finance_trial_balance":
                dataset = ReportExportDataset.FinanceTrialBalance;
                return true;
            case "promo_redemptions":
                dataset = ReportExportDataset.PromoRedemptions;
                return true;
            case "review_summary":
                dataset = ReportExportDataset.ReviewSummary;
                return true;
            default:
                dataset = default;
                return false;
        }
    }

    private static bool TryParseFormat(string value, out ReportExportFormat format)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "csv":
                format = ReportExportFormat.Csv;
                return true;
            case "xlsx":
                format = ReportExportFormat.Xlsx;
                return true;
            case "pdf":
                format = ReportExportFormat.Pdf;
                return true;
            default:
                format = default;
                return false;
        }
    }
}
