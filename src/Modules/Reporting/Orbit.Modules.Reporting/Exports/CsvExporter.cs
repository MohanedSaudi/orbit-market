using System.Text;

namespace Orbit.Modules.Reporting.Exports;

internal sealed record ReportTable(
    string Title,
    IReadOnlyList<string> Headers,
    IReadOnlyList<IReadOnlyList<string>> Rows);

internal interface IReportExporter
{
    ReportExportFormat Format { get; }
    string ContentType { get; }
    string FileExtension { get; }
    byte[] Export(ReportTable table);
}

internal sealed class CsvExporter : IReportExporter
{
    public ReportExportFormat Format => ReportExportFormat.Csv;
    public string ContentType => "text/csv";
    public string FileExtension => ".csv";

    public byte[] Export(ReportTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        StringBuilder sb = new();
        sb.AppendLine(string.Join(',', table.Headers.Select(EscapeCell)));
        foreach (IReadOnlyList<string> row in table.Rows)
        {
            sb.AppendLine(string.Join(',', row.Select(EscapeCell)));
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(sb.ToString());
        byte[] bom = Encoding.UTF8.GetPreamble();
        byte[] result = new byte[bom.Length + utf8.Length];
        Buffer.BlockCopy(bom, 0, result, 0, bom.Length);
        Buffer.BlockCopy(utf8, 0, result, bom.Length, utf8.Length);
        return result;
    }

    private static string EscapeCell(string? value)
    {
        string raw = value ?? string.Empty;
        if (raw.Length > 0 && raw[0] is '=' or '+' or '-' or '@')
        {
            raw = "'" + raw;
        }

        if (raw.Contains(',', StringComparison.Ordinal)
            || raw.Contains('"', StringComparison.Ordinal)
            || raw.Contains('\n', StringComparison.Ordinal)
            || raw.Contains('\r', StringComparison.Ordinal))
        {
            return $"\"{raw.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return raw;
    }
}
