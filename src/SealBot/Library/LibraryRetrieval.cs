using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SealBot;

/// <summary>Serves local library requests during one question and forwards unrelated calls to their origin.</summary>
internal sealed class LibraryRetrieval : ILibraryTools
{
    internal LibraryRetrieval(LibraryIndex index, IAttachmentLoader loader, ILibraryEmbeddings? embeddings,
        int? window, IExternalTools? external)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(loader);
        _index = index;
        _loader = loader;
        _embeddings = embeddings;
        _window = window;
        _external = external;
    }

    /// <inheritdoc/>
    public IReadOnlyList<ExternalToolDefinition> Definitions => _external?.Definitions ?? [];

    /// <inheritdoc/>
    public Task<ToolExecution> ExecuteAsync(FunctionCall call, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(call);
        return _external?.ExecuteAsync(call, token)
            ?? Task.FromResult(ToolExecution.Failed(call, "External tools are unavailable."));
    }

    /// <inheritdoc/>
    public async Task<ToolExecution> RetrieveAsync(FunctionCall call, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(call);
        token.ThrowIfCancellationRequested();
        try
        {
            using var json = JsonDocument.Parse(call.Arguments);
            var input = json.RootElement;
            if (call.Name == ToolNames.LIBRARY_READ)
            {
                if (!Read(input, REFERENCE, out var reference) || Resolve(reference) is not { } match)
                {
                    return ToolExecution.Failed(call, "Choose an existing library reference from this question.");
                }
                var file = await LibraryResult.LoadAsync(match, _loader, token);
                var neighbors = KnowledgeBase.Neighbors(file, match.Passage, token);
                return Publish(call, neighbors.Select(passage => match with { Passage = passage }), reference);
            }
            if (call.Name == ToolNames.LIBRARY_VERIFY)
            {
                if (!Read(input, REFERENCE, out var source, PAIR) || !Read(input, QUOTE, out var quote, PAIR))
                {
                    return ToolExecution.Failed(call, "Supply one reference and a literal quotation.");
                }
                var verdict = LibraryEvidence.Check(Passages, source, quote);
                return ToolExecution.FromExternalTool(call, JsonSerializer.Serialize(verdict));
            }
            if (call.Name == ToolNames.LIBRARY_FOLLOW)
            {
                return await FollowAsync(call, input, token);
            }
            if (call.Name != ToolNames.LIBRARY_SEARCH || !Read(input, QUERY, out var query)
                || LibraryDatabase.Terms(query).Length == 0)
            {
                return ToolExecution.Failed(call, "Supply one short library query.");
            }
            var result = await _index.SearchAsync(query, _loader, _embeddings, _window, null, token, expand: true);
            await result.CreateTaskAsync(query, [], null, _loader, token);
            token.ThrowIfCancellationRequested();
            return Publish(call, result.Matches);
        }
        catch (JsonException)
        {
            return ToolExecution.Failed(call, "Invalid library arguments.");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or NotSupportedException or FormatException)
        {
            token.ThrowIfCancellationRequested();
            return ToolExecution.Failed(call, "Library evidence unavailable. Check the selection and source files.");
        }
    }

    private async Task<ToolExecution> FollowAsync(FunctionCall call, JsonElement input, CancellationToken token)
    {
        if (!Read(input, REFERENCE, out var reference, PAIR) || Resolve(reference) is not { } origin
            || !Read(input, QUERY, out var query, PAIR) || query.Length < MIN_PHRASE
            || LibraryDatabase.Terms(query).Length == 0
            || !origin.Passage.Text.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return ToolExecution.Failed(call, "Quote a phrase from an existing library reference.");
        }
        await LibraryResult.LoadAsync(origin, _loader, token);
        var result = await _index.SearchAsync(query, _loader, null, _window, null, token, origin: origin);
        await result.CreateTaskAsync(query, [], null, _loader, token);
        token.ThrowIfCancellationRequested();
        return Publish(call, result.Matches, reference);
    }

    internal void Seed(ImmutableArray<IndexedPassage> initial) => _matches.AddRange(initial);

    private IndexedPassage? Resolve(string reference) => _matches
        .Where((item, index) => LibraryExcerpt.At(item.Passage, index).Reference == reference).FirstOrDefault();

    private ToolExecution Publish(FunctionCall call, IEnumerable<IndexedPassage> matches,
        string? parent = null)
    {
        var excerpts = new List<LibraryExcerpt>();
        foreach (var hit in matches)
        {
            int index = _matches.FindIndex(item => item.Path == hit.Path && item.Digest == hit.Digest
                && item.Passage == hit.Passage);
            if (index < 0)
            {
                index = _matches.Count;
                _matches.Add(hit);
                if (parent is not null)
                {
                    _parents.Add(LibraryExcerpt.At(hit.Passage, index).Reference, parent);
                }
            }
            excerpts.Add(LibraryExcerpt.At(hit.Passage, index));
        }
        return ToolExecution.FromExternalTool(call, JsonSerializer.Serialize(excerpts));
    }

    private static bool Read(JsonElement input, string name, out string value, int count = 1)
    {
        value = string.Empty;
        if (input.ValueKind != JsonValueKind.Object || input.EnumerateObject().Count() != count
            || !input.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return false;
        }
        value = element.GetString()!.Trim();
        return value.Length is > 0 and <= MAX_QUERY && !value.Any(char.IsControl);
    }

    internal ImmutableArray<KnowledgePassage> Passages => [.. _matches.Select(item => item.Passage)];

    internal string? Parent(string reference) => _parents.GetValueOrDefault(reference);

    private const int MIN_PHRASE = 3;
    private const string QUOTE = "quote";
    private const int PAIR = 2;
    private readonly Dictionary<string, string> _parents = [];
    private const int MAX_QUERY = 256;
    private const string REFERENCE = "reference";
    private const string QUERY = "query";
    private readonly LibraryIndex _index;
    private readonly IAttachmentLoader _loader;
    private readonly ILibraryEmbeddings? _embeddings;
    private readonly int? _window;
    private readonly IExternalTools? _external;
    private readonly List<IndexedPassage> _matches = [];
}
