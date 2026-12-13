using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddReturnInspectionsAndDamagedStock : Migration
{
    private const string InventorySchema = "inventory";
    private static readonly string[] StoreCreatedAtColumns = ["store_id", "created_at"];
    private static readonly string[] StoreRecordedAtColumns = ["store_id", "recorded_at"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "return_inspections",
            schema: InventorySchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                sub_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                stock_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                sku_id = table.Column<Guid>(type: "uuid", nullable: true),
                quantity = table.Column<int>(type: "integer", nullable: true),
                condition = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                inspected_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                inspected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_return_inspections", x => x.id);
                table.CheckConstraint("ck_return_inspections_quantity_positive", "quantity IS NULL OR quantity > 0");
            });

        migrationBuilder.CreateTable(
            name: "damaged_stock",
            schema: InventorySchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                inspection_result_id = table.Column<Guid>(type: "uuid", nullable: false),
                stock_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                sku_id = table.Column<Guid>(type: "uuid", nullable: false),
                warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                sub_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false),
                notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                recorded_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_damaged_stock", x => x.id);
                table.CheckConstraint("ck_damaged_stock_quantity_positive", "quantity > 0");
            });

        migrationBuilder.CreateIndex(
            name: "ux_return_inspections_shipment_id",
            schema: InventorySchema,
            table: "return_inspections",
            column: "shipment_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_return_inspections_sub_order_id",
            schema: InventorySchema,
            table: "return_inspections",
            column: "sub_order_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_return_inspections_store_id_created_at",
            schema: InventorySchema,
            table: "return_inspections",
            columns: StoreCreatedAtColumns);

        migrationBuilder.CreateIndex(
            name: "ux_damaged_stock_inspection_result_id",
            schema: InventorySchema,
            table: "damaged_stock",
            column: "inspection_result_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_damaged_stock_store_id_recorded_at",
            schema: InventorySchema,
            table: "damaged_stock",
            columns: StoreRecordedAtColumns);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(
            name: "damaged_stock",
            schema: InventorySchema);

        migrationBuilder.DropTable(
            name: "return_inspections",
            schema: InventorySchema);
    }
}
