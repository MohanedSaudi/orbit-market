using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Ads.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddAdClicksAndDedup : Migration
{
    private const string AdsSchema = "ads";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "ad_clicks",
            schema: AdsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                auction_id = table.Column<Guid>(type: "uuid", nullable: false),
                campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                product_id = table.Column<Guid>(type: "uuid", nullable: false),
                slot_position = table.Column<int>(type: "integer", nullable: false),
                session_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ip_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                validity = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                invalid_reason = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                charged_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                charged_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                settlement_batch_id = table.Column<Guid>(type: "uuid", nullable: true),
                settled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ad_clicks", x => x.id);
                table.CheckConstraint("ck_ad_clicks_slot_position_positive", "slot_position >= 1");
                table.CheckConstraint("ck_ad_clicks_charged_non_negative", "charged_amount_minor_units >= 0");
            });

        migrationBuilder.CreateTable(
            name: "click_dedup_keys",
            schema: AdsSchema,
            columns: table => new
            {
                dedup_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_click_dedup_keys", x => x.dedup_key);
            });

        migrationBuilder.CreateIndex(
            name: "ix_ad_clicks_campaign_occurred_at_id",
            schema: AdsSchema,
            table: "ad_clicks",
            columns: ["campaign_id", "occurred_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_ad_clicks_unsettled_valid",
            schema: AdsSchema,
            table: "ad_clicks",
            columns: ["campaign_id", "occurred_at", "id"],
            filter: "validity = 'Valid' AND settlement_batch_id IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_click_dedup_keys_expires_at",
            schema: AdsSchema,
            table: "click_dedup_keys",
            column: "expires_at");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(
            name: "click_dedup_keys",
            schema: AdsSchema);

        migrationBuilder.DropTable(
            name: "ad_clicks",
            schema: AdsSchema);
    }
}
