using SealBot.Answers;
using Xunit;

namespace SealBot.Tests;

public sealed class ClocksCardTests
{
    [Theory]
    [InlineData("2026-07-01T22:30", "UTC+02:00", "2026-07-02 05:30")]
    [InlineData("2026-01-01T22:30", "UTC+01:00", "2026-01-02 06:30")]
    [InlineData("2026-10-25T02:30:45+01:00", "UTC+01:00", "2026-10-25 10:30:45")]
    public Task UsesOneInstantAcrossDstAndMidnightAsync(string local, string offset, string destination) =>
        AnswerViewTests.OnDesktopAsync(() =>
        {
            AnswerView.Create("```clocks\n" + Payload(local) + "\n```", out var copy);
            Assert.Contains(offset, copy());
            Assert.Contains(destination, copy());
            Assert.Contains("UTC+09:00", copy());
        });

    [Theory]
    [InlineData("2026-03-29T02:30")]
    [InlineData("2026-10-25T02:30")]
    [InlineData("2026-12-01T15:00+05:00")]
    public void InvalidOrAmbiguousTimeIsNotGuessed(string local) =>
        Assert.Null(AnswerWidget.Parse("clocks", Payload(local)));

    private static string Payload(string local) => $$"""
        {"title":"Встреча","local":"{{local}}","cities":[{"zone":"Europe/Berlin","label":"Берлин"},
        {"zone":"Asia/Tokyo","label":"Токио"}]}
        """;
}
