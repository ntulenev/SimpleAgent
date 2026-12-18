using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;
using Microsoft.Extensions.AI.Evaluation.Reporting;
using Microsoft.Extensions.AI.Evaluation.Reporting.Storage;
using System.Security.Cryptography;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;
using SimpleAgent.Storage;
using SimpleAgent.Terminal;

namespace SimpleAgent.Evaluation;

/// <summary>Writes one diagnostic JSON line per evaluated task and a compact summary to the terminal.</summary>
internal sealed class GaiaReport : IDisposable
{
    internal GaiaReport(OutputFile destination, IEvaluationObserver observer, string? evaluationStore = null)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(observer);
        _observer = observer;
        _store = evaluationStore is null ? null : new DiskBasedResultStore(evaluationStore);
        _writer = new StreamWriter(new FileStream(destination.FullPath, FileMode.CreateNew, FileAccess.Write,
            FileShare.Read), new UTF8Encoding(false))
        { AutoFlush = true };
    }

    internal void BeginTask(DatasetRow row)
    {
        _observer.BeginTask(row);
        _elapsed.Restart();
    }

    internal async Task WriteResultAsync(string id, string answer, string? failure,
        ScoredAnswer? pair, Func<ScoredAnswer[], CancellationToken, Task<bool[]>> score,
        CancellationToken token, DatasetRow row, RunResult? run = null)
    {
        _elapsed.Stop();
        string status = failure is null ? "completed" : "failed";
        bool? correct = null;
        bool? draftCorrect = null;
        bool? workerCorrect = null;
        if (pair is not null)
        {
            try
            {
                if (run?.DraftAnswer is { } draft)
                {
                    var scores = await score([pair, new ScoredAnswer(draft.Trim(), pair.Expected),
                        new ScoredAnswer(run.ResearchAnswer.Trim(), pair.Expected)], token);
                    if (scores is not [var final, var initial, var worker])
                    {
                        throw new InvalidDataException("Expected scores for final, draft and latest worker.");
                    }
                    (correct, draftCorrect, workerCorrect) = (final, initial, worker);
                }
                else
                {
                    correct = (await score([pair], token)).Single();
                }
            }
            catch (Exception ex)
            {
                Write(id, answer, status, failure, null, ex.Message, run: run);
                throw;
            }

            if (correct.Value)
            {
                CorrectCount++;
            }
        }

        IEvaluator evaluator = new GaiaEvaluator(correct, _observer.Calls, row.ExpectedTools, row.ExpectedSequence,
            _observer.ArgumentsMatch, _observer.SourcesMatch, _observer.EvidenceCoverage, _observer.RepeatedCalls);
        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, answer));
        var result = await evaluator.EvaluateAsync([], response, cancellationToken: token);
        if (_store is not null)
        {
            // Dataset IDs are untrusted input. Never use them as paths or store the question or gold label.
            string scenario = "gaia-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)));
            var record = new ScenarioRunResult(scenario, "attempt", _execution, DateTime.UtcNow,
                Array.Empty<ChatMessage>(), response, result, chatDetails: null, tags: [status]);
            await _store.WriteResultsAsync([record], token);
        }
        Write(id, answer, status, failure, correct, run: run, draftCorrect: draftCorrect,
            workerCorrect: workerCorrect, metrics: result.Metrics.ToDictionary(
            pair => pair.Key, pair => pair.Value switch
            {
                BooleanMetric flag => (object?)flag.Value,
                NumericMetric number => number.Value,
                _ => throw new InvalidOperationException("Unsupported evaluation metric.")
            }));
    }

    internal void Write(string id, string? answer, string status, string? error, bool? correct,
        string? scoringError = null, Dictionary<string, object?>? metrics = null,
        RunResult? run = null, bool? draftCorrect = null, bool? workerCorrect = null)
    {
        var calls = _observer.Calls;
        int errors = calls.Count(tool => ToolCallStatus.IsFailure(tool.Status));
        var entry = new
        {
            task_id = id,
            model_answer = answer,
            status,
            correct,
            error,
            scoring_error = scoringError,
            research_mode = _observer.SelectedMode?.ToString(),
            review = run?.DraftAnswer is null ? null : new
            {
                draft_answer = run.DraftAnswer,
                draft_correct = draftCorrect,
                worker_answer = run.ResearchAnswer,
                worker_correct = workerCorrect,
                changed = run.Answer != run.DraftAnswer,
                decisions = run.Reviews.Select(d => new
                {
                    verdict = d.Verdict.ToString(),
                    quotes = d.Evidence.Length,
                    rejection = d.Rejection?.ToString()
                })
            },
            started_turns = _observer.StartedTurns,
            model_turns = _observer.CompletedTurns,
            elapsed_ms = _elapsed.ElapsedMilliseconds,
            response_tokens = _observer.Tokens,
            tool_errors = errors,
            tools = calls,
            metrics
        };
        _writer.WriteLine(JsonSerializer.Serialize(entry, _json));
        string verdict = correct switch { true => "correct", false => "incorrect", null => "unscored" };
        string usage = _observer.Tokens?.ToString("N0", CultureInfo.InvariantCulture)
            ?? "unreported";
        var names = calls.GroupBy(call => call.Name).Select(group => $"{group.Key} ×{group.Count()}");
        string tools = calls.Count == 0 ? "no tools" : string.Join(", ", names);
        Console.WriteLine($"Eval · {RunTrace.Clean(id)} · {status} · {verdict} · {_observer.CompletedTurns} turns · " +
            $"{usage} Responses tokens · {errors} tool errors · {RunTrace.Clean(tools)}");
    }

    /// <inheritdoc/>
    public void Dispose() => _writer.Dispose();

    internal int CorrectCount { get; private set; }

    private static readonly JsonSerializerOptions _json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };
    private readonly System.Diagnostics.Stopwatch _elapsed = new();
    private readonly IEvaluationObserver _observer;
    private readonly IEvaluationResultStore? _store;
    private readonly string _execution = Guid.NewGuid().ToString("N");
    private readonly StreamWriter _writer;
}
