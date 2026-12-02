using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Catalog.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddListingSearchIndex : Migration
{
    private const string CatalogSchema = "catalog";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_extension WHERE extname = 'pg_trgm') THEN
                    CREATE EXTENSION pg_trgm SCHEMA "catalog";
                END IF;
            END
            $$;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION "catalog".normalize_arabic(input text)
            RETURNS text
            LANGUAGE sql
            IMMUTABLE
            STRICT
            PARALLEL SAFE
            AS $$
                SELECT btrim(
                    regexp_replace(
                        translate(
                            regexp_replace(
                                lower(input),
                                U&'[\0610-\061A\0640\064B-\065F\0670\06D6-\06ED]+',
                                '',
                                'g'
                            ),
                            U&'\0622\0623\0625\0671\0629\0649',
                            U&'\0627\0627\0627\0627\0647\064A'
                        ),
                        '\s+',
                        ' ',
                        'g'
                    )
                );
            $$;
            """);

        migrationBuilder.AddColumn<long>(
            name: "min_price_minor",
            schema: CatalogSchema,
            table: "products",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "currency",
            schema: CatalogSchema,
            table: "products",
            type: "character varying(3)",
            maxLength: 3,
            nullable: false,
            defaultValue: "EGP");

        migrationBuilder.AddColumn<decimal>(
            name: "rating_average",
            schema: CatalogSchema,
            table: "products",
            type: "numeric(3,2)",
            precision: 3,
            scale: 2,
            nullable: false,
            defaultValue: 0.00m);

        migrationBuilder.AddColumn<int>(
            name: "rating_count",
            schema: CatalogSchema,
            table: "products",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.Sql(
            """
            ALTER TABLE "catalog".products
                ADD COLUMN brand_normalized text GENERATED ALWAYS AS (
                    "catalog".normalize_arabic(coalesce(brand, ''))
                ) STORED,
                ADD COLUMN search_text_ar text GENERATED ALWAYS AS (
                    "catalog".normalize_arabic(
                        coalesce(title_ar, '') || ' ' || coalesce(description_ar, '') || ' ' || coalesce(brand, '')
                    )
                ) STORED,
                ADD COLUMN search_text_en text GENERATED ALWAYS AS (
                    lower(
                        coalesce(title_en, '') || ' ' || coalesce(description_en, '') || ' ' || coalesce(brand, '')
                    )
                ) STORED,
                ADD COLUMN search_vector tsvector GENERATED ALWAYS AS (
                    setweight(to_tsvector('simple', "catalog".normalize_arabic(coalesce(title_ar, ''))), 'A')
                    || setweight(to_tsvector('english', coalesce(title_en, '')), 'A')
                    || setweight(to_tsvector('simple', "catalog".normalize_arabic(coalesce(brand, ''))), 'B')
                    || setweight(to_tsvector('simple', "catalog".normalize_arabic(coalesce(description_ar, ''))), 'C')
                    || setweight(to_tsvector('english', coalesce(description_en, '')), 'C')
                ) STORED;
            """);

        migrationBuilder.Sql(
            """
            CREATE INDEX ix_products_search_vector_gin
                ON "catalog".products
                USING gin (search_vector)
                WHERE status = 'Published';

            DO $$
            DECLARE
                v_trgm_schema text;
            BEGIN
                SELECT n.nspname INTO v_trgm_schema
                FROM pg_extension e
                JOIN pg_namespace n ON n.oid = e.extnamespace
                WHERE e.extname = 'pg_trgm';

                EXECUTE format(
                    'CREATE INDEX ix_products_search_text_ar_trgm ON "catalog".products USING gin (search_text_ar %I.gin_trgm_ops) WHERE status = ''Published''',
                    v_trgm_schema);

                EXECUTE format(
                    'CREATE INDEX ix_products_search_text_en_trgm ON "catalog".products USING gin (search_text_en %I.gin_trgm_ops) WHERE status = ''Published''',
                    v_trgm_schema);
            END
            $$;

            CREATE INDEX ix_products_published_newest
                ON "catalog".products (published_at DESC, id DESC)
                WHERE status = 'Published';

            CREATE INDEX ix_products_published_price_asc
                ON "catalog".products (min_price_minor ASC, id ASC)
                WHERE status = 'Published' AND min_price_minor IS NOT NULL;

            CREATE INDEX ix_products_published_price_desc
                ON "catalog".products (min_price_minor DESC, id DESC)
                WHERE status = 'Published' AND min_price_minor IS NOT NULL;

            CREATE INDEX ix_products_published_rating_desc
                ON "catalog".products (rating_average DESC, id DESC)
                WHERE status = 'Published';

            CREATE INDEX ix_products_published_category_facets
                ON "catalog".products (category_id, min_price_minor, rating_average, id)
                WHERE status = 'Published';

            CREATE INDEX ix_products_published_brand_normalized
                ON "catalog".products (brand_normalized, id)
                WHERE status = 'Published' AND brand IS NOT NULL;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(
            """
            DROP INDEX IF EXISTS "catalog".ix_products_published_brand_normalized;
            DROP INDEX IF EXISTS "catalog".ix_products_published_category_facets;
            DROP INDEX IF EXISTS "catalog".ix_products_published_rating_desc;
            DROP INDEX IF EXISTS "catalog".ix_products_published_price_desc;
            DROP INDEX IF EXISTS "catalog".ix_products_published_price_asc;
            DROP INDEX IF EXISTS "catalog".ix_products_published_newest;
            DROP INDEX IF EXISTS "catalog".ix_products_search_text_en_trgm;
            DROP INDEX IF EXISTS "catalog".ix_products_search_text_ar_trgm;
            DROP INDEX IF EXISTS "catalog".ix_products_search_vector_gin;

            ALTER TABLE "catalog".products
                DROP COLUMN IF EXISTS search_vector,
                DROP COLUMN IF EXISTS search_text_en,
                DROP COLUMN IF EXISTS search_text_ar,
                DROP COLUMN IF EXISTS brand_normalized;
            """);

        migrationBuilder.DropColumn(name: "rating_count", schema: CatalogSchema, table: "products");
        migrationBuilder.DropColumn(name: "rating_average", schema: CatalogSchema, table: "products");
        migrationBuilder.DropColumn(name: "currency", schema: CatalogSchema, table: "products");
        migrationBuilder.DropColumn(name: "min_price_minor", schema: CatalogSchema, table: "products");

        migrationBuilder.Sql("""DROP FUNCTION IF EXISTS "catalog".normalize_arabic(text);""");
    }
}
