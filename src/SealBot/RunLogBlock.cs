using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SimpleAgent.Terminal;

namespace SealBot;

/// <summary>Shows a run's activity summary or its selectable, chronological execution trace.</summary>
internal sealed class RunLogBlock : StackPanel
{
    internal RunLogBlock()
    {
        _trace.SetResourceReference(Control.BackgroundProperty, "Tint");
        _trace.SetResourceReference(Control.ForegroundProperty, "Ink");
        _timeline.SetResourceReference(Border.BorderBrushProperty, "Line");
        _timeline.Child = _activity;
        Children.Add(_timeline);
        Children.Add(_trace);
    }

    internal void Append(TimeSpan elapsed, string label, string? summary, string description)
    {
        if (summary is not null)
        {
            var line = new TextBlock
            {
                FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = _lineMargin
            };
            line.Inlines.Add(new System.Windows.Documents.Run(RunTrace.Clean(label)) { FontWeight = FontWeights.SemiBold });
            line.Inlines.Add("   " + RunTrace.Clean(summary));
            line.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            _activity.Children.Add(line);
        }

        bool follow = _trace.VerticalOffset + _trace.ViewportHeight >= _trace.ExtentHeight;
        _trace.AppendText($"+{elapsed.TotalSeconds:0.000}s  {label}\n{RunTrace.Clean(description)}\n\n");
        if (follow && _trace.IsVisible)
        {
            _trace.ScrollToEnd();
        }
    }

    internal void Show(bool activity, bool trace)
    {
        _timeline.Visibility = activity ? Visibility.Visible : Visibility.Collapsed;
        _trace.Visibility = trace ? Visibility.Visible : Visibility.Collapsed;
        Visibility = trace || (activity && _activity.Children.Count != 0) ? Visibility.Visible : Visibility.Collapsed;
    }

    private static readonly Thickness _lineMargin = new(0, 3, 0, 4);
    private readonly Border _timeline = new()
    {
        BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(14, 0, 0, 0)
    };
    private readonly StackPanel _activity = new();
    private readonly TextBox _trace = new()
    {
        FontFamily = new FontFamily("Consolas"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
        IsReadOnly = true, IsUndoEnabled = false, Padding = new Thickness(12), BorderThickness = new Thickness(0),
        MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
}
