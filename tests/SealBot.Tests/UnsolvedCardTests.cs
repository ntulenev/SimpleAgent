using System.Windows;
using System.Windows.Automation;
using System.Windows.Documents;
using SealBot.Answers;
using Xunit;

namespace SealBot.Tests;

public sealed class UnsolvedCardTests
{
    [Fact]
    public Task KeepsNextStepAndPartialResultsWhenMainTaskIsUnsolvedAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        var answer = AnswerView.Create("""
            ```unsolved
            {"title":"Нет итога","reason":"Нет цен","next":"Добавьте прайс-лист"}
            ```

            Найдено **42 заказа**.
            """, out var copy);
        string text = copy();
        var block = Assert.IsType<BlockUIContainer>(answer.Document.Blocks.FirstBlock);
        var card = Assert.IsType<UnsolvedCard>(block.Child);
        Assert.Equal(Visibility.Visible, card.NextStep.Visibility);
        Assert.Contains("Добавьте прайс-лист", text);
        Assert.Contains("42 заказа", text);
        Assert.DoesNotContain("unsolved", text);
        Assert.IsType<Paragraph>(answer.Document.Blocks.LastBlock);
    });

    [Fact]
    public Task DisplaysLocalFailureVerbatimWithoutInventingAdviceAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        const string message = "Cannot read [file](https://example.org)\n**error**";
        var card = new UnsolvedCard(new Unsolved("Could not read the file", message, null));
        Assert.Contains(message, AutomationProperties.GetName(card));
        Assert.Equal(Visibility.Collapsed, card.NextStep.Visibility);
    });

    [Fact]
    public Task DoesNotGuessFailureFromWordsOrMissingDataAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        var answer = AnswerView.Create("I couldn't use one source, but another confirmed **42**.");
        Assert.IsType<Paragraph>(answer.Document.Blocks.FirstBlock);
        Assert.Null(AnswerWidget.Parse("unsolved", """{"title":"No total","reason":""}"""));
    });
}
