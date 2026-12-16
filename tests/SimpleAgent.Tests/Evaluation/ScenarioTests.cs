using System.Text.Json;
using SimpleAgent.Evaluation;
using SimpleAgent.Hosting;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Evaluation")]
public sealed class ScenarioTests
{
    [Fact]
    public async Task EvaluateOrderedToolsRecoveryAndEvidenceAsync()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "evaluation-results", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string report = Path.Combine(directory, "metrics.jsonl");
        string manifest = Path.Combine(AppContext.BaseDirectory, "docx", "metadata.jsonl");
        var command = Command.Parse(["eval", "gaia", "--dataset", manifest, "--limit", "6",
            "--output", Path.Combine(directory, "predictions.jsonl"), "--report", report]);
        const string add = """{"operation":"add","left":1,"right":1}""";
        const string bad = """{"operation":"bad","left":1,"right":1}""";
        const string convert = """{"value":3.2,"from":"mi","to":"km"}""";
        const string find = """{"query":"elm quay","occurrence":1}""";
        const string url = "https://example.org/reference";
        var citation = new { type = "url_citation", title = "Reference", url };
        var part = new { type = "output_text", text = "Blue", annotations = new[] { citation } };
        var script = new ScriptedHandler(
            Complete("a", Call("sum", "calculator", add)), Complete("b", Message("2")),
            Complete("c", Call("bad", "calculator", bad)), Complete("d", Call("retry", "calculator", add)),
            Complete("e", Message("2")),
            Complete("f", Call("route", "unit_convert", convert)), Complete("g", Message("5.1499008")),
            Complete("h", Call("row", "docx_find", find)), Complete("i", Message("17")),
            Complete("j", new { type = "web_search_call", status = "completed" },
                new { type = "message", content = new[] { part } }),
            Complete("k", Message("Green")));
        using var session = new Session(script, observeEvaluation: true);
        DatasetRow[] rows =
        [
            new("arithmetic", "Add", null, "2", ["calculator"], ["calculator"], [Json(add)]),
            new("recovery", "Retry", null, "2", ["calculator"], ["calculator", "calculator"], [Json(bad), Json(add)]),
            new("convert", "Convert", null, "5.1499008", ["unit_convert"], ["unit_convert"], [Json(convert)]),
            new("document", "Crates", "dispatch-brief.docx", "17", ["docx_find"], ["docx_find"], [Json(find)],
                ExpectedEvidence: ["Sealed crates = 17"]),
            new("citation", "Colour", null, "Blue", ["web_search"], ["web_search"], [], [url]),
            new("direct", "Repeat Green", null, "Green", [], [], [], [])
        ];
        await GaiaEvaluation.RunBatchAsync(command, session.ConsoleSession, rows, session.Observer,
            (pairs, _) => Task.FromResult(pairs.Select(pair => pair.Answer == pair.Expected).ToArray()), default);

        Assert.Equal("2", Result(1));
        Assert.Equal("2", Result(4));
        Assert.Contains("5.1499008", Result(6));
        Assert.Contains("Sealed crates = 17", Result(8));
        string json = File.ReadAllText(report);
        Assert.DoesNotContain("Sealed crates", json);
        Assert.DoesNotContain("elm quay", json);
        var document = JsonSerializer.Deserialize<JsonElement>(File.ReadLines(report).ElementAt(3));
        var scores = document.GetProperty("metrics");
        Assert.Equal(1, scores.GetProperty("evidence_coverage").GetDouble());
        Assert.True(scores.GetProperty("answer_with_reference_evidence").GetBoolean());
        Assert.Equal(1, scores.GetProperty("tool_attempts").GetDouble());
        Assert.DoesNotContain(url, json);
        Assert.Equal(rows.Length, File.ReadAllLines(report).Length);

        string? Result(int index) => script.Requests[index].GetProperty("input")[0].GetProperty("output").GetString();
        static JsonElement Json(string value) => JsonSerializer.Deserialize<JsonElement>(value);
    }

    [Fact]
    public void OnlySuccessfulCallsContributeEvidenceAndDuplicateAttempts()
    {
        using var session = new Session(new ScriptedHandler(), observeEvaluation: true);
        var observer = session.Observer;
        observer.BeginTask(new("id", "q", null, "answer", ExpectedEvidence: ["blue", "Blue", "red"]));
        var call = new SimpleAgent.Models.Turns.FunctionCall(new("call"), "read_file", "{}");
        observer.ToolStarted(call);
        observer.ToolFinished(SimpleAgent.Models.Tools.ToolExecution.Failed(call, "red"));
        Assert.Equal(0, observer.EvidenceCoverage);
        foreach (var id in new[] { "one", "two" })
        {
            var next = new SimpleAgent.Models.Turns.FunctionCall(new(id), "read_file", "{}");
            observer.ToolStarted(next);
            observer.ToolFinished(SimpleAgent.Models.Tools.ToolExecution.FromText(next, "BLUE"));
        }
        Assert.Equal(0.5, observer.EvidenceCoverage);
        Assert.Equal(1, observer.RepeatedCalls);
        observer.BeginTask(new("next", "q", null, null));
        Assert.Null(observer.EvidenceCoverage);
        Assert.Equal(0, observer.RepeatedCalls);
    }

    [Fact]
    public async Task IncorrectOrderArgumentsAndCitationsCannotPassOnTheCorrectAnswerAloneAsync()
    {
        using var session = new Session(new ScriptedHandler(), observeEvaluation: true);
        var observer = session.Observer;
        observer.BeginTask(new("id", "q", null, "2",
            ExpectedArguments: [JsonSerializer.SerializeToElement(new { x = 1 })],
            ExpectedSources: ["https://example.org"]));
        observer.ToolStarted(new(new("x"), "calculator", """{"x":2}"""));
        var evaluator = new GaiaEvaluator(true, observer.Calls, ["calculator"], ["another"],
            observer.ArgumentsMatch, observer.SourcesMatch);
        var metrics = (await evaluator.EvaluateAsync([], new(new Microsoft.Extensions.AI.ChatMessage(
            Microsoft.Extensions.AI.ChatRole.Assistant, "2")))).Metrics;
        foreach (string key in new[] { "tool_sequence_exact", "tool_arguments_exact", "expected_sources_present" })
        {
            Assert.False(Assert.IsType<Microsoft.Extensions.AI.Evaluation.BooleanMetric>(metrics[key]).Value);
        }
    }
}
