using System.Text;
using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Terminal;

namespace SimpleAgent.Evaluation;

/// <summary>Runs independent GAIA tasks, persists submission rows and scores labeled answers.</summary>
internal static class GaiaEvaluation
{
    internal static async Task RunAsync(Command command, ConsoleSession session, EvaluationObserver? observer,
        CancellationToken token)
    {
        var options = command.Evaluation!;
        var rows = await GaiaBridge.InvokeAsync<DatasetRow[]>("read", options.Dataset, null, token);
        await RunBatchAsync(command, session, rows, observer,
            (pairs, cancellation) => GaiaBridge.InvokeAsync<bool[]>("score", null, pairs, cancellation), token);
        Console.WriteLine($"Answers saved · {Path.GetFullPath(options.Output)}");
        if (options.Report is { } report)
        {
            Console.WriteLine($"Evaluation report saved · {report.FullPath}");
        }
    }

    internal static async Task RunBatchAsync(Command command, ConsoleSession session, DatasetRow[] rows,
        EvaluationObserver? observer, Func<ScoredAnswer[], CancellationToken, Task<bool[]>> score,
        CancellationToken token)
    {
        var options = command.Evaluation!;
        var tasks = Select(rows, options);
        var directory = Path.GetDirectoryName(Path.GetFullPath(options.Dataset))!;
        var files = tasks.Select(task => AttachmentPath(directory, task.File)).ToArray();
        using var output = new FileStream(options.Output, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        using var report = OpenReport(options, observer, output);
        await using var writer = new StreamWriter(output, new UTF8Encoding(false)) { AutoFlush = true };
        var labeled = new List<ScoredAnswer>();
        Console.WriteLine($"GAIA evaluation · {tasks.Length} tasks · request limit {options.MaxRequests}");
        for (int i = 0; i < tasks.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = tasks[i];
            Console.WriteLine($"Task {i + 1}/{tasks.Length} · {RunTrace.Clean(row.Id)}");
            var invocation = command with { Question = row.Question, File = files[i] };
            report?.BeginTask();
            var (answer, failure) = await RunTaskAsync(row.Id, invocation, session, report, token);
            var submission = new { task_id = row.Id, model_answer = answer };
            await writer.WriteLineAsync(JsonSerializer.Serialize(submission).AsMemory(), token);

            ScoredAnswer? pair = null;
            if (!string.IsNullOrWhiteSpace(row.Expected) && row.Expected != "?")
            {
                pair = new ScoredAnswer(answer, row.Expected);
                labeled.Add(pair);
            }

            if (report is not null)
            {
                await report.WriteResultAsync(row.Id, answer, failure, pair, score, token);
            }
        }

        if (labeled.Count != 0)
        {
            int correct = report?.CorrectCount ?? (await score([.. labeled], token)).Count(passed => passed);
            Console.WriteLine($"Official GAIA scorer · {correct}/{labeled.Count} labeled answers correct");
        }
    }

    private static GaiaReport? OpenReport(GaiaOptions options, EvaluationObserver? observer, FileStream submission)
    {
        if (options.Report is null)
        {
            return null;
        }

        try
        {
            return new GaiaReport(options.Report,
                observer ?? throw new InvalidOperationException("The evaluation observer is unavailable."));
        }
        catch
        {
            submission.Dispose();
            File.Delete(submission.Name);
            throw;
        }
    }

    private static async Task<(string Answer, string? Failure)> RunTaskAsync(string id, Command invocation,
        ConsoleSession session, GaiaReport? report, CancellationToken token)
    {
        try
        {
            var result = await session.RunAsync(invocation, token);
            return (result.Answer.Trim(), null);
        }
        catch (Exception ex) when (ex is FileNotFoundException or InvalidDataException or DecoderFallbackException
            or TurnLimitExceededException)
        {
            Console.Error.WriteLine($"Task failed · {RunTrace.Clean(ex.Message)}");
            return (string.Empty, ex.Message);
        }
        catch (Exception ex) when (report is not null)
        {
            report.Write(id, null, ex is OperationCanceledException ? "cancelled" : "aborted", ex.Message, null);
            throw;
        }
    }

    internal static DatasetRow[] Select(DatasetRow[] rows, GaiaOptions options)
    {
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.Id) || string.IsNullOrWhiteSpace(row.Question) || !known.Add(row.Id))
            {
                throw new InvalidDataException("Each GAIA row needs a unique task ID and a question.");
            }
        }

        if (!options.Ids.IsSubsetOf(known))
        {
            throw new ArgumentException("A requested task ID is missing from this split.");
        }

        var selected = rows.Where(r => options.Ids.Count == 0 || options.Ids.Contains(r.Id)).Take(options.Limit);
        return rows.Length == 0 ? throw new InvalidDataException("The selected split is empty.") : selected.ToArray();
    }

    private static string? AttachmentPath(string directory, string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        if (name is "." or ".." || name.IndexOfAny(_invalidNameCharacters) >= 0 || Path.IsPathRooted(name))
        {
            throw new InvalidDataException("A GAIA file_name must be a basename beside the manifest.");
        }

        return Path.Combine(directory, name);
    }

    /// <summary>Contains the question, optional attachment and separately held validation label.</summary>
    /// <param name="Id">The dataset task ID.</param>
    /// <param name="Question">The public model input.</param>
    /// <param name="File">The attachment basename in the split directory.</param>
    /// <param name="Expected">The validation label, when present.</param>
    internal sealed record DatasetRow(string Id, string Question, string? File, string? Expected);

    /// <summary>Supplies one prediction and label exclusively to the scorer.</summary>
    /// <param name="Answer">The model prediction.</param>
    /// <param name="Expected">The validation answer.</param>
    internal sealed record ScoredAnswer(string Answer, string Expected);

    private static readonly char[] _invalidNameCharacters = ['/', '\\', ':'];
}
