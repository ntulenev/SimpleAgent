using System.Windows.Controls;
using System.Windows.Documents;
using SealBot.Answers;
using Xunit;

namespace SealBot.Tests;

public sealed class ChecklistCardTests
{
    [Fact]
    public Task CheckingTasksChangesProgressAndCopiedText() => AnswerViewTests.OnDesktop(() =>
    {
        var view = AnswerView.Create("""
            ```checklist
            {"title":"Поездка","items":["Зарядить телефон","Проверить билет"]}
            ```

            **В путь!**
            """, out var copy);
        var card = Assert.IsType<ChecklistCard>(Assert.IsType<BlockUIContainer>(view.Document.Blocks.FirstBlock).Child);
        Assert.Equal("0 / 2", card.Count.Text);
        var first = Assert.IsType<CheckBox>(card.Tasks.Children[0]);
        first.IsChecked = true;
        Assert.Equal("1 / 2", card.Count.Text);
        Assert.Contains("- [x] Зарядить телефон", copy());
        Assert.Contains("- [ ] Проверить билет", copy());
        Assert.EndsWith("**В путь!**", copy());
        first.IsChecked = false;
        Assert.DoesNotContain("[x]", copy());
    });

    [Theory]
    [InlineData("""{"title":"Test","items":[]}""")]
    [InlineData("""{"title":"Test","items":["  "]}""")]
    [InlineData("""{"title":"Test","items":[null]}""")]
    public void EmptyTasksStayAsCode(string content) => Assert.Null(AnswerWidget.Parse("checklist", content));
}
