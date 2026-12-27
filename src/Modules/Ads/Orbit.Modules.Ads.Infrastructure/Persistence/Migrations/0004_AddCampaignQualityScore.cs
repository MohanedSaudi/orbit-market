using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Ads.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddCampaignQualityScore : Migration
{
    private const string AdsSchema = "ads";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.AddColumn<decimal>(
            name: "quality_score",
            schema: AdsSchema,
            table: "campaigns",
            type: "numeric(5,4)",
            precision: 5,
            scale: 4,
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_campaigns_quality_score_valid",
            schema: AdsSchema,
            table: "campaigns",
            sql: "quality_score IS NULL OR (quality_score > 0 AND quality_score <= 1.0000)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropCheckConstraint(
            name: "ck_campaigns_quality_score_valid",
            schema: AdsSchema,
            table: "campaigns");

        migrationBuilder.DropColumn(
            name: "quality_score",
            schema: AdsSchema,
            table: "campaigns");
    }
}
