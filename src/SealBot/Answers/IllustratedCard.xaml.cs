using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SimpleAgent.Models.Runs;

namespace SealBot.Answers;

/// <summary>Pairs a themed portrait with localized content and a template for each kind of row.</summary>
internal partial class IllustratedCard : UserControl
{
    internal IllustratedCard(DesktopTopic topic, string title, IEnumerable<ICardRow> rows, string? intro = null)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(rows);
        InitializeComponent();
        TopicCard.SetPortrait(Portrait, topic);
        Heading.Text = title;
        Intro.Text = intro;
        Intro.Visibility = intro is null ? Visibility.Collapsed : Visibility.Visible;
        var entries = rows.ToArray();
        Rows.ItemsSource = entries;
        List<string> lines = [title];
        if (intro is not null)
        {
            lines.Add(intro);
        }
        lines.AddRange(entries.Select(row => row.CopyText));
        AutomationProperties.SetName(this, string.Join(Environment.NewLine, lines));
    }
}
