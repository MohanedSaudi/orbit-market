using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Catalog.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddVariantListingReadCopy : Migration
{
    private const string CatalogSchema = "catalog";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.AddColumn<long>(
            name: "display_price_minor",
            schema: CatalogSchema,
            table: "variants",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "currency",
            schema: CatalogSchema,
            table: "variants",
            type: "character varying(3)",
            maxLength: 3,
            nullable: false,
            defaultValue: "EGP");

        migrationBuilder.AddColumn<int>(
            name: "available_quantity",
            schema: CatalogSchema,
            table: "variants",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<long>(
            name: "price_aggregate_version",
            schema: CatalogSchema,
            table: "variants",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddColumn<long>(
            name: "stock_aggregate_version",
            schema: CatalogSchema,
            table: "variants",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropColumn(name: "stock_aggregate_version", schema: CatalogSchema, table: "variants");
        migrationBuilder.DropColumn(name: "price_aggregate_version", schema: CatalogSchema, table: "variants");
        migrationBuilder.DropColumn(name: "available_quantity", schema: CatalogSchema, table: "variants");
        migrationBuilder.DropColumn(name: "currency", schema: CatalogSchema, table: "variants");
        migrationBuilder.DropColumn(name: "display_price_minor", schema: CatalogSchema, table: "variants");
    }
}
