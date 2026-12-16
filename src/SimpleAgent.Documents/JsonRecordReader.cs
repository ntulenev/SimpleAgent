using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tables;

namespace SimpleAgent.Tools;

/// <summary>Projects bounded JSON record arrays into the same local table representation as CSV and Excel.</summary>
internal static class JsonRecordReader
{
    internal static Attachment Decode(Attachment text, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            using var document = JsonDocument.Parse(text.Content, _options);
            List<TableSheet> arrays = [];
            int remainingCells = WorksheetQuery.MAX_CELLS;
            foreach (var (path, records) in RecordArrays(document.RootElement, ROOT_PATH))
            {
                token.ThrowIfCancellationRequested();
                if (arrays.Count >= MAX_ARRAYS || path.Length > MAX_PATH_LENGTH || path.Any(char.IsControl))
                {
                    throw new FormatException($"Choose up to {MAX_ARRAYS} arrays with short, printable paths.");
                }

                var sheet = Project(path, records, remainingCells, token);
                remainingCells -= sheet.Rows * sheet.Columns;
                arrays.Add(sheet);
            }

            var index = arrays.Count == 0 ? JsonRecordIndex.Unavailable(
                "No nonempty arrays of objects with fields found. Use read_file for the original JSON.") :
                JsonRecordIndex.FromArrays(arrays);
            return Attachment.FromJson(text, index);
        }
        catch (JsonException)
        {
            return Attachment.FromJson(text, JsonRecordIndex.Unavailable(
                "Expected valid JSON within the depth limit and without duplicate properties. " +
                    "Use read_file for text."));
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException)
        {
            return Attachment.FromJson(text, JsonRecordIndex.Unavailable(ex.Message));
        }
    }

    private static IEnumerable<(string Path, JsonElement Records)> RecordArrays(JsonElement element, string path)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            if (element.GetArrayLength() > 0 && element.EnumerateArray().All(row =>
                row.ValueKind == JsonValueKind.Object)
                && element.EnumerateArray().Any(row => row.EnumerateObject().Any()))
            {
                yield return (path, element);
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                string segment = property.Name.Replace("~", "~0").Replace("/", "~1");
                foreach (var array in RecordArrays(property.Value, $"{path}/{segment}"))
                {
                    yield return array;
                }
            }
        }
    }

    private static TableSheet Project(string path, JsonElement records, int cellBudget, CancellationToken token)
    {
        List<string> fields = [];
        var positions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in records.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            foreach (var field in record.EnumerateObject())
            {
                string name = field.Name;
                if (positions.TryGetValue(name, out int index))
                {
                    if (fields[index] != name)
                    {
                        throw new FormatException($"Fields differing only in case cannot share a SQL table at {path}.");
                    }
                }
                else
                {
                    if (name.Length == 0 || name != name.Trim() || name.Any(char.IsControl))
                    {
                        throw new FormatException($"Array {path} needs nonblank, trimmed, printable field names.");
                    }

                    positions.Add(name, fields.Count);
                    fields.Add(name);
                    if (fields.Count > WorksheetQuery.MAX_COLUMNS || (long)(records.GetArrayLength() + 1) *
                        fields.Count > cellBudget)
                    {
                        throw new FormatException($"JSON exceeds the field or cell limit at {path}. Use read_file.");
                    }
                }
            }
        }

        IEnumerable<IEnumerable<string>> Rows()
        {
            yield return fields;
            foreach (var record in records.EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                var row = new string[fields.Count];
                foreach (var property in record.EnumerateObject())
                {
                    var value = property.Value;
                    row[positions[property.Name]] = value.ValueKind switch
                    {
                        JsonValueKind.Null => string.Empty,
                        JsonValueKind.String => value.GetString()!,
                        _ => value.GetRawText()
                    };
                }

                yield return row;
            }
        }

        return new TableSheet(path, Rows());
    }

    private const string ROOT_PATH = "$";
    private const int MAX_ARRAYS = 16;
    private const int MAX_PATH_LENGTH = 128;
    private const int MAX_DEPTH = 32;
    private static readonly JsonDocumentOptions _options = new()
    {
        MaxDepth = MAX_DEPTH,
        AllowDuplicateProperties = false
    };
}
