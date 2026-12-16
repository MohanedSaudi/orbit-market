using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Reporting.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class PromoAndReviewProjections : Migration
{
    private const string ReportingSchema = "reporting";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "daily_promo_redemptions",
            schema: ReportingSchema,
            columns: table => new
            {
                metric_date = table.Column<DateOnly>(type: "date", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                coupon_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                redemption_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                total_discount_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                last_projected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_daily_promo_redemptions", x => new { x.metric_date, x.store_id, x.coupon_code, x.currency_code });
            });

        migrationBuilder.CreateTable(
            name: "daily_review_summaries",
            schema: ReportingSchema,
            columns: table => new
            {
                metric_date = table.Column<DateOnly>(type: "date", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                published_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                rating_sum = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                last_projected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_daily_review_summaries", x => new { x.metric_date, x.store_id });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "daily_promo_redemptions", schema: ReportingSchema);
        migrationBuilder.DropTable(name: "daily_review_summaries", schema: ReportingSchema);
    }
}
