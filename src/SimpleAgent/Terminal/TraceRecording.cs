using System.Text;
using System.Text.Json;
using SimpleAgent.Storage;

namespace SimpleAgent.Terminal;

/// <summary>Stores the inspector’s visible events in a bounded, versioned JSONL file.</summary>
internal sealed class TraceRecording
{
    internal TraceRecording(OutputFile destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        _destination = destination;
        AppendLine(JsonSerializer.SerializeToUtf8Bytes(_current, _json));
    }

    internal void Append(TraceEntry entry)
    {
        AppendLine(JsonSerializer.SerializeToUtf8Bytes(entry, _json));
        if (entry.Kind == TraceKind.Completed)
        {
            _destination.Write(stream => _buffer.WriteTo(stream));
        }
    }

    private void AppendLine(byte[] bytes)
    {
        if (_buffer.Length + bytes.Length + 1 > MAX_BYTES)
        {
            throw new InvalidDataException("A trace recording may contain up to 4 MiB.");
        }

        _buffer.Write(bytes);
        _buffer.WriteByte(LINE_FEED);
    }

    internal static IReadOnlyList<TraceEntry> Read(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length is 0 or > MAX_BYTES)
        {
            throw new InvalidDataException("Choose a nonempty trace recording of up to 4 MiB.");
        }

        byte[] bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        using var reader = new StringReader(_utf8.GetString(bytes));
        if (JsonSerializer.Deserialize<Header>(reader.ReadLine()!, _json) != _current)
        {
            throw new InvalidDataException("Unsupported trace format or version.");
        }

        List<TraceEntry> entries = [];
        bool answered = false;
        while (reader.ReadLine() is { } line)
        {
            var entry = JsonSerializer.Deserialize<TraceEntry>(line, _json)
                ?? throw new InvalidDataException("Empty trace event.");
            bool allowed = entry.Kind switch
            {
                TraceKind.Start => entries.Count == 0,
                TraceKind.Stage or TraceKind.Detail or TraceKind.Answer => entries.Count > 0 && !answered,
                TraceKind.Summary or TraceKind.Completed => answered,
                _ => false
            };
            var previous = entries.LastOrDefault();
            if (!allowed || previous?.Kind == TraceKind.Completed || entry.Milliseconds < (previous?.Milliseconds ?? 0))
            {
                throw new InvalidDataException("Invalid trace event sequence.");
            }

            answered |= entry.Kind == TraceKind.Answer;
            entries.Add(entry);
        }

        if (entries.LastOrDefault()?.Kind != TraceKind.Completed)
        {
            throw new InvalidDataException("Incomplete trace recording.");
        }

        return entries;
    }

    /// <summary>Identifies the recording schema before the first event.</summary>
    /// <param name="Format">The application-specific file format.</param>
    /// <param name="Version">The event schema version.</param>
    private sealed record Header(string Format, int Version);

    private const byte LINE_FEED = (byte)'\n';
    private const int MAX_BYTES = 4 * 1024 * 1024;
    private static readonly Header _current = new("simpleagent.trace", 1);
    private static readonly UTF8Encoding _utf8 = new(false, true);
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };
    private readonly OutputFile _destination;
    private readonly MemoryStream _buffer = new();
}
