using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Payments.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddDisputesAndSupportRefunds : Migration
{
    private const string PaymentsSchema = "payments";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "chargebacks",
            schema: PaymentsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                payment_intent_id = table.Column<Guid>(type: "uuid", nullable: false),
                order_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                sub_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                provider_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                provider_dispute_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                disputed_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                reason_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                hold_journal_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                evidence_due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                evidence_submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_chargebacks", x => x.id);
                table.CheckConstraint("ck_chargebacks_disputed_amount_positive", "disputed_amount_minor_units > 0");
            });

        migrationBuilder.CreateTable(
            name: "chargeback_evidences",
            schema: PaymentsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                chargeback_id = table.Column<Guid>(type: "uuid", nullable: false),
                evidence_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                summary = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                document_uri = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                submitted_by = table.Column<Guid>(type: "uuid", nullable: false),
                submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_chargeback_evidences", x => x.id);
                table.ForeignKey(
                    name: "FK_chargeback_evidences_chargebacks_chargeback_id",
                    column: x => x.chargeback_id,
                    principalSchema: PaymentsSchema,
                    principalTable: "chargebacks",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "support_refund_requests",
            schema: PaymentsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                payment_intent_id = table.Column<Guid>(type: "uuid", nullable: false),
                order_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                sub_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                refund_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                agent_limit_minor_units = table.Column<long>(type: "bigint", nullable: false),
                agent_limit_currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                funding_source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                requested_by_role = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                approved_by_role = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                rejected_by = table.Column<Guid>(type: "uuid", nullable: true),
                rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                rejected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                refund_journal_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                refund_provider_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                refund_provider_transaction_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_support_refund_requests", x => x.id);
                table.CheckConstraint("ck_support_refund_requests_amount_positive", "refund_amount_minor_units > 0");
                table.CheckConstraint("ck_support_refund_requests_agent_limit_non_negative", "agent_limit_minor_units >= 0");
            });

        migrationBuilder.CreateTable(
            name: "support_refund_audit_entries",
            schema: PaymentsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                support_refund_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                actor_role = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                funding_source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_support_refund_audit_entries", x => x.id);
                table.ForeignKey(
                    name: "FK_support_refund_audit_entries_support_refund_requests_suppor~",
                    column: x => x.support_refund_request_id,
                    principalSchema: PaymentsSchema,
                    principalTable: "support_refund_requests",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ux_chargebacks_provider_dispute",
            schema: PaymentsSchema,
            table: "chargebacks",
            columns: ["provider_name", "provider_dispute_id"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_chargebacks_payment_intent_id",
            schema: PaymentsSchema,
            table: "chargebacks",
            column: "payment_intent_id");

        migrationBuilder.CreateIndex(
            name: "ix_chargebacks_sub_order_id",
            schema: PaymentsSchema,
            table: "chargebacks",
            column: "sub_order_id");

        migrationBuilder.CreateIndex(
            name: "ix_chargebacks_opened_at_id",
            schema: PaymentsSchema,
            table: "chargebacks",
            columns: ["opened_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_chargeback_evidences_chargeback_id",
            schema: PaymentsSchema,
            table: "chargeback_evidences",
            column: "chargeback_id");

        migrationBuilder.CreateIndex(
            name: "ix_support_refund_requests_sub_order_id",
            schema: PaymentsSchema,
            table: "support_refund_requests",
            column: "sub_order_id");

        migrationBuilder.CreateIndex(
            name: "ix_support_refund_requests_created_at_id",
            schema: PaymentsSchema,
            table: "support_refund_requests",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_support_refund_audit_entries_request_occurred_at",
            schema: PaymentsSchema,
            table: "support_refund_audit_entries",
            columns: ["support_refund_request_id", "occurred_at"]);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "support_refund_audit_entries", schema: PaymentsSchema);
        migrationBuilder.DropTable(name: "support_refund_requests", schema: PaymentsSchema);
        migrationBuilder.DropTable(name: "chargeback_evidences", schema: PaymentsSchema);
        migrationBuilder.DropTable(name: "chargebacks", schema: PaymentsSchema);
    }
}
