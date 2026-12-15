using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Payments.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddPayoutBatches : Migration
{
    private const string PaymentsSchema = "payments";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "payout_batches",
            schema: PaymentsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                total_amount_currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                total_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                built_by = table.Column<Guid>(type: "uuid", nullable: true),
                built_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                reviewed_by = table.Column<Guid>(type: "uuid", nullable: true),
                reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                sending_started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_payout_batches", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "payout_lines",
            schema: PaymentsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                payout_batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                bank_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                masked_iban = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                amount_currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                line_idempotency_key = table.Column<string>(type: "character varying(192)", maxLength: 192, nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                bank_transfer_reference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                ledger_journal_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                failure_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_payout_lines", x => x.id);
                table.ForeignKey(
                    name: "FK_payout_lines_payout_batches_payout_batch_id",
                    column: x => x.payout_batch_id,
                    principalSchema: PaymentsSchema,
                    principalTable: "payout_batches",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ux_payout_batches_idempotency_key",
            schema: PaymentsSchema,
            table: "payout_batches",
            column: "idempotency_key",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_payout_batches_built_at_id",
            schema: PaymentsSchema,
            table: "payout_batches",
            columns: ["built_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_payout_lines_batch_vendor",
            schema: PaymentsSchema,
            table: "payout_lines",
            columns: ["payout_batch_id", "vendor_id"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_payout_lines_idempotency_key",
            schema: PaymentsSchema,
            table: "payout_lines",
            column: "line_idempotency_key",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_payout_lines_vendor_id",
            schema: PaymentsSchema,
            table: "payout_lines",
            column: "vendor_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "payout_lines", schema: PaymentsSchema);
        migrationBuilder.DropTable(name: "payout_batches", schema: PaymentsSchema);
    }
}
