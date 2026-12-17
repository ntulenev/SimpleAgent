using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Evaluation;

/// <summary>Collects per-task usage and tool outcomes while forwarding lifecycle events to the console.</summary>
internal sealed class EvaluationObserver : IEvaluationObserver
{
    internal EvaluationObserver(IRunObserver timeline)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        _timeline = timeline;
    }

    /// <inheritdoc/>
    public void BeginTask(DatasetRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        _arguments = row.ExpectedArguments;
        _sources = row.ExpectedSources;
        _missing = row.ExpectedEvidence?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _required = _missing?.Count ?? 0;
        _successful.Clear();
        RepeatedCalls = 0;
        _index = 0;
        _matched = true;
        SourcesMatch = _sources is null ? null : false;
        SelectedMode = ResearchMode.Single;
        StartedTurns = 0;
        _usage = new RunUsage();
        _calls.Clear();
    }

    /// <inheritdoc/>
    public void RouteSelected(ResearchMode mode, string reason)
    {
        SelectedMode = mode;
        _timeline.RouteSelected(mode, reason);
    }

    /// <inheritdoc/>
    public void ModelStarted(int turn)
    {
        StartedTurns = turn;
        _timeline.ModelStarted(turn);
    }

    /// <inheritdoc/>
    public void ModelFinished(ModelTurn response)
    {
        ArgumentNullException.ThrowIfNull(response);
        _usage.Include(response.Tokens);
        if (_sources is not null && response.Review is null)
        {
            var urls = response.Sources.Select(citation => citation.Url).ToHashSet(StringComparer.Ordinal);
            SourcesMatch = _sources.Length == 0 ? urls.Count == 0 : _sources.All(urls.Contains);
        }
        foreach (string status in response.SearchStatuses)
        {
            _calls.Add(new(StartedTurns, ToolNames.WEB, "hosted", status, null));
        }

        _timeline.ModelFinished(response);
    }

    /// <inheritdoc/>
    public void ToolStarted(FunctionCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        _calls.Add(new(StartedTurns, call.Name, "local", "started", null));
        if (_arguments is not null)
        {
            _matched &= _index < _arguments.Length && Matches(_arguments[_index], call.Arguments);
            _index++;
        }
        _timeline.ToolStarted(call);
    }

    /// <inheritdoc/>
    public void ToolFinished(ToolExecution result)
    {
        ArgumentNullException.ThrowIfNull(result);
        _calls[^1] = _calls[^1] with { Status = result.Error is null ? "completed" : "failed", Error = result.Error };
        if (result.Error is null)
        {
            _missing?.RemoveWhere(text => result.Output.Contains(text, StringComparison.OrdinalIgnoreCase));
            if (!_successful.Add((result.Call.Name, result.Call.Arguments)))
            {
                RepeatedCalls++;
            }
        }
        _timeline.ToolFinished(result);
    }

    /// <inheritdoc/>
    public void CheckpointObserved(TaskCheckpoint checkpoint, int remainingTurns) =>
        _timeline.CheckpointObserved(checkpoint, remainingTurns);

    private static bool Matches(JsonElement expected, string arguments)
    {
        try
        {
            using var json = JsonDocument.Parse(arguments);
            return expected.ValueKind == JsonValueKind.Object && JsonElement.DeepEquals(expected, json.RootElement);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public bool? ArgumentsMatch => _arguments is null ? null : _matched && _index == _arguments.Length;
    public bool? SourcesMatch { get; private set; }
    public double? EvidenceCoverage => _required == 0 ? null : (_required - _missing!.Count) / (double)_required;
    public int RepeatedCalls { get; private set; }
    public ResearchMode? SelectedMode { get; private set; }
    public int StartedTurns { get; private set; }
    public int CompletedTurns => _usage.Turns;
    public long? Tokens => StartedTurns == CompletedTurns ? _usage.Tokens : null;
    public IReadOnlyList<ToolAttempt> Calls => _calls.ToArray();

    private JsonElement[]? _arguments;
    private string[]? _sources;
    private HashSet<string>? _missing;
    private int _required;
    private readonly HashSet<(string Tool, string Arguments)> _successful = [];
    private int _index;
    private bool _matched;
    private readonly IRunObserver _timeline;
    private readonly List<ToolAttempt> _calls = [];
    private RunUsage _usage = new();
}
