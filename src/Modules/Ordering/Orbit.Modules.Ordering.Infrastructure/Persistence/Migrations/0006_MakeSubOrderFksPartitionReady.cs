using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Ordering.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class MakeSubOrderFksPartitionReady : Migration
{
    private const string OrderingSchema = "ordering";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.AddUniqueConstraint(
            name: "ak_sub_orders_placed_at_id",
            schema: OrderingSchema,
            table: "sub_orders",
            columns: ["placed_at", "id"]);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "sub_order_placed_at",
            schema: OrderingSchema,
            table: "order_lines",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.Sql(
            """
            UPDATE ordering.order_lines AS ol
            SET sub_order_placed_at = so.placed_at
            FROM ordering.sub_orders AS so
            WHERE so.id = ol.sub_order_id
              AND ol.sub_order_placed_at IS NULL;
            """);

        migrationBuilder.AlterColumn<DateTimeOffset>(
            name: "sub_order_placed_at",
            schema: OrderingSchema,
            table: "order_lines",
            type: "timestamp with time zone",
            nullable: false,
            oldClrType: typeof(DateTimeOffset),
            oldType: "timestamp with time zone",
            oldNullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_order_lines_sub_order_placed_at_id",
            schema: OrderingSchema,
            table: "order_lines",
            columns: ["sub_order_placed_at", "sub_order_id"]);

        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION ordering.fn_sync_order_line_sub_order_placed_at()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $$
            BEGIN
                IF NEW.sub_order_placed_at IS NULL
                   OR (TG_OP = 'UPDATE'
                       AND NEW.sub_order_id IS DISTINCT FROM OLD.sub_order_id
                       AND NEW.sub_order_placed_at IS NOT DISTINCT FROM OLD.sub_order_placed_at) THEN
                    SELECT placed_at
                    INTO NEW.sub_order_placed_at
                    FROM ordering.sub_orders
                    WHERE id = NEW.sub_order_id;
                END IF;
                RETURN NEW;
            END;
            $$;

            DROP TRIGGER IF EXISTS trg_order_lines_sync_sub_order_placed_at ON ordering.order_lines;
            CREATE TRIGGER trg_order_lines_sync_sub_order_placed_at
                BEFORE INSERT OR UPDATE OF sub_order_id, sub_order_placed_at ON ordering.order_lines
                FOR EACH ROW
                EXECUTE FUNCTION ordering.fn_sync_order_line_sub_order_placed_at();
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_order_lines_sub_orders_sub_order_id",
            schema: OrderingSchema,
            table: "order_lines");

        migrationBuilder.AddForeignKey(
            name: "fk_order_lines_sub_order_placed_at_id",
            schema: OrderingSchema,
            table: "order_lines",
            columns: ["sub_order_placed_at", "sub_order_id"],
            principalSchema: OrderingSchema,
            principalTable: "sub_orders",
            principalColumns: ["placed_at", "id"],
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropForeignKey(
            name: "fk_order_lines_sub_order_placed_at_id",
            schema: OrderingSchema,
            table: "order_lines");

        migrationBuilder.AddForeignKey(
            name: "FK_order_lines_sub_orders_sub_order_id",
            schema: OrderingSchema,
            table: "order_lines",
            column: "sub_order_id",
            principalSchema: OrderingSchema,
            principalTable: "sub_orders",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS trg_order_lines_sync_sub_order_placed_at ON ordering.order_lines;
            DROP FUNCTION IF EXISTS ordering.fn_sync_order_line_sub_order_placed_at();
            """);

        migrationBuilder.DropIndex(
            name: "ix_order_lines_sub_order_placed_at_id",
            schema: OrderingSchema,
            table: "order_lines");

        migrationBuilder.DropColumn(
            name: "sub_order_placed_at",
            schema: OrderingSchema,
            table: "order_lines");

        migrationBuilder.DropUniqueConstraint(
            name: "ak_sub_orders_placed_at_id",
            schema: OrderingSchema,
            table: "sub_orders");
    }
}
