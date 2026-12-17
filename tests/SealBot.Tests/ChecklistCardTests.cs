using System.Windows.Controls;
using System.Windows.Documents;
using SealBot.Answers;
using Xunit;

namespace SealBot.Tests;

public sealed class ChecklistCardTests
{
    [Fact]
    public Task CheckingTasksChangesProgressAndCopiedTextAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        var view = AnswerView.Create("""
            ```checklist
            {"title":"Поездка","items":["Зарядить телефон","Проверить билет"]}
            ```

            **В путь!**
            """, out var copy);
        var card = Assert.IsType<ChecklistCard>(Assert.IsType<BlockUIContainer>(view.Document.Blocks.FirstBlock).Child);
        card.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        card.Measure(new System.Windows.Size(500, 300));
        Assert.Equal("0 / 2", card.Count.Text);
        var row = card.Tasks.ItemContainerGenerator.ContainerFromIndex(0);
        var first = Assert.IsType<CheckBox>(System.Windows.Media.VisualTreeHelper.GetChild(row, 0));
        first.IsChecked = true;
        Assert.Equal("1 / 2", card.Count.Text);
        Assert.Contains("- [x] Зарядить телефон", copy());
        Assert.Contains("- [ ] Проверить билет", copy());
        Assert.EndsWith("**В путь!**", copy());
        first.IsChecked = false;
        Assert.DoesNotContain("[x]", copy());
    });

    [Fact]
    public Task CopyUsesRestoredChecklistValuesInSourceOrderAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        const string answer = """
            ```checklist
            {"title":"First","items":["A","B"]}
            ```

            **Between**

            ```checklist
            {"title":"Second","items":["C","D"]}
            ```
            """;
        var state = new MessageViewState();
        var view = Assert.IsType<FlowDocumentScrollViewer>(
            AnswerView.CreateForChat(answer, "", out _, state));
        var tasks = view.Document.Blocks.OfType<BlockUIContainer>()
            .Select(block => Assert.IsType<ChecklistViewModel>(Assert.IsType<ChecklistCard>(block.Child).DataContext))
            .ToArray();
        tasks[0].Items[0].Completed = true;
        tasks[1].Items[1].Completed = true;

        var restored = AnswerView.CreateForChat(answer, "", out var copy, state);
        restored.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        Assert.Equal("""
            First
            - [x] A
            - [ ] B

            **Between**

            Second
            - [ ] C
            - [x] D
            """.ReplaceLineEndings(), copy().ReplaceLineEndings());
    });

    [Fact]
    public void SeparateAnswersDoNotShareTaskState()
    {
        var data = new Checklist("Plan", ["A", "A"]);
        var first = new ChecklistViewModel(data);
        var second = new ChecklistViewModel(data);
        first.Items[1].Completed = true;
        Assert.Equal("1 / 2", first.Progress);
        Assert.EndsWith("- [x] A", first.Markdown);
        Assert.Equal("0 / 2", second.Progress);
    }

    [Theory]
    [InlineData("""{"title":"Test","items":[]}""")]
    [InlineData("""{"title":"Test","items":["  "]}""")]
    [InlineData("""{"title":"Test","items":[null]}""")]
    public void EmptyTasksStayAsCode(string content) => Assert.Null(AnswerWidget.Parse("checklist", content));
}
