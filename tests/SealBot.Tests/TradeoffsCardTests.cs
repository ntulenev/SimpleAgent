using SealBot.Answers;
using Xunit;

namespace SealBot.Tests;

public sealed class TradeoffsCardTests
{
    [Fact]
    public Task LocalizesBothColumnsAndCopiesDifferentListLengthsAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        AnswerView.Create("""
            ```tradeoffs
            {"title":"Велосипед","prosTitle":"За","pros":["Тишина","Мобильность"],"consTitle":"Против","cons":["Дождь"]}
            ```
            """, out var copy);
        Assert.Equal("Велосипед\nЗа\n- Тишина\n- Мобильность\nПротив\n- Дождь", copy().ReplaceLineEndings("\n"));
    });

    [Theory]
    [InlineData("[]")]
    [InlineData("[null]")]
    [InlineData("null")]
    public void DoesNotPresentAnIncompleteComparison(string cons)
    {
        string json = $$"""
            {"title":"Option","prosTitle":"Pros","pros":["One"],"consTitle":"Cons","cons":{{cons}} }
            """;
        Assert.Null(AnswerWidget.Parse("tradeoffs", json));
    }
}
