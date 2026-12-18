using System.Collections.Immutable;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using SimpleAgent.Hosting;
using Xunit;
using Xunit.Abstractions;

namespace SealBot.Tests;

public sealed class ContextBenchmarkTests(ITestOutputHelper log)
{
    [Theory]
    [InlineData(50, false, false)]
    [InlineData(80, true, false)]
    [InlineData(150, false, true)]
    [InlineData(250, true, true)]
    public void LongConversationPreservesCriticalExcerpts(int count, bool russian, bool noisy)
    {
        string[] markers = russian
            ? ["Сравнить отгрузки", "Только склад Восток", "Решили использовать евро", "Факт 417,25 кг",
                "Осталось проверить май", "Склад закрыт в среду", "Конечная сверка"]
            : ["Audit dispatches", "Only use East depot", "Decision to use EUR", "Confirmed 417.25 kg",
                "TODO verify May", "Depot closed on Wednesday", "Final cross-check"];
        var turns = Build(count, markers, russian, noisy);
        var full = Serialize(turns);
        var tail = Serialize(turns.TakeLast(12));
        var local = new ConversationContext();
        foreach (var turn in turns)
        {
            local.Complete(turn.Question, turn.Answer);
        }
        var selection = new ChatSelection(count, [6]);
        string text = local.Compact(32768, 1024, selection.Pins);
        int original = AgentHost.EstimateTextTokens(full);
        int compact = AgentHost.EstimateTextTokens(text);
        int hits = markers.Count(marker => text.Contains(marker, StringComparison.Ordinal));
        int recent = markers.Count(marker => tail.Contains(marker, StringComparison.Ordinal));
        log.WriteLine($"CONTEXT pairs={count} full={original} compact={compact} tailHits={recent} hits={hits}");
        Assert.True(compact * 4 <= original);
        Assert.Equal(markers.Length, hits);
        Assert.True(hits > recent);
        Assert.DoesNotContain("private-source", text);
        Assert.Contains("\"pinned\":6", text);
        Assert.Equal(count, local.Count);
        var header = new ChatHeader(Guid.NewGuid(), "Benchmark", "model", default, false, false, 1);
        var reopened = ConversationContext.Restore(new SavedChat(header, turns) { Selection = selection });
        Assert.Equal(text, reopened.Reference);
    }

    [Fact]
    public void RestoredLargeDialogueFitsASmallerWindowBeforeItsFirstFollowUp()
    {
        var header = new ChatHeader(Guid.NewGuid(), "Orders", "model", default, false, false, 1);
        string text = string.Concat(Enumerable.Repeat("April inventory. ", 400));
        var turns = Enumerable.Repeat(new ChatExchange("Compare orders", text, [], "m"), 20).ToImmutableArray();
        var restored = ConversationContext.Restore(new SavedChat(header, turns));
        var budget = new SimpleAgent.Models.Runs.ContextBudget(0, 1024, 2048, 0, false);
        Assert.True(AgentHost.EstimateTextTokens(restored.Reference!) > 1024);
        var preview = restored.Inspect("check", budget, 80);
        var compact = restored.Prepare("check", budget, 80);
        Assert.NotNull(compact);
        Assert.Contains(compact, preview);
        Assert.Contains("Compare orders", compact);
        Assert.InRange(AgentHost.EstimateTextTokens(compact), 1, 512);
        Assert.Equal(20, restored.Count);
    }

    [Fact]
    public void AnUnmarkedDetailOutsideTheSummaryNeedsAnExplicitPin()
    {
        var chat = new ConversationContext();
        chat.Complete("Check the schedule", "Ready");
        chat.Complete("Local detail", "The ferry runs on Fridays");
        for (int i = 0; i < 50; i++)
        {
            chat.Complete("Continue", "No change");
        }
        Assert.DoesNotContain("Fridays", chat.Compact(32768, 1024));
        Assert.Contains("Fridays", chat.Compact(32768, 1024, [2]));
    }

    private static ImmutableArray<ChatExchange> Build(int count, string[] markers, bool russian, bool noisy)
    {
        string filler = russian ? "Сверка отправлений по маршруту. " : "Cross-check dispatches along the route. ";
        string text = string.Concat(Enumerable.Repeat(filler, 12));
        var turns = Enumerable.Range(1, count).Select(i =>
            new ChatExchange(noisy ? $"Batch {i}" : filler, text, ["private-source"], "model")).ToArray();
        for (int index = 0; index < markers.Length - 1; index++)
        {
            turns[index] = index % 2 == 0
                ? turns[index] with { Question = markers[index] }
                : turns[index] with { Answer = markers[index] };
        }
        turns[^1] = turns[^1] with { Answer = markers[^1] };
        return [.. turns];
    }

    private static string Serialize(IEnumerable<ChatExchange> turns)
    {
        var options = new JsonSerializerOptions { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };
        return string.Join(Environment.NewLine, turns.Select(turn =>
            JsonSerializer.Serialize(new { question = turn.Question, answer = turn.Answer }, options)));
    }
}
