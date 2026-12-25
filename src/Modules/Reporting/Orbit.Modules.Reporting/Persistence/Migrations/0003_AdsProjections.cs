using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Reporting.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AdsProjections : Migration
{
    private const string ReportingSchema = "reporting";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "daily_ad_campaign_metrics",
            schema: ReportingSchema,
            columns: table => new
            {
                metric_date = table.Column<DateOnly>(type: "date", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false, defaultValue: ""),
                charged_click_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                invalid_click_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                spend_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                attributed_revenue_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                activation_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                pause_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                budget_exhausted_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                last_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                last_pause_reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                last_invalid_reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                last_projected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_daily_ad_campaign_metrics", x => new { x.metric_date, x.store_id, x.campaign_id });
            });

        migrationBuilder.CreateTable(
            name: "daily_ad_placement_expiries",
            schema: ReportingSchema,
            columns: table => new
            {
                metric_date = table.Column<DateOnly>(type: "date", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                expired_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                last_projected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_daily_ad_placement_expiries", x => new { x.metric_date, x.store_id });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "daily_ad_campaign_metrics", schema: ReportingSchema);
        migrationBuilder.DropTable(name: "daily_ad_placement_expiries", schema: ReportingSchema);
    }
}
