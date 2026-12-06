using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Notifications.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class Initial : Migration
{
    private const string NotificationsSchema = "notifications";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.EnsureSchema(name: NotificationsSchema);

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            schema: NotificationsSchema,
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
            schema: NotificationsSchema,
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
            name: "notification_requests",
            schema: NotificationsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                source_event_id = table.Column<Guid>(type: "uuid", nullable: false),
                channel = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                recipient_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                recipient_address = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                locale = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                template_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                subject = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                body = table.Column<string>(type: "text", nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                attempt_count = table.Column<int>(type: "integer", nullable: false),
                max_attempts = table.Column<int>(type: "integer", nullable: false),
                next_retry_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                last_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                sent_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_notification_requests", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "templates",
            schema: NotificationsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                locale = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                subject_template = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                body_template = table.Column<string>(type: "text", nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_templates", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "preferences",
            schema: NotificationsSchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                email_enabled = table.Column<bool>(type: "boolean", nullable: false),
                in_app_enabled = table.Column<bool>(type: "boolean", nullable: false),
                preferred_locale = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_preferences", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: NotificationsSchema,
            table: "outbox_messages",
            columns: ["occurred_at", "event_id"],
            filter: "processed_at IS NULL AND quarantined_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_quarantined",
            schema: NotificationsSchema,
            table: "outbox_messages",
            columns: ["quarantined_at", "event_id"],
            filter: "quarantined_at IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_notification_requests_source_event_channel",
            schema: NotificationsSchema,
            table: "notification_requests",
            columns: ["source_event_id", "channel"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_notification_requests_retry_due",
            schema: NotificationsSchema,
            table: "notification_requests",
            columns: ["status", "next_retry_at_utc"]);

        migrationBuilder.CreateIndex(
            name: "ix_notification_requests_recipient_inbox",
            schema: NotificationsSchema,
            table: "notification_requests",
            columns: ["recipient_user_id", "channel", "created_at_utc", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_templates_key_locale",
            schema: NotificationsSchema,
            table: "templates",
            columns: ["key", "locale"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_preferences_user_id",
            schema: NotificationsSchema,
            table: "preferences",
            column: "user_id",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "preferences", schema: NotificationsSchema);
        migrationBuilder.DropTable(name: "templates", schema: NotificationsSchema);
        migrationBuilder.DropTable(name: "notification_requests", schema: NotificationsSchema);
        migrationBuilder.DropTable(name: "outbox_messages", schema: NotificationsSchema);
        migrationBuilder.DropTable(name: "inbox_messages", schema: NotificationsSchema);
    }
}
