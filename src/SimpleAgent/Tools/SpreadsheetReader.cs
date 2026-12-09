using System.Globalization;
using System.IO.Compression;
using System.Text;
using ExcelDataReader;
using ExcelDataReader.Exceptions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tables;

namespace SimpleAgent.Tools;

/// <summary>Decodes a bounded XLSX or UTF-8 CSV snapshot into local worksheet values.</summary>
internal static class SpreadsheetReader
{
    static SpreadsheetReader()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    internal static async Task<Attachment> LoadAsync(FileStream file, string name, bool csv, CancellationToken token)
    {
        if (file.Length > MAX_BYTES)
        {
            throw new InvalidDataException("Spreadsheets must be at most 4 MiB.");
        }

        byte[] bytes = new byte[checked((int)file.Length)];
        await file.ReadExactlyAsync(bytes, token);
        using var stream = new MemoryStream(bytes, writable: false);
        Attachment? text = null;
        if (csv)
        {
            Utf8.GetCharCount(bytes);
            if (bytes.Contains((byte)0))
            {
                throw new InvalidDataException("CSV attachments must contain UTF-8 text.");
            }

            text = bytes.Length <= Attachment.MAX_BYTES ? Attachment.FromUtf8(name, bytes) : null;
        }
        else
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            if (archive.Entries.Sum(entry => entry.Length) > MAX_EXPANDED_BYTES)
            {
                throw new InvalidDataException("The expanded workbook exceeds 32 MiB.");
            }
        }

        stream.Position = 0;
        var settings = new ExcelReaderConfiguration { FallbackEncoding = Utf8 };
        try
        {
            using var reader = csv ? ExcelReaderFactory.CreateCsvReader(stream, settings) :
                ExcelReaderFactory.CreateOpenXmlReader(stream, settings);
            List<TableSheet> sheets = [];
            long cells = 0;
            do
            {
                List<string[]> rows = [];
                if (sheets.Count >= MAX_SHEETS)
                {
                    throw new InvalidDataException("Too many worksheets in the workbook.");
                }

                while (reader.Read())
                {
                    token.ThrowIfCancellationRequested();
                    cells += Math.Max(1, reader.FieldCount);
                    if (cells > MAX_CELLS)
                    {
                        throw new InvalidDataException("The workbook exceeds the cell limit.");
                    }

                    rows.Add(Enumerable.Range(0, reader.FieldCount).Select(i => Format(reader.GetValue(i))).ToArray());
                }

                sheets.Add(new TableSheet(csv ? "CSV" : reader.Name, rows));
            } while (reader.NextResult());

            return Attachment.FromSheets(name, sheets, text);
        }
        catch (Exception ex) when (ex is ExcelReaderException or System.Xml.XmlException)
        {
            throw new InvalidDataException($"Unable to read spreadsheet '{name}'.", ex);
        }
    }

    private static string Format(object? value) => value switch
    {
        null or DBNull => string.Empty,
        DateTime date when date.TimeOfDay == TimeSpan.Zero => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime timestamp => timestamp.ToString("s", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
    };

    private const int MAX_BYTES = 4 * 1024 * 1024;
    private const int MAX_EXPANDED_BYTES = 32 * 1024 * 1024;
    private const int MAX_CELLS = 500_000;
    private const int MAX_SHEETS = 64;
    private static readonly UTF8Encoding Utf8 = new(false, true);
}
