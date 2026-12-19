using System.Collections.Immutable;
using System.Diagnostics;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Hosting;

/// <summary>Persists charges before more work can start and preserves concurrent stop requests.</summary>
internal sealed class WorkExecution : IRunObserver
{
    internal WorkExecution(IWorkRepository repository, WorkItem item, Action<WorkItem>? progress)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(item);
        _repository = repository;
        _item = item;
        _owner = this;
        _elapsed = item.Elapsed;
        _progress = progress;
    }

    internal WorkExecution(WorkExecution parent, int number, int allowance)
    {
        ArgumentNullException.ThrowIfNull(parent);
        _owner = parent;
        _repository = parent._repository;
        _item = parent.Item;
        _elapsed = _item.Elapsed;
        Number = number;
        ToolAllowance = allowance;
        Library = parent.Library;
        Schemas = parent.Schemas;
    }

    internal void Buffer(WorkDraft result)
    {
        lock (_owner)
        {
            var buffered = Item.Buffered.Add(result);
            if (Item.Research?.Team == true)
            {
                buffered = [.. buffered.OrderBy(draft => draft.Evidence.Step)];
            }
            _owner.Save(Item with { Buffered = buffered });
        }
    }

    internal WorkItem Save(WorkItem next, bool boundary = false) => _owner.Commit(next, boundary, null);

    private WorkItem Commit(WorkItem next, bool boundary, int? settlement)
    {
        _item = _repository.Change(Item.Name, saved =>
            WorkTransitions.Commit(saved, next, boundary, settlement, _elapsed + _watch.Elapsed));
        _progress?.Invoke(Item);
        if (Item.State == WorkState.Cancelled)
        {
            throw new OperationCanceledException("The task was cancelled.");
        }
        return Item;
    }

    internal void BeginRequest(bool planning = false, bool reviewing = false)
    {
        lock (_owner)
        {
            Reserve(planning, reviewing);
        }
    }

    private void Reserve(bool planning, bool reviewing)
    {
        if (Item.State == WorkState.Cancelled)
        {
            throw new OperationCanceledException("The task was cancelled.");
        }
        if (Item.MissingUsage || Item.Budget.Requests <= 0 || Item.Budget.Tokens <= 0)
        {
            throw new InvalidOperationException("The saved request or token budget is exhausted.");
        }
        int step = Number ?? Item.Results.Length + 1;
        var role = TeamSupervisor.Role(Item, step, planning, reviewing);
        if (role.HasValue)
        {
            TeamBudget.Require(TeamBudget.Remaining(Item, step, role));
        }
        var request = new WorkRequest
        {
            Number = Item.Requests + 1,
            Step = step,
            Role = role,
            Reviewing = reviewing,
            Planning = planning || reviewing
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
        bool missing = !new TokenUsage(input, output, tokens).CanCharge;
        if (missing)
        {
            // Persist an unchargeable response before stopping, including on cancellation.
            tokens = null;
            input = input is >= 0 ? input : null;
            output = output is >= 0 ? output : null;
        }
        var slot = Item.Timeline[_position];
        var remaining = TeamBudget.Remaining(Item, slot.Step, slot.Role);
        var request = slot with
        {
            Duration = Stopwatch.GetElapsedTime(_started),
            Input = input,
            Output = output,
            Total = tokens,
            EstimatedUsd = Item.AgentRoutes.Any(route => route.Role == Item.Timeline[_position].Role)
                ? null : Item.Limits.Estimate(input, output, tokens),
            ToolNames = slot.Role.HasValue ? [.. Enumerable.Repeat(ToolNames.WEB, searches)] : [],
            Tools = searches,
            ToolErrors = errors
        };
        WorkTelemetry.Record(request);
        _owner.Commit(Update(request) with
        {
            MissingUsage = Item.MissingUsage
                || missing,
            Tokens = missing ? Item.Tokens : checked(Item.Tokens + tokens!.Value),
            Tools = checked(Item.Tools + searches)
        }, false, _position);
        if (!missing && slot.Role.HasValue && (tokens > remaining.Tokens || searches > remaining.Tools))
        {
            throw new AgentBudgetException();
        }
        if (missing && !failed)
        {
            throw new InvalidDataException("The provider omitted valid usage required for task budgeting.");
        }
    }

    private WorkItem Update(WorkRequest request) =>
        Item with { Timeline = Item.Timeline.SetItem(_position, request) };

    /// <inheritdoc/>
    public void ModelStarted(int turn) => BeginRequest();

    /// <inheritdoc/>
    public void ModelFailed(FailedUsage usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        lock (_owner)
        {
            RecordUsage(usage.Total, usage.Input, usage.Output, usage.Searches, usage.SearchErrors, failed: true);
        }
    }

    /// <inheritdoc/>
    public void ModelFinished(ModelTurn response)
    {
        ArgumentNullException.ThrowIfNull(response);
        Record(response.Tokens, response.InputTokens, response.OutputTokens, response.SearchStatuses.Length,
            response.SearchStatuses.Count(ToolCallStatus.IsFailure));
    }

    /// <inheritdoc/>
    public void ToolStarted(FunctionCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        lock (_owner)
        {
            StartTool(call.Name);
        }
    }

    private void StartTool(string name)
    {
        if (Item.Budget.Tools <= 0)
        {
            throw new InvalidOperationException("The saved tool budget is exhausted.");
        }
        var last = Item.Timeline[_position];
        if (last.Role.HasValue && TeamBudget.Remaining(Item, last.Step, last.Role).Tools == 0)
        {
            throw new AgentBudgetException();
        }
        string identifier = SpecialistTools.Contains(name) ? name : UNAVAILABLE;
        var names = last.Role.HasValue ? last.ToolNames.Add(identifier) : last.ToolNames;
        Save(Update(last with { Tools = last.Tools + 1, ToolNames = names }) with { Tools = Item.Tools + 1 });
    }

    /// <inheritdoc/>
    public void ToolFinished(ToolExecution result)
    {
        ArgumentNullException.ThrowIfNull(result);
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
            _reads.Add(result);
        }
        if (result.Error is not null)
        {
            WorkTelemetry.ToolError();
            var last = Item.Timeline[_position];
            Save(Update(last with { ToolErrors = last.ToolErrors + 1 }));
        }
    }

    internal ImmutableArray<ToolExecution> Reads
    {
        get
        {
            lock (_owner)
            {
                return [.. _reads];
            }
        }
    }

    internal ImmutableArray<WorkSchema> Schemas { get; set; } = [];
    internal IExternalTools? External { get; set; }
    internal SimpleAgent.Models.Documents.KnowledgeBase? Library { get; set; }
    internal WorkItem Item => _owner._item;
    internal ImmutableHashSet<string> SpecialistTools { get; set; } = [];
    internal int? Number { get; }
    internal int? ToolAllowance { get; }
    private const string UNAVAILABLE = "unavailable";
    private readonly List<ToolExecution> _reads = [];
    private WorkItem _item;
    private readonly WorkExecution _owner;
    private int _position;
    private long _started;
    private readonly IWorkRepository _repository;
    private readonly TimeSpan _elapsed;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly Action<WorkItem>? _progress;
}
