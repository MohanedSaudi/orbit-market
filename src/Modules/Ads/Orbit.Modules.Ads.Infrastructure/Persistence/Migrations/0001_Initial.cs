using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Ads.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class Initial : Migration
{
    private const string AdsSchema = "ads";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.EnsureSchema(name: AdsSchema);

        migrationBuilder.Sql(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_extension WHERE extname = 'btree_gist') THEN
                    CREATE EXTENSION btree_gist SCHEMA "ads";
                END IF;
            END
            $$;
            """);

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            schema: AdsSchema,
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
            schema: AdsSchema,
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
            name: "ad_wallets",
            schema: AdsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                balance_minor_units = table.Column<long>(type: "bigint", nullable: false),
                balance_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                low_balance_threshold_minor_units = table.Column<long>(type: "bigint", nullable: false),
                low_balance_threshold_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ad_wallets", x => x.id);
                table.CheckConstraint("ck_ad_wallets_balance_non_negative", "balance_minor_units >= 0");
                table.CheckConstraint("ck_ad_wallets_threshold_non_negative", "low_balance_threshold_minor_units >= 0");
                table.CheckConstraint("ck_ad_wallets_currency_match", "balance_currency = low_balance_threshold_currency");
            });

        migrationBuilder.CreateTable(
            name: "wallet_entries",
            schema: AdsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                wallet_id = table.Column<Guid>(type: "uuid", nullable: false),
                direction = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                amount_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                balance_after_minor_units = table.Column<long>(type: "bigint", nullable: false),
                balance_after_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                reference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_wallet_entries", x => x.id);
                table.CheckConstraint("ck_wallet_entries_amount_positive", "amount_minor_units > 0");
                table.CheckConstraint("ck_wallet_entries_balance_after_non_negative", "balance_after_minor_units >= 0");
                table.CheckConstraint("ck_wallet_entries_currency_match", "amount_currency = balance_after_currency");
                table.ForeignKey(
                    name: "FK_wallet_entries_ad_wallets_wallet_id",
                    column: x => x.wallet_id,
                    principalSchema: AdsSchema,
                    principalTable: "ad_wallets",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "placement_slots",
            schema: AdsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                name_en = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                name_ar = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                daily_rate_minor_units = table.Column<long>(type: "bigint", nullable: false),
                daily_rate_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                min_duration_days = table.Column<int>(type: "integer", nullable: false),
                max_duration_days = table.Column<int>(type: "integer", nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_placement_slots", x => x.id);
                table.CheckConstraint("ck_placement_slots_daily_rate_positive", "daily_rate_minor_units > 0");
                table.CheckConstraint("ck_placement_slots_duration_valid", "min_duration_days >= 1 AND max_duration_days >= min_duration_days");
            });

        migrationBuilder.CreateTable(
            name: "placement_bookings",
            schema: AdsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                slot_id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                total_fee_minor_units = table.Column<long>(type: "bigint", nullable: false),
                total_fee_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                creative_url = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                expired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_placement_bookings", x => x.id);
                table.CheckConstraint("ck_placement_bookings_period_valid", "ends_at > starts_at");
                table.CheckConstraint("ck_placement_bookings_total_fee_positive", "total_fee_minor_units > 0");
                table.ForeignKey(
                    name: "FK_placement_bookings_placement_slots_slot_id",
                    column: x => x.slot_id,
                    principalSchema: AdsSchema,
                    principalTable: "placement_slots",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "campaigns",
            schema: AdsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                store_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                bid_max_cpc_minor_units = table.Column<long>(type: "bigint", nullable: false),
                bid_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                daily_budget_limit_minor_units = table.Column<long>(type: "bigint", nullable: false),
                daily_budget_spent_minor_units = table.Column<long>(type: "bigint", nullable: false),
                daily_budget_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                daily_budget_date = table.Column<DateOnly>(type: "date", nullable: false),
                targeting_product_ids = table.Column<string>(type: "jsonb", nullable: false),
                targeting_category_ids = table.Column<string>(type: "jsonb", nullable: false),
                targeting_keywords = table.Column<string>(type: "jsonb", nullable: false),
                schedule_starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                schedule_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                pause_reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_campaigns", x => x.id);
                table.CheckConstraint("ck_campaigns_bid_positive", "bid_max_cpc_minor_units > 0");
                table.CheckConstraint("ck_campaigns_daily_budget_positive", "daily_budget_limit_minor_units > 0");
                table.CheckConstraint(
                    "ck_campaigns_daily_budget_spent_valid",
                    "daily_budget_spent_minor_units >= 0 AND daily_budget_spent_minor_units <= daily_budget_limit_minor_units");
                table.CheckConstraint(
                    "ck_campaigns_bid_within_budget",
                    "bid_max_cpc_minor_units <= daily_budget_limit_minor_units AND bid_currency = daily_budget_currency");
                table.CheckConstraint(
                    "ck_campaigns_schedule_valid",
                    "(schedule_starts_at IS NULL AND schedule_ends_at IS NULL) OR (schedule_starts_at IS NOT NULL AND schedule_ends_at IS NOT NULL AND schedule_ends_at > schedule_starts_at)");
            });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: AdsSchema,
            table: "outbox_messages",
            columns: ["occurred_at", "event_id"],
            filter: "processed_at IS NULL AND quarantined_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_quarantined",
            schema: AdsSchema,
            table: "outbox_messages",
            columns: ["quarantined_at", "event_id"],
            filter: "quarantined_at IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_ad_wallets_store_id",
            schema: AdsSchema,
            table: "ad_wallets",
            column: "store_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_ad_wallets_created_at_id",
            schema: AdsSchema,
            table: "ad_wallets",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_wallet_entries_wallet_occurred_at_id",
            schema: AdsSchema,
            table: "wallet_entries",
            columns: ["wallet_id", "occurred_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_placement_slots_code",
            schema: AdsSchema,
            table: "placement_slots",
            column: "code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_placement_slots_created_at_id",
            schema: AdsSchema,
            table: "placement_slots",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_placement_bookings_slot_id",
            schema: AdsSchema,
            table: "placement_bookings",
            column: "slot_id");

        migrationBuilder.CreateIndex(
            name: "ix_placement_bookings_store_status",
            schema: AdsSchema,
            table: "placement_bookings",
            columns: ["store_id", "status"]);

        migrationBuilder.CreateIndex(
            name: "ix_placement_bookings_created_at_id",
            schema: AdsSchema,
            table: "placement_bookings",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_campaigns_store_status",
            schema: AdsSchema,
            table: "campaigns",
            columns: ["store_id", "status"]);

        migrationBuilder.CreateIndex(
            name: "ix_campaigns_created_at_id",
            schema: AdsSchema,
            table: "campaigns",
            columns: ["created_at", "id"]);

        migrationBuilder.Sql(
            """
            DO $$
            DECLARE
                v_gist_schema text;
            BEGIN
                SELECT n.nspname INTO v_gist_schema
                FROM pg_extension e
                JOIN pg_namespace n ON n.oid = e.extnamespace
                WHERE e.extname = 'btree_gist';

                EXECUTE format(
                    'ALTER TABLE "ads".placement_bookings ADD CONSTRAINT ex_placement_bookings_slot_period_no_overlap EXCLUDE USING gist (slot_id %I.gist_uuid_ops WITH =, tstzrange(starts_at, ends_at, ''[)'') WITH &&) WHERE (status <> ''Cancelled'')',
                    v_gist_schema);
            END
            $$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "campaigns", schema: AdsSchema);
        migrationBuilder.DropTable(name: "placement_bookings", schema: AdsSchema);
        migrationBuilder.DropTable(name: "placement_slots", schema: AdsSchema);
        migrationBuilder.DropTable(name: "wallet_entries", schema: AdsSchema);
        migrationBuilder.DropTable(name: "ad_wallets", schema: AdsSchema);
        migrationBuilder.DropTable(name: "outbox_messages", schema: AdsSchema);
        migrationBuilder.DropTable(name: "inbox_messages", schema: AdsSchema);
    }
}
