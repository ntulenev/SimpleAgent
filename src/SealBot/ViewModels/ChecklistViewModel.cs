using System.ComponentModel;
using SealBot.Answers;

namespace SealBot;

/// <summary>Tracks the progress and accessible Markdown of a single checklist answer.</summary>
internal sealed class ChecklistViewModel : INotifyPropertyChanged
{
    internal ChecklistViewModel(Checklist checklist)
    {
        ArgumentNullException.ThrowIfNull(checklist);
        Title = checklist.Title;
        Items = checklist.Items.Select(label => new ChecklistItemViewModel(label)).ToArray();
        foreach (var item in Items)
        {
            item.PropertyChanged += (_, _) =>
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Completed)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Progress)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Markdown)));
            };
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public string Title { get; }
    public IReadOnlyList<ChecklistItemViewModel> Items { get; }
    public int Completed => Items.Count(item => item.Completed);
    public string Progress => $"{Completed} / {Items.Count}";
    public string Markdown => Title + Environment.NewLine + string.Join(Environment.NewLine,
        Items.Select(item => (item.Completed ? "- [x] " : "- [ ] ") + item.Label));
}
