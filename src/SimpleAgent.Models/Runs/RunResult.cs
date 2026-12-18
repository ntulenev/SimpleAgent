using System.Collections.Immutable;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Models.Runs;

/// <summary>The final model answer and the evidence accumulated during its run.</summary>
public sealed class RunResult
{
    /// <summary>Snapshots a finished run once the model has no pending work.</summary>
    /// <param name="final">The terminal model turn.</param>
    /// <param name="history">Each earlier turn continued with tool results or a recovery request.</param>
    public RunResult(ModelTurn final, IEnumerable<ToolContinuation> history)
    {
        ArgumentNullException.ThrowIfNull(final);
        ArgumentNullException.ThrowIfNull(history);
        if (!final.Calls.IsEmpty)
        {
            throw new ArgumentException("A finished run cannot have pending calls.", nameof(final));
        }

        if (string.IsNullOrWhiteSpace(final.Answer))
        {
            throw new ArgumentException("A finished run requires an answer.", nameof(final));
        }

        var executions = ImmutableArray.CreateBuilder<ToolExecution>();
        var sources = new HashSet<SourceCitation>();
        var usage = new RunUsage();
        foreach (var step in history)
        {
            ArgumentNullException.ThrowIfNull(step);
            executions.AddRange(step.Outputs);
            sources.UnionWith(step.Origin.Sources);
            foreach (var result in step.Outputs)
            {
                if (result.EntityPath is { } path)
                {
                    sources.UnionWith(path.Sources);
                }
                else if (result.DocumentSource is { } source)
                {
                    sources.Add(source);
                }
            }
            usage.Include(step.Origin.Tokens);
        }

        usage.Include(final.Tokens);
        sources.UnionWith(final.Sources);
        Answer = final.Answer;
        ResearchAnswer = final.Answer;
        FinalResponse = final.Id;
        ResearchResponse = final.Id;
        Turns = usage.Turns;
        Executions = executions.ToImmutable();
        Sources = [.. sources];
        Tokens = usage.Tokens;
    }

    private RunResult(RunResult draft, ModelTurn? review, RunResult? original = null, ModelTurn? first = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ResearchAnswer = draft.Answer;
        DraftAnswer = original?.Answer ?? draft.Answer;
        bool accepted = first is null || review?.Review?.Verdict is ReviewVerdict.Approve or ReviewVerdict.Correct;
        var published = accepted ? review : null;
        Answer = published?.Answer ?? DraftAnswer;
        FinalResponse = published?.Id ?? (original ?? draft).FinalResponse;
        ResearchResponse = draft.ResearchResponse;
        Executions = draft.Executions;
        Sources = draft.Sources;
        Turns = draft.Turns;
        Tokens = draft.Tokens;
        foreach (var turn in new[] { first, review })
        {
            if (turn is null)
            {
                continue;
            }
            ValidateReview(turn);
            Turns++;
            Tokens += turn.Tokens;
            if (turn.Review is { } decision)
            {
                Reviews = Reviews.Add(decision);
            }
        }
    }

    /// <summary>Checks whether a later document read proves a named record despite a speculative phrase miss.</summary>
    /// <param name="task">Direct document request and its original files.</param>
    /// <param name="miss">Unverified text checkpoint from the earlier read.</param>
    public bool ConfirmsRecordAfterMiss(AgentTask task, TaskCheckpoint miss)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(miss);
        return RecordReport.ConfirmsAfterMiss(task, this, miss);
    }

    /// <summary>Rebuilds a labelled answer from two uniquely verified records, preserving the model draft.</summary>
    /// <param name="task">The original task and the authorized attachments.</param>
    public RunResult WithRecordReport(AgentTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (RecordReport.Render(task, this) is not { } answer || answer == Answer)
        {
            return this;
        }
        var result = (RunResult)MemberwiseClone();
        result.Answer = answer;
        return result;
    }

    /// <summary>Restores an exact reversed pair of verified quotes without changing the research transcript.</summary>
    /// <param name="question">Request for three ordered lines.</param>
    /// <param name="records">Unambiguous quotes in approved document order.</param>
    public RunResult WithOrderedRecords(string question, IReadOnlyList<string> records)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(records);
        if (records is not [var a, var b] || a == b || CodedRecord.Parse(a) is null || CodedRecord.Parse(b) is null
            || Answer.ReplaceLineEndings(LF).Split(LINE_END, StringSplitOptions.TrimEntries)
                is not [var decision, var second, var first] || a != first || b != second)
        {
            return this;
        }
        var result = (RunResult)MemberwiseClone();
        result.Answer = $"{decision}\n{a}\n{b}";
        result = result.WithComparison(question, records);
        return RequestedResult.Supported(question, result.Answer, records) ? result : this;
    }

    /// <summary>Applies an unambiguous local comparison while retaining the original research answer.</summary>
    /// <param name="question">Labelled comparison requested by the user.</param>
    /// <param name="records">Verbatim evidence in verified document order.</param>
    public RunResult WithComparison(string question, IReadOnlyList<string> records)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(records);
        string corrected = RequestedResult.CorrectComparison(question, Answer, records);
        if (corrected == Answer)
        {
            return this;
        }
        var result = (RunResult)MemberwiseClone();
        result.Answer = corrected;
        return result;
    }

    /// <summary>Includes one text-only reviewer response while retaining the research evidence.</summary>
    /// <param name="review">A complete independent answer without additional tools or citations.</param>
    public RunResult WithReview(ModelTurn review)
    {
        ArgumentNullException.ThrowIfNull(review);
        return new RunResult(this, review);
    }

    /// <summary>Includes a bounded evidence repair and retains the original answer unless verified.</summary>
    /// <param name="original">The original research result before requesting additional evidence.</param>
    /// <param name="first">The inconclusive review that prompted repair.</param>
    /// <param name="final">The second decision, or null if no fresh evidence could be reviewed.</param>
    public RunResult WithRecheck(RunResult original, ModelTurn first, ModelTurn? final)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(first);
        if (first.Review?.Verdict != ReviewVerdict.Uncertain || original.Turns >= Turns)
        {
            throw new ArgumentException("Expected a resumed draft after an uncertain decision.", nameof(first));
        }
        return new RunResult(this, final, original, first);
    }

    private static void ValidateReview(ModelTurn review)
    {
        if (!review.Calls.IsEmpty || !review.Sources.IsEmpty || !review.SearchStatuses.IsEmpty
            || string.IsNullOrWhiteSpace(review.Answer))
        {
            throw new ArgumentException("Expected a text-only review.", nameof(review));
        }
    }

    /// <summary>Gets the worker's original answer before independent review, if requested.</summary>
    public string? DraftAnswer { get; }

    /// <summary>Gets the latest worker answer represented by the research conversation ID.</summary>
    public string ResearchAnswer { get; }

    /// <summary>Gets structured review outcomes in request order.</summary>
    public ImmutableArray<ReviewDecision> Reviews { get; } = [];

    /// <summary>Gets the final visible answer.</summary>
    public string Answer { get; private set; }
    /// <summary>Gets the worker response ID for follow-ups, independent of stateless review.</summary>
    public ResponseId ResearchResponse { get; }
    /// <summary>Gets the response identifier that supplied the displayed answer.</summary>
    public ResponseId FinalResponse { get; }
    /// <summary>Gets the number of completed requests.</summary>
    public int Turns { get; }
    /// <summary>Gets the ordered local tool attempts.</summary>
    public ImmutableArray<ToolExecution> Executions { get; }
    /// <summary>Gets all cited sources.</summary>
    public ImmutableArray<SourceCitation> Sources { get; }
    /// <summary>Gets total reported token usage.</summary>
    public long? Tokens { get; }

    private const string LF = "\n";
    private const char LINE_END = '\n';
}
