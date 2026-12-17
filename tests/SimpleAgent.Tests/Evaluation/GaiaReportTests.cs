using System.Text.Json;
using SimpleAgent.Evaluation;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;
using SimpleAgent.Storage;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Evaluation")]
public sealed class GaiaReportTests
{
    [Theory]
    [InlineData("41", "42", false, true)]
    [InlineData("42", "41", true, false)]
    public async Task ScoresOriginalDraftAndPublishedAnswerSeparatelyAsync(string draft, string answer,
        bool before, bool after)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            using var session = new Session(new ScriptedHandler(), observeEvaluation: true);
            var path = Path.Combine(directory.FullName, "review.jsonl");
            using (var report = new GaiaReport(new OutputFile(path, ".jsonl"), session.Observer))
            {
                var row = new DatasetRow("task", "Private question", null, "42");
                report.BeginTask(row);
                var run = new RunResult(new ModelTurn(new("worker"), [], draft, [], 2), [])
                    .WithReview(ModelTurn.FromReview(new("review"), draft, new ReviewDecision(ReviewVerdict.Correct,
                        answer, "Private reason", [new ReviewEvidence(1, "Private quote")]), 3));
                await report.WriteResultAsync(row.Id, answer, null, new ScoredAnswer(answer, "42"), ScoreAsync,
                    default, row, run);
                Assert.Equal(after ? 1 : 0, report.CorrectCount);
            }
            var text = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("Private", text);
            using var json = JsonDocument.Parse(text);
            var review = json.RootElement.GetProperty("review");
            Assert.Equal(draft, review.GetProperty("draft_answer").GetString());
            Assert.Equal(before, review.GetProperty("draft_correct").GetBoolean());
            Assert.Equal(before, review.GetProperty("worker_correct").GetBoolean());
            var decision = review.GetProperty("decisions")[0];
            Assert.Equal("Correct", decision.GetProperty("verdict").GetString());
            Assert.Equal(JsonValueKind.Null, decision.GetProperty("rejection").ValueKind);
            Assert.Equal(after, json.RootElement.GetProperty("correct").GetBoolean());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task RejectedReviewReportsOnlyTheLocalCategoryAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            using var session = new Session(new ScriptedHandler(), observeEvaluation: true);
            var path = Path.Combine(directory.FullName, "rejection.jsonl");
            using (var report = new GaiaReport(new OutputFile(path, ".jsonl"), session.Observer))
            {
                var row = new DatasetRow("task", "Private question", null, "42");
                report.BeginTask(row);
                var rejection = new ReviewDecision(ReviewVerdict.Invalid, null, "Private reason", [])
                { Rejection = ReviewRejection.QuoteMismatch };
                var run = new RunResult(new ModelTurn(new("worker"), [], "42", [], 2), [])
                    .WithReview(ModelTurn.FromReview(new("review"), "42", rejection, 3));
                await report.WriteResultAsync(row.Id, run.Answer, null, new ScoredAnswer(run.Answer, "42"),
                    ScoreAsync, default, row, run);
            }
            var text = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("Private", text);
            using var json = JsonDocument.Parse(text);
            var review = json.RootElement.GetProperty("review");
            Assert.False(review.GetProperty("changed").GetBoolean());
            var decision = review.GetProperty("decisions")[0];
            Assert.Equal("Invalid", decision.GetProperty("verdict").GetString());
            Assert.Equal("QuoteMismatch", decision.GetProperty("rejection").GetString());
            Assert.Equal(0, decision.GetProperty("quotes").GetInt32());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task OfflineBaselineProducesAStandardEvaluationRecordAsync()
    {
        string destination = Path.Combine(AppContext.BaseDirectory, "evaluation-results", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);
        string store = Path.Combine(destination, "store");
        string report = Path.Combine(destination, "record.jsonl");
        var command = Command.Parse(["eval", "gaia", "--dataset", Path.Combine(destination, "metadata.jsonl"),
            "--output", Path.Combine(destination, "answers.jsonl"), "--report", report, "--evaluation-store", store]);
        var scripted = new ScriptedHandler(
            Complete("a", Call("sum", "calculator", """{"operation":"add","left":1,"right":1}""")),
            Complete("b", Message("2")));
        using var session = new Session(scripted, observeEvaluation: true);
        await GaiaEvaluation.RunBatchAsync(command, session.ConsoleSession,
            [new DatasetRow("arithmetic", "Private question", null, "2", ["calculator"])],
            session.Observer, ScoreAsync, default);
        var results = new Microsoft.Extensions.AI.Evaluation.Reporting.Storage.DiskBasedResultStore(store);
        var records = await results.ReadResultsAsync().ToListAsync();
        var record = Assert.Single(records);
        Assert.Empty(record.Messages);
        Assert.Equal("2", record.ModelResponse.Text);
        Assert.Contains("tool_selection_exact", record.EvaluationResult.Metrics.Keys);
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(report));
        var metrics = document.RootElement.GetProperty("metrics");
        Assert.True(metrics.GetProperty("answer_correct").GetBoolean());
        Assert.True(metrics.GetProperty("tool_selection_exact").GetBoolean());
        Assert.Equal(1d, metrics.GetProperty("tool_success_rate").GetDouble());
        Assert.Equal(2, document.RootElement.GetProperty("model_turns").GetInt32());
    }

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
            var rows = new DatasetRow[] { new("labeled", "Look up and count", null, "2", ["calculator", "web_search"]),
                new("hidden", "Another task", null, "?"),
                new("missing", "Read the file", "absent.csv", "private label", ["private tool"]) };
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
                measuredSession.Observer, ScoreAsync, default);
            await GaiaEvaluation.RunBatchAsync(Command.Parse(["eval", "gaia", "--dataset", manifest, "--limit", "3",
                "--output", control]), plainSession.ConsoleSession, rows, null, ScoreAsync, default);

            Assert.Equal(await File.ReadAllTextAsync(control), await File.ReadAllTextAsync(submission));
            Assert.Equal(4, measured.Requests.Count);
            Assert.Equal(unmeasured.Requests.Select(payload => payload.GetRawText()),
                measured.Requests.Select(payload => payload.GetRawText()));
            var lines = await File.ReadAllLinesAsync(report);
            Assert.Equal(3, lines.Length);
            Assert.DoesNotContain("private label", string.Join("", lines));
            Assert.DoesNotContain("private tool", string.Join("", lines));
            using var first = JsonDocument.Parse(lines[0]);
            var row = first.RootElement;
            Assert.Equal("labeled", row.GetProperty("task_id").GetString());
            Assert.True(row.GetProperty("correct").GetBoolean());
            var metrics = row.GetProperty("metrics");
            Assert.True(metrics.GetProperty("answer_correct").GetBoolean());
            Assert.True(metrics.GetProperty("answer_present").GetBoolean());
            Assert.True(metrics.GetProperty("tool_selection_exact").GetBoolean());
            Assert.Equal(2d / 3, metrics.GetProperty("tool_success_rate").GetDouble());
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
            foreach (string key in new[] { "tool_success_rate", "tool_selection_exact", "answer_correct" })
            {
                Assert.Equal(JsonValueKind.Null, hidden.RootElement.GetProperty("metrics").GetProperty(key).ValueKind);
            }
            Assert.Equal(0, hidden.RootElement.GetProperty("tool_errors").GetInt32());
            using var missing = JsonDocument.Parse(lines[2]);
            Assert.Equal("failed", missing.RootElement.GetProperty("status").GetString());
            Assert.False(missing.RootElement.GetProperty("correct").GetBoolean());
            Assert.False(missing.RootElement.GetProperty("metrics").GetProperty("tool_selection_exact").GetBoolean());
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
            DatasetRow[] rows = [new("done", "First", null, "?"), new("stopped", "Second", null, "?")];
            await Assert.ThrowsAsync<InvalidOperationException>(() => GaiaEvaluation.RunBatchAsync(command,
                session.ConsoleSession, rows, session.Observer, ScoreAsync, default));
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
                session.Observer, ScoreAsync, default);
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
                [new("a", "One", null, "?")], session.Observer, ScoreAsync, default));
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

    private static Task<bool[]> ScoreAsync(ScoredAnswer[] pairs, CancellationToken token) =>
        Task.FromResult(pairs.Select(pair => pair.Answer == pair.Expected).ToArray());
}
