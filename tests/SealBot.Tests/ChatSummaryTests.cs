using System.Collections.Immutable;
using System.Text.Json;
using Xunit;

namespace SealBot.Tests;

public sealed class ChatSummaryTests
{
    [Fact]
    public void CompactionAttributesNotesAndPreservesRecentTextWithoutToolMetadata()
    {
        ImmutableArray<ChatExchange> turns =
        [
            new("Audit orders", "Confirmed 45 crates", ["private citation"], "model"),
            new("Use only CSV", "Решили вести учет в евро", [], "m"),
            new("TODO verify Berlin", "Pending source", [], "m"),
            new("A", "B", [], "m"), new("C", "D", [], "m"), new("Last", "Answer", [], "m")
        ];
        string text = ChatReplay.Build(turns, compact: true);
        using var json = JsonDocument.Parse(text.Split(Environment.NewLine)[0]);
        Assert.Equal("Audit orders", json.RootElement.GetProperty("goal").GetString());
        var notes = json.RootElement.GetProperty("notes");
        Assert.Contains("45 crates", notes.GetProperty("reportedFacts")[0].GetString());
        Assert.Contains("#2 user", notes.GetProperty("constraints")[0].GetString());
        Assert.Contains("евро", notes.GetProperty("decisions")[0].GetString());
        Assert.Contains("Berlin", notes.GetProperty("openItems")[0].GetString());
        Assert.DoesNotContain("private citation", text);
        Assert.EndsWith("\"answer\":\"Answer\"}", text);
        Assert.Equal("Pending source", turns[2].Answer);
    }

    [Fact]
    public void BoundsEscapedAndMultilingualNotesWithoutBreakingSurrogates()
    {
        string goal = string.Concat(Enumerable.Repeat("\u0001🎁", 2000));
        var turns = Enumerable.Repeat(new ChatExchange(goal, "Decision " + goal, [], "m"), 90).ToImmutableArray();
        var text = ChatReplay.Build(turns, compact: true);
        Assert.InRange(text.Length, 1, ChatReplay.CONTEXT_LIMIT);
        foreach (var line in text.Split(Environment.NewLine))
        {
            using var json = JsonDocument.Parse(line);
            Assert.Equal(JsonValueKind.Object, json.RootElement.ValueKind);
        }
        Assert.Equal("a…", ChatSummary.Clip("a🎁", 2));
        Assert.Empty(ChatReplay.Build([]));
    }
}
