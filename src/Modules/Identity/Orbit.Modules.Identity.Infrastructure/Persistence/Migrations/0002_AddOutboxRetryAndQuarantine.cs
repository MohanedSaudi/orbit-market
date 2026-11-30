using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class AddOutboxRetryAndQuarantine : Migration
{
    private const string IdentitySchema = "identity";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: IdentitySchema,
            table: "outbox_messages");

        migrationBuilder.AddColumn<int>(
            name: "attempt_count",
            schema: IdentitySchema,
            table: "outbox_messages",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "next_attempt_at",
            schema: IdentitySchema,
            table: "outbox_messages",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "quarantined_at",
            schema: IdentitySchema,
            table: "outbox_messages",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: IdentitySchema,
            table: "outbox_messages",
            columns: ["occurred_at", "event_id"],
            filter: "processed_at IS NULL AND quarantined_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_quarantined",
            schema: IdentitySchema,
            table: "outbox_messages",
            columns: ["quarantined_at", "event_id"],
            filter: "quarantined_at IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropIndex(
            name: "ix_outbox_messages_quarantined",
            schema: IdentitySchema,
            table: "outbox_messages");

        migrationBuilder.DropIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: IdentitySchema,
            table: "outbox_messages");

        migrationBuilder.DropColumn(
            name: "attempt_count",
            schema: IdentitySchema,
            table: "outbox_messages");

        migrationBuilder.DropColumn(
            name: "next_attempt_at",
            schema: IdentitySchema,
            table: "outbox_messages");

        migrationBuilder.DropColumn(
            name: "quarantined_at",
            schema: IdentitySchema,
            table: "outbox_messages");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unprocessed",
            schema: IdentitySchema,
            table: "outbox_messages",
            columns: ["occurred_at", "event_id"],
            filter: "processed_at IS NULL");
    }
}
