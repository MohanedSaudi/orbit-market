using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Reporting.Persistence;

namespace Orbit.Modules.Reporting.Tests;

public sealed class ReportingDbContextModelTests
{
    [Fact]
    public void Model_ConfiguresReportingSchema_InboxOutbox_AndFourProjectionTablesWithTimestamptz()
    {
        DbContextOptions<ReportingDbContext> options = new DbContextOptionsBuilder<ReportingDbContext>()
            .UseNpgsql("Host=localhost;Database=orbit_reporting_model_test")
            .Options;

        using ReportingDbContext dbContext = new(options, TimeProvider.System);
        IModel model = dbContext.Model;

        Assert.Equal("reporting", model.GetDefaultSchema());

        Assert.NotNull(model.FindEntityType(typeof(InboxMessage)));
        Assert.NotNull(model.FindEntityType(typeof(OutboxMessage)));

        IEntityType? vendorSales = model.FindEntityType(typeof(DailyVendorSalesRecord));
        IEntityType? funnel = model.FindEntityType(typeof(DailyFunnelRecord));
        IEntityType? gmv = model.FindEntityType(typeof(DailyGmvRecord));
        IEntityType? takeRate = model.FindEntityType(typeof(DailyTakeRateRecord));

        Assert.NotNull(vendorSales);
        Assert.NotNull(funnel);
        Assert.NotNull(gmv);
        Assert.NotNull(takeRate);

        Assert.Equal("daily_vendor_sales", vendorSales.GetTableName());
        Assert.Equal("daily_funnel", funnel.GetTableName());
        Assert.Equal("daily_gmv", gmv.GetTableName());
        Assert.Equal("daily_take_rate", takeRate.GetTableName());

        Assert.Equal(
            ["SaleDate", "VendorId", "CurrencyCode"],
            vendorSales.FindPrimaryKey()!.Properties.Select(p => p.Name).ToArray());
        Assert.Equal(["MetricDate"], funnel.FindPrimaryKey()!.Properties.Select(p => p.Name).ToArray());
        Assert.Equal(["MetricDate", "CurrencyCode"], gmv.FindPrimaryKey()!.Properties.Select(p => p.Name).ToArray());
        Assert.Equal(["MetricDate", "CurrencyCode"], takeRate.FindPrimaryKey()!.Properties.Select(p => p.Name).ToArray());

        foreach (IEntityType entityType in new[] { vendorSales, funnel, gmv, takeRate })
        {
            IProperty? lastProjectedAt = entityType.FindProperty("LastProjectedAt");
            Assert.NotNull(lastProjectedAt);
            Assert.Equal("timestamp with time zone", lastProjectedAt.GetColumnType());
        }
    }
}
