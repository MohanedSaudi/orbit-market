using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Ordering.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddReturnRequests : Migration
{
    private const string OrderingSchema = "ordering";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "return_requests",
            schema: OrderingSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                sub_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                order_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                details = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                photo_urls = table.Column<string>(type: "jsonb", nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                max_refundable_minor_units = table.Column<long>(type: "bigint", nullable: false),
                max_refundable_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                refund_minor_units = table.Column<long>(type: "bigint", nullable: true),
                refund_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                approved_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                rejected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                rejected_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                completed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                resolution_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_return_requests", x => x.id);
                table.CheckConstraint(
                    "ck_return_requests_max_refundable_positive",
                    "max_refundable_minor_units > 0");
                table.CheckConstraint(
                    "ck_return_requests_refund_bounds",
                    "refund_minor_units IS NULL OR (refund_minor_units > 0 AND refund_minor_units <= max_refundable_minor_units)");
            });

        migrationBuilder.CreateIndex(
            name: "ux_return_requests_sub_order_active",
            schema: OrderingSchema,
            table: "return_requests",
            column: "sub_order_id",
            unique: true,
            filter: "status <> 'Rejected'");

        migrationBuilder.CreateIndex(
            name: "ix_return_requests_store_status_requested_at",
            schema: OrderingSchema,
            table: "return_requests",
            columns: ["store_id", "status", "requested_at"]);

        migrationBuilder.CreateIndex(
            name: "ix_return_requests_buyer_requested_at",
            schema: OrderingSchema,
            table: "return_requests",
            columns: ["buyer_id", "requested_at"]);

        migrationBuilder.CreateIndex(
            name: "ix_return_requests_requested_at_id",
            schema: OrderingSchema,
            table: "return_requests",
            columns: ["requested_at", "id"]);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(
            name: "return_requests",
            schema: OrderingSchema);
    }
}
