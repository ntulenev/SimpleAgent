using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;

namespace SimpleAgent.Evaluation;

/// <summary>Evaluates a completed GAIA attempt without sending labels to a model.</summary>
/// <param name="correct">The official scorer verdict, if available.</param>
/// <param name="calls">Tool observations from this task only.</param>
/// <param name="expectedTools">Optional reference set, with an empty set meaning no tools.</param>
/// <param name="sequence">Reference attempt order, including hosted calls and retries.</param>
/// <param name="arguments">Whether the local arguments matched their references.</param>
/// <param name="sources">Whether the final citations included the requested URLs.</param>
/// <param name="coverage">Fraction of distinct reference excerpts retrieved from successful local tools.</param>
/// <param name="repeats">Successful local calls with identical name and serialized arguments after the first.</param>
internal sealed class GaiaEvaluator(bool? correct, IReadOnlyList<ToolAttempt> calls, string[]? expectedTools,
    string[]? sequence, bool? arguments, bool? sources, double? coverage = null, int repeats = 0)
    : IEvaluator
{
    /// <inheritdoc/>
    public ValueTask<EvaluationResult> EvaluateAsync(IEnumerable<ChatMessage> messages, ChatResponse modelResponse,
        ChatConfiguration? chatConfiguration = null, IEnumerable<EvaluationContext>? additionalContext = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(modelResponse);
        cancellationToken.ThrowIfCancellationRequested();
        var names = calls.Select(call => call.Name).ToHashSet(StringComparer.Ordinal);
        double? success = calls.Count == 0 ? null : calls.Count(c => c.Status == "completed") / (double)calls.Count;
        var pending = new HashSet<string>(StringComparer.Ordinal);
        bool failed = false;
        foreach (var call in calls)
        {
            if (call.Status == "completed")
            {
                pending.Remove(call.Name);
            }
            else
            {
                failed = true;
                pending.Add(call.Name);
            }
        }
        return ValueTask.FromResult(new EvaluationResult(
            new BooleanMetric(ANSWER_PRESENT, !string.IsNullOrWhiteSpace(modelResponse.Text)),
            new BooleanMetric(ANSWER_CORRECT, correct),
            new BooleanMetric(TOOL_SELECTION, expectedTools is null ? null : names.SetEquals(expectedTools)),
            new BooleanMetric(SEQUENCE, sequence is null ? null : calls.Select(c => c.Name).SequenceEqual(sequence)),
            new BooleanMetric(ARGUMENTS, arguments),
            new BooleanMetric(SOURCES, sources),
            new NumericMetric(EVIDENCE, coverage),
            new BooleanMetric(SUPPORTED, correct.HasValue && coverage.HasValue
                ? correct.Value && coverage.Value == 1 && sources is not false : null),
            new NumericMetric(ATTEMPTS, calls.Count),
            new NumericMetric(REPEATS, repeats),
            new BooleanMetric(RECOVERY, failed ? pending.Count == 0 : null),
            new NumericMetric(TOOL_SUCCESS, success)));
    }

    /// <inheritdoc/>
    public IReadOnlyCollection<string> EvaluationMetricNames =>
        [ANSWER_PRESENT, ANSWER_CORRECT, TOOL_SELECTION, TOOL_SUCCESS, SEQUENCE, ARGUMENTS, SOURCES, RECOVERY,
            EVIDENCE, SUPPORTED, ATTEMPTS, REPEATS];

    private const string EVIDENCE = "evidence_coverage";
    private const string SUPPORTED = "answer_with_reference_evidence";
    private const string ATTEMPTS = "tool_attempts";
    private const string REPEATS = "repeated_successful_calls";
    private const string SEQUENCE = "tool_sequence_exact";
    private const string ARGUMENTS = "tool_arguments_exact";
    private const string SOURCES = "expected_sources_present";
    private const string RECOVERY = "tool_recovery";

    private const string ANSWER_PRESENT = "answer_present";
    private const string ANSWER_CORRECT = "answer_correct";
    private const string TOOL_SELECTION = "tool_selection_exact";
    private const string TOOL_SUCCESS = "tool_success_rate";
}
