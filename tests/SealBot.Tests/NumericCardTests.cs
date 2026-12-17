using SealBot.Answers;
using Xunit;

namespace SealBot.Tests;

public sealed class NumericCardTests
{
    [Fact]
    public Task DisplaysLocalizedConversionAndWorkingAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        var card = Assert.IsType<NumericCard>(AnswerWidget.Parse("result",
            """{"label":"72 °F","value":"22,2 °C","details":"(72 − 32) × 5/9"}"""));
        Assert.Equal("22,2 °C", card.Value.Text);
        Assert.Equal("(72 − 32) × 5/9", card.Details.Text);
    });

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 4, 0.25)]
    [InlineData(42, 42, 1)]
    public Task BarsShareOneScaleAsync(int first, int second, double expected) => AnswerViewTests.OnDesktopAsync(() =>
    {
        var card = Assert.IsType<NumericCard>(AnswerWidget.Parse("bars", $$$"""
            {"title":"Orders","items":[{"label":"A","value":{{{first}}}},{"label":"B","value":{{{second}}}}]}
            """));
        Assert.Equal(2, card.Rows.Items.Count);
        var width = Assert.IsType<Bar>(card.Rows.Items[0]).Filled;
        Assert.True(width.IsStar);
        Assert.Equal(expected, width.Value);
    });

    [Theory]
    [InlineData("result", """{"label":"Question","value":""}""")]
    [InlineData("bars", """{"title":"Test","items":[{"label":"A","value":1},{"label":"B","value":-1}]}""")]
    [InlineData("bars", """{"title":"Test","items":[{"label":"A","value":1},{"label":"B"}]}""")]
    [InlineData("bars", """{"title":"Test","items":[{"label":"A","value":1}]}""")]
    [InlineData("bars", """{"title":"Test","items":null}""")]
    [InlineData("unknown", "{}")]
    public void UnsupportedDataIsNotPlotted(string kind, string content) =>
        Assert.Null(AnswerWidget.Parse(kind, content));
}
