using System.Collections.Immutable;
using SimpleAgent.Models.Tasks;
using SimpleAgent.Models.Teams;

namespace SimpleAgent.Hosting;

/// <summary>Projects the committed prefix of a supervisor's ledger into immutable worker handoffs.</summary>
internal static class TeamWorkspace
{
    internal static ImmutableArray<AgentResult> Publish(WorkItem item)
    {
        if (item.Research?.Team != true)
        {
            return [];
        }
        var workers = item.Assignments;
        var entries = ImmutableArray.CreateBuilder<AgentResult>();
        foreach (var (index, answer) in item.Results.Index())
        {
            var assignment = workers[index];
            var findings = item.Evidence.FirstOrDefault(entry => entry.Step == assignment.Id.Step);
            var claims = findings?.Claims ?? [];
            var sources = claims.Select(claim => claim.SourceKey).OfType<SourceId>();
            entries.Add(new AgentResult(assignment, answer, sources));
        }
        return entries.ToImmutable();
    }

    internal static object Handoffs(WorkItem item) => item.AgentResults.Select(result => new
    {
        worker = result.Assignment.Role.ToString(),
        step = result.Assignment.Instruction,
        result = result.Answer,
        sources = result.Sources.Select(id => id.Value),
        findings = item.Evidence.FirstOrDefault(entry => entry.Step == result.Assignment.Id.Step)
    });
}
