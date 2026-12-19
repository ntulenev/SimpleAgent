using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Tasks;
using SimpleAgent.Models.Teams;
using SimpleAgent.Models.Tools;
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

    [Fact]
    public async Task RegisteredProfilesDenyWritesAndSeparateNetworkAccessAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN));
        await host.StartAsync();
        var registry = host.Services.GetRequiredService<IAgentRegistry>();
        foreach (var role in Enum.GetValues<AgentRole>())
        {
            var profile = registry.Resolve(role);
            Assert.Equal(role, profile.Role);
            Assert.DoesNotContain(ToolNames.WRITE_REPORT, profile.Tools);
            Assert.Equal(role == AgentRole.WebResearcher, profile.Tools.Contains(ToolNames.WEB));
        }
        Assert.Empty(registry.Resolve(AgentRole.Writer).Tools);
        Assert.Throws<ArgumentOutOfRangeException>(() => registry.Resolve((AgentRole)100));
        await host.StopAsync();
    }

    [Fact]
    public async Task SupervisorDispatchesReviewedAssignmentsAndChargesEachRoleAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN, Calculate(), Finding("found", "calculator", "6"),
            DeepResearchTests.ReviewResponse(true), Finding("report", "S1.1", "6"),
            DeepResearchTests.ReviewResponse(true)));
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var plan = await engine.CreateAsync("roles", GOAL, TeamSetup, null, default);
        Assert.Equal(WorkState.Paused, plan.State);
        var store = host.Services.GetRequiredService<IWorkStore>();
        Assert.ThrowsAny<InvalidDataException>(() => store.Edit(plan, ["[web] Search", "Report"]));
        var approved = store.Edit(plan, ["[data] Compute", "Report"]);
        Assert.Equal(1, Assert.Single(approved.Assignments[1].Dependencies).Step);
        var done = await engine.ResumeReviewedAsync(approved, false, null, default);
        Assert.Equal(WorkState.Completed, done.State);
        Assert.Equal([AgentRole.Planner, AgentRole.DataAnalyst, AgentRole.DataAnalyst, AgentRole.Verifier,
            AgentRole.Writer, AgentRole.Critic], done.Timeline.Select(entry => entry.Role!.Value).ToArray());
        Assert.Empty((done with { Research = null }).Assignments);
        Assert.Empty(approved.AgentResults);
        var published = store.Get(done.Name).AgentResults;
        Assert.Equal(done.Results.ToArray(), published.Select(result => result.Answer).ToArray());
        Assert.All(published, result => Assert.Equal("S1.1", Assert.Single(result.Sources).Value));
        Assert.Contains("DataAnalyst · S1.1", done.FinalResult);
        Assert.Contains("Writer · S1.1", done.FinalResult);
        await host.StopAsync();
    }

    private static WorkSetup TeamSetup => new()
    {
        Research = new ResearchBrief("Local sources", "Verify totals", "Summary") { Team = true }
    };

    [Fact]
    public async Task IsolatedPromptsExcludePeersPrivateProjectNotesAndUnapprovedSearchContextAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN));
        await host.StartAsync();
        var setup = TeamSetup with { Parallel = true };
        var task = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync("isolated", "private goal", setup, null, default);
        var resumed = task with
        {
            Steps = ["Base", "Peer", "+ [data] Sum", "[web] Read public rates", "Report"],
            Results = ["approved evidence", "peer secret"],
            Research = task.Research! with { Project = "Study", Context = "private context" },
            Web = true
        };
        var math = WorkPromptBuilder.Build(resumed, 2, resumed.Steps[2], null, null);
        Assert.Contains("approved evidence", math);
        Assert.DoesNotContain("peer secret", math);
        Assert.DoesNotContain("private context", math);
        var next = resumed with { Results = resumed.Results.Add("private total") };
        var web = WorkPromptBuilder.Build(next, 3, next.Steps[3], null, null);
        Assert.Contains("Read public rates", web);
        Assert.DoesNotContain("private", web);
        Assert.DoesNotContain("peer secret", web);
        Assert.DoesNotContain("approved evidence", web);
        await host.StopAsync();
    }

    [Fact]
    public async Task ResearcherReceivesLibraryPassagesWithoutUnrelatedAttachmentsAsync()
    {
        string library = Path.Combine(_root.FullName, "library.txt");
        string other = Path.Combine(_root.FullName, "confidential.txt");
        await File.WriteAllTextAsync(library, "Dispatch registry supply code BlueHarbor");
        await File.WriteAllTextAsync(other, "Dispatch registry supply code RedValley");
        var handler = new ScriptedHandler(PLAN,
            ResponseFrames.Complete("one", ResponseFrames.Message("""{"fulfilled":true}""")));
        using var host = Build(handler);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var setup = TeamSetup with { Files = [other], Knowledge = [library] };
        var task = await engine.CreateAsync("library", "Dispatch registry supply", setup, null, default);
        var stopped = await engine.ResumeReviewedAsync(task, false, null, default);
        Assert.Equal(WorkState.NeedsReview, stopped.State);
        var request = handler.Requests[1].ToString();
        Assert.Contains("BlueHarbor", request);
        Assert.DoesNotContain("RedValley", request);
        Assert.DoesNotContain("confidential.txt", request);
        await host.StopAsync();
    }

    private const string GOAL = "Compare totals";
}
