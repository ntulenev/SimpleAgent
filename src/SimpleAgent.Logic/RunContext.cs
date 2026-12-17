using SimpleAgent.Abstractions;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Logic;

/// <summary>Owns the permissions, evidence, browser and request budget of one task.</summary>
internal sealed class RunContext : IAsyncDisposable
{
    internal RunContext(AgentTask task, IModelClient client, IRunObserver observer, ILocalTools tools,
        IRunToolDispatcher dispatcher, int maxTurns, long? maxTokens = null,
        int? maxExternalTools = null, AgentPolicies? policies = null, IRunJournal? journal = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _journal = journal;
        _task = task;
        _client = client;
        _observer = observer;
        _maxTurns = maxTurns;
        _maxExternalTools = maxExternalTools;
        _policies = policies ?? new AgentPolicies();
        _remainingCalls = _policies.MaxToolCalls;
        _budget = new TokenBudget(maxTokens);
        _dispatcher = dispatcher;
        _allowance = new AttachmentAllowance(task.OffersBuiltInTool(ToolNames.OPEN_DOCUMENT));
        _webSession = _allowance.WebDocumentsEnabled ? tools.StartWebSession() : null;
    }

    internal void ActivateSkill(string instructions) => _task = _task.WithSkill(instructions);

    internal bool HasSkill => _task.SkillInstructions is not null;

    internal int TurnLimit => _maxTurns;

    internal string Question => _task.Question;

    private async Task<ModelTurn> ObserveAsync(Func<Task<ModelTurn>> send)
    {
        try
        {
            return await send();
        }
        catch (Exception error) when (error.Data[typeof(FailedUsage)] is FailedUsage usage)
        {
            Usage.Include(usage.Total);
            AgentTelemetry.RecordUsage(usage.Total);
            _observer.ModelFailed(usage);
            throw;
        }
    }

    internal async Task<ModelTurn> ReviewAsync(IReviewAgent reviewer, RunResult draft, CancellationToken token,
        string? originalAnswer = null)
    {
        token.ThrowIfCancellationRequested();
        _budget.RequireCapacity();
        int turn = draft.Turns + _priorReviews + 1;
        _observer.ModelStarted(turn);
        var review = await ObserveAsync(() => AgentTelemetry.MeasureAsync("agent.review", () =>
            AgentTelemetry.MeasureAsync(AgentTelemetry.MODEL, () => reviewer.ReviewAsync(_task, draft, token), turn)));
        Usage.Include(review.Tokens);
        if (originalAnswer is not null && draft.Answer != originalAnswer
            && review.Review is { Verdict: ReviewVerdict.Approve, Evidence.IsEmpty: true })
        {
            // A changed worker draft needs the same quoted support as a direct correction.
            var invalid = new ReviewDecision(ReviewVerdict.Invalid, null, "Revised answer lacks a quote.", [])
            {
                Rejection = ReviewRejection.MissingEvidence
            };
            review = ModelTurn.FromReview(review.Id, originalAnswer, invalid, review.Tokens,
                review.InputTokens, review.OutputTokens);
        }
        AgentTelemetry.RecordUsage(review.Tokens);
        _observer.ModelFinished(review);
        _budget.Record(new TokenUsage(review.InputTokens, review.OutputTokens, review.Tokens));
        System.Diagnostics.Activity.Current?.SetTag("agent.review.verdict", review.Review?.Verdict.ToString());
        System.Diagnostics.Activity.Current?.SetTag("agent.review.rejection", review.Review?.Rejection?.ToString());
        return review;
    }

    internal bool CanReview => _budget.HasCapacity;

    internal bool TryRepairAfterReview(RunResult draft)
    {
        // The worker limit already excludes one reserved review. Charge the first review before resuming.
        if (_repairing || !CanReview || _remainingCalls == 0 || _maxTurns - draft.Turns - 1 < MIN_REPAIR_TURNS)
        {
            return false;
        }
        _priorReviews++;
        RepairEvidence();
        return true;
    }

    internal bool Repairing => _repairing;

    internal RunUsage Usage { get; } = new();

    internal void RepairEvidence(string? check = null)
    {
        _repairing = true;
        History.RequestEvidence(check);
        AgentTelemetry.RecordRecovery();
    }

    internal RunHistory History { get; } = new();

    internal bool RequiresApproval(string name) =>
        _policies.Permission(_task, name) == ToolPermission.RequireApproval;

    internal bool? RecordedDecision(FunctionCall call) =>
        _journal?.Result(call) is not null ? !_journal.WasDenied(call) : null;

    internal ToolExecution Reject(FunctionCall call)
    {
        var result = ToolExecution.Failed(call, "The user did not approve this operation.");
        _journal?.Record(result, denied: true);
        _observer.ToolStarted(call);
        _observer.ToolFinished(result);
        return result;
    }

    internal async Task<(AgentTask Turn, ModelTurn Response)> RequestAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Remaining <= 0)
        {
            throw new TurnLimitExceededException(_maxTurns);
        }

        _budget.RequireCapacity();
        _observer.ModelStarted(CompletedTurns + 1);
        var available = _task.WithUserClarification(_dispatcher.CanClarify && Remaining > 1);
        var turn = _allowance.PrepareTurn(available).WithTurnBudget(Remaining, CompletedTurns, History.PendingChecks);
        turn = turn.RestrictTools(name => _policies.Permission(available,
            name) != ToolPermission.Deny, _remainingCalls);
        if (_repairing)
        {
            turn = turn.RestrictTools(name => !available.ExternalTools.ContainsKey(name)
                && name is not (ToolNames.WRITE_REPORT or ToolNames.ASK_USER), _remainingCalls);
        }
        if (_maxExternalTools is { } limit && !turn.IsFinalTurn && turn.ExternalTools.Count > limit)
        {
            turn = ExternalToolSelection.Select(turn, limit, History.Last);
        }
        var response = _journal?.Restore(History.Count);
        if (response is null)
        {
            response = await ObserveAsync(() => AgentTelemetry.MeasureAsync(AgentTelemetry.MODEL,
                () => _client.SendAsync(turn, History.Last, token), turn: CompletedTurns + 1));
            Usage.Include(response.Tokens);
            _journal?.Record(response);
            AgentTelemetry.RecordUsage(response.Tokens);
        }
        _allowance.PrepareTextReads(response.Calls.Count(call => call.Name == ToolNames.READ_FILE));
        _observer.ModelFinished(response);
        if (_remainingCalls is { } remaining)
        {
            if (response.SearchStatuses.Length > remaining)
            {
                throw new InvalidDataException("The provider exceeded the hosted tool allowance.");
            }
            _remainingCalls = remaining - response.SearchStatuses.Length;
        }
        _budget.Record(new TokenUsage(response.InputTokens, response.OutputTokens, response.Tokens));
        if (!response.Calls.IsEmpty)
        {
            _budget.RequireCapacity();
        }
        if (turn.IsFinalTurn && !response.Calls.IsEmpty)
        {
            throw new TurnLimitExceededException(_maxTurns);
        }

        return (turn, response);
    }

    internal async Task<ToolExecution> ExecuteAsync(AgentTask turn, FunctionCall call, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_remainingCalls == 0)
        {
            return ToolExecution.Failed(call, "The task tool call limit is exhausted.");
        }
        if (_remainingCalls is not null)
        {
            _remainingCalls--;
        }
        if (_journal?.Result(call) is { } recorded)
        {
            return recorded;
        }
        if (turn.Tools.Contains(call.Name) && (turn.ExternalTools.ContainsKey(call.Name)
            || call.Name == ToolNames.WRITE_REPORT))
        {
            _journal?.BeginEffect(call);
        }
        var execution = await AgentTelemetry.MeasureAsync(AgentTelemetry.TOOL,
            () => _dispatcher.ExecuteAsync(turn, call, _allowance, _webSession, token),
            tool: turn.OffersBuiltInTool(call.Name) ? call.Name : "external-or-unavailable");
        if (execution.FileNumber is { } number)
        {
            if (_task.Files.Length > 1 && number > 0 && number <= _task.Files.Length)
            {
                _task = _task.SelectFile(number);
            }
            else
            {
                execution = ToolExecution.Failed(call, "Choose an attachment number offered for this message.");
            }
        }

        var admitted = _allowance.Admit(execution);
        _journal?.Record(admitted, denied: false);
        return admitted;
    }

    internal void Start(FunctionCall call) => _observer.ToolStarted(call);

    internal void Finish(ToolExecution result)
    {
        AgentTelemetry.RecordTool(result.Error is not null);
        _observer.ToolFinished(result);
        if (result.Checkpoint is { } check)
        {
            History.Observe(check, _task.ReportPrefix is null ? null : result.DocumentName);
            _observer.CheckpointObserved(check, Remaining - 1);
        }
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => _webSession?.DisposeAsync() ?? ValueTask.CompletedTask;

    private int CompletedTurns => History.Count + _priorReviews;

    private int Remaining => _maxTurns - CompletedTurns;

    private const int MIN_REPAIR_TURNS = 2;

    private readonly IModelClient _client;
    private readonly TokenBudget _budget;
    private readonly IRunObserver _observer;
    private readonly IRunToolDispatcher _dispatcher;
    private readonly AttachmentAllowance _allowance;
    private readonly IInteractiveWebSession? _webSession;
    private readonly AgentPolicies _policies;
    private readonly IRunJournal? _journal;
    private int _priorReviews;
    private bool _repairing;
    private int? _remainingCalls;
    private readonly int _maxTurns;
    private readonly int? _maxExternalTools;
    private AgentTask _task;
}
