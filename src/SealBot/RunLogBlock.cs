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
        Children.Add(_activity);
        Children.Add(_trace);
    }

    internal void Append(TimeSpan elapsed, string label, string? summary, string description)
    {
        if (summary is not null)
        {
            var line = new TextBlock
            {
                Text = RunTrace.Clean($"{label}  ·  {summary}"), TextWrapping = TextWrapping.Wrap, Margin = _lineMargin
            };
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
        _activity.Visibility = activity ? Visibility.Visible : Visibility.Collapsed;
        _trace.Visibility = trace ? Visibility.Visible : Visibility.Collapsed;
        Visibility = trace || (activity && _activity.Children.Count != 0) ? Visibility.Visible : Visibility.Collapsed;
    }

    private static readonly Thickness _lineMargin = new(0, 3, 0, 4);
    private readonly StackPanel _activity = new();
    private readonly TextBox _trace = new()
    {
        FontFamily = new FontFamily("Consolas"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
        IsReadOnly = true, IsUndoEnabled = false, Padding = new Thickness(12), BorderThickness = new Thickness(0),
        MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
}
