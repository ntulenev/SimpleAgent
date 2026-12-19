using System.Text.Json;
using SimpleAgent.Hosting;
using Xunit;
using Xunit.Abstractions;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class ResearchBenchmarkTests
{
    public ResearchBenchmarkTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void ComparesPublishedChecksWithHeldOutLabels()
    {
        var ids = new HashSet<string>();
        int baselineRejected = 0;
        int baselineAccepted = 0;
        int rejected = 0;
        int accepted = 0;
        foreach (var sample in Samples())
        {
            Assert.True(ids.Add(sample.GetProperty("id").GetString()!));
            var item = Investigation(sample.GetProperty("question").GetString()!);
            string quote = sample.GetProperty("quote").GetString()!;
            string good = sample.GetProperty("supported").GetString()!;
            string bad = sample.GetProperty("unsupported").GetString()!;
            Assert.NotEqual(good, bad);
            var positive = Draft(quote, good);
            var negative = Draft(quote, bad);
            var baseline = item with { Research = null };
            baselineAccepted += Accepts(baseline, positive) ? 1 : 0;
            baselineRejected += Accepts(baseline, negative) ? 0 : 1;
            bool pass = Accepts(item, positive);
            bool blocked = !Accepts(item, negative);
            accepted += pass ? 1 : 0;
            rejected += blocked ? 1 : 0;
            _output.WriteLine($"{item.Goal} correct accepted={pass}, error rejected={blocked}");
            Assert.False(Accepts(item, positive with { Answer = "No matching claim" }));
        }
        Assert.Equal(12, ids.Count);
        Assert.Equal(ids.Count, accepted);
        Assert.True(rejected >= 10);
        Assert.True(accepted >= baselineAccepted);
        Assert.True(rejected > baselineRejected);
        _output.WriteLine($"Standard checks: retained {baselineAccepted}/{ids.Count}, blocked {baselineRejected}");
        _output.WriteLine($"Correct answers retained {accepted}/{ids.Count}, errors detected {rejected}/{ids.Count}");
    }

    private static bool Accepts(WorkItem item, WorkDraft draft) =>
        WorkValidation.Inspect(item, draft).Kind == WorkFindingKind.Accept;

    private static JsonElement[] Samples()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "research", "quality.json");
        return JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText(path))!;
    }

    private static WorkItem Investigation(string question) => new()
    {
        Name = "benchmark",
        Goal = question,
        Provider = "offline",
        Model = "benchmark",
        Limits = new WorkOptions(),
        Research = new ResearchBrief("Selected sources", "Quote the answer", "Summary"),
        Steps = ["Read terms", "Report"],
        Validate = true
    };

    private static WorkDraft Draft(string quote, string claim) => new(claim, new WorkEvidence
    {
        Step = 1,
        Structured = true,
        Fulfilled = true,
        Sources = [new WorkSource("S1.1", "read_file", "terms.txt", quote, "", true)],
        Claims = [new WorkClaim(claim, quote, "S1.1")]
    }, string.Empty);

    private readonly ITestOutputHelper _output;
}
