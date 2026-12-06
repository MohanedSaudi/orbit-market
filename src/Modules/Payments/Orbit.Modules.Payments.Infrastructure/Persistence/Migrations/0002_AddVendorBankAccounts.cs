using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Payments.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddVendorBankAccounts : Migration
{
    private const string PaymentsSchema = "payments";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "vendor_bank_accounts",
            schema: PaymentsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                account_holder_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                bank_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                iban = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: false),
                swift_bic = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: true),
                currency_code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                last_changed_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                cooling_off_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_vendor_bank_accounts", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ux_vendor_bank_accounts_vendor_id",
            schema: PaymentsSchema,
            table: "vendor_bank_accounts",
            column: "vendor_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_vendor_bank_accounts_cooling_off_until",
            schema: PaymentsSchema,
            table: "vendor_bank_accounts",
            column: "cooling_off_until");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(
            name: "vendor_bank_accounts",
            schema: PaymentsSchema);
    }
}
