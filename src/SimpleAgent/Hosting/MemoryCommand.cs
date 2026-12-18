namespace SimpleAgent.Hosting;

/// <summary>Executes a user-selected note operation without initializing a provider.</summary>
/// <param name="Action">The local operation name.</param>
/// <param name="Kind">The classification for a new note.</param>
/// <param name="Value">The note text or search phrase.</param>
internal sealed record MemoryCommand(string Action, string? Kind, string? Value)
{
    private long NoteId { get; init; }

    internal static MemoryCommand Parse(string[] args) => args switch
    {
        ["add", var kind, var text] when MemoryNote.Kinds.Contains(kind) => new("add", kind, text),
        ["show", var id] when long.TryParse(id, out long number) && number > 0 =>
            new("show", null, null) { NoteId = number },
        ["list"] => new("list", null, null),
        ["search", var query] when !string.IsNullOrWhiteSpace(query) => new("search", null, query),
        ["edit", var id, var text] when long.TryParse(id, out long number) && number > 0 =>
            new("edit", null, text) { NoteId = number },
        ["forget", var id] when long.TryParse(id, out long number) && number > 0 =>
            new("forget", null, null) { NoteId = number },
        _ => throw new ArgumentException("Use memory PROFILE add fact|preference|decision|episode TEXT, " +
            "list, show ID, search QUERY, edit ID TEXT or forget ID.")
    };

    internal IEnumerable<string> Run(IMemoryWorkspace store) => Action switch
    {
        "add" => [$"Saved note {store.Add(Kind!, Value!)}."],
        "show" => store.Notes().SingleOrDefault(item => item.Id == NoteId) is { } note
            ? [$"{note.Id} [{note.Kind}] {note.Text}", $"Source: {note.Source}"] : ["No matching note."],
        "edit" => [store.Edit(NoteId, Value!) ? "Note updated." : "No matching note."],
        "forget" => [store.Forget(NoteId) ? "Note removed." : "No matching note."],
        _ => store.List(Value)
    };
}
