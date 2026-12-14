using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Ordering.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddLineMinCommissionFee : Migration
{
    private const string OrderingSchema = "ordering";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.AddColumn<long>(
            name: "min_item_commission_fee_minor_units",
            schema: OrderingSchema,
            table: "order_lines",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddCheckConstraint(
            name: "ck_order_lines_min_item_commission_fee_non_negative",
            schema: OrderingSchema,
            table: "order_lines",
            sql: "min_item_commission_fee_minor_units >= 0");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropCheckConstraint(
            name: "ck_order_lines_min_item_commission_fee_non_negative",
            schema: OrderingSchema,
            table: "order_lines");

        migrationBuilder.DropColumn(
            name: "min_item_commission_fee_minor_units",
            schema: OrderingSchema,
            table: "order_lines");
    }
}
