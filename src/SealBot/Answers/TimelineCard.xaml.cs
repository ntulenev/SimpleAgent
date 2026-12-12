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
        AutomationProperties.SetName(this, timeline.Title + Environment.NewLine +
            string.Join(Environment.NewLine, timeline.Events.Select(item =>
                $"{item.When} · {item.Label}" + (item.Details is null ? string.Empty : $" — {item.Details}"))));
    }
}

/// <summary>Chronologically ordered milestones for one schedule or history.</summary>
/// <param name="Title">Name of the timeline.</param>
/// <param name="Events">Events in the original order, including simultaneous events.</param>
internal sealed record Timeline(string Title, Milestone[] Events)
{
    internal bool IsValid => AnswerWidget.IsLabel(Title) && Events is { Length: >= MIN_EVENTS and <= MAX_EVENTS }
        && Events.All(item => item is not null && AnswerWidget.IsLabel(item.When) && AnswerWidget.IsLabel(item.Label)
            && (item.Details is null || AnswerWidget.IsLabel(item.Details)));

    private const int MIN_EVENTS = 2;
    private const int MAX_EVENTS = 12;
}

/// <summary>A dated event with optional context.</summary>
/// <param name="When">Localized time, date or period.</param>
/// <param name="Label">What happened or is planned.</param>
/// <param name="Details">Optional additional context such as a venue.</param>
internal sealed record Milestone(string When, string Label, string? Details);
