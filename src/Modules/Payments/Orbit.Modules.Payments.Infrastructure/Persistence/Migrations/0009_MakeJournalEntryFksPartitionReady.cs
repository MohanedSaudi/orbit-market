using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Modules.Payments.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal sealed partial class MakeJournalEntryFksPartitionReady : Migration
{
    private const string PaymentsSchema = "payments";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.AddUniqueConstraint(
            name: "ak_journal_entries_posted_at_id",
            schema: PaymentsSchema,
            table: "journal_entries",
            columns: ["posted_at", "id"]);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "reversed_entry_posted_at",
            schema: PaymentsSchema,
            table: "journal_entries",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "journal_entry_posted_at",
            schema: PaymentsSchema,
            table: "journal_lines",
            type: "timestamp with time zone",
            nullable: true);

        // Temporarily disable append-only immutability triggers strictly for the one-time backfill.
        migrationBuilder.Sql(
            """
            ALTER TABLE payments.journal_entries DISABLE TRIGGER trg_journal_entries_immutable;
            UPDATE payments.journal_entries AS rev
            SET reversed_entry_posted_at = orig.posted_at
            FROM payments.journal_entries AS orig
            WHERE orig.id = rev.reversed_entry_id
              AND rev.reversed_entry_posted_at IS NULL;
            ALTER TABLE payments.journal_entries ENABLE TRIGGER trg_journal_entries_immutable;

            ALTER TABLE payments.journal_lines DISABLE TRIGGER trg_journal_lines_immutable;
            UPDATE payments.journal_lines AS jl
            SET journal_entry_posted_at = je.posted_at
            FROM payments.journal_entries AS je
            WHERE je.id = jl.journal_entry_id
              AND jl.journal_entry_posted_at IS NULL;
            ALTER TABLE payments.journal_lines ENABLE TRIGGER trg_journal_lines_immutable;
            """);

        migrationBuilder.AlterColumn<DateTimeOffset>(
            name: "journal_entry_posted_at",
            schema: PaymentsSchema,
            table: "journal_lines",
            type: "timestamp with time zone",
            nullable: false,
            oldClrType: typeof(DateTimeOffset),
            oldType: "timestamp with time zone",
            oldNullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_journal_entries_reversed_entry_pair",
            schema: PaymentsSchema,
            table: "journal_entries",
            sql: "(reversed_entry_id IS NULL) = (reversed_entry_posted_at IS NULL)");

        migrationBuilder.CreateIndex(
            name: "ix_journal_entries_reversed_posted_at_id",
            schema: PaymentsSchema,
            table: "journal_entries",
            columns: ["reversed_entry_posted_at", "reversed_entry_id"],
            filter: "reversed_entry_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_journal_lines_entry_posted_at_id",
            schema: PaymentsSchema,
            table: "journal_lines",
            columns: ["journal_entry_posted_at", "journal_entry_id"]);

        migrationBuilder.Sql(
            """
            CREATE OR REPLACE FUNCTION payments.fn_sync_journal_entry_reversed_posted_at()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $$
            BEGIN
                IF NEW.reversed_entry_id IS NOT NULL AND NEW.reversed_entry_posted_at IS NULL THEN
                    SELECT posted_at
                    INTO NEW.reversed_entry_posted_at
                    FROM payments.journal_entries
                    WHERE id = NEW.reversed_entry_id;
                END IF;
                RETURN NEW;
            END;
            $$;

            DROP TRIGGER IF EXISTS trg_journal_entries_sync_reversed_posted_at ON payments.journal_entries;
            CREATE TRIGGER trg_journal_entries_sync_reversed_posted_at
                BEFORE INSERT ON payments.journal_entries
                FOR EACH ROW
                EXECUTE FUNCTION payments.fn_sync_journal_entry_reversed_posted_at();

            CREATE OR REPLACE FUNCTION payments.fn_sync_journal_line_entry_posted_at()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $$
            BEGIN
                IF NEW.journal_entry_posted_at IS NULL THEN
                    SELECT posted_at
                    INTO NEW.journal_entry_posted_at
                    FROM payments.journal_entries
                    WHERE id = NEW.journal_entry_id;
                END IF;
                RETURN NEW;
            END;
            $$;

            DROP TRIGGER IF EXISTS trg_journal_lines_sync_entry_posted_at ON payments.journal_lines;
            CREATE TRIGGER trg_journal_lines_sync_entry_posted_at
                BEFORE INSERT ON payments.journal_lines
                FOR EACH ROW
                EXECUTE FUNCTION payments.fn_sync_journal_line_entry_posted_at();
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_journal_entries_journal_entries_reversed_entry_id",
            schema: PaymentsSchema,
            table: "journal_entries");

        migrationBuilder.DropForeignKey(
            name: "FK_journal_lines_journal_entries_journal_entry_id",
            schema: PaymentsSchema,
            table: "journal_lines");

        migrationBuilder.AddForeignKey(
            name: "fk_journal_entries_reversed_posted_at_id",
            schema: PaymentsSchema,
            table: "journal_entries",
            columns: ["reversed_entry_posted_at", "reversed_entry_id"],
            principalSchema: PaymentsSchema,
            principalTable: "journal_entries",
            principalColumns: ["posted_at", "id"],
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "fk_journal_lines_entry_posted_at_id",
            schema: PaymentsSchema,
            table: "journal_lines",
            columns: ["journal_entry_posted_at", "journal_entry_id"],
            principalSchema: PaymentsSchema,
            principalTable: "journal_entries",
            principalColumns: ["posted_at", "id"],
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropForeignKey(
            name: "fk_journal_lines_entry_posted_at_id",
            schema: PaymentsSchema,
            table: "journal_lines");

        migrationBuilder.DropForeignKey(
            name: "fk_journal_entries_reversed_posted_at_id",
            schema: PaymentsSchema,
            table: "journal_entries");

        migrationBuilder.AddForeignKey(
            name: "FK_journal_lines_journal_entries_journal_entry_id",
            schema: PaymentsSchema,
            table: "journal_lines",
            column: "journal_entry_id",
            principalSchema: PaymentsSchema,
            principalTable: "journal_entries",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_journal_entries_journal_entries_reversed_entry_id",
            schema: PaymentsSchema,
            table: "journal_entries",
            column: "reversed_entry_id",
            principalSchema: PaymentsSchema,
            principalTable: "journal_entries",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS trg_journal_lines_sync_entry_posted_at ON payments.journal_lines;
            DROP FUNCTION IF EXISTS payments.fn_sync_journal_line_entry_posted_at();
            DROP TRIGGER IF EXISTS trg_journal_entries_sync_reversed_posted_at ON payments.journal_entries;
            DROP FUNCTION IF EXISTS payments.fn_sync_journal_entry_reversed_posted_at();
            """);

        migrationBuilder.DropIndex(
            name: "ix_journal_lines_entry_posted_at_id",
            schema: PaymentsSchema,
            table: "journal_lines");

        migrationBuilder.DropIndex(
            name: "ix_journal_entries_reversed_posted_at_id",
            schema: PaymentsSchema,
            table: "journal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_journal_entries_reversed_entry_pair",
            schema: PaymentsSchema,
            table: "journal_entries");

        migrationBuilder.DropColumn(
            name: "journal_entry_posted_at",
            schema: PaymentsSchema,
            table: "journal_lines");

        migrationBuilder.DropColumn(
            name: "reversed_entry_posted_at",
            schema: PaymentsSchema,
            table: "journal_entries");

        migrationBuilder.DropUniqueConstraint(
            name: "ak_journal_entries_posted_at_id",
            schema: PaymentsSchema,
            table: "journal_entries");
    }
}
