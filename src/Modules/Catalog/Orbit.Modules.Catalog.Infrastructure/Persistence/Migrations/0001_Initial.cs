using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Catalog.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class Initial : Migration
{
    private const string CatalogSchema = "catalog";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.EnsureSchema(name: CatalogSchema);

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            schema: CatalogSchema,
            columns: table => new
            {
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                type = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                causation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                trace_parent = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                aggregate_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                aggregate_version = table.Column<long>(type: "bigint", nullable: false),
                payload = table.Column<string>(type: "jsonb", nullable: false),
                processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                error = table.Column<string>(type: "text", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inbox_messages", x => x.event_id);
            });

        migrationBuilder.CreateTable(
            name: "outbox_messages",
            schema: CatalogSchema,
            columns: table => new
            {
                event_id = table.Column<Guid>(type: "uuid", nullable: false),
                type = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                causation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                trace_parent = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                aggregate_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                aggregate_version = table.Column<long>(type: "bigint", nullable: false),
                payload = table.Column<string>(type: "jsonb", nullable: false),
                processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                error = table.Column<string>(type: "text", nullable: true),
                attempt_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                quarantined_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_outbox_messages", x => x.event_id);
            });

        migrationBuilder.CreateTable(
            name: "categories",
            schema: CatalogSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                slug = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                attribute_template = table.Column<string>(type: "jsonb", nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                name_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                name_en = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_categories", x => x.id);
                table.ForeignKey(
                    name: "FK_categories_categories_parent_id",
                    column: x => x.parent_id,
                    principalSchema: CatalogSchema,
                    principalTable: "categories",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "products",
            schema: CatalogSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                category_id = table.Column<Guid>(type: "uuid", nullable: false),
                slug = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                brand = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                attributes = table.Column<string>(type: "jsonb", nullable: false),
                submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                rejected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                unpublished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                reviewed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                unpublish_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                description_ar = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                description_en = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                title_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                title_en = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_products", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "store_summaries",
            schema: CatalogSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                name_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                source_aggregate_version = table.Column<long>(type: "bigint", nullable: false),
                refreshed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_store_summaries", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "product_media",
            schema: CatalogSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                product_id = table.Column<Guid>(type: "uuid", nullable: false),
                storage_key = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                content_type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                alt_text = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                display_order = table.Column<int>(type: "integer", nullable: false),
                is_primary = table.Column<bool>(type: "boolean", nullable: false),
                uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_product_media", x => x.id);
                table.ForeignKey(
                    name: "FK_product_media_products_product_id",
                    column: x => x.product_id,
                    principalSchema: CatalogSchema,
                    principalTable: "products",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "variants",
            schema: CatalogSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                product_id = table.Column<Guid>(type: "uuid", nullable: false),
                sku = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                attributes = table.Column<string>(type: "jsonb", nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                title_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                title_en = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_variants", x => x.id);
                table.ForeignKey(
                    name: "FK_variants_products_product_id",
                    column: x => x.product_id,
                    principalSchema: CatalogSchema,
                    principalTable: "products",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_quarantined",
            schema: CatalogSchema,
            table: "outbox_messages",
            columns: ["quarantined_at", "event_id"],
            filter: "quarantined_at IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: CatalogSchema,
            table: "outbox_messages",
            columns: ["occurred_at", "event_id"],
            filter: "processed_at IS NULL AND quarantined_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_categories_created_at_id",
            schema: CatalogSchema,
            table: "categories",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_categories_parent_id",
            schema: CatalogSchema,
            table: "categories",
            column: "parent_id");

        migrationBuilder.CreateIndex(
            name: "ux_categories_slug",
            schema: CatalogSchema,
            table: "categories",
            column: "slug",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_products_category_id_status",
            schema: CatalogSchema,
            table: "products",
            columns: ["category_id", "status"]);

        migrationBuilder.CreateIndex(
            name: "ix_products_created_at_id",
            schema: CatalogSchema,
            table: "products",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_products_store_id_slug",
            schema: CatalogSchema,
            table: "products",
            columns: ["store_id", "slug"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_store_summaries_is_active",
            schema: CatalogSchema,
            table: "store_summaries",
            column: "is_active");

        migrationBuilder.CreateIndex(
            name: "ix_product_media_product_id_display_order",
            schema: CatalogSchema,
            table: "product_media",
            columns: ["product_id", "display_order"]);

        migrationBuilder.CreateIndex(
            name: "ix_variants_created_at_id",
            schema: CatalogSchema,
            table: "variants",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_variants_product_id_sku",
            schema: CatalogSchema,
            table: "variants",
            columns: ["product_id", "sku"],
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "product_media", schema: CatalogSchema);
        migrationBuilder.DropTable(name: "variants", schema: CatalogSchema);
        migrationBuilder.DropTable(name: "categories", schema: CatalogSchema);
        migrationBuilder.DropTable(name: "products", schema: CatalogSchema);
        migrationBuilder.DropTable(name: "store_summaries", schema: CatalogSchema);
        migrationBuilder.DropTable(name: "inbox_messages", schema: CatalogSchema);
        migrationBuilder.DropTable(name: "outbox_messages", schema: CatalogSchema);
    }
}
