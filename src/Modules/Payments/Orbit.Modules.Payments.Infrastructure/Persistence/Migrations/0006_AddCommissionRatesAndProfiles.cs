using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Payments.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddCommissionRatesAndProfiles : Migration
{
    private const string PaymentsSchema = "payments";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "category_commission_rates",
            schema: PaymentsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                category_id = table.Column<Guid>(type: "uuid", nullable: false),
                category_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                base_rate = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: false),
                min_item_fee_minor_units = table.Column<long>(type: "bigint", nullable: false),
                min_item_fee_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                updated_by = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_category_commission_rates", x => x.id);
                table.CheckConstraint("ck_category_commission_rates_base_rate", "base_rate >= 0 AND base_rate <= 1");
                table.CheckConstraint("ck_category_commission_rates_min_item_fee", "min_item_fee_minor_units >= 0");
            });

        migrationBuilder.CreateTable(
            name: "vendor_commission_profiles",
            schema: PaymentsSchema,
            columns: table => new
            {
                vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                current_tier = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                tier_reduction_rate = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: false, defaultValue: 0m),
                tier_source_aggregate_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                current_plan = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                plan_reduction_rate = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: false, defaultValue: 0m),
                plan_source_aggregate_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_vendor_commission_profiles", x => x.vendor_id);
                table.CheckConstraint(
                    "ck_vendor_commission_profiles_tier_reduction",
                    "tier_reduction_rate >= 0 AND tier_reduction_rate <= 1");
                table.CheckConstraint(
                    "ck_vendor_commission_profiles_plan_reduction",
                    "plan_reduction_rate >= 0 AND plan_reduction_rate <= 1");
            });

        migrationBuilder.CreateIndex(
            name: "ux_category_commission_rates_category_id",
            schema: PaymentsSchema,
            table: "category_commission_rates",
            column: "category_id",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "vendor_commission_profiles", schema: PaymentsSchema);
        migrationBuilder.DropTable(name: "category_commission_rates", schema: PaymentsSchema);
    }
}
