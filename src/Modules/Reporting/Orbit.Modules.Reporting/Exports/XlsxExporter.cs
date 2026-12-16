using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace Orbit.Modules.Reporting.Exports;

internal sealed class XlsxExporter : IReportExporter
{
    private const string ContentTypesXml = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
          <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
          <Default Extension="xml" ContentType="application/xml"/>
          <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
          <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
        </Types>
        """;

    private const string RootRelsXml = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
        </Relationships>
        """;

    private const string WorkbookRelsXml = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
        </Relationships>
        """;

    public ReportExportFormat Format => ReportExportFormat.Xlsx;
    public string ContentType => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public string FileExtension => ".xlsx";

    public byte[] Export(ReportTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        using MemoryStream stream = new();
        using (ZipArchive archive = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "[Content_Types].xml", ContentTypesXml);
            WriteEntry(archive, "_rels/.rels", RootRelsXml);
            WriteEntry(archive, "xl/workbook.xml", BuildWorkbookXml(table.Title));
            WriteEntry(archive, "xl/_rels/workbook.xml.rels", WorkbookRelsXml);
            WriteEntry(archive, "xl/worksheets/sheet1.xml", BuildWorksheetXml(table));
        }

        return stream.ToArray();
    }

    private static string BuildWorkbookXml(string title)
    {
        string safeName = SecurityElement.Escape(string.IsNullOrWhiteSpace(title) ? "Report" : title);
        if (safeName.Length > 31)
        {
            safeName = safeName[..31];
        }

        return $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheets>
                <sheet name="{safeName}" sheetId="1" r:id="rId1"/>
              </sheets>
            </workbook>
            """;
    }

    private static string BuildWorksheetXml(ReportTable table)
    {
        StringBuilder sb = new();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");

        int rowIndex = 1;
        AppendRow(sb, rowIndex++, table.Headers);
        foreach (IReadOnlyList<string> row in table.Rows)
        {
            AppendRow(sb, rowIndex++, row);
        }

        sb.Append("</sheetData></worksheet>");
        return sb.ToString();
    }

    private static void AppendRow(StringBuilder sb, int rowIndex, IReadOnlyList<string> cells)
    {
        sb.Append(CultureInfo.InvariantCulture, $"<row r=\"{rowIndex}\">");
        for (int col = 0; col < cells.Count; col++)
        {
            string cellRef = $"{ColumnLetter(col)}{rowIndex}";
            string escaped = SecurityElement.Escape(cells[col] ?? string.Empty);
            sb.Append(CultureInfo.InvariantCulture, $"<c r=\"{cellRef}\" t=\"inlineStr\"><is><t>{escaped}</t></is></c>");
        }

        sb.Append("</row>");
    }

    private static string ColumnLetter(int zeroBasedIndex)
    {
        StringBuilder sb = new();
        int index = zeroBasedIndex;
        do
        {
            sb.Insert(0, (char)('A' + (index % 26)));
            index = (index / 26) - 1;
        }
        while (index >= 0);

        return sb.ToString();
    }

    private static void WriteEntry(ZipArchive archive, string path, string content)
    {
        ZipArchiveEntry entry = archive.CreateEntry(path, CompressionLevel.Fastest);
        using StreamWriter writer = new(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }
}
