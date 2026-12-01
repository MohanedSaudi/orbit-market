using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class Initial : Migration
{
    private const string InventorySchema = "inventory";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.EnsureSchema(name: InventorySchema);

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            schema: InventorySchema,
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
            schema: InventorySchema,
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
            name: "warehouses",
            schema: InventorySchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                is_default = table.Column<bool>(type: "boolean", nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_warehouses", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "stock_items",
            schema: InventorySchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                sku_id = table.Column<Guid>(type: "uuid", nullable: false),
                warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                sku_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                on_hand = table.Column<int>(type: "integer", nullable: false),
                reserved = table.Column<int>(type: "integer", nullable: false),
                low_stock_threshold = table.Column<int>(type: "integer", nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_stock_items", x => x.id);
                table.CheckConstraint("ck_stock_items_available_non_negative", "on_hand >= reserved");
                table.CheckConstraint("ck_stock_items_low_stock_threshold_non_negative", "low_stock_threshold >= 0");
                table.CheckConstraint("ck_stock_items_on_hand_non_negative", "on_hand >= 0");
                table.CheckConstraint("ck_stock_items_reserved_non_negative", "reserved >= 0");
            });

        migrationBuilder.CreateTable(
            name: "reservations",
            schema: InventorySchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                order_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                committed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                expired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                release_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_reservations", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "stock_adjustments",
            schema: InventorySchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                stock_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                delta = table.Column<int>(type: "integer", nullable: false),
                on_hand_before = table.Column<int>(type: "integer", nullable: false),
                on_hand_after = table.Column<int>(type: "integer", nullable: false),
                reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                reference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_stock_adjustments", x => x.id);
                table.ForeignKey(
                    name: "FK_stock_adjustments_stock_items_stock_item_id",
                    column: x => x.stock_item_id,
                    principalSchema: InventorySchema,
                    principalTable: "stock_items",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "reservation_lines",
            schema: InventorySchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                stock_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                sku_id = table.Column<Guid>(type: "uuid", nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_reservation_lines", x => x.id);
                table.CheckConstraint("ck_reservation_lines_quantity_positive", "quantity > 0");
                table.ForeignKey(
                    name: "FK_reservation_lines_reservations_reservation_id",
                    column: x => x.reservation_id,
                    principalSchema: InventorySchema,
                    principalTable: "reservations",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_quarantined",
            schema: InventorySchema,
            table: "outbox_messages",
            columns: ["quarantined_at", "event_id"],
            filter: "quarantined_at IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: InventorySchema,
            table: "outbox_messages",
            columns: ["occurred_at", "event_id"],
            filter: "processed_at IS NULL AND quarantined_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_warehouses_created_at_id",
            schema: InventorySchema,
            table: "warehouses",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_warehouses_store_id_code",
            schema: InventorySchema,
            table: "warehouses",
            columns: ["store_id", "code"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_stock_items_created_at_id",
            schema: InventorySchema,
            table: "stock_items",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_stock_items_store_id_sku_id",
            schema: InventorySchema,
            table: "stock_items",
            columns: ["store_id", "sku_id"]);

        migrationBuilder.CreateIndex(
            name: "ux_stock_items_sku_id_warehouse_id",
            schema: InventorySchema,
            table: "stock_items",
            columns: ["sku_id", "warehouse_id"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_stock_adjustments_stock_item_id_occurred_at",
            schema: InventorySchema,
            table: "stock_adjustments",
            columns: ["stock_item_id", "occurred_at"]);

        migrationBuilder.CreateIndex(
            name: "ix_reservations_active_expires_at",
            schema: InventorySchema,
            table: "reservations",
            column: "expires_at",
            filter: "status = 'Active'");

        migrationBuilder.CreateIndex(
            name: "ix_reservations_created_at_id",
            schema: InventorySchema,
            table: "reservations",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_reservations_order_group_id",
            schema: InventorySchema,
            table: "reservations",
            column: "order_group_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_reservation_lines_reservation_id_sku_id",
            schema: InventorySchema,
            table: "reservation_lines",
            columns: ["reservation_id", "sku_id"],
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "reservation_lines", schema: InventorySchema);
        migrationBuilder.DropTable(name: "stock_adjustments", schema: InventorySchema);
        migrationBuilder.DropTable(name: "reservations", schema: InventorySchema);
        migrationBuilder.DropTable(name: "stock_items", schema: InventorySchema);
        migrationBuilder.DropTable(name: "warehouses", schema: InventorySchema);
        migrationBuilder.DropTable(name: "inbox_messages", schema: InventorySchema);
        migrationBuilder.DropTable(name: "outbox_messages", schema: InventorySchema);
    }
}
