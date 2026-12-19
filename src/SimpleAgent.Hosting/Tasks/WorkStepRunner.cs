using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Logic;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Teams;

namespace SimpleAgent.Hosting;

/// <summary>Applies the saved policy, selects inputs and runs an isolated agent for one step.</summary>
internal sealed class WorkStepRunner : IWorkStepRunner
{
    internal WorkStepRunner(IWorkRepository repository, IOptions<RunOptions> run, IAgentRegistry registry,
        Func<IRunObserver, IOptions<RunOptions>, AgentRole?, IAgentRunner> createRunner)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(createRunner);
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        _repository = repository;
        _run = run.Value;
        _createRunner = createRunner;
    }

    /// <inheritdoc/>
    public async Task<(string Answer, WorkEvidence Evidence)> RunAsync(WorkExecution work,
        IReadOnlyList<Attachment> files, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(files);
        var item = work.Item;
        var budget = item.Budget;
        if (budget.Requests <= 0 || budget.Tokens <= 0)
        {
            throw new InvalidOperationException("Task budget exhausted.");
        }
        int index = work.Number is { } number ? number - 1 : item.Results.Length;
        var profile = item.Research?.Team == true ? _registry.Resolve(item.Assignments[index].Role) : null;
        if (profile is not null)
        {
            budget = TeamBudget.Remaining(item, index + 1, profile.Role);
            TeamBudget.Require(budget);
        }
        item = ResearchQuestion.ContextFor(item, index);
        int tools = Math.Min(work.ToolAllowance ?? budget.Tools, budget.Tools);
        bool web = item.Web && (profile is null || profile.Role == AgentRole.WebResearcher);
        var external = profile is null || profile.Role == AgentRole.Researcher ? work.External : null;
        var options = item.Policy!.ForStep(item.Budget, _run.MaxTurns, tools, external is not null, web);
        var runner = _createRunner(work, Options.Create(options), profile?.Role);
        string step = item.Steps[index];
        string? bound = WorkDocuments.Binding(item, step);
        if (profile is not null && bound is null)
        {
            files = profile.Role == AgentRole.Researcher && work.Library is { } approved ? approved.Documents : [];
        }
        string? selected = bound ?? (profile is null ? WorkDocuments.Preferred(item, step) : null);
        var available = bound is null ? files : files.Where(file => file.Name == bound).ToList();
        bool extract = item.Validate && bound is not null && index + 1 < item.Steps.Length;
        bool direct = item.Route?.Strategy == WorkStrategy.Single;
        string question = direct ? item.Goal : extract ? WorkFactCodec.Question(item, step, bound!)
            : WorkPromptBuilder.Build(item, index, step, selected ?? available.FirstOrDefault()?.Name, bound);
        if (profile is not null)
        {
            question = profile.Instructions + "\n" + question;
        }
        var task = extract ? AgentTask.ForExtraction(question, available.Single())
            : available.Count == 0 ? new AgentTask(question, web, null)
            : AgentTask.ForChat(question, available, null);
        if (bound is null && selected is not null)
        {
            int position = available.TakeWhile(file => file.Name != selected).Count();
            task = task.SelectFile(position < available.Count ? position + 1 : 0);
        }
        if (!extract && (profile is null || profile.Role == AgentRole.Researcher) && work.Library is { } library)
        {
            task = task.WithKnowledge(library, token);
        }
        if (profile is null && !extract && item.Skill is { } skill)
        {
            task = task.WithSkill(skill);
        }
        WorkConsent? consent = null;
        if (!extract && external is { } connected && tools > 0)
        {
            var definitions = connected.Definitions.Where(tool => !tool.Destructive).ToArray();
            if (profile is not null)
            {
                definitions = [.. definitions.Select(tool => tool with { RequiresApproval = true })];
            }
            task = task.WithExternalTools(definitions);
            consent = new WorkConsent(work, _repository, definitions);
        }
        if (profile is not null)
        {
            work.SpecialistTools = profile.Tools.Union(task.ExternalTools.Keys);
            task = task.WithToolCeiling(work.SpecialistTools, tools);
        }
        if (tools == 0)
        {
            task = task.RestrictTools(_ => false, 0);
        }
        if (item.Validate)
        {
            task = task.WithHostValidation();
        }
        var mode = profile is null && !extract && item.UseWorkflow ? ResearchMode.Workflow : ResearchMode.Single;
        var result = await runner.RunAsync(task.ForBackgroundStep().WithMode(mode), token, external, consent);
        if (result.Answer.Length > WorkItem.MAX_RESULT)
        {
            throw new InvalidDataException("The step result exceeded the saved answer limit.");
        }
        return WorkEvidence.Collect(item, result, index + 1);
    }

    private readonly IWorkRepository _repository;
    private readonly IAgentRegistry _registry;
    private readonly RunOptions _run;
    private readonly Func<IRunObserver, IOptions<RunOptions>, AgentRole?, IAgentRunner> _createRunner;
}
