using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Ordering.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class Initial : Migration
{
    private const string OrderingSchema = "ordering";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.EnsureSchema(name: OrderingSchema);

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            schema: OrderingSchema,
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
            schema: OrderingSchema,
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
            name: "carts",
            schema: OrderingSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: true),
                guest_token = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_carts", x => x.id);
                table.CheckConstraint("ck_carts_owner_present", "buyer_id IS NOT NULL OR guest_token IS NOT NULL");
            });

        migrationBuilder.CreateTable(
            name: "cart_items",
            schema: OrderingSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                cart_id = table.Column<Guid>(type: "uuid", nullable: false),
                sku_id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false),
                added_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_cart_items", x => x.id);
                table.CheckConstraint("ck_cart_items_quantity_range", "quantity >= 1 AND quantity <= 99");
                table.ForeignKey(
                    name: "FK_cart_items_carts_cart_id",
                    column: x => x.cart_id,
                    principalSchema: OrderingSchema,
                    principalTable: "carts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "order_groups",
            schema: OrderingSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                cart_id = table.Column<Guid>(type: "uuid", nullable: false),
                idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                step = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                grand_total_minor_units = table.Column<long>(type: "bigint", nullable: false),
                grand_total_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                shipping_recipient_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                shipping_phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                shipping_line1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                shipping_line2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                shipping_city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                shipping_governorate_code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                shipping_postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                shipping_country_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                price_snapshot_id = table.Column<Guid>(type: "uuid", nullable: true),
                coupon_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                payment_intent_id = table.Column<Guid>(type: "uuid", nullable: true),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                priced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                stock_reserved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                payment_initiated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                compensation_started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                stock_released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                coupon_reverted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                payment_voided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                rejected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                failure_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                is_expired_failure = table.Column<bool>(type: "boolean", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                reservation_ids = table.Column<string>(type: "jsonb", nullable: false),
                sub_order_ids = table.Column<string>(type: "jsonb", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_order_groups", x => x.id);
                table.CheckConstraint("ck_order_groups_grand_total_non_negative", "grand_total_minor_units >= 0");
            });

        migrationBuilder.CreateTable(
            name: "sub_orders",
            schema: OrderingSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                order_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                shipping_recipient_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                shipping_phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                shipping_line1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                shipping_line2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                shipping_city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                shipping_governorate_code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                shipping_postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                shipping_country_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                shipping_fee_minor_units = table.Column<long>(type: "bigint", nullable: false),
                shipping_fee_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                subtotal_minor_units = table.Column<long>(type: "bigint", nullable: false),
                subtotal_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                total_minor_units = table.Column<long>(type: "bigint", nullable: false),
                total_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                return_window_days = table.Column<int>(type: "integer", nullable: false),
                placed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                packed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                shipped_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                return_window_closes_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cancellation_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                shipment_id = table.Column<Guid>(type: "uuid", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sub_orders", x => x.id);
                table.CheckConstraint("ck_sub_orders_shipping_non_negative", "shipping_fee_minor_units >= 0");
                table.CheckConstraint("ck_sub_orders_subtotal_non_negative", "subtotal_minor_units >= 0");
                table.CheckConstraint("ck_sub_orders_total_non_negative", "total_minor_units >= 0");
                table.CheckConstraint("ck_sub_orders_return_window_positive", "return_window_days >= 1");
            });

        migrationBuilder.CreateTable(
            name: "order_lines",
            schema: OrderingSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                sub_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                sku_id = table.Column<Guid>(type: "uuid", nullable: false),
                sku_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false),
                unit_price_minor_units = table.Column<long>(type: "bigint", nullable: false),
                unit_price_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                gross_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                gross_amount_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                discount_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                discount_amount_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                net_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                net_amount_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                tax_rate = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: false),
                tax_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                tax_amount_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                commission_rate = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: false),
                priced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                is_cancelled = table.Column<bool>(type: "boolean", nullable: false),
                cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cancellation_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_order_lines", x => x.id);
                table.CheckConstraint("ck_order_lines_quantity_positive", "quantity >= 1");
                table.CheckConstraint("ck_order_lines_gross_non_negative", "gross_amount_minor_units >= 0");
                table.CheckConstraint("ck_order_lines_discount_non_negative", "discount_amount_minor_units >= 0");
                table.CheckConstraint("ck_order_lines_net_non_negative", "net_amount_minor_units >= 0");
                table.CheckConstraint("ck_order_lines_tax_rate_valid", "tax_rate >= 0 AND tax_rate < 1");
                table.CheckConstraint("ck_order_lines_commission_rate_valid", "commission_rate >= 0 AND commission_rate <= 1");
                table.ForeignKey(
                    name: "FK_order_lines_sub_orders_sub_order_id",
                    column: x => x.sub_order_id,
                    principalSchema: OrderingSchema,
                    principalTable: "sub_orders",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_quarantined",
            schema: OrderingSchema,
            table: "outbox_messages",
            columns: ["quarantined_at", "event_id"],
            filter: "quarantined_at IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: OrderingSchema,
            table: "outbox_messages",
            columns: ["occurred_at", "event_id"],
            filter: "processed_at IS NULL AND quarantined_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ux_carts_active_buyer",
            schema: OrderingSchema,
            table: "carts",
            column: "buyer_id",
            unique: true,
            filter: "status = 'Active' AND buyer_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_carts_active_guest",
            schema: OrderingSchema,
            table: "carts",
            column: "guest_token",
            unique: true,
            filter: "status = 'Active' AND guest_token IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_carts_status_expires_at",
            schema: OrderingSchema,
            table: "carts",
            columns: ["status", "expires_at"]);

        migrationBuilder.CreateIndex(
            name: "ix_carts_created_at_id",
            schema: OrderingSchema,
            table: "carts",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_cart_items_cart_id_sku_id",
            schema: OrderingSchema,
            table: "cart_items",
            columns: ["cart_id", "sku_id"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_order_groups_idempotency_key",
            schema: OrderingSchema,
            table: "order_groups",
            column: "idempotency_key",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_order_groups_buyer_started_at",
            schema: OrderingSchema,
            table: "order_groups",
            columns: ["buyer_id", "started_at"]);

        migrationBuilder.CreateIndex(
            name: "ix_order_groups_started_at_id",
            schema: OrderingSchema,
            table: "order_groups",
            columns: ["started_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_sub_orders_order_group_id",
            schema: OrderingSchema,
            table: "sub_orders",
            column: "order_group_id");

        migrationBuilder.CreateIndex(
            name: "ix_sub_orders_buyer_placed_at",
            schema: OrderingSchema,
            table: "sub_orders",
            columns: ["buyer_id", "placed_at"]);

        migrationBuilder.CreateIndex(
            name: "ix_sub_orders_store_status_placed_at",
            schema: OrderingSchema,
            table: "sub_orders",
            columns: ["store_id", "status", "placed_at"]);

        migrationBuilder.CreateIndex(
            name: "ix_sub_orders_placed_at_id",
            schema: OrderingSchema,
            table: "sub_orders",
            columns: ["placed_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_order_lines_sub_order_id",
            schema: OrderingSchema,
            table: "order_lines",
            column: "sub_order_id");

        migrationBuilder.CreateIndex(
            name: "ix_order_lines_sku_id",
            schema: OrderingSchema,
            table: "order_lines",
            column: "sku_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "order_lines", schema: OrderingSchema);
        migrationBuilder.DropTable(name: "sub_orders", schema: OrderingSchema);
        migrationBuilder.DropTable(name: "order_groups", schema: OrderingSchema);
        migrationBuilder.DropTable(name: "cart_items", schema: OrderingSchema);
        migrationBuilder.DropTable(name: "carts", schema: OrderingSchema);
        migrationBuilder.DropTable(name: "inbox_messages", schema: OrderingSchema);
        migrationBuilder.DropTable(name: "outbox_messages", schema: OrderingSchema);
    }
}
