using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class Initial : Migration
{
    private const string IdentitySchema = "identity";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.EnsureSchema(name: IdentitySchema);

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            schema: IdentitySchema,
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
            schema: IdentitySchema,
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
                table.PrimaryKey("PK_outbox_messages", x => x.event_id);
            });

        migrationBuilder.CreateTable(
            name: "role_assignments",
            schema: IdentitySchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                roles = table.Column<string[]>(type: "text[]", nullable: false),
                is_suspended = table.Column<bool>(type: "boolean", nullable: false),
                suspended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                suspension_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_role_assignments", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "security_incidents",
            schema: IdentitySchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                session_id = table.Column<Guid>(type: "uuid", nullable: true),
                severity = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                resolution_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                event_ip_address = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                event_occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                event_summary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                event_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                event_user_agent = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_security_incidents", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "user_profiles",
            schema: IdentitySchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                keycloak_subject_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                phone_number = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                email_verified = table.Column<bool>(type: "boolean", nullable: false),
                email_verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                deletion_requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                deletion_grace_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                anonymized_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_user_profiles", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "user_sessions",
            schema: IdentitySchema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                keycloak_session_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                current_refresh_token_hash = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                rotated_refresh_token_hashes = table.Column<List<string>>(type: "text[]", nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                rotation_count = table.Column<int>(type: "integer", nullable: false),
                device_info = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                ip_address = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_rotated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                revocation_reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_user_sessions", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: IdentitySchema,
            table: "outbox_messages",
            columns: ["occurred_at", "event_id"],
            filter: "processed_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_role_assignments_created_at_id",
            schema: IdentitySchema,
            table: "role_assignments",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_role_assignments_user_id",
            schema: IdentitySchema,
            table: "role_assignments",
            column: "user_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_security_incidents_occurred_at_id",
            schema: IdentitySchema,
            table: "security_incidents",
            columns: ["occurred_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_security_incidents_user_id_occurred_at",
            schema: IdentitySchema,
            table: "security_incidents",
            columns: ["user_id", "occurred_at"]);

        migrationBuilder.CreateIndex(
            name: "ix_user_profiles_created_at_id",
            schema: IdentitySchema,
            table: "user_profiles",
            columns: ["created_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ux_user_profiles_email",
            schema: IdentitySchema,
            table: "user_profiles",
            column: "email",
            unique: true,
            filter: "email IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_user_profiles_keycloak_subject_id",
            schema: IdentitySchema,
            table: "user_profiles",
            column: "keycloak_subject_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_user_sessions_started_at_id",
            schema: IdentitySchema,
            table: "user_sessions",
            columns: ["started_at", "id"]);

        migrationBuilder.CreateIndex(
            name: "ix_user_sessions_user_id_status",
            schema: IdentitySchema,
            table: "user_sessions",
            columns: ["user_id", "status"]);

        migrationBuilder.CreateIndex(
            name: "ux_user_sessions_keycloak_session_id",
            schema: IdentitySchema,
            table: "user_sessions",
            column: "keycloak_session_id",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropTable(name: "inbox_messages", schema: IdentitySchema);
        migrationBuilder.DropTable(name: "outbox_messages", schema: IdentitySchema);
        migrationBuilder.DropTable(name: "role_assignments", schema: IdentitySchema);
        migrationBuilder.DropTable(name: "security_incidents", schema: IdentitySchema);
        migrationBuilder.DropTable(name: "user_profiles", schema: IdentitySchema);
        migrationBuilder.DropTable(name: "user_sessions", schema: IdentitySchema);
    }
}
