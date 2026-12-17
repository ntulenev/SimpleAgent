using System.Windows.Documents;
using SealBot.Answers;
using Xunit;

namespace SealBot.Tests;

public sealed class WeatherTests
{
    [Fact]
    public Task RendersWeatherWithDailyDetailsAndKeepsFollowingSourceAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        var document = AnswerView.Create("""
            ```weather
            {"location":"Берлин","period":"сегодня, 12 декабря 2026","temperature":"3 °C",
             "condition":"Переменная облачность, днем небольшой снег","details":"Ночью около 0 °C",
             "days":[{"period":"воскресенье, 13 декабря 2026","temperature":"2 °C",
             "condition":"Холодно, снег и снежная крупа утром, затем смесь снега и дождя",
             "details":"Ночью до -2 °C; ожидается 1–3 см снега"}]}
            ```
            [Источник](https://example.org)
            """).Document;
        var card = Assert.IsType<WeatherCard>(Assert.IsType<BlockUIContainer>(document.Blocks.FirstBlock).Child);
        var weather = Assert.IsType<Weather>(card.DataContext);
        Assert.Equal("Берлин", weather.Location);
        Assert.StartsWith("Ночью", Assert.Single(weather.Days!).Details);
        Assert.IsType<Hyperlink>(Assert.IsType<Paragraph>(document.Blocks.LastBlock).Inlines.FirstInline);
    });

    [Theory]
    [InlineData("3 °C")]
    [InlineData("3 °c")]
    [InlineData("3 °\u0421")]
    [InlineData("3 °\u0441")]
    [InlineData("37 °F")]
    [InlineData("37 °f")]
    public void ForecastRecognizesTemperatureSuffixes(string temperature)
    {
        var forecast = new Forecast { Period = "Today", Condition = "Cloudy", Temperature = temperature };
        Assert.True(forecast.IsComplete);
    }

    [Fact]
    public Task AcceptsCurrentConditionsWithoutAForecastAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        Assert.IsType<WeatherCard>(AnswerWidget.Parse("weather", CURRENT));
        Assert.IsType<Paragraph>(AnswerView.Create("```weather\n" + CURRENT).Document.Blocks.FirstBlock);
    });

    [Theory]
    [InlineData("{}")]
    [InlineData("{broken")]
    [InlineData("""{"location":"A","period":"Today","condition":"Rain","temperature":"12"}""")]
    [InlineData("""{"location":"A","period":"Today","condition":"Rain","temperature":"4°C","days":[null]}""")]
    [InlineData("""{"location":"A","period":"Today","condition":"Rain","temperature":"4°C","extra":"data"}""")]
    public Task InvalidWeatherKeepsOriginalDataAsync(string content) => AnswerViewTests.OnDesktopAsync(() =>
    {
        var document = AnswerView.Create($"```weather\n{content}\n```").Document;
        Assert.IsType<Paragraph>(document.Blocks.FirstBlock);
        Assert.Contains(content, new TextRange(document.ContentStart, document.ContentEnd).Text);
    });

    private const string CURRENT = """{"location":"Boston","period":"Now","condition":"Fog","temperature":"50°F"}""";
}
