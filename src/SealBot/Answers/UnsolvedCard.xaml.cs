using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace SealBot.Answers;

/// <summary>Shows the reason a task stopped and a possible next step. Error text stays literal.</summary>
internal partial class UnsolvedCard : UserControl
{
    internal UnsolvedCard(Unsolved issue)
    {
        InitializeComponent();
        DataContext = issue;
        NextStep.Visibility = issue.Next is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(this, issue.Title + Environment.NewLine + issue.Reason +
            (issue.Next is null ? string.Empty : Environment.NewLine + issue.Next));
    }
}

/// <summary>Describes a final unresolved task in the language of the response.</summary>
/// <param name="Title">Short summary of the missing outcome.</param>
/// <param name="Reason">Explanation of what prevented completion.</param>
/// <param name="Next">Optional action that could unblock the task.</param>
internal sealed record Unsolved(string Title, string Reason, string? Next)
{
    internal bool IsValid => AnswerWidget.IsLabel(Title) && IsExplanation(Reason)
        && (Next is null || IsExplanation(Next));

    private static bool IsExplanation(string text) => !string.IsNullOrWhiteSpace(text)
        && text.Length <= MAX_EXPLANATION_LENGTH;

    private const int MAX_EXPLANATION_LENGTH = 600;
}
