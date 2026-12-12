using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace SealBot.Answers;

/// <summary>Shows a prominent result or a comparison on a common zero-based scale.</summary>
internal partial class NumericCard : UserControl
{
    internal NumericCard(Calculation result)
    {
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

/// <summary>One chart row with complementary widths relative to the largest value.</summary>
/// <param name="Label">Category displayed above the bar.</param>
/// <param name="Value">Original magnitude, including decimal precision.</param>
/// <param name="Filled">Proportional width of the accent stripe.</param>
/// <param name="Empty">Unused portion of the track.</param>
internal sealed record Bar(string Label, decimal Value, GridLength Filled, GridLength Empty);

/// <summary>Reported calculation with the original input and an optional explanation.</summary>
/// <param name="Label">Input expression or quantity.</param>
/// <param name="Value">Formatted result including units.</param>
/// <param name="Details">Optional formula or precision note.</param>
internal sealed record Calculation(string Label, string Value, string? Details)
{
    internal bool IsValid => AnswerWidget.IsLabel(Label) && AnswerWidget.IsLabel(Value)
        && (Details is null || AnswerWidget.IsLabel(Details));
}

/// <summary>One labeled measurement in a comparison or time series.</summary>
/// <param name="Label">Category name.</param>
/// <param name="Value">Reported magnitude in the common unit.</param>
internal sealed record Quantity(string Label, [property: System.Text.Json.Serialization.JsonRequired] decimal Value);

/// <summary>Comparable quantities in the same unit, in the order provided by the assistant.</summary>
/// <param name="Title">Name and unit of the measure.</param>
/// <param name="Items">Quantities to compare.</param>
internal sealed record Comparison(string Title, Quantity[] Items)
{
    internal bool IsValid => AnswerWidget.IsLabel(Title) && Items is { Length: >= MIN_ITEMS and <= MAX_ITEMS }
        && Items.All(item => item is { Value: >= 0 } && AnswerWidget.IsLabel(item.Label));

    private const int MIN_ITEMS = 2;
    private const int MAX_ITEMS = 10;
}
