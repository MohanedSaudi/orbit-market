using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Payments.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddPaymentPurposeAndStoreId : Migration
{
    private const string PaymentsSchema = "payments";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.AddColumn<string>(
            name: "purpose",
            schema: PaymentsSchema,
            table: "payment_intents",
            type: "character varying(32)",
            maxLength: 32,
            nullable: false,
            defaultValue: "OrderCheckout");

        migrationBuilder.AddColumn<Guid>(
            name: "store_id",
            schema: PaymentsSchema,
            table: "payment_intents",
            type: "uuid",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropColumn(
            name: "store_id",
            schema: PaymentsSchema,
            table: "payment_intents");

        migrationBuilder.DropColumn(
            name: "purpose",
            schema: PaymentsSchema,
            table: "payment_intents");
    }
}
