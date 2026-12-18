using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace SealBot.Answers;

/// <summary>Shows the reason a task stopped and a possible next step. Error text stays literal.</summary>
internal partial class UnsolvedCard : UserControl
{
    internal UnsolvedCard(Unsolved issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        InitializeComponent();
        DataContext = issue;
        NextStep.Visibility = issue.Next is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(this, issue.Title + Environment.NewLine + issue.Reason +
            (issue.Next is null ? string.Empty : Environment.NewLine + issue.Next));
    }
}
