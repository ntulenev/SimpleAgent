using System.Text.Json;
using SealBot.Answers;
using SimpleAgent.Models.Runs;
using SimpleAgent.Presentation;
using Xunit;

namespace SealBot.Tests;

public sealed class WidgetPromptTests
{
    [Theory]
    [InlineData("Plain text", true)]
    [InlineData("```csharp\nvar x = 1;\n```", true)]
    [InlineData("```checklist\n{\"title\":\"Tasks\",\"items\":[\"A\"]}\n```", true)]
    [InlineData("```checklist\n{\"title\":\"Tasks\",\"items\":[]}\n```", false)]
    [InlineData("```trend\n{\"title\":\"Orders\",\"items\":[{\"label\":\"May\"}]}\n```", false)]
    [InlineData("```bars\n{}", false)]
    public void ReviewedWidgetsUseTheRendererContracts(string text, bool valid) =>
        Assert.Equal(valid, AnswerView.ValidateReview("Summarize", text));

    [Fact]
    public void BlockLengthAppliesToTheWholeJsonIncludingWhitespace()
    {
        const string content = """{"title":"List","items":["A"]}""";
        string block = content.PadRight(4096);
        Assert.Contains("each block within 4096 characters", Instructions());
        Assert.DoesNotContain("{{", Instructions());
        Assert.NotNull(WidgetParser.Parse("list", block));
        Assert.Null(WidgetParser.Parse("list", block + " "));
    }

    [Theory]
    [InlineData("list", 120, "120 characters per string")]
    [InlineData("games", 360, "description (up to 360 characters)")]
    [InlineData("news", 360, "summary within 360 characters")]
    [InlineData("christmas", 720, "message (up to 720 characters)")]
    [InlineData("newyear", 720, "message (up to 720 characters)")]
    [InlineData("address", 240, "240 characters for each address")]
    [InlineData("hours", 240, "240 characters for each address")]
    [InlineData("recipe", 240, "steps (up to 240 characters each)")]
    [InlineData("steps", 240, "actions in order (up to 240 characters")]
    [InlineData("sports", 480, "summary up to 480")]
    [InlineData("score", 32, "32 characters max")]
    public void PromptAndParserAgreeOnFieldLengths(string field, int limit, string expected)
    {
        string tag = field == "score" ? "sports" : field;
        Assert.Contains(expected, Instructions());
        string value = new('a', limit);
        Assert.NotNull(WidgetParser.Parse(tag, Payload(field, value)));
        Assert.Null(WidgetParser.Parse(tag, Payload(field, value + "a")));
        Assert.Null(WidgetParser.Parse(tag, Payload(field, "a\nb")));
    }

    private static string Instructions() =>
        AgentInstructions.InstructionsFor(AgentTask.ForChat("Tell me more", [], null), null, true);

    private static string Payload(string field, string value)
    {
        object card = field switch
        {
            "list" => new { title = "A", items = new[] { value } },
            "games" => new { title = "A", games = new[] { new { name = "A", description = value } } },
            "news" => new
            {
                title = "A",
                stories = new[] { new { date = "A", source = "B", headline = "C",
                summary = value } }
            },
            "christmas" or "newyear" => new { title = "A", message = value },
            "address" => new { title = "A", places = new[] { new { name = "A", address = value } } },
            "hours" => new { title = "A", address = value, schedule = new[] { new { day = "A", time = "B" } } },
            "recipe" => new { title = "A", ingredients = new[] { "A" }, steps = new[] { value } },
            "steps" => new { title = "A", steps = new[] { value } },
            "sports" => new { sport = "A", title = "B", summary = value },
            "score" => new { sport = "A", title = "B", summary = "C", result = value },
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
        return JsonSerializer.Serialize(card);
    }
}
