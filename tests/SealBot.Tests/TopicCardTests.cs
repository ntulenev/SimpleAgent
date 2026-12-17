using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using SealBot.Answers;
using Xunit;

namespace SealBot.Tests;

public sealed class TopicCardTests
{
    [Theory]
    [InlineData("timeline")]
    [InlineData("json")]
    [InlineData("")]
    public Task DisplaysTheSingleReportedBackyardUltraMilestoneAsync(string tag) => AnswerViewTests.OnDesktopAsync(() =>
    {
        string answer = $$"""
            Вот таймлайн.

            ```{{tag}}
            {"title":"Мальта Backyard Ultra – 2024","events":[
              {"when":"19–20 Oct 2024","label":"21 круг","details":"140.826 км"}
            ]}
            ```

            [Источник](https://example.org)
            """;
        const string question = "На Мальте щас проходит Backyard Ultra. Найди таймлайн прошлого года";
        var view = Assert.IsType<FlowDocumentScrollViewer>(AnswerView.CreateForChat(answer, question, out var copy));
        var container = Assert.Single(view.Document.Blocks.OfType<BlockUIContainer>());
        var card = Assert.IsType<TimelineCard>(container.Child);
        Assert.Equal(Visibility.Visible, card.Athlete.Visibility);
        Assert.Single(Assert.IsType<Timeline>(card.DataContext).Events);
        Assert.Contains("19–20 Oct 2024 · 21 круг — 140.826 км", copy());
        Assert.Contains("[Источник](https://example.org)", copy());
        Assert.DoesNotContain("```", copy());
    });

    [Fact]
    public Task ShowsFinishInSportsCardWithoutSplitTimesAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        const string answer = """
            ```json
            {"sport":"Бег","title":"Backyard Ultra","result":"21 круг","summary":"Нет данных по кругам."}
            ```
            """;
        var view = Assert.IsType<FlowDocumentScrollViewer>(
            AnswerView.CreateForChat(answer, "Backyard Ultra?", out var copy));
        Assert.IsType<SportsCard>(Assert.IsType<BlockUIContainer>(view.Document.Blocks.FirstBlock).Child);
        Assert.Contains("21 круг", copy());
        Assert.Contains("Нет данных по кругам.", copy());
    });

    [Fact]
    public Task KeepsRaceNotesWhenSportsBlockContainsEventsAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        const string answer = """
            ```sports
            {"title":"Backyard Ultra","events":[{"when":"08:00","label":"Start"},{"when":"09:00","label":"Lap 1"}],
             "note":"No further splits available."}
            ```
            """;
        var view = Assert.IsType<FlowDocumentScrollViewer>(
            AnswerView.CreateForChat(answer, "Backyard Ultra?", out var copy));
        var card = Assert.IsType<TimelineCard>(Assert.IsType<BlockUIContainer>(view.Document.Blocks.FirstBlock).Child);
        Assert.Equal(2, Assert.IsType<Timeline>(card.DataContext).Events.Length);
        Assert.EndsWith("No further splits available.", copy());
        Assert.Equal(AutomationProperties.GetName(card), copy());
    });

    [Theory]
    [InlineData("Погода в Таллине?", "SealBot weather presenter")]
    [InlineData("Будет ли завтра дождь?", "SealBot weather presenter")]
    [InlineData("Who won the backyard ultra?", "SealBot athlete")]
    public Task PreservesPlainAnswerAndLinksWithMascotAsync(string question, string presenter) =>
        AnswerViewTests.OnDesktopAsync(() =>
        {
            const string answer = "**Сводка**\n\n[Источник](https://example.org)";
            var card = Assert.IsType<TopicCard>(AnswerView.CreateForChat(answer, question, out var copy));
            Assert.Equal(presenter, AutomationProperties.GetName(card.Presenter));
            var view = Assert.IsType<FlowDocumentScrollViewer>(card.Body.Content);
            Assert.IsType<Hyperlink>(Assert.IsType<Paragraph>(view.Document.Blocks.LastBlock).Inlines.FirstInline);
            Assert.Equal(answer, copy());
        });

    [Theory]
    [InlineData("weather")]
    [InlineData("json")]
    [InlineData("")]
    public Task RendersWeatherWithCyrillicTemperatureUnitAsync(string tag) => AnswerViewTests.OnDesktopAsync(() =>
    {
        string answer = $$"""
            ```{{tag}}
            {"location":"Таллин","period":"Сегодня","condition":"Облачно","temperature":"−2 °С"}
            ```
            """;
        var view = Assert.IsType<FlowDocumentScrollViewer>(
            AnswerView.CreateForChat(answer, "Как погода?", out var copy));
        Assert.IsType<WeatherCard>(Assert.IsType<BlockUIContainer>(view.Document.Blocks.FirstBlock).Child);
        Assert.Contains("−2 °С", copy());
    });

    [Theory]
    [InlineData("Погода в Берлине, только текстом", "Солнечно")]
    [InlineData("Транспорт в Берлине", "Поезд")]
    [InlineData("Погоди минутку", "Хорошо")]
    [InlineData("Погода без виджета", "Солнечно")]
    [InlineData("Покажи погоду в JSON",
        "```json\n{\"location\":\"A\",\"period\":\"B\",\"condition\":\"C\",\"temperature\":\"2°C\"}\n```")]
    [InlineData("Погода в Таллине", "```weather\n{}\n```")]
    [InlineData("Счёт в хоккее", "```json\n{\"title\":\"T\",\"events\":[]}\n```")]
    [InlineData("Счёт в хоккее", "```json\nnot JSON\n```")]
    public Task PreservesExplicitFormatsAndInvalidCodeAsync(string question, string answer) =>
        AnswerViewTests.OnDesktopAsync(() =>
        {
            var view = Assert.IsType<FlowDocumentScrollViewer>(
                AnswerView.CreateForChat(answer, question, out var copy));
            Assert.IsType<Paragraph>(view.Document.Blocks.FirstBlock);
            Assert.Equal(answer, copy());
        });
}
