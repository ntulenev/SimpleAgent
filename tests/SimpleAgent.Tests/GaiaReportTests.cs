using System.Text.Json;
using SimpleAgent.Evaluation;
using SimpleAgent.Hosting;
using Xunit;

namespace SimpleAgent.Tests;

public sealed partial class RunTests
{
    [Fact]
    public async Task EvaluationReportAddsMetricsWithoutChangingRequestsOrPredictionsAsync()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string manifest = Path.Combine(dir.FullName, "metadata.jsonl");
            string submission = Path.Combine(dir.FullName, "answers.jsonl");
            string control = Path.Combine(dir.FullName, "control.jsonl");
            string report = Path.Combine(dir.FullName, "metrics.jsonl");
            var rows = new GaiaEvaluation.DatasetRow[] { new("labeled", "Look up and count", null, "2"),
                new("hidden", "Another task", null, "?"),
                new("missing", "Read the file", "absent.csv", "private label") };
            string[] responses = [Complete("a", new { type = "web_search_call", status = "completed" },
                Call("bad", "calculator", """{"operation":"bogus","left":1,"right":1}""")),
                Complete("b", Call("ok", "calculator", """{"operation":"add","left":1,"right":1}""")),
                Complete("c", Message("2")), Complete("d", Message("ungraded"))];
            var measured = new ScriptedHandler(responses);
            var unmeasured = new ScriptedHandler(responses);
            using var measuredSession = new Session(measured, observeEvaluation: true);
            using var plainSession = new Session(unmeasured);
            await GaiaEvaluation.RunBatchAsync(Command.Parse(["eval", "gaia", "--dataset", manifest, "--limit", "3",
                "--output", submission, "--report", report]), measuredSession.ConsoleSession, rows,
                measuredSession.Observer, Score, default);
            await GaiaEvaluation.RunBatchAsync(Command.Parse(["eval", "gaia", "--dataset", manifest, "--limit", "3",
                "--output", control]), plainSession.ConsoleSession, rows, null, Score, default);

            Assert.Equal(await File.ReadAllTextAsync(control), await File.ReadAllTextAsync(submission));
            Assert.Equal(4, measured.Requests.Count);
            Assert.Equal(unmeasured.Requests.Select(payload => payload.GetRawText()),
                measured.Requests.Select(payload => payload.GetRawText()));
            var lines = await File.ReadAllLinesAsync(report);
            Assert.Equal(3, lines.Length);
            Assert.DoesNotContain("private label", string.Join("", lines));
            using var first = JsonDocument.Parse(lines[0]);
            var row = first.RootElement;
            Assert.Equal("labeled", row.GetProperty("task_id").GetString());
            Assert.True(row.GetProperty("correct").GetBoolean());
            Assert.Equal(3, row.GetProperty("model_turns").GetInt32());
            Assert.Equal(21, row.GetProperty("response_tokens").GetInt64());
            Assert.Equal(1, row.GetProperty("tool_errors").GetInt32());
            var tools = row.GetProperty("tools");
            Assert.Equal("web_search", tools[0].GetProperty("name").GetString());
            Assert.Equal("hosted", tools[0].GetProperty("source").GetString());
            Assert.Equal("failed", tools[1].GetProperty("status").GetString());
            Assert.Contains("divide", tools[1].GetProperty("error").GetString());
            Assert.Equal(2, tools[2].GetProperty("turn").GetInt32());
            using var hidden = JsonDocument.Parse(lines[1]);
            Assert.Equal(JsonValueKind.Null, hidden.RootElement.GetProperty("correct").ValueKind);
            Assert.Equal(0, hidden.RootElement.GetProperty("tool_errors").GetInt32());
            using var missing = JsonDocument.Parse(lines[2]);
            Assert.Equal("failed", missing.RootElement.GetProperty("status").GetString());
            Assert.False(missing.RootElement.GetProperty("correct").GetBoolean());
            Assert.Equal(0, missing.RootElement.GetProperty("response_tokens").GetInt64());
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task BudgetInterruptionLeavesFinishedRowsAndMarksTheInterruptedTaskAsync()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string answers = Path.Combine(dir.FullName, "answers.jsonl");
            string report = Path.Combine(dir.FullName, "metrics.jsonl");
            var command = Command.Parse(["eval", "gaia", "--dataset", Path.Combine(dir.FullName, "metadata.jsonl"),
                "--output", answers, "--report", report]);
            var handler = new ScriptedHandler(Complete("a", Message("Done")));
            using var session = new Session(new EvaluationBudget(1, handler), observeEvaluation: true);
            GaiaEvaluation.DatasetRow[] rows = [new("done", "First", null, "?"), new("stopped", "Second", null, "?")];
            await Assert.ThrowsAsync<InvalidOperationException>(() => GaiaEvaluation.RunBatchAsync(command,
                session.ConsoleSession, rows, session.Observer, Score, default));
            Assert.Single(await File.ReadAllLinesAsync(answers));
            Assert.Single(handler.Requests);
            var lines = await File.ReadAllLinesAsync(report);
            Assert.Equal(2, lines.Length);
            using var aborted = JsonDocument.Parse(lines[1]);
            Assert.Equal("aborted", aborted.RootElement.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, aborted.RootElement.GetProperty("response_tokens").ValueKind);
            Assert.Equal(1, aborted.RootElement.GetProperty("started_turns").GetInt32());
            Assert.Equal(0, aborted.RootElement.GetProperty("model_turns").GetInt32());
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task TurnLimitReportsUsageAndOnlyExecutedToolsAsync()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string report = Path.Combine(dir.FullName, "report.jsonl");
            var command = Command.Parse(["eval", "gaia", "--dataset", Path.Combine(dir.FullName, "metadata.jsonl"),
                "--output", Path.Combine(dir.FullName, "answers.jsonl"), "--report", report]);
            var last = Complete("b", Call("never-started", "calculator", "{}"))
                .Replace("\"usage\":{\"total_tokens\":7}", "\"usage\":null");
            using var session = new Session(new ScriptedHandler(Complete("a", Call("bad", "calculator", "{}")), last),
                maxTurns: 2, observeEvaluation: true);
            await GaiaEvaluation.RunBatchAsync(command, session.ConsoleSession, [new("limited", "Count", null, "?")],
                session.Observer, Score, default);
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(report));
            Assert.Equal("failed", json.RootElement.GetProperty("status").GetString());
            Assert.Contains("turn limit", json.RootElement.GetProperty("error").GetString());
            Assert.Equal(2, json.RootElement.GetProperty("model_turns").GetInt32());
            Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("response_tokens").ValueKind);
            Assert.Equal(1, json.RootElement.GetProperty("tools").GetArrayLength());
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task ReportCollisionAfterParsingLeavesSubmissionAvailableForRetryAsync()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string answers = Path.Combine(dir.FullName, "answers.jsonl");
            string report = Path.Combine(dir.FullName, "metrics.jsonl");
            var command = Command.Parse(["eval", "gaia", "--dataset", Path.Combine(dir.FullName, "metadata.jsonl"),
                "--output", answers, "--report", report]);
            await File.WriteAllTextAsync(report, "occupied");
            var transport = new ScriptedHandler();
            using var session = new Session(transport, observeEvaluation: true);
            await Assert.ThrowsAsync<IOException>(() => GaiaEvaluation.RunBatchAsync(command, session.ConsoleSession,
                [new("a", "One", null, "?")], session.Observer, Score, default));
            Assert.False(File.Exists(answers));
            Assert.Equal("occupied", await File.ReadAllTextAsync(report));
            Assert.Empty(transport.Requests);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task GradingFailurePreservesTheSubmissionAndObservedUsageAsync()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string answers = Path.Combine(dir.FullName, "answers.jsonl");
            string report = Path.Combine(dir.FullName, "metrics.jsonl");
            var command = Command.Parse(["eval", "gaia", "--dataset", Path.Combine(dir.FullName, "metadata.jsonl"),
                "--output", answers, "--report", report]);
            using var session = new Session(new ScriptedHandler(Complete("a", Message("42"))), observeEvaluation: true);
            await Assert.ThrowsAsync<InvalidDataException>(() => GaiaEvaluation.RunBatchAsync(command,
                session.ConsoleSession, [new("answer", "What is the answer?", null, "42")], session.Observer,
                (_, _) => throw new InvalidDataException("Scorer unavailable."), default));
            Assert.Contains("42", await File.ReadAllTextAsync(answers));
            using var row = JsonDocument.Parse(await File.ReadAllTextAsync(report));
            Assert.Equal("completed", row.RootElement.GetProperty("status").GetString());
            Assert.Equal("Scorer unavailable.", row.RootElement.GetProperty("scoring_error").GetString());
            Assert.Equal(JsonValueKind.Null, row.RootElement.GetProperty("correct").ValueKind);
            Assert.Equal(7, row.RootElement.GetProperty("response_tokens").GetInt64());
        }
        finally
        {
            dir.Delete(true);
        }
    }

    private static Task<bool[]> Score(GaiaEvaluation.ScoredAnswer[] pairs, CancellationToken token) =>
        Task.FromResult(pairs.Select(pair => pair.Answer == pair.Expected).ToArray());
}
