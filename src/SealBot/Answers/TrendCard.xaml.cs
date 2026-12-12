using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SealBot.Answers;

/// <summary>Plots an ordered series with one point centered above each exact value and period.</summary>
internal partial class TrendCard : UserControl
{
    internal TrendCard(Trend trend)
    {
        InitializeComponent();
        DataContext = trend;
        AutomationProperties.SetName(this, trend.Title + Environment.NewLine +
            string.Join(Environment.NewLine, trend.Items.Select(item => $"{item.Label} · {item.Value}")));
        foreach (var item in trend.Items)
        {
            var dot = new Ellipse
            {
                Width = DIAMETER, Height = DIAMETER, StrokeThickness = 2, ToolTip = $"{item.Label} · {item.Value}"
            };
            dot.SetResourceReference(Shape.FillProperty, "Accent");
            dot.SetResourceReference(Shape.StrokeProperty, "Surface");
            Plot.Children.Add(dot);
            _dots.Add(dot);
        }
    }

    private void Redraw(object sender, SizeChangedEventArgs e)
    {
        var items = ((Trend)DataContext).Items;
        decimal min = items.Min(item => item.Value);
        decimal max = items.Max(item => item.Value);
        double width = Plot.ActualWidth / items.Length;
        double height = Plot.ActualHeight - DIAMETER;
        double Top(decimal value) => RADIUS + (1 - Fraction(value, min, max)) * height;

        Baseline.Visibility = min < 0 && max > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Baseline.Visibility == Visibility.Visible)
        {
            Baseline.X2 = Plot.ActualWidth;
            Baseline.Y1 = Baseline.Y2 = Top(0);
        }

        var points = new PointCollection();
        for (int i = 0; i < items.Length; i++)
        {
            var point = new Point((i + HALF) * width, Top(items[i].Value));
            points.Add(point);
            Canvas.SetLeft(_dots[i], point.X - RADIUS);
            Canvas.SetTop(_dots[i], point.Y - RADIUS);
        }
        Curve.Points = points;
    }

    internal static double Fraction(decimal value, decimal min, decimal max)
    {
        if (min == max)
        {
            return HALF;
        }

        // A span across opposite decimal extremes can exceed decimal.MaxValue.
        return min < 0 && max > 0
            ? ((double)value - (double)min) / ((double)max - (double)min)
            : (double)((value - min) / (max - min));
    }

    private const double HALF = 0.5;
    private const double DIAMETER = 10;
    private const double RADIUS = DIAMETER * HALF;
    private readonly List<Ellipse> _dots = [];
}

/// <summary>One evenly spaced series in the order supplied by the answer.</summary>
/// <param name="Title">Name and common unit of the measurement.</param>
/// <param name="Items">Periods and their signed values.</param>
internal sealed record Trend(string Title, Quantity[] Items)
{
    internal bool IsValid => AnswerWidget.IsLabel(Title) && Items is { Length: >= MIN_POINTS and <= MAX_POINTS }
        && Items.All(item => item is not null && AnswerWidget.IsLabel(item.Label));

    private const int MIN_POINTS = 2;
    private const int MAX_POINTS = 8;
}
