using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Reporting.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class Initial : Migration
{
    private const string ReportingSchema = "reporting";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.EnsureSchema(name: ReportingSchema);

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            schema: ReportingSchema,
            columns: table => new
            {
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                type = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                causation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                trace_parent = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                aggregate_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                aggregate_version = table.Column<long>(type: "bigint", nullable: false),
                payload = table.Column<string>(type: "jsonb", nullable: false),
                processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                error = table.Column<string>(type: "text", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inbox_messages", x => x.event_id);
            });

        migrationBuilder.CreateTable(
            name: "outbox_messages",
            schema: ReportingSchema,
            columns: table => new
            {
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                type = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                causation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                trace_parent = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                aggregate_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                aggregate_version = table.Column<long>(type: "bigint", nullable: false),
                payload = table.Column<string>(type: "jsonb", nullable: false),
                processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                error = table.Column<string>(type: "text", nullable: true),
                attempt_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                quarantined_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_outbox_messages", x => x.event_id);
            });

        migrationBuilder.CreateTable(
            name: "daily_vendor_sales",
            schema: ReportingSchema,
            columns: table => new
            {
                sale_date = table.Column<DateOnly>(type: "date", nullable: false),
                vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                completed_order_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                cancelled_order_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                gross_sales_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                cancelled_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                commission_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                escrow_released_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                last_projected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_daily_vendor_sales", x => new { x.sale_date, x.vendor_id, x.currency_code });
            });

        migrationBuilder.CreateTable(
            name: "daily_funnel",
            schema: ReportingSchema,
            columns: table => new
            {
                metric_date = table.Column<DateOnly>(type: "date", nullable: false),
                checkouts_started = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                order_groups_placed = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                payments_captured = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                orders_completed = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                orders_cancelled = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                last_projected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_daily_funnel", x => x.metric_date);
            });

        migrationBuilder.CreateTable(
            name: "daily_gmv",
            schema: ReportingSchema,
            columns: table => new
            {
                metric_date = table.Column<DateOnly>(type: "date", nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                order_group_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                placed_gmv_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                captured_gmv_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                refunded_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                last_projected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_daily_gmv", x => new { x.metric_date, x.currency_code });
            });

        migrationBuilder.CreateTable(
            name: "daily_take_rate",
            schema: ReportingSchema,
            columns: table => new
            {
                metric_date = table.Column<DateOnly>(type: "date", nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                captured_gmv_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                refunded_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                commission_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                escrow_released_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                last_projected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_daily_take_rate", x => new { x.metric_date, x.currency_code });
            });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: ReportingSchema,
            table: "outbox_messages",
            columns: ["occurred_at", "event_id"],
            filter: "processed_at IS NULL AND quarantined_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_quarantined",
            schema: ReportingSchema,
            table: "outbox_messages",
            columns: ["quarantined_at", "event_id"],
            filter: "quarantined_at IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_daily_vendor_sales_vendor_date",
            schema: ReportingSchema,
            table: "daily_vendor_sales",
            columns: ["vendor_id", "sale_date"]);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "daily_take_rate", schema: ReportingSchema);
        migrationBuilder.DropTable(name: "daily_gmv", schema: ReportingSchema);
        migrationBuilder.DropTable(name: "daily_funnel", schema: ReportingSchema);
        migrationBuilder.DropTable(name: "daily_vendor_sales", schema: ReportingSchema);
        migrationBuilder.DropTable(name: "outbox_messages", schema: ReportingSchema);
        migrationBuilder.DropTable(name: "inbox_messages", schema: ReportingSchema);
    }
}
