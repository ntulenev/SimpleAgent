using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace SealBot.Answers;

/// <summary>Tracks local checklist progress for this answer without submitting another request.</summary>
internal partial class ChecklistCard : UserControl
{
    internal ChecklistCard(Checklist checklist)
    {
        InitializeComponent();
        Heading.Text = checklist.Title;
        foreach (var task in checklist.Items)
        {
            var label = new TextBlock { Text = task, TextWrapping = TextWrapping.Wrap };
            var box = new CheckBox { Content = label };
            AutomationProperties.SetName(box, task);
            box.Checked += UpdateTask;
            box.Unchecked += UpdateTask;
            Tasks.Children.Add(box);
        }
        RefreshProgress();
    }

    private void UpdateTask(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        ((TextBlock)box.Content).TextDecorations = box.IsChecked == true ? TextDecorations.Strikethrough : null;
        RefreshProgress();
    }

    private void RefreshProgress()
    {
        var tasks = Tasks.Children.Cast<CheckBox>();
        int total = Tasks.Children.Count;
        int completed = tasks.Count(task => task.IsChecked == true);
        Count.Text = $"{completed} / {total}";
        Done.Width = new GridLength(completed, GridUnitType.Star);
        Remaining.Width = new GridLength(total - completed, GridUnitType.Star);
        AutomationProperties.SetName(this, Heading.Text + Environment.NewLine +
            string.Join(Environment.NewLine, tasks.Select(task =>
                (task.IsChecked == true ? "- [x] " : "- [ ] ") + AutomationProperties.GetName(task))));
    }
}

/// <summary>A bounded list of actions the user can check off.</summary>
/// <param name="Title">Goal of the list.</param>
/// <param name="Items">Pending tasks in display order.</param>
internal sealed record Checklist(string Title, string[] Items)
{
    internal bool IsValid => AnswerWidget.IsLabel(Title) && Items is { Length: > 0 and <= MAX_TASKS }
        && Items.All(AnswerWidget.IsLabel);

    private const int MAX_TASKS = 15;
}
