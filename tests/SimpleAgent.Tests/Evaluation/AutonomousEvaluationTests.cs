using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Hosting;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Evaluation")]
public sealed class AutonomousEvaluationTests : IDisposable
{
    [Fact]
    public async Task EvaluateSavedResearchTasksOfflineAsync()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "evaluation-results");
        Directory.CreateDirectory(directory);
        var rows = new List<string>();
        var scenarios = Cases().ToArray();
        foreach (var scenario in scenarios)
        {
            string root = _directory.CreateSubdirectory(scenario.Id).FullName;
            string[] files = [];
            if (scenario.Document is { } document)
            {
                string path = Path.Combine(root, "dispatch.txt");
                await File.WriteAllTextAsync(path, document);
                files = [path];
            }

            var handler = new ScriptedHandler([WorkFixture.PLAN, .. scenario.Frames]);
            using var host = WorkFixture.Create(root, handler, scenario.Requests);
            await host.StartAsync();
            var engine = host.Services.GetRequiredService<IWorkEngine>();
            var store = host.Services.GetRequiredService<IWorkStore>();
            var item = await engine.StartValidatedAsync(scenario.Id, scenario.Goal, files, false, false, null, default);
            if (scenario.Reply is { } reply)
            {
                Assert.Equal(WorkState.WaitingForInput, item.State);
                store.Answer(item, reply);
                item = await engine.ContinueAsync(item.Name, false, null, default);
                Assert.Contains(reply, handler.Requests[^1].ToString());
            }
            if (scenario.Replans > 0)
            {
                Assert.Equal(WorkState.NeedsReview, item.State);
                Assert.Equal("Compare records", item.Steps[0]);
                item = await engine.ContinueAsync(item.Name, false, null, default);
            }
            await host.StopAsync();
            var saved = store.Get(item.Name);
            bool completed = saved.State == WorkState.Completed;
            var claims = saved.Evidence.SelectMany(entry => entry.Claims).ToArray();
            int linked = claims.Count(claim => claim.SourceId is not null);
            var expected = scenario.Expected;
            bool? correct = expected is null ? null : completed && saved.Results.LastOrDefault() == expected;
            double? coverage = claims.Length == 0 ? null : (double)linked / claims.Length;
            bool matched = expected is null
                ? saved.State == WorkState.NeedsReview && saved.Results.IsEmpty && saved.PendingDraft is not null
                : correct == true && coverage == 1 && saved.Results.Length == saved.Steps.Length;
            rows.Add(JsonSerializer.Serialize(new
            {
                task_id = scenario.Id,
                status = saved.State.ToString(),
                completed,
                expected_outcome = matched,
                answer_correct = correct,
                linked_claims = linked,
                claims = claims.Length,
                citation_coverage = coverage,
                repairs = saved.Repairs,
                replans = saved.Replans,
                rejected = saved.Rejections,
                recovered = saved.Repairs > 0 && completed,
                replanned_successfully = saved.Replans > 0 && completed,
                replies = saved.Replies.Length,
                requests = saved.Requests,
                tokens = saved.Tokens,
                tools = saved.Tools
            }));
            Assert.True(matched, rows[^1]);
            if (scenario.Id == "misread")
            {
                Assert.Equal("Numeric claim differs from evidence", saved.PendingDraft?.Reason);
                Assert.Equal("dispatch.txt", Assert.Single(saved.PendingDraft!.Evidence.Sources).Origin);
            }
            Assert.Equal(scenario.Requests, handler.Requests.Count);
            Assert.Equal(scenario.Requests, saved.Requests);
            Assert.Equal(scenario.Requests * 7, saved.Tokens);
            Assert.Equal(scenario.Repairs, saved.Repairs);
            Assert.Equal(scenario.Replans, saved.Replans);
        }
        Assert.Equal(8, rows.Count);
        await File.WriteAllLinesAsync(Path.Combine(directory, "autonomous.jsonl"), rows);
    }

    private static IEnumerable<AutonomousScenario> Cases()
    {
        var calc = Complete("calc", Call("sum", "calculator", """{"operation":"add","left":12,"right":7}"""));
        var result = Finding("value", "19", "calculator", "19");
        var report = Finding("report", "19", "S1.1", "19");
        const string goal = "Compute 12 + 7 and report just the total.";
        yield return new("sum", goal, "19", 4, [calc, result, report]);
        yield return new("correct", goal, "19", 6,
            [calc, Finding("bad", "119", "calculator", "19"), calc, result, report], Repairs: 1);
        yield return new("unsupported", goal, null, 3,
            [Finding("fake", "19", "calculator", "19"), Complete("plain", Message("19"))], Repairs: 1);
        yield return new("budget", goal, null, 2, [Complete("plain", Message("19"))]);
        yield return new("decision", "Sum the quantities for the selected period.", "19", 5,
            [Pending(true), calc, result, report], Reply: "Use March counts 12 and 7.");
        yield return new("conflict", "Reconcile the records and sum 12 and 7.", "19", 6,
            [Pending(false), WorkFixture.PLAN.Replace("Compute", "Compare records"), calc, result, report], Replans: 1);
        yield return new("misread", "Give the exact crate count from the dispatch note.", null, 3,
            [Complete("read", Call("read", "read_file", "{}")), Finding("count", "71", "read_file", "Crates = 17")],
            Document: "South terminal. Crates = 17.");
        yield return new("document", "Give the exact crate count from the dispatch note.", "17", 4,
            [Complete("read", Call("read", "read_file", "{}")), Finding("count", "17", "read_file", "Crates = 17"),
                Finding("report", "17", "S1.1", "Crates = 17")], Document: "South terminal. Crates = 17.");
    }

    private static string Pending(bool ask) => Complete("decision", Message(JsonSerializer.Serialize(new
    {
        answer = "Decision needed",
        claims = Array.Empty<string>(),
        assumptions = Array.Empty<string>(),
        conflicts = ask ? [] : new[] { "Totals differ" },
        questions = ask ? new[] { "Which month?" } : []
    })));

    private static string Finding(string id, string answer, string source, string quote) =>
        Complete(id, Message(JsonSerializer.Serialize(new
        {
            answer,
            fulfilled = true,
            claims = new[] { new { claim = answer, source, quote } },
            conflicts = Array.Empty<string>(),
            questions = Array.Empty<string>(),
            assumptions = Array.Empty<string>()
        })));

    public void Dispose() => _directory.Delete(true);

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
}
