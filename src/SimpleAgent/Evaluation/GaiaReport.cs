using System.Globalization;
using System.Text;
using System.Text.Json;
using SimpleAgent.Storage;
using SimpleAgent.Terminal;

namespace SimpleAgent.Evaluation;

/// <summary>Writes one diagnostic JSON line per evaluated task and a compact summary to the terminal.</summary>
internal sealed class GaiaReport : IDisposable
{
    internal GaiaReport(OutputFile destination, EvaluationObserver observer)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(observer);
        _observer = observer;
        _writer = new StreamWriter(new FileStream(destination.FullPath, FileMode.CreateNew, FileAccess.Write,
            FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
    }

    internal void BeginTask() => _observer.BeginTask();

    internal async Task WriteResultAsync(string id, string answer, string? failure,
        GaiaEvaluation.ScoredAnswer? pair, Func<GaiaEvaluation.ScoredAnswer[], CancellationToken, Task<bool[]>> score,
        CancellationToken token)
    {
        string status = failure is null ? "completed" : "failed";
        bool? correct = null;
        if (pair is not null)
        {
            try
            {
                correct = (await score([pair], token)).Single();
            }
            catch (Exception ex)
            {
                Write(id, answer, status, failure, null, ex.Message);
                throw;
            }

            if (correct.Value)
            {
                CorrectCount++;
            }
        }

        Write(id, answer, status, failure, correct);
    }

    internal void Write(string id, string? answer, string status, string? error, bool? correct,
        string? scoringError = null)
    {
        var calls = _observer.Calls;
        int errors = calls.Count(tool => tool.Status is "failed" or "incomplete");
        var entry = new { task_id = id, model_answer = answer, status, correct, error, scoring_error = scoringError,
            started_turns = _observer.StartedTurns, model_turns = _observer.CompletedTurns,
            response_tokens = _observer.Tokens, tool_errors = errors, tools = calls };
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
    private readonly EvaluationObserver _observer;
    private readonly StreamWriter _writer;
}
