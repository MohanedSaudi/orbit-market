using Microsoft.EntityFrameworkCore.Migrations;

using Orbit.Modules.Payments.Infrastructure.Ledger;

namespace Orbit.Modules.Payments.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class Initial : Migration
{
    private const string PaymentsSchema = "payments";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.EnsureSchema(name: PaymentsSchema);

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            schema: PaymentsSchema,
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
            schema: PaymentsSchema,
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
            name: "payment_intents",
            schema: PaymentsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                order_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                authorized_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                authorized_currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                captured_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                captured_currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                refunded_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                refunded_currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                capture_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                payment_method = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                provider_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                provider_transaction_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                failure_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                authorized_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                captured_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                voided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                failed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_payment_intents", x => x.id);
                table.CheckConstraint("ck_payment_intents_amount_positive", "amount_minor_units > 0");
                table.CheckConstraint("ck_payment_intents_authorized_non_negative", "authorized_amount_minor_units >= 0");
                table.CheckConstraint("ck_payment_intents_captured_bounds", "captured_amount_minor_units >= 0 AND captured_amount_minor_units <= authorized_amount_minor_units");
                table.CheckConstraint("ck_payment_intents_refunded_bounds", "refunded_amount_minor_units >= 0 AND refunded_amount_minor_units <= captured_amount_minor_units");
            });

        migrationBuilder.CreateTable(
            name: "ledger_accounts",
            schema: PaymentsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                code = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                account_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ledger_accounts", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "journal_entries",
            schema: PaymentsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                reference_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                reference_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                reversed_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_journal_entries", x => x.id);
                table.ForeignKey(
                    name: "FK_journal_entries_journal_entries_reversed_entry_id",
                    column: x => x.reversed_entry_id,
                    principalSchema: PaymentsSchema,
                    principalTable: "journal_entries",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "journal_lines",
            schema: PaymentsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                journal_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                ledger_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                debit_minor_units = table.Column<long>(type: "bigint", nullable: false),
                credit_minor_units = table.Column<long>(type: "bigint", nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                memo = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_journal_lines", x => x.id);
                table.CheckConstraint(
                    "ck_journal_lines_single_sided_positive",
                    "(debit_minor_units > 0 AND credit_minor_units = 0) OR (credit_minor_units > 0 AND debit_minor_units = 0)");
                table.ForeignKey(
                    name: "FK_journal_lines_journal_entries_journal_entry_id",
                    column: x => x.journal_entry_id,
                    principalSchema: PaymentsSchema,
                    principalTable: "journal_entries",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_journal_lines_ledger_accounts_ledger_account_id",
                    column: x => x.ledger_account_id,
                    principalSchema: PaymentsSchema,
                    principalTable: "ledger_accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_quarantined",
            schema: PaymentsSchema,
            table: "outbox_messages",
            columns: ["quarantined_at", "event_id"],
            filter: "quarantined_at IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: PaymentsSchema,
            table: "outbox_messages",
            columns: ["occurred_at", "event_id"],
            filter: "processed_at IS NULL AND quarantined_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ux_payment_intents_idempotency_key",
            schema: PaymentsSchema,
            table: "payment_intents",
            column: "idempotency_key",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_payment_intents_order_group_id",
            schema: PaymentsSchema,
            table: "payment_intents",
            column: "order_group_id");

        migrationBuilder.CreateIndex(
            name: "ix_payment_intents_created_at_id",
            schema: PaymentsSchema,
            table: "payment_intents",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_ledger_accounts_code",
            schema: PaymentsSchema,
            table: "ledger_accounts",
            column: "code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_ledger_accounts_owner_type_currency",
            schema: PaymentsSchema,
            table: "ledger_accounts",
            columns: ["owner_id", "account_type", "currency_code"]);

        migrationBuilder.CreateIndex(
            name: "ux_journal_entries_idempotency_key",
            schema: PaymentsSchema,
            table: "journal_entries",
            column: "idempotency_key",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_journal_entries_reversed_entry_id",
            schema: PaymentsSchema,
            table: "journal_entries",
            column: "reversed_entry_id",
            unique: true,
            filter: "reversed_entry_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_journal_entries_reference",
            schema: PaymentsSchema,
            table: "journal_entries",
            columns: ["reference_type", "reference_id"]);

        migrationBuilder.CreateIndex(
            name: "ix_journal_entries_posted_at_id",
            schema: PaymentsSchema,
            table: "journal_entries",
            columns: ["posted_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_journal_lines_journal_entry_id",
            schema: PaymentsSchema,
            table: "journal_lines",
            column: "journal_entry_id");

        migrationBuilder.CreateIndex(
            name: "ix_journal_lines_account_entry",
            schema: PaymentsSchema,
            table: "journal_lines",
            columns: ["ledger_account_id", "journal_entry_id"]);

        migrationBuilder.Sql(BalanceCheckTriggerSql.LoadUpSql());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(BalanceCheckTriggerSql.DropSql);

        migrationBuilder.DropTable(name: "journal_lines", schema: PaymentsSchema);
        migrationBuilder.DropTable(name: "journal_entries", schema: PaymentsSchema);
        migrationBuilder.DropTable(name: "ledger_accounts", schema: PaymentsSchema);
        migrationBuilder.DropTable(name: "payment_intents", schema: PaymentsSchema);
        migrationBuilder.DropTable(name: "inbox_messages", schema: PaymentsSchema);
        migrationBuilder.DropTable(name: "outbox_messages", schema: PaymentsSchema);
    }
}
