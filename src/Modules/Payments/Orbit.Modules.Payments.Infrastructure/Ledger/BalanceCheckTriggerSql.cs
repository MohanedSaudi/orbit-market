using System.Reflection;

namespace Orbit.Modules.Payments.Infrastructure.Ledger;

internal static class BalanceCheckTriggerSql
{
    private const string ResourceName = "Orbit.Modules.Payments.Infrastructure.Ledger.BalanceCheckTrigger.sql";

    public static string LoadUpSql()
    {
        Assembly assembly = typeof(BalanceCheckTriggerSql).Assembly;
        using Stream stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded SQL resource '{ResourceName}' was not found.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    public static string DropSql =>
        """
        DROP TRIGGER IF EXISTS trg_journal_lines_immutable ON payments.journal_lines;
        DROP TRIGGER IF EXISTS trg_journal_entries_immutable ON payments.journal_entries;
        DROP FUNCTION IF EXISTS payments.fn_reject_ledger_mutation();
        DROP TRIGGER IF EXISTS trg_journal_lines_balance_check ON payments.journal_lines;
        DROP TRIGGER IF EXISTS trg_journal_entries_balance_check ON payments.journal_entries;
        DROP FUNCTION IF EXISTS payments.fn_check_journal_entry_balanced();
        """;
}
