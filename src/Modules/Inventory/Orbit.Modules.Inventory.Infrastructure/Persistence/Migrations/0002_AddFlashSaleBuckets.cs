using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddFlashSaleBuckets : Migration
{
    private const string InventorySchema = "inventory";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.AddColumn<Guid>(
            name: "flash_sale_bucket_id",
            schema: InventorySchema,
            table: "reservation_lines",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "flash_sale_rule_id",
            schema: InventorySchema,
            table: "reservation_lines",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "flash_sale_rules",
            schema: InventorySchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                stock_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                sku_id = table.Column<Guid>(type: "uuid", nullable: false),
                max_per_buyer = table.Column<int>(type: "integer", nullable: false),
                total_allocated = table.Column<int>(type: "integer", nullable: false),
                bucket_count = table.Column<int>(type: "integer", nullable: false),
                starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_flash_sale_rules", x => x.id);
                table.CheckConstraint("ck_flash_sale_rules_bucket_count_range", "bucket_count >= 1 AND bucket_count <= 64");
                table.CheckConstraint("ck_flash_sale_rules_max_per_buyer_positive", "max_per_buyer >= 1");
                table.CheckConstraint("ck_flash_sale_rules_total_allocated_positive", "total_allocated >= 1");
                table.CheckConstraint("ck_flash_sale_rules_valid_window", "ends_at > starts_at");
                table.ForeignKey(
                    name: "FK_flash_sale_rules_stock_items_stock_item_id",
                    column: x => x.stock_item_id,
                    principalSchema: InventorySchema,
                    principalTable: "stock_items",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "flash_sale_buckets",
            schema: InventorySchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                flash_sale_rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                sku_id = table.Column<Guid>(type: "uuid", nullable: false),
                bucket_index = table.Column<int>(type: "integer", nullable: false),
                allocated = table.Column<int>(type: "integer", nullable: false),
                reserved = table.Column<int>(type: "integer", nullable: false),
                committed = table.Column<int>(type: "integer", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_flash_sale_buckets", x => x.id);
                table.CheckConstraint("ck_flash_sale_buckets_allocated_non_negative", "allocated >= 0");
                table.CheckConstraint("ck_flash_sale_buckets_capacity", "reserved + committed <= allocated");
                table.CheckConstraint("ck_flash_sale_buckets_committed_non_negative", "committed >= 0");
                table.CheckConstraint("ck_flash_sale_buckets_index_non_negative", "bucket_index >= 0");
                table.CheckConstraint("ck_flash_sale_buckets_reserved_non_negative", "reserved >= 0");
                table.ForeignKey(
                    name: "FK_flash_sale_buckets_flash_sale_rules_flash_sale_rule_id",
                    column: x => x.flash_sale_rule_id,
                    principalSchema: InventorySchema,
                    principalTable: "flash_sale_rules",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "flash_sale_buyer_usages",
            schema: InventorySchema,
            columns: table => new
            {
                flash_sale_rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                reserved_quantity = table.Column<int>(type: "integer", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_flash_sale_buyer_usages", x => new { x.flash_sale_rule_id, x.buyer_id });
                table.CheckConstraint("ck_flash_sale_buyer_usages_reserved_non_negative", "reserved_quantity >= 0");
                table.ForeignKey(
                    name: "FK_flash_sale_buyer_usages_flash_sale_rules_flash_sale_rule_id",
                    column: x => x.flash_sale_rule_id,
                    principalSchema: InventorySchema,
                    principalTable: "flash_sale_rules",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ux_flash_sale_buckets_rule_id_bucket_index",
            schema: InventorySchema,
            table: "flash_sale_buckets",
            columns: ["flash_sale_rule_id", "bucket_index"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_flash_sale_rules_created_at_id",
            schema: InventorySchema,
            table: "flash_sale_rules",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_flash_sale_rules_sku_id_active_window",
            schema: InventorySchema,
            table: "flash_sale_rules",
            columns: ["sku_id", "starts_at", "ends_at"],
            filter: "is_active = TRUE");

        migrationBuilder.CreateIndex(
            name: "IX_flash_sale_rules_stock_item_id",
            schema: InventorySchema,
            table: "flash_sale_rules",
            column: "stock_item_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(
            name: "flash_sale_buckets",
            schema: InventorySchema);

        migrationBuilder.DropTable(
            name: "flash_sale_buyer_usages",
            schema: InventorySchema);

        migrationBuilder.DropTable(
            name: "flash_sale_rules",
            schema: InventorySchema);

        migrationBuilder.DropColumn(
            name: "flash_sale_bucket_id",
            schema: InventorySchema,
            table: "reservation_lines");

        migrationBuilder.DropColumn(
            name: "flash_sale_rule_id",
            schema: InventorySchema,
            table: "reservation_lines");
    }
}
