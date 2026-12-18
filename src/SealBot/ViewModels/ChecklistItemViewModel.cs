using System.ComponentModel;

namespace SealBot;

/// <summary>Represents one independently selectable task in a checklist answer.</summary>
internal sealed class ChecklistItemViewModel : INotifyPropertyChanged
{
    internal ChecklistItemViewModel(string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        Label = label;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public string Label { get; }
    public bool Completed
    {
        get => _completed;
        set
        {
            if (_completed != value)
            {
                _completed = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Completed)));
            }
        }
    }

    private bool _completed;
}
