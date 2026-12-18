using SimpleAgent.Hosting;

namespace SealBot.Tests;

internal sealed class MemoryFixture : IMemoryWorkspace
{
    public void SelectProfile(string? profile) => ActiveProfile = profile;

    public IReadOnlyList<MemoryNote> Notes() => Current.ToArray();

    public long Add(string kind, string text)
    {
        Current.Insert(0, new MemoryNote(++_id, kind, text));
        return _id;
    }

    public long Accept(MemorySuggestion suggestion)
    {
        long id = Add(suggestion.Kind, suggestion.Text);
        Current[0] = Current[0] with { Source = suggestion.Source };
        return id;
    }

    public bool Edit(long id, string text)
    {
        int position = Current.FindIndex(note => note.Id == id);
        if (position < 0)
        {
            return false;
        }
        Current[position] = Current[position] with { Text = text };
        return true;
    }

    public bool Forget(long id) => Current.RemoveAll(note => note.Id == id) != 0;
    public IReadOnlyList<string> Recall(string question) => throw new NotSupportedException();
    public IReadOnlyList<string> List(string? query) => throw new NotSupportedException();

    private List<MemoryNote> Current
    {
        get
        {
            string key = ActiveProfile ?? throw new InvalidOperationException();
            if (!_profiles.TryGetValue(key, out var notes))
            {
                _profiles[key] = notes = [];
            }
            return notes;
        }
    }

    public string? ActiveProfile { get; private set; }
    public bool SemanticEnabled => false;
    private readonly Dictionary<string, List<MemoryNote>> _profiles = [];
    private long _id;
}
