using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using SimpleAgent.Logic;
using SimpleAgent.Mcp;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.OpenAI;

namespace SimpleAgent.Hosting;

/// <summary>Runs a saved research plan with a fresh harness session for each pending step.</summary>
internal sealed class WorkEngine : IWorkEngine
{
    /// <summary>Connects an isolated task executor to the configured model and read-only tools.</summary>
    /// <param name="store">Local task storage.</param>
    /// <param name="limits">New task limits.</param>
    /// <param name="model">Provider settings.</param>
    /// <param name="run">Research turn limits and host restrictions.</param>
    /// <param name="provider">Shared model connection.</param>
    /// <param name="steps">Isolated worker for sequential and parallel plan steps.</param>
    /// <param name="memory">Storage settings for each task's own memory store.</param>
    /// <param name="connections">Validated external tool allowlist for background tasks.</param>
    public WorkEngine(IWorkStore store, IOptions<WorkOptions> limits, IOptions<OpenAiOptions> model,
        IOptions<RunOptions> run, IChatClient provider, IWorkStepRunner steps,
        IOptions<MemoryOptions> memory, IOptions<WorkConnections> connections)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(steps);
        _memory = memory;
        _connections = connections.Value;
        _store = store;
        _model = model;
        _limits = limits.Value;
        _run = run.Value;
        _provider = provider;
        _steps = steps;
    }

    /// <inheritdoc/>
    public Task<WorkItem> StartAsync(string name, string goal, string[] files, bool web, bool planOnly,
        Action<WorkItem>? progress, CancellationToken token) =>
        CreateAsync(name, goal, new WorkSetup { Files = files, Web = web, PlanOnly = planOnly }, progress, token);

    /// <inheritdoc/>
    public Task<WorkItem> StartValidatedAsync(string name, string goal, string[] files, bool web, bool planOnly,
        Action<WorkItem>? progress, CancellationToken token) =>
        CreateAsync(name, goal, new WorkSetup { Files = files, Web = web, PlanOnly = planOnly, Validate = true },
            progress, token);

    /// <inheritdoc/>
    public async Task<WorkItem> CreateAsync(string name, string goal, WorkSetup setup, Action<WorkItem>? progress,
        CancellationToken token)
    {
        WorkItem.ValidateName(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(setup.Files);
        ArgumentNullException.ThrowIfNull(setup.Knowledge);
        var route = WorkRoute.Choose(goal, setup, _limits, _run);
        var files = setup.Files.Concat(setup.Knowledge).ToArray();
        if (goal.Length > WorkItem.MAX_GOAL_LENGTH || files.Length > MAX_FILES
            || files.DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).Count() != files.Length)
        {
            throw new ArgumentException(
                $"Use up to {MAX_FILES} distinct filenames and a goal of up to 4000 characters.");
        }
        RequireFileAccess(files.Length, _run.AgentPolicies);
        using var lease = _store.Acquire(name);
        var identity = await ResolveOwnerAsync(token);
        var inputs = ImmutableArray.CreateBuilder<WorkFile>();
        foreach (var path in files)
        {
            inputs.Add(await WorkFile.CaptureAsync(path, token));
        }
        string? skill = null;
        if (setup.Skill is { } directory)
        {
            RequireFileAccess(1, _run.AgentPolicies);
            skill = await SelectedSkill.ResolveAsync(directory, setup.Preview ?? SelectedSkill.Preview(directory),
                _provider, token);
        }
        IReadOnlyList<string> notes = [];
        if (setup.Profile is { } profile)
        {
            var memory = new MemoryStore(_memory);
            memory.SelectProfile(profile);
            notes = memory.Recall(goal);
        }
        var item = _store.Create(new WorkItem
        {
            Name = name,
            Goal = goal,
            Model = identity.Model,
            Provider = identity.Provider,
            AccountId = identity.AccountId,
            Limits = _limits,
            Policy = WorkExecutionPolicy.Capture(_run),
            Route = route,
            Parallel = setup.Parallel && !setup.Mcp || route?.Strategy == WorkStrategy.CheckedParallel,
            Validate = setup.Validate
                || route?.Strategy is WorkStrategy.CheckedSequential or WorkStrategy.CheckedParallel,
            UseWorkflow = _run.UseWorkflow,
            ReviewPlan = setup.PlanOnly,
            Files = inputs.ToImmutable(),
            Web = setup.Web,
            KnowledgeCount = setup.Knowledge.Length,
            Skill = skill,
            Notes = [.. notes],
            ConnectorId = setup.Mcp ? ConnectorId() : null,
            State = WorkState.Planning,
            Updated = DateTimeOffset.UtcNow
        });
        return await ExecuteAsync(item, setup.PlanOnly, progress, token);
    }

    /// <inheritdoc/>
    public Task<WorkItem> ContinueAsync(string name, bool retry, Action<WorkItem>? progress,
        CancellationToken token) => RestartAsync(name, retry, false, progress, token);

    /// <inheritdoc/>
    public Task<WorkItem> ReplanAsync(string name, Action<WorkItem>? progress, CancellationToken token) =>
        RestartAsync(name, false, true, progress, token);

    private async Task<WorkItem> RestartAsync(string name, bool retry, bool replan, Action<WorkItem>? progress,
        CancellationToken token)
    {
        using var lease = _store.Acquire(name);
        var snapshot = _store.Get(name);
        var target = Identity;
        if (snapshot.Model != target.Model || snapshot.Provider != target.Provider)
        {
            throw new InvalidOperationException("Restore the original task provider and model.");
        }
        if (snapshot.Provider == ProviderIdentity.CODEX && snapshot.AccountId is null)
        {
            throw new InvalidOperationException(
                "Review this legacy task and use chatgpt task bind-account NAME --confirm.");
        }
        var identity = await ResolveOwnerAsync(token);
        var item = _store.Change(name, saved =>
        {
            if (saved.State == WorkState.WaitingForInput)
            {
                throw new InvalidOperationException("Answer the pending question before continuing.");
            }
            if (saved.State is WorkState.Completed or WorkState.Cancelled
                || !replan && retry != (saved.State == WorkState.Failed))
            {
                throw new InvalidOperationException("Use retry for a failed task or resume for an unfinished task.");
            }
            if (saved.AccountId != identity.AccountId)
            {
                throw new InvalidOperationException("Restore the original task account.");
            }
            var policy = WorkExecutionPolicy.Capture(_run, saved.Policy);
            if (_run.UseWorkflow && saved.Route is not null)
            {
                throw new InvalidOperationException("Adaptive plans cannot run on a host requiring workflow mode.");
            }
            saved = saved with
            {
                Limits = saved.Limits.Restrict(_limits),
                Policy = policy,
                UseWorkflow = saved.UseWorkflow || _run.UseWorkflow
            };
            if (saved.Validate && !WorkValidation.HasBudget(saved))
            {
                throw new InvalidOperationException("The saved task has no remaining budget.");
            }
            RequireFileAccess(saved.Files.Length, policy.Permissions);
            if (saved.ConnectorId is not null && policy.Permissions.ExternalMcp == ToolPermission.Deny)
            {
                throw new InvalidOperationException("External tools are disabled for this task.");
            }
            var state = replan || saved.ReviewPlan || saved.Steps.IsEmpty
                ? WorkState.Planning : WorkState.Running;
            return saved with
            {
                State = state,
                ReviewPlan = replan || saved.ReviewPlan,
                Error = null,
                Failure = null,
                Route = replan && saved.Route?.Strategy == WorkStrategy.Single ? null : saved.Route
            };
        });
        return await ExecuteAsync(item, item.ReviewPlan, progress, token);
    }

    private McpOptions Connections()
    {
        if (_run.AgentPolicies.ExternalMcp == ToolPermission.Deny)
        {
            throw new InvalidOperationException("External tools are disabled by the host.");
        }
        return _connections.Settings
            ?? throw new InvalidOperationException("Set SimpleAgent__Tasks__McpConfig to a trusted allowlist.");
    }

    private string ConnectorId() => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(Connections())));

    private static void RequireFileAccess(int count, AgentPolicies permissions)
    {
        if (count > 0 && permissions.FileRead != ToolPermission.Allow)
        {
            throw new InvalidOperationException("Autonomous document tasks require permitted file reads.");
        }
    }

    private async Task<WorkItem> ExecuteAsync(WorkItem item, bool planOnly, Action<WorkItem>? progress,
        CancellationToken token)
    {
        var work = new WorkExecution(_store, item, progress);
        string phase = WorkFailure.INPUT;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            var remaining = TimeSpan.FromMinutes(item.Limits.MaxMinutes) - item.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                throw new TimeoutException("The task time budget is exhausted.");
            }
            deadline.CancelAfter(remaining);
            work.Save(work.Item);
            var files = new List<Attachment>();
            foreach (var file in item.Files)
            {
                using var guard = File.OpenRead(file.Path);
                if (await WorkFile.CaptureAsync(file.Path, deadline.Token) != file)
                {
                    throw new InvalidDataException("An input changed. Restore the original document.");
                }
                files.Add(await AgentHost.LoadAttachmentAsync(file.Path, deadline.Token));
            }
            deadline.Token.ThrowIfCancellationRequested();
            if (item.ConnectorId is not null && item.ConnectorId != ConnectorId())
            {
                throw new InvalidOperationException("Restore the task MCP configuration.");
            }
            await using var connections = item.ConnectorId is null ? null
                : await McpToolSession.OpenAsync(Options.Create(Connections()), deadline.Token);
            work.External = connections;
            if (item.KnowledgeCount > 0)
            {
                work.Library = new KnowledgeBase(files.TakeLast(item.KnowledgeCount));
            }
            if (item.Policy!.Permissions.FileRead == ToolPermission.Allow)
            {
                work.Schemas = WorkSchema.Discover(item, files);
            }
            phase = WorkFailure.PLANNING;
            if (item.State == WorkState.Planning && item.Route?.Strategy == WorkStrategy.Single)
            {
                work.Save(work.Item with
                {
                    Steps = [WorkRoute.DIRECT_STEP],
                    ReviewPlan = false,
                    State = planOnly ? WorkState.Paused : WorkState.Running
                }, boundary: true);
            }
            else if (item.State == WorkState.Planning)
            {
                using var planner = new PlanningChatClient(_provider, _model);
                var steps = await WorkTelemetry.MeasureAsync(item.Steps.IsEmpty ? "plan" : "replan",
                    () => WorkPlanner.PlanAsync(planner, work, deadline.Token));
                work.Save(work.Item with
                {
                    Steps = steps,
                    ReviewPlan = false,
                    FixedOperands = false,
                    State = planOnly ? WorkState.Paused : WorkState.Running,
                    Replans = item.Replans + (item.Steps.IsEmpty ? 0 : 1),
                    PendingDraft = null,
                    Buffered = []
                }, boundary: true);
            }
            phase = WorkFailure.STEP;
            while (work.Item.Active)
            {
                deadline.Token.ThrowIfCancellationRequested();
                var local = WorkFinalizer.Render(work.Item);
                if (work.Item.Validate && !WorkValidation.HasBudget(work.Item)
                    && (local is null || work.Item.MissingUsage || work.Item.Budget.Tokens < 0)
                    && !work.Item.Buffered.Any(draft => draft.Evidence.Step == work.Item.Results.Length + 1))
                {
                    work.Save(work.Item with { State = WorkState.NeedsReview, Error = "Budget exhausted" });
                    break;
                }
                try
                {
                    await WorkGraph.GatherAsync(work, (child, ct) => _steps.RunAsync(child, files, ct), deadline.Token);
                }
                catch (InvalidDataException error) when (!deadline.IsCancellationRequested
                    && error.Data[typeof(WorkFailure)] is int step
                    && WorkFallback.Sequential(work.Item, step) is { } ordered)
                {
                    work.Save(ordered, boundary: true);
                    continue;
                }
                var buffered = work.Item.Buffered.FirstOrDefault(entry =>
                    entry.Evidence.Step == work.Item.Results.Length + 1);
                var current = work.Item;
                if (buffered is null && WorkFormula.Parse(current, current.Steps,
                    current.Results.Length) is { } formula)
                {
                    formula = formula.Bind(current);
                    if (!formula.MatchesMeasures(current))
                    {
                        return work.Save(current with
                        {
                            State = WorkState.NeedsReview,
                            Error = "Check the selected fact against the subject and measure named in the goal."
                        });
                    }
                    if (WorkRecord.MissingOperand(current, formula))
                    {
                        // Only the final synthesis remains. Keep both reads and do not invent a numeric fact.
                        work.Save(current with { Steps = current.Steps.RemoveAt(current.Results.Length) },
                            boundary: true);
                        continue;
                    }
                    if (current.Budget.Tools > 0)
                    {
                        work.Save(current with { Tools = current.Tools + 1 });
                        buffered = formula.Evaluate(current);
                    }
                    if (buffered is null)
                    {
                        work.Save(work.Item with
                        {
                            State = WorkState.NeedsReview,
                            Error = "Check calculation inputs, decimal range and tool budget."
                        });
                        break;
                    }
                }
                buffered ??= local;
                (string Answer, WorkEvidence Evidence) result;
                try
                {
                    result = buffered is null
                        ? await WorkTelemetry.MeasureAsync("step", () => _steps.RunAsync(work, files, deadline.Token))
                        : (buffered.Answer, buffered.Evidence);
                }
                catch (InvalidDataException error) when (!deadline.IsCancellationRequested
                    && error.Data[typeof(EvidenceRejection)] is EvidenceRejection
                    && WorkFallback.Checked(work.Item, work.Reads) is { } fallback)
                {
                    work.Save(fallback, boundary: true);
                    continue;
                }
                if (!result.Evidence.Questions.IsEmpty && !CanRetryLookup(work.Item, result.Evidence))
                {
                    work.Save(work.Item with
                    {
                        State = WorkState.WaitingForInput,
                        Buffered = [],
                        PendingDraft = new WorkDraft(result.Answer, result.Evidence, "Answer required"),
                        Error = null
                    });
                    break;
                }
                if (!result.Evidence.Facts.IsEmpty && WorkOperand.Select(work.Item, result.Evidence) is { } operand)
                {
                    result.Evidence = result.Evidence with { Operand = operand };
                }
                if (work.Item.Validate && !await AcceptAsync(work, result.Answer, result.Evidence, deadline.Token))
                {
                    continue;
                }
                var results = work.Item.Results.Add(result.Answer);
                var state = results.Length == work.Item.Steps.Length ? WorkState.Completed : WorkState.Running;
                work.Save(work.Item with
                {
                    Results = results,
                    Evidence = work.Item.Evidence.Add(result.Evidence),
                    State = state,
                    PendingDraft = null,
                    Error = null,
                    Buffered = work.Item.Buffered.RemoveAll(entry => entry.Evidence.Step == results.Length)
                }, boundary: true);
            }
            return work.Item;
        }
        catch (OperationCanceledException) when (work.Item.State == WorkState.Cancelled)
        {
            return work.Item;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return work.Save(work.Item with { State = WorkState.Paused });
        }
        catch (Exception ex) when (work.Item.Validate && (deadline.IsCancellationRequested
            || !WorkValidation.HasBudget(work.Item)) && work.Item.State != WorkState.Cancelled)
        {
            return work.Save(work.Item with
            {
                State = WorkState.NeedsReview,
                Error = "Budget exhausted",
                Failure = WorkFailure.Describe(ex, work.Item, phase, item.Requests)
            });
        }
        catch (Exception ex)
        {
            string error = deadline.IsCancellationRequested ? "Time limit reached" : ex.GetType().Name;
            var failure = WorkFailure.Describe(ex, work.Item,
                work.Item.State == WorkState.Planning && phase == WorkFailure.STEP ? WorkFailure.PLANNING : phase,
                item.Requests);
            work.Save(work.Item with { State = WorkState.Failed, Error = error, Failure = failure });
            throw;
        }
    }

    private static bool CanRetryLookup(WorkItem item, WorkEvidence evidence) =>
        item is { Validate: true, ConnectorId: null, Web: false, PendingDraft: null, State: WorkState.Running }
        && evidence.NeedsLookup && evidence.Conflicts.IsEmpty && evidence.Step < item.Steps.Length
        && WorkDocuments.Binding(item, item.Steps[evidence.Step - 1]) is not null
        && item.Budget.Tools > 0 && WorkValidation.HasBudget(item);

    private async Task<bool> AcceptAsync(WorkExecution work, string answer, WorkEvidence evidence,
        CancellationToken token)
    {
        var item = work.Item;
        var draft = new WorkDraft(answer, evidence, string.Empty);
        var decision = await WorkValidation.RouteAsync(item, draft, token);
        if (decision == WorkValidation.ACCEPT)
        {
            return true;
        }
        string reason = WorkValidation.Check(item, draft);
        draft = draft with { Reason = reason, Issue = WorkReadRepair.Describe(item, evidence, reason) };
        bool repair = decision == WorkValidation.REPAIR;
        bool replan = decision == WorkValidation.REPLAN;
        if (repair && WorkFallback.Sequential(item, evidence.Step) is { } ordered)
        {
            item = ordered;
        }
        work.Save(item with
        {
            PendingDraft = draft,
            Error = draft.Reason,
            Rejections = item.Rejections + 1,
            Buffered = replan ? [] : item.Buffered.RemoveAll(entry => entry.Evidence.Step == evidence.Step),
            Repairs = item.Repairs + (repair ? 1 : 0),
            State = repair ? WorkState.Running : replan ? WorkState.Planning : WorkState.NeedsReview
        }, boundary: true);
        if (replan && work.Item.Active)
        {
            using var planner = new PlanningChatClient(_provider, _model);
            var revised = await WorkTelemetry.MeasureAsync("replan",
                () => WorkPlanner.PlanAsync(planner, work, token));
            work.Save(work.Item with
            {
                Steps = revised,
                State = WorkState.NeedsReview,
                Replans = item.Replans + 1
            });
        }
        return false;
    }

    private ProviderIdentity Identity => ProviderIdentity.From(_provider, _model.Value);
    private async ValueTask<ProviderIdentity> ResolveOwnerAsync(CancellationToken token) =>
        _provider.GetService<CodexProvider>() is { } codex ? await codex.ResolveIdentityAsync(token) : Identity;

    async ValueTask<ProviderIdentity?> IWorkEngine.ScheduleTargetAsync(DateTimeOffset now, CancellationToken token)
    {
        var target = Identity;
        if (_provider.GetService<CodexProvider>() is not { } codex)
        {
            return target;
        }
        return _store.HasDue(now, target) ? await codex.CheckWorkerAccountAsync(token) : null;
    }

    async Task<WorkItem> IWorkEngine.BindAccountAsync(string name, CancellationToken token)
    {
        using var lease = _store.Acquire(name);
        var saved = _store.Get(name);
        if (saved.Provider != ProviderIdentity.CODEX || saved.AccountId is not null
            || Identity.Provider != saved.Provider || Identity.Model != saved.Model)
        {
            throw new InvalidOperationException("Select an unbound Codex task and its original model.");
        }
        var owner = await ResolveOwnerAsync(token);
        return _store.Change(name, item => item with { AccountId = owner.AccountId });
    }

    private const int MAX_FILES = 8;
    private readonly IOptions<MemoryOptions> _memory;
    private readonly WorkConnections _connections;
    private readonly IWorkStore _store;
    private readonly WorkOptions _limits;
    private readonly IOptions<OpenAiOptions> _model;
    private readonly RunOptions _run;
    private readonly IChatClient _provider;
    private readonly IWorkStepRunner _steps;
}
