using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Pricing.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddCouponsAndPromotions : Migration
{
    private const string PricingSchema = "pricing";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "coupons",
            schema: PricingSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                discount_kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                percentage = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                fixed_amount_minor_units = table.Column<long>(type: "bigint", nullable: true),
                fixed_amount_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                max_discount_minor_units = table.Column<long>(type: "bigint", nullable: true),
                max_discount_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                minimum_basket_minor_units = table.Column<long>(type: "bigint", nullable: true),
                minimum_basket_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                global_cap = table.Column<int>(type: "integer", nullable: true),
                per_user_limit = table.Column<int>(type: "integer", nullable: false),
                starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                used_count = table.Column<int>(type: "integer", nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                is_stackable = table.Column<bool>(type: "boolean", nullable: false),
                allow_flash_sale_items = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_coupons", x => x.id);
                table.CheckConstraint("ck_coupons_used_count_non_negative", "used_count >= 0");
                table.CheckConstraint("ck_coupons_global_cap_valid", "global_cap IS NULL OR (global_cap > 0 AND used_count <= global_cap)");
                table.CheckConstraint("ck_coupons_per_user_limit_positive", "per_user_limit > 0");
                table.CheckConstraint("ck_coupons_window_valid", "ends_at > starts_at");
            });

        migrationBuilder.CreateTable(
            name: "coupon_user_usages",
            schema: PricingSchema,
            columns: table => new
            {
                coupon_id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                used_count = table.Column<int>(type: "integer", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_coupon_user_usages", x => new { x.coupon_id, x.buyer_id });
                table.CheckConstraint("ck_coupon_user_usages_used_count_non_negative", "used_count >= 0");
                table.ForeignKey(
                    name: "FK_coupon_user_usages_coupons_coupon_id",
                    column: x => x.coupon_id,
                    principalSchema: PricingSchema,
                    principalTable: "coupons",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "coupon_redemptions",
            schema: PricingSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                coupon_id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                coupon_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                order_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                discount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                discount_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                redeemed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                reverted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                revert_reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_coupon_redemptions", x => x.id);
                table.CheckConstraint("ck_coupon_redemptions_discount_non_negative", "discount_minor_units >= 0");
                table.ForeignKey(
                    name: "FK_coupon_redemptions_coupons_coupon_id",
                    column: x => x.coupon_id,
                    principalSchema: PricingSchema,
                    principalTable: "coupons",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "promotions",
            schema: PricingSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                stage = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                stacking_group = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                priority = table.Column<int>(type: "integer", nullable: false),
                starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                total_budget_minor_units = table.Column<long>(type: "bigint", nullable: true),
                spent_budget_minor_units = table.Column<long>(type: "bigint", nullable: false),
                budget_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                allows_coupon_stacking = table.Column<bool>(type: "boolean", nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_promotions", x => x.id);
                table.CheckConstraint("ck_promotions_spent_non_negative", "spent_budget_minor_units >= 0");
                table.CheckConstraint(
                    "ck_promotions_total_budget_valid",
                    "total_budget_minor_units IS NULL OR (total_budget_minor_units > 0 AND spent_budget_minor_units <= total_budget_minor_units)");
                table.CheckConstraint("ck_promotions_window_valid", "ends_at > starts_at");
            });

        migrationBuilder.CreateTable(
            name: "promotion_budget_usages",
            schema: PricingSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                promotion_id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                order_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                amount_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                reserved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                reverted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                revert_reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_promotion_budget_usages", x => x.id);
                table.CheckConstraint("ck_promotion_budget_usages_amount_positive", "amount_minor_units > 0");
                table.ForeignKey(
                    name: "FK_promotion_budget_usages_promotions_promotion_id",
                    column: x => x.promotion_id,
                    principalSchema: PricingSchema,
                    principalTable: "promotions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ux_coupons_store_code",
            schema: PricingSchema,
            table: "coupons",
            columns: ["store_id", "code"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_coupons_created_at_id",
            schema: PricingSchema,
            table: "coupons",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_coupon_redemptions_coupon_order_group",
            schema: PricingSchema,
            table: "coupon_redemptions",
            columns: ["coupon_id", "order_group_id"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_coupon_redemptions_order_group_status",
            schema: PricingSchema,
            table: "coupon_redemptions",
            columns: ["order_group_id", "status"]);

        migrationBuilder.CreateIndex(
            name: "ix_coupon_redemptions_coupon_buyer",
            schema: PricingSchema,
            table: "coupon_redemptions",
            columns: ["coupon_id", "buyer_id"]);

        migrationBuilder.CreateIndex(
            name: "ix_promotions_store_active",
            schema: PricingSchema,
            table: "promotions",
            columns: ["store_id", "is_active"]);

        migrationBuilder.CreateIndex(
            name: "ix_promotions_created_at_id",
            schema: PricingSchema,
            table: "promotions",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_promotion_budget_usages_promotion_order_group",
            schema: PricingSchema,
            table: "promotion_budget_usages",
            columns: ["promotion_id", "order_group_id"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_promotion_budget_usages_order_group_status",
            schema: PricingSchema,
            table: "promotion_budget_usages",
            columns: ["order_group_id", "status"]);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "promotion_budget_usages", schema: PricingSchema);
        migrationBuilder.DropTable(name: "promotions", schema: PricingSchema);
        migrationBuilder.DropTable(name: "coupon_redemptions", schema: PricingSchema);
        migrationBuilder.DropTable(name: "coupon_user_usages", schema: PricingSchema);
        migrationBuilder.DropTable(name: "coupons", schema: PricingSchema);
    }
}
