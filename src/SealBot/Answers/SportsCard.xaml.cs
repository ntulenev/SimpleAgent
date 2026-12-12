using System.Windows.Automation;
using System.Windows.Controls;

namespace SealBot.Answers;

/// <summary>Displays a sports answer alongside SealBot in athletic kit.</summary>
internal partial class SportsCard : UserControl
{
    /// <summary>Uses the same sports data for the card, screen readers and copying.</summary>
    /// <param name="brief">Validated sports answer in the user's language.</param>
    internal SportsCard(SportsBrief brief)
    {
        InitializeComponent();
        DataContext = brief;
        List<string> lines = [brief.Sport, brief.Title];
        if (brief.Result is not null)
        {
            lines.Add(brief.Result);
        }
        lines.Add(brief.Summary);
        if (brief.Facts is not null)
        {
            lines.AddRange(brief.Facts.Select(fact => $"{fact.Label} · {fact.Value}"));
        }
        AutomationProperties.SetName(this, string.Join(Environment.NewLine, lines));
    }
}

/// <summary>One supporting detail such as a venue, period score or ranking.</summary>
/// <param name="Label">Name of the detail.</param>
/// <param name="Value">Formatted value including units where applicable.</param>
internal sealed record SportsFact(string Label, string Value);

/// <summary>Sports information that can be shown with or without a score.</summary>
/// <param name="Sport">Sport or discipline shown above the title.</param>
/// <param name="Title">Participants, event or topic of the question.</param>
/// <param name="Summary">Short answer or context for the result.</param>
/// <param name="Result">Optional score, time or measurement with its original formatting.</param>
/// <param name="Facts">Optional supporting details in display order.</param>
internal sealed record SportsBrief(string Sport, string Title, string Summary, string? Result, SportsFact[]? Facts)
{
    internal bool IsValid => AnswerWidget.IsLabel(Sport) && AnswerWidget.IsLabel(Title)
        && AnswerWidget.IsSingleLine(Summary, MAX_SUMMARY_LENGTH)
        && (Result is null || AnswerWidget.IsSingleLine(Result, MAX_RESULT_LENGTH))
        && (Facts is null || Facts.Length <= MAX_FACTS && Facts.All(fact =>
            fact is not null && AnswerWidget.IsLabel(fact.Label) && AnswerWidget.IsLabel(fact.Value)));

    private const int MAX_SUMMARY_LENGTH = 480;
    private const int MAX_RESULT_LENGTH = 32;
    private const int MAX_FACTS = 6;
}
