using System.Globalization;
using System.Text;

namespace Orbit.Modules.Reporting.Exports;

internal sealed class PdfExporter : IReportExporter
{
    public ReportExportFormat Format => ReportExportFormat.Pdf;
    public string ContentType => "application/pdf";
    public string FileExtension => ".pdf";

    public byte[] Export(ReportTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        StringBuilder contentStream = new();
        contentStream.AppendLine("BT");
        contentStream.AppendLine("/F1 12 Tf");
        contentStream.AppendLine("40 760 Td");
        contentStream.AppendLine(CultureInfo.InvariantCulture, $"({EscapePdfText(table.Title)}) Tj");
        contentStream.AppendLine("/F1 9 Tf");
        contentStream.AppendLine("0 -20 Td");
        contentStream.AppendLine(CultureInfo.InvariantCulture, $"({EscapePdfText(string.Join(" | ", table.Headers))}) Tj");

        foreach (IReadOnlyList<string> row in table.Rows.Take(45))
        {
            contentStream.AppendLine("0 -14 Td");
            contentStream.AppendLine(CultureInfo.InvariantCulture, $"({EscapePdfText(string.Join(" | ", row))}) Tj");
        }

        contentStream.AppendLine("ET");
        string streamBody = contentStream.ToString();
        int streamLen = Encoding.ASCII.GetByteCount(streamBody);

        string[] objects =
        [
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n",
            "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n",
            "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>\nendobj\n",
            "4 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n",
            $"5 0 obj\n<< /Length {streamLen} >>\nstream\n{streamBody}endstream\nendobj\n",
        ];

        using MemoryStream ms = new();
        WriteAscii(ms, "%PDF-1.4\n");

        long[] offsets = new long[objects.Length + 1];
        for (int i = 0; i < objects.Length; i++)
        {
            offsets[i + 1] = ms.Position;
            WriteAscii(ms, objects[i]);
        }

        long xrefOffset = ms.Position;
        WriteAscii(ms, $"xref\n0 {objects.Length + 1}\n");
        WriteAscii(ms, "0000000000 65535 f \n");
        for (int i = 1; i <= objects.Length; i++)
        {
            WriteAscii(ms, $"{offsets[i].ToString("D10", CultureInfo.InvariantCulture)} 00000 n \n");
        }

        WriteAscii(ms, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");
        return ms.ToArray();
    }

    private static string EscapePdfText(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        StringBuilder sb = new(input.Length);
        foreach (char c in input)
        {
            char safe = c is >= ' ' and <= '~' ? c : '?';
            if (safe is '\\' or '(' or ')')
            {
                sb.Append('\\');
            }

            sb.Append(safe);
        }

        return sb.ToString();
    }

    private static void WriteAscii(Stream stream, string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}
