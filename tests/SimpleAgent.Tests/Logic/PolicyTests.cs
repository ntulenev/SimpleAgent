using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using SimpleAgent.Terminal;
using SimpleAgent.Tools;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Logic")]
public sealed class PolicyTests
{
    [Theory]
    [InlineData(ToolPermission.Deny, "yes", false)]
    [InlineData(ToolPermission.RequireApproval, "yes", true)]
    [InlineData(ToolPermission.RequireApproval, "no", false)]
    [InlineData(ToolPermission.RequireApproval, null, false)]
    [InlineData(ToolPermission.Allow, null, true)]
    public async Task HostPolicyGuardsEachReportAsync(ToolPermission policy, string? decision, bool expected)
    {
        var scenario = Batch(new FunctionCall(new("write"), "write_report", """{"markdown":"hello"}"""));
        var writer = new RecordingReportWriter();
        var runner = TestAgentFactory.Create(scenario, new LocalTools(reports: writer), scenario,
            Options.Create(new RunOptions { AgentPolicies = new() { FileWrite = policy } }),
            new RecordingLogger<AgentRunner>());
        using var output = new StringWriter();
        using var input = new StringReader(decision ?? "");
        var channel = decision is null ? null : new ConsoleClarification(input, output);
        var task = new AgentTask("Write", false, null, exportReport: true);
        var result = await runner.RunAsync(task, default, null, channel);
        Assert.Equal(expected, Assert.Single(result.Executions).Error is null);
        Assert.Equal(expected ? 1 : 0, writer.Reports.Count);
        if (policy == ToolPermission.Deny)
        {
            Assert.Empty(output.ToString());
        }
    }

    [Theory]
    [InlineData(ToolPermission.Allow)]
    [InlineData(ToolPermission.Deny)]
    [InlineData(ToolPermission.RequireApproval)]
    public void IndexedLibraryOperationsShareTheFileReadPolicy(ToolPermission permission)
    {
        var policy = new AgentPolicies { FileRead = permission };
        var task = AgentTask.ForChat("expenses", [], null).WithLibrarySearch();
        string[] names =
        [
            ToolNames.LIBRARY_SEARCH, ToolNames.LIBRARY_READ, ToolNames.LIBRARY_FOLLOW, ToolNames.LIBRARY_VERIFY
        ];
        foreach (string name in names)
        {
            Assert.True(task.OffersBuiltInTool(name));
            Assert.Equal(permission, policy.Permission(task, name));
            Assert.False(task.WithRemainingTurns(1).OffersBuiltInTool(name));
            Assert.False(task.RestrictTools(_ => true, 0).OffersBuiltInTool(name));
        }
    }

    [Fact]
    public async Task ToolBudgetStopsTheSecondCallInTheSameBatchAsync()
    {
        var tools = new RecordingExternalTools("run");
        var task = new AgentTask("Run", false, null).WithExternalTools(tools.Definitions);
        var scenario = Batch(new FunctionCall(new("a"), "run", "{}"), new FunctionCall(new("b"), "run", "{}"));
        var runner = TestAgentFactory.Create(scenario, scenario, scenario,
            Options.Create(new RunOptions { AgentPolicies = new() { MaxToolCalls = 1 } }),
            new RecordingLogger<AgentRunner>());
        var result = await runner.RunAsync(task, default, tools);
        Assert.Equal("a", Assert.Single(tools.Calls).Id.Value);
        Assert.Contains("limit", result.Executions[1].Error);
    }

    [Fact]
    public async Task HostedSearchSharesTheDispatchAllowanceAsync()
    {
        var scenario = new Scenario(new ModelTurn(new("turn"), [], "ok", [], 4, ["completed"]));
        var task = new AgentTask("Find", true, null);
        await using var run = new RunContext(task, scenario, scenario, scenario,
            new RunToolDispatcher(scenario, null, null), 2,
            policies: new() { MaxToolCalls = 1 });
        var (turn, _) = await run.RequestAsync(default);
        Assert.Equal(1, turn.RemainingToolCalls);
        var call = new FunctionCall(new("id"), "calculator", "{}");
        Assert.Contains("limit", (await run.ExecuteAsync(turn, call, default)).Error);
    }

    [Fact]
    public async Task DeniedCapabilitiesStayOutOfDeclarationsAndDispatchAsync()
    {
        var tools = new RecordingExternalTools("publish");
        var task = new AgentTask("Read", true, Attachment.FromUtf8("sample.txt", "hello"u8))
            .WithExternalTools(tools.Definitions);
        var policies = new AgentPolicies
        {
            WebSearch = ToolPermission.RequireApproval,
            WebRead = ToolPermission.Deny,
            FileRead = ToolPermission.Deny,
            ExternalMcp = ToolPermission.Deny
        };
        var scenario = Batch();
        await using var run = new RunContext(task, scenario, scenario, scenario,
            new RunToolDispatcher(scenario, tools, null), 2, policies: policies);
        var (turn, _) = await run.RequestAsync(default);
        Assert.Empty(turn.ExternalTools);
        foreach (string name in new[] { "web_search", "read_file", "open_document", "publish" })
        {
            Assert.DoesNotContain(name, turn.Tools);
            Assert.NotNull((await run.ExecuteAsync(turn, new(new("call"), name, "{}"), default)).Error);
        }
        Assert.Empty(tools.Calls);
    }

    [Theory]
    [InlineData("Deny", true)]
    [InlineData("99", false)]
    public async Task PoliciesAreValidatedAtStartupAsync(string permission, bool valid)
    {
        using var host = Composition.Build(Command.Parse(["demo"]), new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?> { ["SimpleAgent:AgentPolicies:FileWrite"] = permission }
        });
        if (!valid)
        {
            await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
            return;
        }
        await host.StartAsync();
        Assert.Equal(ToolPermission.Deny,
            host.Services.GetRequiredService<IOptions<RunOptions>>().Value.AgentPolicies.FileWrite);
        await host.StopAsync();
    }

    private static Scenario Batch(params FunctionCall[] calls) =>
        new(new ModelTurn(new("one"), calls, calls.Length == 0 ? "done" : "", [], 1),
            new ModelTurn(new("two"), [], "done", [], 1));
}
