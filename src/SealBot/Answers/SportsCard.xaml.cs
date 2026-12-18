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
        ArgumentNullException.ThrowIfNull(brief);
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
