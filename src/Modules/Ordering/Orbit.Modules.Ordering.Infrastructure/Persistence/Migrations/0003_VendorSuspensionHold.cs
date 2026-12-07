using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Ordering.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class VendorSuspensionHold : Migration
{
    private const string OrderingSchema = "ordering";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.AddColumn<bool>(
            name: "is_flagged_for_review",
            schema: OrderingSchema,
            table: "sub_orders",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "review_flag_reason",
            schema: OrderingSchema,
            table: "sub_orders",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "review_flagged_at",
            schema: OrderingSchema,
            table: "sub_orders",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "vendor_store_statuses",
            schema: OrderingSchema,
            columns: table => new
            {
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                is_suspended = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                suspension_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                source_aggregate_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_vendor_store_statuses", x => x.store_id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_vendor_store_statuses_is_suspended",
            schema: OrderingSchema,
            table: "vendor_store_statuses",
            column: "is_suspended");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(
            name: "vendor_store_statuses",
            schema: OrderingSchema);

        migrationBuilder.DropColumn(
            name: "is_flagged_for_review",
            schema: OrderingSchema,
            table: "sub_orders");

        migrationBuilder.DropColumn(
            name: "review_flag_reason",
            schema: OrderingSchema,
            table: "sub_orders");

        migrationBuilder.DropColumn(
            name: "review_flagged_at",
            schema: OrderingSchema,
            table: "sub_orders");
    }
}
