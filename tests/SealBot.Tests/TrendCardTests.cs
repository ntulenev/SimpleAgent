using System.Windows;
using SealBot.Answers;
using Xunit;

namespace SealBot.Tests;

public sealed class TrendCardTests
{
    [Fact]
    public Task ResizesAndKeepsSignedValuesAlignedWithTheirLabelsAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        var card = Assert.IsType<TrendCard>(AnswerWidget.Parse("trend", """
            {"title":"°C","items":[{"label":"Mon","value":-3},{"label":"Tue","value":0},{"label":"Wed","value":3}]}
            """));
        card.Measure(new Size(500, 300));
        card.Arrange(new Rect(0, 0, 500, 300));
        card.UpdateLayout();
        var points = card.Curve.Points;
        Assert.Equal(3, points.Count);
        Assert.True(points[0].Y > points[1].Y && points[1].Y > points[2].Y);
        Assert.Equal(card.Baseline.Y1, points[1].Y);
        Assert.Equal(card.Plot.ActualWidth / 2, points[1].X, 6);
        card.Arrange(new Rect(0, 0, 700, 300));
        card.UpdateLayout();
        Assert.True(card.Curve.Points[1].X > points[1].X);
    });

    [Fact]
    public void FlatAndExtremeSeriesRemainFinite()
    {
        Assert.Equal(0.5, TrendCard.Fraction(7, 7, 7));
        Assert.Equal(0.5, TrendCard.Fraction(0, decimal.MinValue, decimal.MaxValue));
        Assert.Equal(0, TrendCard.Fraction(decimal.MaxValue - 1, decimal.MaxValue - 1, decimal.MaxValue));
    }

    [Fact]
    public void MissingValuesDoNotBecomeZero() =>
        Assert.Null(AnswerWidget.Parse("trend",
            """{"title":"Test","items":[{"label":"A","value":0},{"label":"B"}]}"""));
}
