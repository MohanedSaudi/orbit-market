using System.IO.Compression;
using System.Text;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Reporting.Consumers;
using Orbit.Modules.Reporting.ExportReport;
using Orbit.Modules.Reporting.Exports;
using Orbit.Modules.Reporting.Projections;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Reporting.Tests;

public sealed class ReportingExportsAndProjectionsTests
{
    [Fact]
    public void CsvExporter_GeneratesRfc4180Csv_WithFormulaNeutralization()
    {
        CsvExporter exporter = new();
        ReportTable table = new(
            "Vendor Sales",
            ["Store", "Amount"],
            [
                ["=SUM(A1:A2)", "100.50"],
                ["Cairo, Crafts", "250.00"],
            ]);

        byte[] bytes = exporter.Export(table);
        string csv = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');

        Assert.Contains("Store,Amount", csv, StringComparison.Ordinal);
        Assert.Contains("'=SUM(A1:A2),100.50", csv, StringComparison.Ordinal);
        Assert.Contains("\"Cairo, Crafts\",250.00", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void XlsxExporter_GeneratesValidOpenXmlZipPackage()
    {
        XlsxExporter exporter = new();
        ReportTable table = new(
            "Trial Balance",
            ["Account", "Debits", "Credits"],
            [
                ["1000 Cash", "5000", "0"],
                ["2000 Payable", "0", "5000"],
            ]);

        byte[] bytes = exporter.Export(table);
        using MemoryStream ms = new(bytes);
        using ZipArchive zip = new(ms, ZipArchiveMode.Read);

        Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        Assert.NotNull(zip.GetEntry("xl/workbook.xml"));
        ZipArchiveEntry? sheet = zip.GetEntry("xl/worksheets/sheet1.xml");
        Assert.NotNull(sheet);

        using StreamReader reader = new(sheet.Open(), Encoding.UTF8);
        string xml = reader.ReadToEnd();
        Assert.Contains("1000 Cash", xml, StringComparison.Ordinal);
        Assert.Contains("5000", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void PdfExporter_GeneratesValidPdfDocument()
    {
        PdfExporter exporter = new();
        ReportTable table = new(
            "Finance Trial Balance",
            ["Account", "Debits", "Credits"],
            [
                ["1000 Cash", "5000", "0"],
            ]);

        byte[] bytes = exporter.Export(table);
        string pdf = Encoding.ASCII.GetString(bytes);

        Assert.StartsWith("%PDF-1.4", pdf, StringComparison.Ordinal);
        Assert.Contains("Finance Trial Balance", pdf, StringComparison.Ordinal);
        Assert.Contains("1000 Cash", pdf, StringComparison.Ordinal);
        Assert.Contains("%%EOF", pdf, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportJob_GeneratesXlsxAndPdfArtifacts_ForVendorAndFinance()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        Guid vendorId = Guid.CreateVersion7(now);

        ServiceCollection services = new();
        services.AddSingleton<TimeProvider>(new FixedTimeProvider(now));
        services.AddSingleton<IDailyVendorSalesReader>(new StubVendorSalesReader(vendorId, now));
        services.AddSingleton<IGmvReader>(new StubGmvReader(now));
        services.AddSingleton<IPaymentsApi>(new StubPaymentsApi(now));
        services.AddSingleton<IDailyPromoRedemptionReader>(new StubPromoReader(vendorId, now));
        services.AddSingleton<IDailyReviewSummaryReader>(new StubReviewReader(vendorId, now));
        services.AddSingleton<IExportArtifactStore, InMemoryExportArtifactStore>();
        services.AddSingleton<CsvExporter>();
        services.AddSingleton<XlsxExporter>();
        services.AddSingleton<PdfExporter>();

        await using ServiceProvider sp = services.BuildServiceProvider();
        ExportJob job = new(
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<IExportArtifactStore>(),
            new FixedTimeProvider(now),
            NullLogger<ExportJob>.Instance);

        Guid vendorJobId = Guid.CreateVersion7(now);
        ExportArtifact vendorArtifact = await job.ExecuteAsync(
            new ExportJobRequest(
                vendorJobId,
                ReportExportDataset.VendorSales,
                ReportExportFormat.Xlsx,
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 16),
                vendorId,
                "EGP"),
            ct);

        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", vendorArtifact.ContentType);
        Assert.EndsWith(".xlsx", vendorArtifact.FileName, StringComparison.Ordinal);
        Assert.True(vendorArtifact.Content.Length > 0);

        Guid financeJobId = Guid.CreateVersion7(now);
        ExportArtifact financeArtifact = await job.ExecuteAsync(
            new ExportJobRequest(
                financeJobId,
                ReportExportDataset.FinanceTrialBalance,
                ReportExportFormat.Pdf,
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 16),
                null,
                "EGP"),
            ct);

        Assert.Equal("application/pdf", financeArtifact.ContentType);
        Assert.EndsWith(".pdf", financeArtifact.FileName, StringComparison.Ordinal);
        Assert.StartsWith("%PDF-1.4", Encoding.ASCII.GetString(financeArtifact.Content), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportReportHandler_EnqueuesExportJob_AndReturnsAcceptedMetadata()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        RecordingExportScheduler scheduler = new();
        Guid storeId = Guid.CreateVersion7(now);
        Guid vendorUserId = Guid.CreateVersion7(now);
        ExportReportHandler handler = new(
            scheduler,
            new StubExportVendorsApi(storeId, vendorUserId),
            new FixedTimeProvider(now),
            NullLogger<ExportReportHandler>.Instance);

        ExportReportRequest request = new(
            Dataset: "vendor_sales",
            Format: "xlsx",
            FromDate: new DateOnly(2026, 12, 1),
            ToDate: new DateOnly(2026, 12, 16),
            StoreId: storeId,
            CurrencyCode: "EGP",
            ActorUserId: vendorUserId,
            IsVendor: true);

        Result<ExportReportResponse> result = await handler.HandleAsync(request, ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("Scheduled", result.Value.Status);
        Assert.Equal("xlsx", result.Value.Format);
        Assert.Single(scheduler.Scheduled);
    }

    [Fact]
    public void ReportingConsumers_RegistersPricingAndReviewsR2QueuesAndEvents()
    {
        ServiceCollection services = new();
        services.AddReportingConsumers();
        IntegrationEventTypeRegistry registry = new IntegrationEventTypeRegistry()
            .RegisterReportingConsumedEvents();

        Assert.True(registry.TryResolve(PricingEventTypes.CouponRedeemed, 1, out Type? couponType));
        Assert.Equal(typeof(CouponRedeemedIntegrationEvent), couponType);
        Assert.True(registry.TryResolve(ReviewEventTypes.ReviewPublished, 1, out Type? reviewType));
        Assert.Equal(typeof(ReviewPublishedIntegrationEvent), reviewType);

        List<ConsumerQueueRegistration> queues = [.. services
            .Where(d => d.ServiceType == typeof(ConsumerQueueRegistration) && d.ImplementationInstance is ConsumerQueueRegistration)
            .Select(d => (ConsumerQueueRegistration)d.ImplementationInstance!)];

        Assert.Contains(queues, q => q.QueueName == ReportingConsumers.PricingQueueName && q.RoutingKeys.Contains(PricingEventTypes.CouponRedeemed));
        Assert.Contains(queues, q => q.QueueName == ReportingConsumers.ReviewsQueueName && q.RoutingKeys.Contains(ReviewEventTypes.ReviewPublished));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class RecordingExportScheduler : IReportExportScheduler
    {
        public List<ExportJobRequest> Scheduled { get; } = [];

        public Task<string> ScheduleAsync(ExportJobRequest request, CancellationToken cancellationToken)
        {
            Scheduled.Add(request);
            return Task.FromResult($"hf-{request.ExportId:N}");
        }
    }

    private sealed class StubExportVendorsApi(Guid allowedStoreId, Guid allowedUserId) : IVendorsApi
    {
        public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult<StoreDto?>(null);

        public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult(storeId == allowedStoreId);

        public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(storeId == allowedStoreId && userId == allowedUserId);
    }

    private sealed class StubVendorSalesReader(Guid vendorId, DateTimeOffset now) : IDailyVendorSalesReader
    {
        public Task<ProjectionSnapshot<DailyVendorSalesRow>> GetByVendorAsync(
            Guid id, DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken)
            => Task.FromResult(ProjectionSnapshot<DailyVendorSalesRow>.Create(
                [new DailyVendorSalesRow(fromDate, vendorId, "EGP", 4, 0, 120_000, 0, 12_000, 108_000, now)],
                r => r.LastProjectedAt,
                now));
    }

    private sealed class StubGmvReader(DateTimeOffset now) : IGmvReader
    {
        public Task<ProjectionSnapshot<GmvRow>> GetRangeAsync(
            DateOnly fromDate, DateOnly toDate, string? currencyCode, CancellationToken cancellationToken)
            => Task.FromResult(ProjectionSnapshot<GmvRow>.Create([], r => r.LastProjectedAt, now));
    }

    private sealed class StubPromoReader(Guid storeId, DateTimeOffset now) : IDailyPromoRedemptionReader
    {
        public Task<ProjectionSnapshot<DailyPromoRedemptionRow>> GetRangeAsync(
            DateOnly fromDate, DateOnly toDate, Guid? filterStoreId, CancellationToken cancellationToken)
            => Task.FromResult(ProjectionSnapshot<DailyPromoRedemptionRow>.Create(
                [new DailyPromoRedemptionRow(fromDate, storeId, "SAVE10", "EGP", 3, 15_000, now)],
                r => r.LastProjectedAt,
                now));
    }

    private sealed class StubReviewReader(Guid storeId, DateTimeOffset now) : IDailyReviewSummaryReader
    {
        public Task<ProjectionSnapshot<DailyReviewSummaryRow>> GetRangeAsync(
            DateOnly fromDate, DateOnly toDate, Guid? filterStoreId, CancellationToken cancellationToken)
            => Task.FromResult(ProjectionSnapshot<DailyReviewSummaryRow>.Create(
                [new DailyReviewSummaryRow(fromDate, storeId, 5, 23, now)],
                r => r.LastProjectedAt,
                now));
    }

    private sealed class StubPaymentsApi(DateTimeOffset now) : IPaymentsApi
    {
        public Task<InitiatePaymentResultDto> InitiatePaymentAsync(InitiatePaymentRequestDto request, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<PaymentOperationResultDto> CapturePaymentAsync(CapturePaymentRequestDto request, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<PaymentOperationResultDto> VoidAuthorizationAsync(VoidAuthorizationRequestDto request, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<PaymentOperationResultDto> RefundPaymentAsync(RefundPaymentRequestDto request, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<PaymentIntentDto?> GetPaymentIntentAsync(Guid paymentIntentId, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<VendorBalanceDto?> GetVendorBalanceAsync(Guid vendorId, string currencyCode, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<TrialBalanceDto> GetTrialBalanceAsync(DateTimeOffset asOfUtc, string currencyCode, CancellationToken cancellationToken)
            => Task.FromResult(new TrialBalanceDto(
                now,
                currencyCode,
                5000,
                5000,
                [new TrialBalanceLineDto(Guid.CreateVersion7(now), "1000", "Cash", "Asset", 5000, 0)]));
    }
}
