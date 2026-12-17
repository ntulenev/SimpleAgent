using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SealBot.Answers;
using Xunit;

namespace SealBot.Tests;

public sealed class IllustratedCardTests
{
    [Theory]
    [InlineData("Во что поиграть вдвоём?", "games", "Games", GAMES, "Шахматы · 2 игрока — Ставьте мат.")]
    [InlineData("Board games?", "json", "Games", GAMES, "Шахматы")]
    [InlineData("Последние новости об играх", "news", "News", NEWS, "1 May · Post — Park opens")]
    [InlineData("Today's headlines?", "json", "News", NEWS, "1 May · Post — Park opens")]
    [InlineData("Поздравь с Новым годом", "newyear", "NewYear", NEWYEAR, "✦ Испечь печенье")]
    [InlineData("New Year's Eve ideas", "json", "NewYear", NEWYEAR, "✦ Испечь печенье")]
    [InlineData("Что подарить на Рождество?", "christmas", "Christmas", CHRISTMAS, "Season’s greetings!")]
    [InlineData("Christmas greetings", "json", "Christmas", CHRISTMAS, "Season’s greetings!")]
    [InlineData("Список городов", "list", "List", LIST, "2. Париж")]
    [InlineData("List of books", "json", "List", LIST, "2. Париж")]
    [InlineData("Где находится музей?", "address", "Address", ADDRESS, "Склад — ул. Мира, 1 · Со двора")]
    [InlineData("Street address of the library?", "json", "Address", ADDRESS, "Склад — ул. Мира, 1 · Со двора")]
    [InlineData("Адрес и часы работы музея на Новый год", "hours", "Hours", HOURS, "1 января · Выходной")]
    [InlineData("Is the museum open on Christmas?", "json", "Hours", HOURS, "1 января · Выходной")]
    [InlineData("Как испечь рождественский пирог?", "recipe", "Recipe", RECIPE, "1. Заварить")]
    [InlineData("Recipe for two?", "json", "Recipe", RECIPE, "1. Заварить")]
    [InlineData("Как отмыть окно?", "steps", "Steps", STEPS, "2. Вымыть пол")]
    [InlineData("Step-by-step guide to folding a letter", "json", "Steps", STEPS, "2. Вымыть пол")]
    public Task DisplaysAndCopiesCardAsync(string question, string tag, string portrait,
        string json, string expected) =>
        AnswerViewTests.OnDesktopAsync(() =>
        {
            const string source = "[Источник](https://example.org)";
            string answer = $"```{tag}\n{json}\n```\n\n{source}";
            var view = Assert.IsType<FlowDocumentScrollViewer>(
                AnswerView.CreateForChat(answer, question, out var copy));
            var container = Assert.IsType<BlockUIContainer>(view.Document.Blocks.FirstBlock);
            var card = Assert.IsType<IllustratedCard>(container.Child);
            card.Measure(new Size(330, double.PositiveInfinity));
            card.Arrange(new Rect(card.DesiredSize));
            var labels = Labels(card.Rows).ToArray();
            if (card.Rows.Items.Count > 0)
            {
                Assert.NotEmpty(labels);
                Assert.All(labels, label => Assert.Equal(TextWrapping.Wrap, label.TextWrapping));
            }
            Assert.True(card.Portrait.Source.Width > 0);
            var image = Assert.IsType<BitmapImage>(card.Portrait.Source);
            Assert.Contains(portrait + "Seal.png", image.UriSource.ToString());
            Assert.Contains(expected, AutomationProperties.GetName(card));
            Assert.Equal(AutomationProperties.GetName(card) + "\n\n" + source, copy());
            Assert.IsType<Hyperlink>(Assert.IsType<Paragraph>(view.Document.Blocks.LastBlock).Inlines.FirstInline);
            var prose = Assert.IsType<TopicCard>(AnswerView.CreateForChat(source, question, out var original));
            Assert.Equal("SealBot " + portrait, AutomationProperties.GetName(prose.Presenter));
            Assert.Equal(source, original());
        });

    [Theory]
    [InlineData("games", """{"title":"Games","games":[null]}""")]
    [InlineData("games", """{"title":"Games","games":[{"name":"Go","description":""}]}""")]
    [InlineData("news", """{"title":"News","stories":[]}""")]
    [InlineData("news", """{"title":"News","stories":[{"date":"May","headline":"H","summary":"S"}]}""")]
    [InlineData("newyear", """{"title":"Holiday","message":" "}""")]
    [InlineData("christmas", """{"title":"X","message":"Hi","ideas":[null]}""")]
    [InlineData("list", """{"title":"T","items":["a",null]}""")]
    [InlineData("list", """{"title":"List","items":[]}""")]
    [InlineData("address", """{"title":"T","places":[{"name":"A","address":""}]}""")]
    [InlineData("address", """{"title":"T","places":[null]}""")]
    [InlineData("hours", """{"title":"T","schedule":[{"day":"Mon"}]}""")]
    [InlineData("hours", """{"title":"T","schedule":[null]}""")]
    [InlineData("recipe", """{"title":"T","ingredients":[],"steps":["A"]}""")]
    [InlineData("recipe", """{"title":"T","ingredients":["A"],"steps":[null]}""")]
    [InlineData("steps", """{"title":"T","steps":[""]}""")]
    [InlineData("steps", """{"title":"T","steps":[null]}""")]
    public Task LeavesUnsupportedContentIntactAsync(string tag, string json) => AnswerViewTests.OnDesktopAsync(() =>
    {
        string answer = $"```{tag}\n{json}\n```";
        var view = AnswerView.Create(answer, out var copy);
        Assert.IsType<Paragraph>(view.Document.Blocks.FirstBlock);
        Assert.Equal(answer, copy());
    });

    [Fact]
    public Task CapsInstructionsAndPreservesBothHolidayCardsAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        var tooLong = System.Text.Json.JsonSerializer.Serialize(
            new { title = "Guide", steps = new[] { new string('a', 241) } });
        Assert.Null(AnswerWidget.Parse("steps", tooLong));
        var answer = $"```newyear\n{NEWYEAR}\n```\n\n```christmas\n{CHRISTMAS}\n```";
        var view = AnswerView.Create(answer, out var copy);
        Assert.Equal(2, view.Document.Blocks.OfType<BlockUIContainer>().Count());
        Assert.Contains("С Новым годом!", copy());
        Assert.Contains("Season’s greetings!", copy());
        Assert.DoesNotContain("```", copy());
    });

    private static IEnumerable<TextBlock> Labels(DependencyObject parent)
    {
        if (parent is TextBlock label)
        {
            yield return label;
            yield break;
        }
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            foreach (var child in Labels(VisualTreeHelper.GetChild(parent, i)))
            {
                yield return child;
            }
        }
    }

    private const string NEWS = """
        {"title":"Local","stories":[{"date":"1 May","source":"Post","headline":"Park opens","summary":"Free entry."}]}
        """;
    private const string NEWYEAR = """
        {"title":"Ура!","message":"С Новым годом!","ideas":["Испечь печенье"]}
        """;
    private const string CHRISTMAS = """
        {"title":"Christmas","message":"Season’s greetings!"}
        """;
    private const string LIST = """
        {"title":"Города","items":["Берлин","Париж"]}
        """;
    private const string ADDRESS = """
        {"title":"Где забрать","places":[{"name":"Склад","address":"ул. Мира, 1","note":"Со двора"}]}
        """;
    private const string HOURS = """
        {"title":"Музей","address":"ул. Мира, 1","schedule":[{"day":"1 января","time":"Выходной"}]}
        """;
    private const string RECIPE = """
        {"title":"Чай","info":"2 порции","ingredients":["Вода 500 мл","Чай"],"steps":["Заварить"]}
        """;
    private const string STEPS = """
        {"title":"Уборка","steps":["Протереть полки","Вымыть пол"]}
        """;
    private const string GAMES = """
        {"title":"На двоих","games":[{"name":"Шахматы","info":"2 игрока","description":"Ставьте мат."}]}
        """;
}
