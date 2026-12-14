using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Vendors.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddTiersAndPlans : Migration
{
    private const string VendorsSchema = "vendors";
    private static readonly string[] StoreOccurredColumns = ["store_id", "occurred_at"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "vendor_metrics",
            schema: VendorsSchema,
            columns: table => new
            {
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                current_tier = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                pending_downgrade_tier = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                grace_warning_issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                grace_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                last_evaluated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                latest_window_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                latest_window_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                latest_window_days = table.Column<int>(type: "integer", nullable: true),
                latest_completed_orders = table.Column<int>(type: "integer", nullable: true),
                latest_cancelled_orders = table.Column<int>(type: "integer", nullable: true),
                latest_late_shipments = table.Column<int>(type: "integer", nullable: true),
                latest_faulty_returns = table.Column<int>(type: "integer", nullable: true),
                latest_average_rating = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_vendor_metrics", x => x.store_id);
            });

        migrationBuilder.CreateTable(
            name: "plan_subscriptions",
            schema: VendorsSchema,
            columns: table => new
            {
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                plan = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                monthly_fee_minor_units = table.Column<long>(type: "bigint", nullable: true),
                monthly_fee_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                commission_reduction_rate = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: false),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                current_period_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_plan_subscriptions", x => x.store_id);
            });

        migrationBuilder.CreateTable(
            name: "vendor_metric_events",
            schema: VendorsSchema,
            columns: table => new
            {
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                sub_order_id = table.Column<Guid>(type: "uuid", nullable: true),
                rating = table.Column<int>(type: "integer", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_vendor_metric_events", x => x.event_id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_vendor_metrics_last_evaluated_at",
            schema: VendorsSchema,
            table: "vendor_metrics",
            column: "last_evaluated_at");

        migrationBuilder.CreateIndex(
            name: "ix_vendor_metric_events_store_occurred",
            schema: VendorsSchema,
            table: "vendor_metric_events",
            columns: StoreOccurredColumns);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "vendor_metric_events", schema: VendorsSchema);
        migrationBuilder.DropTable(name: "plan_subscriptions", schema: VendorsSchema);
        migrationBuilder.DropTable(name: "vendor_metrics", schema: VendorsSchema);
    }
}
