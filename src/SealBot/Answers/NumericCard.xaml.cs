using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace SealBot.Answers;

/// <summary>Shows a prominent result or a comparison on a common zero-based scale.</summary>
internal partial class NumericCard : UserControl
{
    internal NumericCard(Calculation result)
    {
        ArgumentNullException.ThrowIfNull(result);
        InitializeComponent();
        Heading.Text = result.Label;
        Value.Text = result.Value;
        Details.Text = result.Details;
        Details.Visibility = result.Details is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(this, $"{result.Label} → {result.Value}" +
            (result.Details is null ? string.Empty : Environment.NewLine + result.Details));
    }

    internal NumericCard(Comparison chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        InitializeComponent();
        Heading.Text = chart.Title;
        AutomationProperties.SetName(this, chart.Title + Environment.NewLine +
            string.Join(Environment.NewLine, chart.Items.Select(item => $"{item.Label} · {item.Value}")));
        Value.Visibility = Details.Visibility = Visibility.Collapsed;
        decimal maximum = chart.Items.Max(item => item.Value);
        Rows.ItemsSource = chart.Items.Select(item =>
        {
            double fraction = maximum == 0 ? 0 : (double)(item.Value / maximum);
            return new Bar(item.Label, item.Value, new GridLength(fraction, GridUnitType.Star),
                new GridLength(1 - fraction, GridUnitType.Star));
        }).ToArray();
    }
}
