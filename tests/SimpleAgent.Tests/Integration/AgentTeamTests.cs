using SimpleAgent.Models.Tasks;
using SimpleAgent.Models.Teams;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class AgentTeamTests : WorkTestBase
{
    [Fact]
    public void HandoffsFreezeReferencesAndRejectCyclesOrSupervisorDelegation()
    {
        var parents = new List<AgentId> { new(1) };
        var worker = new AgentAssignment(new AgentId(2), AgentRole.Writer, GOAL, parents);
        var source = SourceId.Create(1, 1);
        var sources = new List<SourceId> { source, source };
        var result = new AgentResult(worker, "Report", sources);
        parents.Clear();
        sources.Clear();
        Assert.Equal(1, Assert.Single(result.Assignment.Dependencies).Step);
        Assert.Equal(source, Assert.Single(result.Sources));
        Assert.Throws<ArgumentException>(() => new AgentAssignment(new(1), AgentRole.Researcher, GOAL, [new(1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AgentAssignment(new(1), AgentRole.Supervisor, GOAL, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AgentId(0));
    }

    private const string GOAL = "Compare totals";
}
