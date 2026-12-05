using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Fulfillment.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class Initial : Migration
{
    private const string FulfillmentSchema = "fulfillment";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.EnsureSchema(name: FulfillmentSchema);

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            schema: FulfillmentSchema,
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
            schema: FulfillmentSchema,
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
            name: "pending_shipments",
            schema: FulfillmentSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                sub_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                order_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                recipient_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                recipient_phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                address_line1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                address_line2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                address_city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                address_governorate_code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                address_postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                address_country_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                source_event_id = table.Column<Guid>(type: "uuid", nullable: false),
                source_aggregate_version = table.Column<long>(type: "bigint", nullable: false),
                confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                materialized_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                booked_shipment_id = table.Column<Guid>(type: "uuid", nullable: true),
                booked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_pending_shipments", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "shipments",
            schema: FulfillmentSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                sub_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                direction = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                carrier_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                tracking_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                failed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                return_received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_shipments", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "shipment_tracking_events",
            schema: FulfillmentSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                external_event_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                reported_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                location = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_shipment_tracking_events", x => x.id);
                table.ForeignKey(
                    name: "FK_shipment_tracking_events_shipments_shipment_id",
                    column: x => x.shipment_id,
                    principalSchema: FulfillmentSchema,
                    principalTable: "shipments",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: FulfillmentSchema,
            table: "outbox_messages",
            columns: ["occurred_at", "event_id"],
            filter: "processed_at IS NULL AND quarantined_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_quarantined",
            schema: FulfillmentSchema,
            table: "outbox_messages",
            columns: ["quarantined_at", "event_id"],
            filter: "quarantined_at IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_pending_shipments_sub_order",
            schema: FulfillmentSchema,
            table: "pending_shipments",
            column: "sub_order_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_pending_shipments_store_materialized",
            schema: FulfillmentSchema,
            table: "pending_shipments",
            columns: ["store_id", "materialized_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_shipments_carrier_tracking",
            schema: FulfillmentSchema,
            table: "shipments",
            columns: ["carrier_code", "tracking_number"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_shipments_sub_order_direction",
            schema: FulfillmentSchema,
            table: "shipments",
            columns: ["sub_order_id", "direction"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_shipments_store_created_id",
            schema: FulfillmentSchema,
            table: "shipments",
            columns: ["store_id", "created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_shipment_tracking_events_shipment_event",
            schema: FulfillmentSchema,
            table: "shipment_tracking_events",
            columns: ["shipment_id", "external_event_id"],
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "shipment_tracking_events", schema: FulfillmentSchema);
        migrationBuilder.DropTable(name: "shipments", schema: FulfillmentSchema);
        migrationBuilder.DropTable(name: "pending_shipments", schema: FulfillmentSchema);
        migrationBuilder.DropTable(name: "outbox_messages", schema: FulfillmentSchema);
        migrationBuilder.DropTable(name: "inbox_messages", schema: FulfillmentSchema);
    }
}
