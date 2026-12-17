using System.Windows.Automation;
using System.Windows.Documents;
using SealBot.Answers;
using Xunit;

namespace SealBot.Tests;

public sealed class SportsCardTests
{
    [Fact]
    public Task RendersMatchAndCopiesScoreFactsAndSourceAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        var view = AnswerView.Create("""
            ```sports
            {"sport":"Хоккей","title":"Север и Юг","result":"3 : 2","summary":"Финал, овертайм",
             "facts":[{"label":"Броски","value":"30 : 24"},{"label":"Зрители","value":"8 400"}]}
            ```

            [Источник](https://example.org)
            """, out var copy);
        var card = Assert.IsType<SportsCard>(Assert.IsType<BlockUIContainer>(view.Document.Blocks.FirstBlock).Child);
        Assert.Equal("3 : 2", Assert.IsType<SportsBrief>(card.DataContext).Result);
        Assert.IsType<Hyperlink>(Assert.IsType<Paragraph>(view.Document.Blocks.LastBlock).Inlines.FirstInline);
        Assert.Equal("""
            Хоккей
            Север и Юг
            3 : 2
            Финал, овертайм
            Броски · 30 : 24
            Зрители · 8 400

            [Источник](https://example.org)
            """.ReplaceLineEndings(), copy().ReplaceLineEndings());
    });

    [Fact]
    public Task ShowsRulesWithoutInventingAResultAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        var card = Assert.IsType<SportsCard>(AnswerWidget.Parse("sports",
            """{"sport":"Tennis","title":"Scoring","summary":"Love means zero points."}"""));
        string text = AutomationProperties.GetName(card).ReplaceLineEndings("\n");
        Assert.Equal("Tennis\nScoring\nLove means zero points.", text);
    });

    [Theory]
    [InlineData(480, true)]
    [InlineData(481, false)]
    public Task AllowsLongerExplanationsThanLabelsAsync(int length, bool expected) =>
        AnswerViewTests.OnDesktopAsync(() =>
    {
        var brief = new SportsBrief("Football", "Offside", new string('a', length), null, null);
        Assert.Equal(expected, brief.IsValid);
    });

    [Theory]
    [InlineData("""{"sport":"Running","title":"Race"}""")]
    [InlineData("""{"sport":" ","title":"Race","summary":"Final"}""")]
    [InlineData("""{"sport":"Run","title":"Race","summary":"Final","result":"123456789012345678901234567890123"}""")]
    [InlineData("""{"sport":"Running","title":"Race","summary":"Final","facts":[null]}""")]
    [InlineData("""{"sport":"Running","title":"Race","summary":"Final","facts":[{"label":"Time","value":""}]}""")]
    [InlineData("""{"sport":"Running","title":"Race","summary":"Final","url":"https://example.org"}""")]
    public Task KeepsInvalidSportsBlockReadableAsync(string json) => AnswerViewTests.OnDesktopAsync(() =>
    {
        var view = AnswerView.Create($"```sports\n{json}\n```", out var copy);
        Assert.IsType<Paragraph>(view.Document.Blocks.FirstBlock);
        Assert.Contains(json, copy());
    });

    [Theory]
    [InlineData(6, true)]
    [InlineData(7, false)]
    public Task LimitsSupportingFactsAsync(int count, bool expected) => AnswerViewTests.OnDesktopAsync(() =>
    {
        var facts = Enumerable.Repeat(new { label = "Lap", value = "1:30" }, count);
        var json = System.Text.Json.JsonSerializer.Serialize(
            new { sport = "Running", title = "Race", summary = "Finished", facts });
        Assert.Equal(expected, AnswerWidget.Parse("sports", json) is SportsCard);
    });
}
