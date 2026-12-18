using System.Windows.Automation;
using System.Windows.Controls;

namespace SealBot.Answers;

/// <summary>Shows events along a time axis without reinterpreting localized date labels.</summary>
internal partial class TimelineCard : UserControl
{
    internal TimelineCard(Timeline timeline)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        InitializeComponent();
        DataContext = timeline;
        var lines = timeline.Events.Select(item =>
            $"{item.When} · {item.Label}" + (item.Details is null ? string.Empty : $" — {item.Details}"));
        string text = timeline.Title + Environment.NewLine + string.Join(Environment.NewLine, lines);
        AutomationProperties.SetName(this, timeline.Note is null ? text : text + Environment.NewLine + timeline.Note);
    }

    internal void ShowAthlete() => Athlete.Visibility = System.Windows.Visibility.Visible;
}
