using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Pricing.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddPromotionRulesAndPlatformCampaigns : Migration
{
    private const string PricingSchema = "pricing";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "platform_campaigns",
            schema: PricingSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                description = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                funding = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_platform_campaigns", x => x.id);
                table.CheckConstraint("ck_platform_campaigns_window_valid", "ends_at > starts_at");
                table.CheckConstraint("ck_platform_campaigns_vendor_funding", "funding = 'Vendor'");
            });

        migrationBuilder.CreateIndex(
            name: "ix_platform_campaigns_active_created_at",
            schema: PricingSchema,
            table: "platform_campaigns",
            columns: ["is_active", "created_at"]);

        migrationBuilder.AddColumn<Guid>(
            name: "campaign_id",
            schema: PricingSchema,
            table: "promotions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "expired_at",
            schema: PricingSchema,
            table: "promotions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "rule_discount_kind",
            schema: PricingSchema,
            table: "promotions",
            type: "character varying(24)",
            maxLength: 24,
            nullable: false,
            defaultValue: "Percentage");

        migrationBuilder.AddColumn<decimal>(
            name: "rule_percentage",
            schema: PricingSchema,
            table: "promotions",
            type: "numeric(5,2)",
            precision: 5,
            scale: 2,
            nullable: false,
            defaultValue: 10m);

        migrationBuilder.AddColumn<long>(
            name: "rule_amount_minor_units",
            schema: PricingSchema,
            table: "promotions",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "rule_max_discount_minor_units",
            schema: PricingSchema,
            table: "promotions",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "rule_minimum_basket_minor_units",
            schema: PricingSchema,
            table: "promotions",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "rule_buy_quantity",
            schema: PricingSchema,
            table: "promotions",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "rule_get_quantity",
            schema: PricingSchema,
            table: "promotions",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "rule_currency",
            schema: PricingSchema,
            table: "promotions",
            type: "character varying(3)",
            maxLength: 3,
            nullable: false,
            defaultValue: "EGP");

        migrationBuilder.AddColumn<string>(
            name: "rule_funding",
            schema: PricingSchema,
            table: "promotions",
            type: "character varying(16)",
            maxLength: 16,
            nullable: false,
            defaultValue: "Vendor");

        migrationBuilder.AddColumn<string>(
            name: "rule_target_sku_ids",
            schema: PricingSchema,
            table: "promotions",
            type: "jsonb",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.AddCheckConstraint(
            name: "ck_promotions_vendor_funding",
            schema: PricingSchema,
            table: "promotions",
            sql: "rule_funding = 'Vendor'");

        migrationBuilder.AddForeignKey(
            name: "FK_promotions_platform_campaigns_campaign_id",
            schema: PricingSchema,
            table: "promotions",
            column: "campaign_id",
            principalSchema: PricingSchema,
            principalTable: "platform_campaigns",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.CreateIndex(
            name: "ux_promotions_campaign_store",
            schema: PricingSchema,
            table: "promotions",
            columns: ["campaign_id", "store_id"],
            unique: true,
            filter: "campaign_id IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropForeignKey(
            name: "FK_promotions_platform_campaigns_campaign_id",
            schema: PricingSchema,
            table: "promotions");

        migrationBuilder.DropIndex(
            name: "ux_promotions_campaign_store",
            schema: PricingSchema,
            table: "promotions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_promotions_vendor_funding",
            schema: PricingSchema,
            table: "promotions");

        migrationBuilder.DropColumn(name: "campaign_id", schema: PricingSchema, table: "promotions");
        migrationBuilder.DropColumn(name: "expired_at", schema: PricingSchema, table: "promotions");
        migrationBuilder.DropColumn(name: "rule_discount_kind", schema: PricingSchema, table: "promotions");
        migrationBuilder.DropColumn(name: "rule_percentage", schema: PricingSchema, table: "promotions");
        migrationBuilder.DropColumn(name: "rule_amount_minor_units", schema: PricingSchema, table: "promotions");
        migrationBuilder.DropColumn(name: "rule_max_discount_minor_units", schema: PricingSchema, table: "promotions");
        migrationBuilder.DropColumn(name: "rule_minimum_basket_minor_units", schema: PricingSchema, table: "promotions");
        migrationBuilder.DropColumn(name: "rule_buy_quantity", schema: PricingSchema, table: "promotions");
        migrationBuilder.DropColumn(name: "rule_get_quantity", schema: PricingSchema, table: "promotions");
        migrationBuilder.DropColumn(name: "rule_currency", schema: PricingSchema, table: "promotions");
        migrationBuilder.DropColumn(name: "rule_funding", schema: PricingSchema, table: "promotions");
        migrationBuilder.DropColumn(name: "rule_target_sku_ids", schema: PricingSchema, table: "promotions");

        migrationBuilder.DropTable(name: "platform_campaigns", schema: PricingSchema);
    }
}
