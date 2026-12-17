using SealBot.Answers;
using Xunit;

namespace SealBot.Tests;

public sealed class TimelineCardTests
{
    [Fact]
    public Task PreservesOrderAndOptionalDetailsAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        var view = AnswerView.Create("""
            ```timeline
            {"title":"Суббота","events":[{"when":"09:00","label":"Встреча","details":"Вокзал"},
            {"when":"09:00","label":"Регистрация"},{"when":"10:00","label":"Отправление"}]}
            ```
            """, out var copy);
        var block = Assert.IsType<System.Windows.Documents.BlockUIContainer>(view.Document.Blocks.FirstBlock);
        Assert.IsType<TimelineCard>(block.Child);
        Assert.Equal("Суббота\n09:00 · Встреча — Вокзал\n09:00 · Регистрация\n10:00 · Отправление",
            copy().ReplaceLineEndings("\n"));
    });

    [Theory]
    [InlineData("""{"title":"Test","events":[]}""")]
    [InlineData("""{"title":"Test","events":[null,{"when":"Monday","label":"Review"}]}""")]
    [InlineData("""{"title":"Test","events":[{"when":"Friday"},{"when":"Monday","label":"Review"}]}""")]
    public void IncompleteEventsStayAsCode(string content) => Assert.Null(AnswerWidget.Parse("timeline", content));
}
