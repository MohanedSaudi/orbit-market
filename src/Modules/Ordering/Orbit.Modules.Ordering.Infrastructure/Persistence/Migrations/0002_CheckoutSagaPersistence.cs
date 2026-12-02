using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Ordering.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class CheckoutSagaPersistence : Migration
{
    private const string OrderingSchema = "ordering";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.AddColumn<string>(
            name: "pricing_snapshot",
            schema: OrderingSchema,
            table: "order_groups",
            type: "jsonb",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "idempotency_records",
            schema: OrderingSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                scope = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                idempotency_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                is_success = table.Column<bool>(type: "boolean", nullable: true),
                response_payload = table.Column<string>(type: "jsonb", nullable: true),
                error_code = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                error_description = table.Column<string>(type: "text", nullable: true),
                error_type = table.Column<int>(type: "integer", nullable: true),
                error_validation_errors = table.Column<string>(type: "jsonb", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_idempotency_records", x => x.id);
                table.CheckConstraint("ck_idempotency_records_status", "status IN ('InProgress', 'Completed')");
            });

        migrationBuilder.CreateIndex(
            name: "ux_idempotency_records_scope_key",
            schema: OrderingSchema,
            table: "idempotency_records",
            columns: ["scope", "idempotency_key"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_idempotency_records_expires_at",
            schema: OrderingSchema,
            table: "idempotency_records",
            column: "expires_at");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(
            name: "idempotency_records",
            schema: OrderingSchema);

        migrationBuilder.DropColumn(
            name: "pricing_snapshot",
            schema: OrderingSchema,
            table: "order_groups");
    }
}
