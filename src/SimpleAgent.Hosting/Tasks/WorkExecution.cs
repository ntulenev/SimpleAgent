using System.Diagnostics;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Hosting;

/// <summary>Persists charges before more work can start and preserves concurrent stop requests.</summary>
internal sealed class WorkExecution : IRunObserver
{
    internal WorkExecution(IWorkStore store, WorkItem item, Action<WorkItem>? progress)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(item);
        _store = store;
        _item = item;
        _owner = this;
        _elapsed = item.Elapsed;
        _progress = progress;
    }

    internal WorkExecution(WorkExecution parent, int number, int allowance)
        : this(parent._store, parent.Item, null)
    {
        _owner = parent;
        Number = number;
        ToolAllowance = allowance;
        Library = parent.Library;
        Schemas = parent.Schemas;
    }

    internal void Buffer(WorkDraft result)
    {
        lock (_owner)
        {
            _owner.Save(Item with { Buffered = Item.Buffered.Add(result) });
        }
    }

    internal WorkItem Save(WorkItem next, bool boundary = false) => _owner.Commit(next, boundary, null);

    private WorkItem Commit(WorkItem next, bool boundary, int? settlement)
    {
        _item = _store.Change(Item.Name, saved =>
        {
            if (saved.State == WorkState.Cancelled)
            {
                // In-flight requests can still report usage. Never accept a step or another reservation here.
                if (settlement is not { } slot || slot >= saved.Timeline.Length
                    || saved.Timeline[slot].Duration.HasValue
                    || saved.Timeline[slot].Number != next.Timeline[slot].Number)
                {
                    return saved;
                }
                var receipt = next.Timeline[slot];
                return saved with
                {
                    Timeline = saved.Timeline.SetItem(slot, receipt),
                    Tokens = receipt.Total is >= 0 ? checked(saved.Tokens + receipt.Total.Value) : saved.Tokens,
                    MissingUsage = saved.MissingUsage || receipt.Total is null or < 0,
                    Tools = checked(saved.Tools + receipt.Tools),
                    Elapsed = _elapsed + _watch.Elapsed
                };
            }
            var state = saved.State == WorkState.Pausing && next.Active
                ? boundary ? WorkState.Paused : WorkState.Pausing : next.State;
            return next with { State = state, Elapsed = _elapsed + _watch.Elapsed };
        });
        _progress?.Invoke(Item);
        if (Item.State == WorkState.Cancelled)
        {
            throw new OperationCanceledException("The task was cancelled.");
        }
        return Item;
    }

    internal void BeginRequest(bool planning = false)
    {
        lock (_owner)
        {
            Reserve(planning);
        }
    }

    private void Reserve(bool planning)
    {
        if (Item.State == WorkState.Cancelled)
        {
            throw new OperationCanceledException("The task was cancelled.");
        }
        if (Item.MissingUsage || Item.Budget.Requests <= 0 || Item.Budget.Tokens <= 0)
        {
            throw new InvalidOperationException("The saved request or token budget is exhausted.");
        }
        var request = new WorkRequest
        {
            Number = Item.Requests + 1,
            Step = Number ?? Item.Results.Length + 1,
            Planning = planning
        };
        Save(Item with { Requests = request.Number, Timeline = Item.Timeline.Add(request) });
        _position = Item.Timeline.Length - 1;
        _started = Stopwatch.GetTimestamp();
        WorkTelemetry.Started();
    }

    internal void Record(long? tokens, long? input, long? output, int searches, int errors)
    {
        lock (_owner)
        {
            RecordUsage(tokens, input, output, searches, errors);
        }
    }

    private void RecordUsage(long? tokens, long? input, long? output, int searches, int errors,
        bool failed = false)
    {
        if (Item.Timeline[_position].Duration.HasValue)
        {
            return;
        }
        var request = Item.Timeline[_position] with
        {
            Duration = Stopwatch.GetElapsedTime(_started),
            Input = input,
            Output = output,
            Total = tokens,
            EstimatedUsd = Item.Limits.Estimate(input, output, tokens),
            Tools = searches,
            ToolErrors = errors
        };
        WorkTelemetry.Record(request);
        bool missing = tokens is null or < 0;
        _owner.Commit(Update(request) with
        {
            MissingUsage = Item.MissingUsage
                || missing,
            Tokens = missing ? Item.Tokens : checked(Item.Tokens + tokens!.Value),
            Tools = checked(Item.Tools + searches)
        }, false, _position);
        if (missing && !failed)
        {
            throw new InvalidDataException("The provider omitted usage required for task budgeting.");
        }
    }

    private WorkItem Update(WorkRequest request) =>
        Item with { Timeline = Item.Timeline.SetItem(_position, request) };

    /// <inheritdoc/>
    public void ModelStarted(int turn) => BeginRequest();

    /// <inheritdoc/>
    public void ModelFailed(FailedUsage usage)
    {
        lock (_owner)
        {
            RecordUsage(usage.Total, usage.Input, usage.Output, 0, 0, failed: true);
        }
    }

    /// <inheritdoc/>
    public void ModelFinished(ModelTurn response)
    {
        ArgumentNullException.ThrowIfNull(response);
        Record(response.Tokens, response.InputTokens, response.OutputTokens, response.SearchStatuses.Length,
            response.SearchStatuses.Count(status => status is "failed" or "incomplete"));
    }

    /// <inheritdoc/>
    public void ToolStarted(FunctionCall call)
    {
        lock (_owner)
        {
            StartTool();
        }
    }

    private void StartTool()
    {
        if (Item.Budget.Tools <= 0)
        {
            throw new InvalidOperationException("The saved tool budget is exhausted.");
        }
        var last = Item.Timeline[_position];
        Save(Update(last with { Tools = last.Tools + 1 }) with { Tools = Item.Tools + 1 });
    }

    /// <inheritdoc/>
    public void ToolFinished(ToolExecution result)
    {
        lock (_owner)
        {
            FinishTool(result);
        }
    }

    private void FinishTool(ToolExecution result)
    {
        if (Item.Route?.Strategy == WorkStrategy.Single && result.Error is null
            && result.Call.Name is ToolNames.READ_FILE or ToolNames.PDF_READ_PAGE or ToolNames.TABLE_READ)
        {
            Reads.Add(result);
        }
        if (result.Error is not null)
        {
            WorkTelemetry.ToolError();
            var last = Item.Timeline[_position];
            Save(Update(last with { ToolErrors = last.ToolErrors + 1 }));
        }
    }

    internal System.Collections.Immutable.ImmutableArray<WorkSchema> Schemas { get; set; } = [];
    internal List<ToolExecution> Reads { get; } = [];
    internal IExternalTools? External { get; set; }
    internal SimpleAgent.Models.Documents.KnowledgeBase? Library { get; set; }
    internal WorkItem Item => _owner._item;
    internal int? Number { get; }
    internal int? ToolAllowance { get; }
    private WorkItem _item;
    private readonly WorkExecution _owner;
    private int _position;
    private long _started;
    private readonly IWorkStore _store;
    private readonly TimeSpan _elapsed;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly Action<WorkItem>? _progress;
}
