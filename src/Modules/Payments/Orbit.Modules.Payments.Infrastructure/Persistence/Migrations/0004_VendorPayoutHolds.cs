using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Payments.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class VendorPayoutHolds : Migration
{
    private const string PaymentsSchema = "payments";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "vendor_payout_holds",
            schema: PaymentsSchema,
            columns: table => new
            {
                vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                is_held = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                source_aggregate_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                held_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                reinstated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_vendor_payout_holds", x => x.vendor_id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_vendor_payout_holds_is_held",
            schema: PaymentsSchema,
            table: "vendor_payout_holds",
            column: "is_held");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(
            name: "vendor_payout_holds",
            schema: PaymentsSchema);
    }
}
