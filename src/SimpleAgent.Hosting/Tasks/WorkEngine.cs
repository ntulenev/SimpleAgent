using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SimpleAgent.Logic;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Teams;
using SimpleAgent.OpenAI;

namespace SimpleAgent.Hosting;

/// <summary>Runs a saved research plan with a fresh harness session for each pending step.</summary>
internal sealed class WorkEngine : IWorkEngine
{
    /// <summary>Connects an isolated task executor to the configured model and read-only tools.</summary>
    /// <param name="repository">Committed snapshots.</param>
    /// <param name="lease">Exclusive execution rights.</param>
    /// <param name="dispatcher">Compatible schedule lookup.</param>
    /// <param name="limits">New task limits.</param>
    /// <param name="model">Provider settings.</param>
    /// <param name="run">Research turn limits and host restrictions.</param>
    /// <param name="provider">Shared model connection.</param>
    /// <param name="pipeline">Runs and validates the pending plan.</param>
    /// <param name="resources">Verified input documents, memory and connector access.</param>
    /// <param name="skills">Reads and validates selected skill previews.</param>
    /// <param name="logger">Reports failed notifications without including task data.</param>
    /// <param name="router">Trusted specialist providers.</param>
    /// <param name="planning">Creates an isolated client for each planning request.</param>
    public WorkEngine(IWorkRepository repository, IWorkLease lease, IWorkDispatcher dispatcher,
        IOptions<WorkOptions> limits, IOptions<OpenAiOptions> model, IPlanningClientFactory planning,
        IOptions<RunOptions> run, IChatClient provider, IWorkPipeline pipeline, ITeamRouter router,
        IWorkResources resources, SimpleAgent.Skills.ISkillLoader skills, ILogger<WorkEngine> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(planning);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(router);
        _router = router;
        _planning = planning;
        _skills = skills;
        _logger = logger;
        _resources = resources;
        _lease = lease;
        _dispatcher = dispatcher;
        _repository = repository;
        _model = model;
        _limits = limits.Value;
        _run = run.Value;
        _provider = provider;
        _pipeline = pipeline;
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
        var routes = setup.Research?.Team == true ? _router.Routes : [];
        if (!routes.IsEmpty && setup.Research?.MaxUsd is not null)
        {
            throw new ArgumentException("Use one priced model for a research cost ceiling.");
        }
        var limits = setup.Research?.Apply(_limits) ?? _limits;
        if (setup.Research is not null)
        {
            setup = setup with { Adaptive = false, Validate = true, PlanOnly = true };
        }
        var route = WorkRoute.Choose(goal, setup, _limits, _run);
        var files = setup.Inputs.Concat(setup.References).ToArray();
        WorkItem.ValidateResources(goal, files);
        WorkTransitions.RequireFileAccess(files.Length, _run.AgentPolicies);
        using var lease = _lease.Acquire(name);
        var identity = await ResolveOwnerAsync(token);
        if (setup.Research?.Project is not null && (setup.ProjectOwner is not { } expected
            || expected.Provider != identity.Provider || expected.AccountId != identity.AccountId))
        {
            throw new InvalidOperationException("Reopen the workspace with the current task account.");
        }
        var inputs = await _resources.CaptureAsync(files, token);
        if (!setup.IndexedSources.IsEmpty && !inputs.Skip(setup.Inputs.Count).SequenceEqual(setup.IndexedSources))
        {
            throw new InvalidDataException("Indexed sources changed. Review the selection again.");
        }
        string? skill = null;
        if (setup.Skill is { } directory)
        {
            WorkTransitions.RequireFileAccess(1, _run.AgentPolicies);
            skill = await _skills.ResolveAsync(directory, setup.Preview ?? _skills.Preview(directory),
                _provider, token);
        }
        IReadOnlyList<string> notes = setup.Profile is { } profile ? _resources.Recall(profile, goal) : [];
        var item = _repository.Create(new WorkItem
        {
            Name = name,
            Goal = goal,
            Model = identity.Model,
            Provider = identity.Provider,
            AccountId = identity.AccountId,
            Limits = limits,
            Research = setup.Research,
            AgentRoutes = routes,
            Policy = WorkExecutionPolicy.Capture(_run),
            Route = route,
            Parallel = setup.Parallel && !setup.Mcp || route?.Strategy == WorkStrategy.CheckedParallel,
            Validate = setup.Validate
                || route?.Strategy is WorkStrategy.CheckedSequential or WorkStrategy.CheckedParallel,
            UseWorkflow = _run.UseWorkflow,
            ReviewPlan = setup.PlanOnly,
            Files = inputs,
            Web = setup.Web,
            KnowledgeCount = setup.References.Count,
            Skill = skill,
            Notes = [.. notes],
            ConnectorId = setup.Mcp ? _resources.ConnectorId() : null,
            Attempt = Guid.NewGuid(),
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

    /// <inheritdoc/>
    public Task<WorkItem> ResumeReviewedAsync(WorkItem snapshot, bool replan, Action<WorkItem>? progress,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return RestartAsync(snapshot.Name, snapshot.State == WorkState.Failed, replan, progress, token, snapshot);
    }

    private async Task<WorkItem> RestartAsync(string name, bool retry, bool replan, Action<WorkItem>? progress,
        CancellationToken token, WorkItem? expected = null)
    {
        using var lease = _lease.Acquire(name);
        var snapshot = _repository.Read(name);
        snapshot.RequireCurrent(expected);
        if (snapshot.Research?.Team == true && !snapshot.AgentRoutes.SequenceEqual(_router.Routes))
        {
            throw new InvalidOperationException("Restore the original specialist model routes.");
        }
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
        var item = _repository.Change(name, saved =>
        {
            saved.RequireCurrent(expected);
            return WorkTransitions.Restart(saved, identity, _run, _limits, retry, replan);
        });
        return await ExecuteAsync(item, item.ReviewPlan, progress, token);
    }

    private async Task<WorkItem> ExecuteAsync(WorkItem item, bool planOnly, Action<WorkItem>? progress,
        CancellationToken token)
    {
        var work = new WorkExecution(_repository, item,
            progress is null ? null : snapshot => Notify(progress, snapshot));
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
            var files = await _resources.LoadAsync(item.Files, deadline.Token);
            await using var connections = item.ConnectorId is null ? null
                : await _resources.ConnectAsync(item.ConnectorId, deadline.Token);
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
            await PlanAsync(work, item, planOnly, deadline.Token);
            phase = WorkFailure.STEP;
            return await _pipeline.RunAsync(work, files, deadline.Token);
        }
        catch (OperationCanceledException) when (work.Item.State == WorkState.Cancelled)
        {
            return work.Item;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return work.Save(work.Item with { State = WorkState.Paused });
        }
        catch (Exception ex)
        {
            var failure = WorkFailurePolicy.Apply(work.Item, ex, phase, item.Requests,
                deadline.IsCancellationRequested);
            var saved = work.Save(failure);
            if (failure.State == WorkState.NeedsReview)
            {
                return saved;
            }
            throw;
        }
    }

    private async Task PlanAsync(WorkExecution work, WorkItem item, bool planOnly, CancellationToken token)
    {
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
            using var planner = _planning.Create(item.Research?.Team == true ? AgentRole.Planner : null);
            var steps = await WorkTelemetry.MeasureAsync(item.Steps.IsEmpty ? "plan" : "replan",
                () => WorkPlanner.PlanAsync(planner, work, token));
            work.Save(work.Item with
            {
                Steps = steps,
                ReviewPlan = false,
                FixedOperands = false,
                Review = null,
                State = planOnly ? WorkState.Paused : WorkState.Running,
                Replans = item.Replans + (item.Steps.IsEmpty ? 0 : 1),
                PendingDraft = null,
                Buffered = []
            }, boundary: true);
        }
    }

    private void Notify(Action<WorkItem> progress, WorkItem snapshot)
    {
        try
        {
            progress.Invoke(snapshot);
        }
        catch (Exception error)
        {
            // A notification runs after commit. Even a failed log sink must leave that commit intact.
            try
            {
                _logger.LogWarning("Task progress notification failed with {Category}", error.GetType().Name);
            }
            catch (Exception)
            {
                // The diagnostic sink may share the same closed output stream.
            }
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<AgentRoute> ConfiguredRoutes => _router.Routes;

    private ProviderIdentity Identity => ProviderIdentity.From(_provider, _model.Value);
    private async ValueTask<ProviderIdentity> ResolveOwnerAsync(CancellationToken token) =>
        _provider.GetService<IProviderIdentitySource>() is { } source
            ? await source.ResolveIdentityAsync(token) : Identity;

    async ValueTask<WorkItem?> IWorkEngine.ClaimAsync(DateTimeOffset now, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var target = await ((IWorkEngine)this).ScheduleTargetAsync(now, token);
        token.ThrowIfCancellationRequested();
        return target is null ? null : _dispatcher.Take(now, target);
    }

    void IWorkEngine.Settle(WorkItem result) => _dispatcher.Settle(result);

    async ValueTask<ScheduleTarget?> IWorkEngine.ScheduleTargetAsync(DateTimeOffset now, CancellationToken token)
    {
        var target = ScheduleTarget.From(Identity, _run, _resources.AvailableConnectorId);
        if (_provider.GetService<IProviderIdentitySource>() is not { } source)
        {
            return target;
        }
        return _dispatcher.HasDue(now, target) && await source.CheckWorkerAccountAsync(token) is { } owner
            ? target with { Owner = owner } : null;
    }

    async Task<WorkItem> IWorkEngine.BindAccountAsync(string name, CancellationToken token)
    {
        using var lease = _lease.Acquire(name);
        var saved = _repository.Read(name);
        if (saved.Provider != ProviderIdentity.CODEX || saved.AccountId is not null
            || Identity.Provider != saved.Provider || Identity.Model != saved.Model)
        {
            throw new InvalidOperationException("Select an unbound Codex task and its original model.");
        }
        var owner = await ResolveOwnerAsync(token);
        return _repository.Change(name, item => item with { AccountId = owner.AccountId });
    }

    private readonly SimpleAgent.Skills.ISkillLoader _skills;
    private readonly ITeamRouter _router;
    private readonly IWorkResources _resources;
    private readonly ILogger<WorkEngine> _logger;
    private readonly IWorkLease _lease;
    private readonly IWorkDispatcher _dispatcher;
    private readonly IWorkRepository _repository;
    private readonly WorkOptions _limits;
    private readonly IOptions<OpenAiOptions> _model;
    private readonly RunOptions _run;
    private readonly IPlanningClientFactory _planning;
    private readonly IChatClient _provider;
    private readonly IWorkPipeline _pipeline;
}
