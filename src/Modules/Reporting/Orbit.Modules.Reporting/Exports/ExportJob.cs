using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Reporting.Projections;

namespace Orbit.Modules.Reporting.Exports;

public enum ReportExportFormat
{
    Csv = 0,
    Xlsx = 1,
    Pdf = 2,
}

public enum ReportExportDataset
{
    VendorSales = 0,
    AdminGmv = 1,
    FinanceTrialBalance = 2,
    PromoRedemptions = 3,
    ReviewSummary = 4,
}

public sealed record ExportJobRequest(
    Guid ExportId,
    ReportExportDataset Dataset,
    ReportExportFormat Format,
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? StoreId,
    string CurrencyCode);

public sealed record ExportArtifact(
    Guid ExportId,
    string FileName,
    string ContentType,
    byte[] Content,
    DateTimeOffset GeneratedAtUtc,
    ReportExportDataset Dataset = ReportExportDataset.VendorSales,
    Guid? StoreId = null);

public interface IExportArtifactStore
{
    Task SaveAsync(ExportArtifact artifact, CancellationToken cancellationToken);
    Task<ExportArtifact?> GetAsync(Guid exportId, CancellationToken cancellationToken);
}

internal sealed class InMemoryExportArtifactStore : IExportArtifactStore
{
    private readonly ConcurrentDictionary<Guid, ExportArtifact> _artifacts = new();

    public Task SaveAsync(ExportArtifact artifact, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        _artifacts[artifact.ExportId] = artifact;
        return Task.CompletedTask;
    }

    public Task<ExportArtifact?> GetAsync(Guid exportId, CancellationToken cancellationToken)
        => Task.FromResult(_artifacts.TryGetValue(exportId, out ExportArtifact? artifact) ? artifact : null);
}

public interface IReportExportScheduler
{
    Task<string> ScheduleAsync(ExportJobRequest request, CancellationToken cancellationToken);
}

internal sealed class NoOpReportExportScheduler : IReportExportScheduler
{
    public Task<string> ScheduleAsync(ExportJobRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult($"noop-{request.ExportId:N}");
    }
}

/// <summary>
/// Hangfire-schedulable job that materializes Reporting datasets into CSV, XLSX, or PDF artifacts.
/// </summary>
public sealed class ExportJob
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IExportArtifactStore _artifactStore;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ExportJob> _logger;

    public ExportJob(
        IServiceScopeFactory scopeFactory,
        IExportArtifactStore artifactStore,
        TimeProvider timeProvider,
        ILogger<ExportJob> logger)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _artifactStore = artifactStore ?? throw new ArgumentNullException(nameof(artifactStore));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<ExportArtifact> ExecuteAsync(ExportJobRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.exports.generate");
        activity?.SetTag("orbit.reporting.export_id", request.ExportId);
        activity?.SetTag("orbit.reporting.dataset", request.Dataset.ToString());
        activity?.SetTag("orbit.reporting.format", request.Format.ToString());

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        ReportTable table = await BuildTableAsync(scope.ServiceProvider, request, cancellationToken).ConfigureAwait(false);

        IReportExporter exporter = request.Format switch
        {
            ReportExportFormat.Csv => scope.ServiceProvider.GetRequiredService<CsvExporter>(),
            ReportExportFormat.Xlsx => scope.ServiceProvider.GetRequiredService<XlsxExporter>(),
            ReportExportFormat.Pdf => scope.ServiceProvider.GetRequiredService<PdfExporter>(),
            _ => throw new ArgumentOutOfRangeException(nameof(request), "Unsupported export format."),
        };
        byte[] content = exporter.Export(table);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        string fileName = $"{request.Dataset.ToString().ToLowerInvariant()}-{request.ExportId:N}{exporter.FileExtension}";

        ExportArtifact artifact = new(
            request.ExportId,
            fileName,
            exporter.ContentType,
            content,
            now,
            request.Dataset,
            request.StoreId);
        await _artifactStore.SaveAsync(artifact, cancellationToken).ConfigureAwait(false);

        ReportingTelemetry.RecordQuery($"export_{request.Format.ToString().ToLowerInvariant()}", isFresh: true);
        ReportingTelemetry.ExportGenerated(
            _logger,
            request.ExportId,
            request.Dataset,
            request.Format,
            content.Length);

        return artifact;
    }

    private async Task<ReportTable> BuildTableAsync(
        IServiceProvider sp,
        ExportJobRequest request,
        CancellationToken cancellationToken)
    {
        return request.Dataset switch
        {
            ReportExportDataset.VendorSales => await BuildVendorSalesTableAsync(sp, request, cancellationToken).ConfigureAwait(false),
            ReportExportDataset.AdminGmv => await BuildAdminGmvTableAsync(sp, request, cancellationToken).ConfigureAwait(false),
            ReportExportDataset.FinanceTrialBalance => await BuildTrialBalanceTableAsync(sp, request, cancellationToken).ConfigureAwait(false),
            ReportExportDataset.PromoRedemptions => await BuildPromoTableAsync(sp, request, cancellationToken).ConfigureAwait(false),
            ReportExportDataset.ReviewSummary => await BuildReviewTableAsync(sp, request, cancellationToken).ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(request), "Unsupported export dataset."),
        };
    }

    private static async Task<ReportTable> BuildVendorSalesTableAsync(
        IServiceProvider sp, ExportJobRequest req, CancellationToken ct)
    {
        Guid storeId = req.StoreId ?? Guid.Empty;
        IDailyVendorSalesReader reader = sp.GetRequiredService<IDailyVendorSalesReader>();
        ProjectionSnapshot<DailyVendorSalesRow> snap = await reader.GetByVendorAsync(storeId, req.FromDate, req.ToDate, ct).ConfigureAwait(false);
        return new ReportTable(
            $"Vendor Sales ({req.FromDate:yyyy-MM-dd}..{req.ToDate:yyyy-MM-dd})",
            ["Date", "VendorId", "Currency", "Completed", "Cancelled", "GrossMinor", "CommissionMinor", "EscrowReleasedMinor"],
            [.. snap.Rows.Select(r => (IReadOnlyList<string>)
            [
                r.SaleDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                r.VendorId.ToString("D"),
                r.CurrencyCode,
                r.CompletedOrderCount.ToString(CultureInfo.InvariantCulture),
                r.CancelledOrderCount.ToString(CultureInfo.InvariantCulture),
                r.GrossSalesMinorUnits.ToString(CultureInfo.InvariantCulture),
                r.CommissionMinorUnits.ToString(CultureInfo.InvariantCulture),
                r.EscrowReleasedMinorUnits.ToString(CultureInfo.InvariantCulture),
            ])]);
    }

    private static async Task<ReportTable> BuildAdminGmvTableAsync(
        IServiceProvider sp, ExportJobRequest req, CancellationToken ct)
    {
        IGmvReader reader = sp.GetRequiredService<IGmvReader>();
        ProjectionSnapshot<GmvRow> snap = await reader.GetRangeAsync(req.FromDate, req.ToDate, req.CurrencyCode, ct).ConfigureAwait(false);
        return new ReportTable(
            $"Admin GMV ({req.FromDate:yyyy-MM-dd}..{req.ToDate:yyyy-MM-dd})",
            ["Date", "Currency", "OrderGroups", "PlacedGmvMinor", "CapturedGmvMinor", "RefundedMinor"],
            [.. snap.Rows.Select(r => (IReadOnlyList<string>)
            [
                r.MetricDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                r.CurrencyCode,
                r.OrderGroupCount.ToString(CultureInfo.InvariantCulture),
                r.PlacedGmvMinorUnits.ToString(CultureInfo.InvariantCulture),
                r.CapturedGmvMinorUnits.ToString(CultureInfo.InvariantCulture),
                r.RefundedMinorUnits.ToString(CultureInfo.InvariantCulture),
            ])]);
    }

    private async Task<ReportTable> BuildTrialBalanceTableAsync(
        IServiceProvider sp, ExportJobRequest req, CancellationToken ct)
    {
        IPaymentsApi paymentsApi = sp.GetRequiredService<IPaymentsApi>();
        TrialBalanceDto tb = await paymentsApi.GetTrialBalanceAsync(_timeProvider.GetUtcNow(), req.CurrencyCode, ct).ConfigureAwait(false);
        return new ReportTable(
            $"Finance Trial Balance ({tb.CurrencyCode})",
            ["AccountCode", "AccountName", "AccountType", "DebitsMinor", "CreditsMinor"],
            [.. tb.Lines.Select(l => (IReadOnlyList<string>)
            [
                l.AccountCode,
                l.AccountName,
                l.AccountType,
                l.TotalDebitsMinorUnits.ToString(CultureInfo.InvariantCulture),
                l.TotalCreditsMinorUnits.ToString(CultureInfo.InvariantCulture),
            ])]);
    }

    private static async Task<ReportTable> BuildPromoTableAsync(
        IServiceProvider sp, ExportJobRequest req, CancellationToken ct)
    {
        IDailyPromoRedemptionReader reader = sp.GetRequiredService<IDailyPromoRedemptionReader>();
        ProjectionSnapshot<DailyPromoRedemptionRow> snap = await reader.GetRangeAsync(req.FromDate, req.ToDate, req.StoreId, ct).ConfigureAwait(false);
        return new ReportTable(
            $"Promo Redemptions ({req.FromDate:yyyy-MM-dd}..{req.ToDate:yyyy-MM-dd})",
            ["Date", "StoreId", "CouponCode", "Currency", "Redemptions", "TotalDiscountMinor"],
            [.. snap.Rows.Select(r => (IReadOnlyList<string>)
            [
                r.MetricDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                r.StoreId.ToString("D"),
                r.CouponCode,
                r.CurrencyCode,
                r.RedemptionCount.ToString(CultureInfo.InvariantCulture),
                r.TotalDiscountMinorUnits.ToString(CultureInfo.InvariantCulture),
            ])]);
    }

    private static async Task<ReportTable> BuildReviewTableAsync(
        IServiceProvider sp, ExportJobRequest req, CancellationToken ct)
    {
        IDailyReviewSummaryReader reader = sp.GetRequiredService<IDailyReviewSummaryReader>();
        ProjectionSnapshot<DailyReviewSummaryRow> snap = await reader.GetRangeAsync(req.FromDate, req.ToDate, req.StoreId, ct).ConfigureAwait(false);
        return new ReportTable(
            $"Review Summary ({req.FromDate:yyyy-MM-dd}..{req.ToDate:yyyy-MM-dd})",
            ["Date", "StoreId", "PublishedCount", "RatingSum"],
            [.. snap.Rows.Select(r => (IReadOnlyList<string>)
            [
                r.MetricDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                r.StoreId.ToString("D"),
                r.PublishedCount.ToString(CultureInfo.InvariantCulture),
                r.RatingSum.ToString(CultureInfo.InvariantCulture),
            ])]);
    }
}
