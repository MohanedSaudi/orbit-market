using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Payments.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddReconciliationRuns : Migration
{
    private const string PaymentsSchema = "payments";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "reconciliation_runs",
            schema: PaymentsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                report_date = table.Column<DateOnly>(type: "date", nullable: false),
                provider_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ledger_item_count = table.Column<int>(type: "integer", nullable: false),
                provider_item_count = table.Column<int>(type: "integer", nullable: false),
                ledger_net_minor_units = table.Column<long>(type: "bigint", nullable: false),
                provider_net_minor_units = table.Column<long>(type: "bigint", nullable: false),
                executed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_reconciliation_runs", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "reconciliation_discrepancies",
            schema: PaymentsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                reconciliation_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                provider_transaction_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                payment_intent_id = table.Column<Guid>(type: "uuid", nullable: true),
                operation_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                expected_ledger_minor_units = table.Column<long>(type: "bigint", nullable: false),
                expected_ledger_currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                provider_reported_minor_units = table.Column<long>(type: "bigint", nullable: false),
                provider_reported_currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                difference_minor_units = table.Column<long>(type: "bigint", nullable: false),
                description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_reconciliation_discrepancies", x => x.id);
                table.ForeignKey(
                    name: "FK_reconciliation_discrepancies_reconciliation_runs_reconcilia~",
                    column: x => x.reconciliation_run_id,
                    principalSchema: PaymentsSchema,
                    principalTable: "reconciliation_runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ux_reconciliation_runs_date_provider_currency",
            schema: PaymentsSchema,
            table: "reconciliation_runs",
            columns: ["report_date", "provider_name", "currency_code"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_reconciliation_runs_executed_at_id",
            schema: PaymentsSchema,
            table: "reconciliation_runs",
            columns: ["executed_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_reconciliation_discrepancies_run_id",
            schema: PaymentsSchema,
            table: "reconciliation_discrepancies",
            column: "reconciliation_run_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(
            name: "reconciliation_discrepancies",
            schema: PaymentsSchema);

        migrationBuilder.DropTable(
            name: "reconciliation_runs",
            schema: PaymentsSchema);
    }
}
