using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Pricing.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class Initial : Migration
{
    private const string PricingSchema = "pricing";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.EnsureSchema(name: PricingSchema);

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            schema: PricingSchema,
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
            schema: PricingSchema,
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
            name: "price_lists",
            schema: PricingSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                is_default = table.Column<bool>(type: "boolean", nullable: false),
                flat_shipping_minor_units = table.Column<long>(type: "bigint", nullable: false),
                flat_shipping_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_price_lists", x => x.id);
                table.CheckConstraint("ck_price_lists_flat_shipping_non_negative", "flat_shipping_minor_units >= 0");
            });

        migrationBuilder.CreateTable(
            name: "price_entries",
            schema: PricingSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                price_list_id = table.Column<Guid>(type: "uuid", nullable: false),
                sku_id = table.Column<Guid>(type: "uuid", nullable: false),
                category_id = table.Column<Guid>(type: "uuid", nullable: false),
                sku_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                unit_price_minor_units = table.Column<long>(type: "bigint", nullable: false),
                unit_price_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                tax_rate = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: false),
                is_priced = table.Column<bool>(type: "boolean", nullable: false),
                effective_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                effective_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_price_entries", x => x.id);
                table.CheckConstraint("ck_price_entries_unit_price_non_negative", "unit_price_minor_units >= 0");
                table.CheckConstraint("ck_price_entries_tax_rate_valid", "tax_rate >= 0 AND tax_rate < 1");
                table.ForeignKey(
                    name: "FK_price_entries_price_lists_price_list_id",
                    column: x => x.price_list_id,
                    principalSchema: PricingSchema,
                    principalTable: "price_lists",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_quarantined",
            schema: PricingSchema,
            table: "outbox_messages",
            columns: ["quarantined_at", "event_id"],
            filter: "quarantined_at IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: PricingSchema,
            table: "outbox_messages",
            columns: ["occurred_at", "event_id"],
            filter: "processed_at IS NULL AND quarantined_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_price_lists_created_at_id",
            schema: PricingSchema,
            table: "price_lists",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_price_lists_store_default",
            schema: PricingSchema,
            table: "price_lists",
            column: "store_id",
            unique: true,
            filter: "is_default = true");

        migrationBuilder.CreateIndex(
            name: "ix_price_entries_sku_id",
            schema: PricingSchema,
            table: "price_entries",
            column: "sku_id");

        migrationBuilder.CreateIndex(
            name: "ux_price_entries_price_list_id_sku_id",
            schema: PricingSchema,
            table: "price_entries",
            columns: ["price_list_id", "sku_id"],
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "price_entries", schema: PricingSchema);
        migrationBuilder.DropTable(name: "price_lists", schema: PricingSchema);
        migrationBuilder.DropTable(name: "inbox_messages", schema: PricingSchema);
        migrationBuilder.DropTable(name: "outbox_messages", schema: PricingSchema);
    }
}
