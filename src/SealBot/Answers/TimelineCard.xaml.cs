using System.Windows.Automation;
using System.Windows.Controls;

namespace SealBot.Answers;

/// <summary>Shows events along a time axis without reinterpreting localized date labels.</summary>
internal partial class TimelineCard : UserControl
{
    internal TimelineCard(Timeline timeline)
    {
        InitializeComponent();
        DataContext = timeline;
        var lines = timeline.Events.Select(item =>
            $"{item.When} · {item.Label}" + (item.Details is null ? string.Empty : $" — {item.Details}"));
        string text = timeline.Title + Environment.NewLine + string.Join(Environment.NewLine, lines);
        AutomationProperties.SetName(this, timeline.Note is null ? text : text + Environment.NewLine + timeline.Note);
    }

    internal void ShowAthlete() => Athlete.Visibility = System.Windows.Visibility.Visible;
}

/// <summary>Chronologically ordered milestones for one schedule or history.</summary>
/// <param name="Title">Name of the timeline.</param>
/// <param name="Events">Events in the original order, including simultaneous events.</param>
/// <param name="Note">Optional context, such as a limitation on the available race splits.</param>
internal sealed record Timeline(string Title, Milestone[] Events, string? Note = null)
{
    internal bool IsValid => AnswerWidget.IsLabel(Title) && Events is { Length: >= MIN_EVENTS and <= MAX_EVENTS }
        && (Note is null || AnswerWidget.IsSingleLine(Note, MAX_NOTE_LENGTH))
        && Events.All(item => item is not null && AnswerWidget.IsLabel(item.When) && AnswerWidget.IsLabel(item.Label)
            && (item.Details is null || AnswerWidget.IsSingleLine(item.Details, MAX_NOTE_LENGTH)));

    private const int MIN_EVENTS = 1;
    private const int MAX_EVENTS = 12;
    private const int MAX_NOTE_LENGTH = 480;
}

/// <summary>A dated event with optional context.</summary>
/// <param name="When">Localized time, date or period.</param>
/// <param name="Label">What happened or is planned.</param>
/// <param name="Details">Optional additional context such as a venue.</param>
internal sealed record Milestone(string When, string Label, string? Details);
