using System.Collections.Immutable;
using SimpleAgent.Models.Teams;

namespace SimpleAgent.Hosting;

/// <summary>Derives one level of delegation from the current approved research plan.</summary>
internal static class TeamSupervisor
{
    internal static ImmutableArray<AgentAssignment> Assign(WorkItem item)
    {
        if (item.Research?.Team != true || item.Steps.IsEmpty)
        {
            return [];
        }
        var workers = ImmutableArray.CreateBuilder<AgentAssignment>();
        foreach (var question in item.Questions)
        {
            var role = Select(item, question.Instruction);
            workers.Add(new AgentAssignment(new AgentId(question.Number), role, question.Instruction,
                question.DependsOn.Select(step => new AgentId(step))));
        }
        workers.Add(new AgentAssignment(new AgentId(item.Steps.Length), AgentRole.Writer, item.Steps[^1],
            workers.Select(worker => worker.Id)));
        return workers.ToImmutable();
    }

    internal static AgentRole? Role(WorkItem item, int step, bool planning, bool reviewing)
    {
        if (item.Research?.Team != true)
        {
            return null;
        }
        if (reviewing)
        {
            return item.Review?.Covers(item) == true ? AgentRole.Critic : AgentRole.Verifier;
        }
        return planning ? AgentRole.Planner : item.Assignments[step - 1].Role;
    }

    internal static void Validate(WorkItem item, ImmutableArray<string> steps)
    {
        if (item.Research?.Team != true)
        {
            return;
        }
        foreach (var question in (item with { Steps = steps }).Questions)
        {
            var role = Select(item, question.Instruction);
            if (role == AgentRole.WebResearcher && !item.Web
                || question.Instruction.Equals(WEB, StringComparison.OrdinalIgnoreCase)
                || question.Instruction.Equals(DATA, StringComparison.OrdinalIgnoreCase))
            {
                throw WorkPlanIssue.Invalid(WorkPlanIssueCodes.PLAN_STEPS,
                    "Supply an investigation after the role marker and use [web] only with web access.",
                    question.Number);
            }
        }
        if (Marked(steps[^1], WEB) || Marked(steps[^1], DATA) || WorkDocuments.Binding(item, steps[^1]) is not null)
        {
            throw WorkPlanIssue.Invalid(WorkPlanIssueCodes.PLAN_STEPS, "Reserve the final step for a report.");
        }
    }

    private static AgentRole Select(WorkItem item, string step)
    {
        if (WorkDocuments.Binding(item, step) is not null)
        {
            return AgentRole.DocumentAnalyst;
        }
        if (step.StartsWith(WorkFormula.PREFIX, StringComparison.OrdinalIgnoreCase) || Marked(step, DATA))
        {
            return AgentRole.DataAnalyst;
        }
        return Marked(step, WEB) ? AgentRole.WebResearcher : AgentRole.Researcher;
    }

    private static bool Marked(string step, string marker) =>
        step.StartsWith(marker + " ", StringComparison.OrdinalIgnoreCase)
        || step.Equals(marker, StringComparison.OrdinalIgnoreCase);

    internal const string GUIDANCE =
        " For research steps prefix the instruction with [data] for local math, or [web] for public sources " +
        "only when web is enabled. Use bound read steps for files. Unmarked research has local tools only. " +
        "Keep the last step tool-free. Do not include private data in public search instructions.";
    private const string DATA = "[data]";
    private const string WEB = "[web]";
}
