using System.Windows.Documents;
using SealBot.Answers;
using Xunit;

namespace SealBot.Tests;

public sealed class AnswerViewTests
{
    [Fact]
    public Task CopiesReadableWidgetValuesAlongsideOriginalMarkdownAsync() => OnDesktopAsync(() =>
    {
        const string answer = """
            **Данные**

            ```weather
            {"location":"Берлин","period":"Сегодня","temperature":"4 °C","condition":"Облачно"}
            ```

            ```bars
            {"title":"Заказы","items":[{"label":"A","value":2},{"label":"B","value":4}]}
            ```

            ```result
            {"label":"Всего","value":"6"}
            ```

            [Источник](https://example.org)
            """;
        AnswerView.Create(answer.ReplaceLineEndings("\r\n"), out var copy);
        Assert.Equal("""
            **Данные**

            Берлин
            Сегодня · 4 °C · Облачно

            Заказы
            A · 2
            B · 4

            Всего → 6

            [Источник](https://example.org)
            """.ReplaceLineEndings(), copy().ReplaceLineEndings());
    });

    [Fact]
    public Task KeepsTheHeadingSizeHierarchyAsync() => OnDesktopAsync(() =>
    {
        var view = AnswerView.Create("# Title\n\n## Section\n\n### Detail\n\n#### Subtopic");
        var sizes = view.Document.Blocks.Cast<Paragraph>().Select(block => block.FontSize);
        Assert.Equal<double>([24, 20, 18, 18], sizes);
    });

    [Fact]
    public Task DisplaysSelectableMarkdownUsingNativeDocumentElementsAsync() => OnDesktopAsync(() =>
    {
        var view = AnswerView.Create("""
            ## Results

            **Three** *options* with `code`

            3. Third
            4. Fourth

            > Quoted

            | Name | Value |
            | --- | --- |
            | Ada | 42 |

            ```cs
            var literal = "**value**";
            ```
            """);
        Assert.True(view.IsSelectionEnabled);
        Assert.False(view.IsToolBarVisible);
        var blocks = view.Document.Blocks.ToArray();
        Assert.True(Assert.IsType<Paragraph>(blocks[0]).FontSize > view.FontSize);
        Assert.IsType<Bold>(Assert.IsType<Paragraph>(blocks[1]).Inlines.FirstInline);
        Assert.Equal(3, Assert.IsType<List>(blocks[2]).StartIndex);
        Assert.IsType<Section>(blocks[3]);
        Assert.Equal(2, Assert.IsType<Table>(blocks[4]).RowGroups[0].Rows.Count);
        Assert.Contains("**value**", new TextRange(blocks[5].ContentStart, blocks[5].ContentEnd).Text);
    });

    [Fact]
    public Task OnlyHttpsLinksAreInteractiveAndExternalContentStaysInertAsync() => OnDesktopAsync(() =>
    {
        var document = AnswerView.Create("""
            [Source](https://example.org) [File](file:///c:/test) [Other](custom:action)
            ![Remote](https://example.org/a.png) <script>test</script>
            """).Document;
        var paragraph = Assert.IsType<Paragraph>(document.Blocks.FirstBlock);
        var link = Assert.Single(paragraph.Inlines.OfType<Hyperlink>());
        Assert.Equal("https://example.org/", link.ToolTip);
        Assert.DoesNotContain(paragraph.Inlines, span => span is InlineUIContainer);
        Assert.Contains("<script>", new TextRange(document.ContentStart, document.ContentEnd).Text);
    });

    internal static Task OnDesktopAsync(Action check)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                // Separate STA threads still share the WPF assembly resource package.
                lock (_desktopResources)
                {
                    check();
                }
                completion.SetResult();
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static readonly Lock _desktopResources = new();
}
