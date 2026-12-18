using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Durability;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using SimpleAgent.OpenAI;
using SimpleAgent.Terminal;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class DurableRunTests : IDisposable
{
    [Fact]
    public async Task RequiredInputsAreCheckedBeforeOpeningOrReturningAsync()
    {
        using var journal = Journal(false);
        await Assert.ThrowsAsync<ArgumentNullException>("task", () => journal.OpenAsync(null!, default).AsTask());
        Assert.Empty(_root.GetFiles());
        Assert.Throws<ArgumentNullException>("cells", () =>
            DocumentRecords.Complete(ToolNames.TABLE_READ, "", null!, false));
        Assert.Empty(DocumentRecords.Complete(ToolNames.TABLE_READ, "", [], false));
        var review = new ReviewDecision(ReviewVerdict.Correct, "fixed", "reason", []);
        Assert.Throws<ArgumentNullException>("draft", () => ModelTurn.FromReview(new("r"), null!, review, 1));
        Assert.Equal("fixed", ModelTurn.FromReview(new("r"), "draft", review, 1).Answer);
    }

    [Fact]
    public void ReadsLegacyCheckpointsAndKeepsEarlierReceiptsFrozen()
    {
        const string json = """
            {"Version":1,"Fingerprint":"original","Turns":[{"Id":"first","Calls":[],"Answer":"ok",
             "Sources":[],"Tokens":7,"Searches":["completed"],"Results":{}}],"PendingEffect":null,"ReportHash":null}
            """;
        var snapshot = System.Text.Json.JsonSerializer.Deserialize<RunSnapshot>(json)!;
        var turn = Assert.Single(snapshot.Turns);
        var next = turn with { Results = turn.Results.Add("call", new SavedResult("done", null, false)) };
        Assert.Empty(snapshot.Turns[0].Results);
        Assert.Single(next.Results);
        Assert.Equal("completed", Assert.Single(turn.Restore().SearchStatuses));
    }

    [Fact]
    public async Task CliResumesAtTheNextRequestAndChecksThePublishedFileAsync()
    {
        var path = Path.Combine(_root.FullName, "answer.md");
        var first = new ScriptedHandler(Complete("original", Call("write", "write_report",
            """{"markdown":"hello"}""")));
        string[] initial = ["ask", "--no-web", "--checkpoint", "demo", "--out", path, "--pause-after", "1", "Write"];
        string[] resume = ["ask", "--no-web", "--resume", "demo", "--out", path, "Write"];
        Assert.Equal(3, await RunAsync(initial, first));
        Assert.Single(first.Requests);
        Assert.Equal("hello", File.ReadAllText(path));
        var second = new ScriptedHandler(Complete("final", Message("Done")));
        Assert.Equal(0, await RunAsync(resume, second));
        var request = Assert.Single(second.Requests);
        Assert.Equal("original", request.GetProperty("previous_response_id").GetString());
        var output = request.GetProperty("input")[0];
        Assert.Equal("write", output.GetProperty("call_id").GetString());
        Assert.Contains("Saved", output.GetProperty("output").GetString());
        var unused = new ScriptedHandler();
        Assert.Equal(0, await RunAsync(resume, unused));
        File.WriteAllText(path, "changed by user");
        Assert.Equal(1, await RunAsync(resume, unused));
        Assert.Empty(unused.Requests);
        Assert.Equal("changed by user", File.ReadAllText(path));
        Assert.DoesNotContain("private-test-key", File.ReadAllText(Path.Combine(_root.FullName, "run-demo.json")));
    }

    [Fact]
    public async Task PendingApprovalSurvivesRestartAndCompletedCallsRunOnlyOnceAsync()
    {
        var tools = new RecordingExternalTools("send", true);
        var task = new AgentTask("Send", false, null).WithExternalTools(tools.Definitions);
        var call = new FunctionCall(new("id"), "send", "{}");
        var first = new Scenario(new ModelTurn(new("turn"), [call], "", [], 10));
        using (var journal = Journal(false))
        {
            await Assert.ThrowsAsync<ResearchPausedException>(() =>
                Runner(first, journal).RunAsync(task, default, tools, Review("pause")));
        }
        Assert.Empty(tools.Calls);
        var second = new Scenario(new ModelTurn(new("finish"), [], "done", [], 4));
        using (var journal = Journal(true))
        {
            var result = await Runner(second, journal).RunAsync(task, default, tools, Review("yes"));
            Assert.Equal(2, result.Turns);
            Assert.Equal(14, result.Tokens);
            Assert.Equal("turn", Assert.Single(second.Turns)!.Origin.Id.Value);
        }
        using (var journal = Journal(true))
        {
            var replay = new Scenario();
            var result = await Runner(replay, journal).RunAsync(task, default, tools, Review("pause"));
            Assert.Equal("remote", Assert.Single(result.Executions).Output);
            Assert.Empty(replay.Turns);
        }
        Assert.Single(tools.Calls);
    }

    [Fact]
    public async Task CancellationAfterAnEffectRestoresItsReceiptAndKeepsTheOriginalBudgetAsync()
    {
        using var cancellation = new CancellationTokenSource();
        var tools = new RecordingExternalTools("send");
        var task = new AgentTask("Send", false, null).WithExternalTools(tools.Definitions);
        var call = new FunctionCall(new("call"), "send", "{}");
        var scenario = new Scenario(new ModelTurn(new("turn"), [call], "", [], 10))
        {
            AfterTool = cancellation.Cancel
        };
        using (var original = Journal(false))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                Runner(scenario, original).RunAsync(task, cancellation.Token, tools));
        }
        Assert.Single(tools.Calls);
        using var resume = Journal(true);
        var next = new Scenario(new ModelTurn(new("done"), [], "done", [], 2));
        var result = await Runner(next, resume).RunAsync(task, default, tools);
        Assert.Equal(12, result.Tokens);
        Assert.Single(tools.Calls);
        Assert.Single(next.Turns);
    }

    [Fact]
    public void ChangedReceiptsFailIntegrityChecks()
    {
        var task = new AgentTask("Send", false, null);
        var call = new FunctionCall(new("a"), "send", "{}");
        using (var initial = Journal(false))
        {
            initial.Open(task);
            initial.Record(new ModelTurn(new("turn"), [call], "", [], 4));
            initial.BeginEffect(call);
            initial.Record(ToolExecution.FromExternalTool(call, "receipt-one"), false);
        }
        var path = Path.Combine(_root.FullName, "run-work.json");
        File.WriteAllText(path, File.ReadAllText(path).Replace("receipt-one", "receipt-two"));
        using var resume = Journal(true);
        Assert.Throws<InvalidDataException>(() => resume.Open(task));
    }

    [Fact]
    public void AmbiguousEffectsAreNeverRetried()
    {
        var task = new AgentTask("Send", false, null);
        var call = new FunctionCall(new("a"), "write_report", "{}");
        using (var initial = Journal(false))
        {
            initial.Open(task);
            initial.Record(new ModelTurn(new("turn"), [call], "", [], 4));
            initial.BeginEffect(call);
        }
        using var resume = Journal(true);
        var exception = Assert.Throws<InvalidOperationException>(() => resume.Open(task));
        Assert.Contains("unknown outcome", exception.Message);
    }

    [Fact]
    public void RejectsConcurrentWritersAndChangedInputs()
    {
        var task = new AgentTask("One", false, null);
        using (var first = Journal(false))
        {
            first.Open(task);
            using var concurrent = Journal(true);
            Assert.Throws<IOException>(() => concurrent.Open(task));
        }
        using (var other = Journal(true))
        {
            Assert.Throws<InvalidDataException>(() => other.Open(new AgentTask("Two", false, null)));
        }
        using var overwrite = Journal(false);
        Assert.Throws<IOException>(() => overwrite.Open(task));
    }

    [Fact]
    public async Task IncompatibleProvidersAndNamesFailAtStartupAsync()
    {
        var handler = new ScriptedHandler();
        Assert.Equal(2, await RunAsync(["ask", "--checkpoint", "../invalid", "q"], handler));
        Assert.Equal(2, await RunAsync(["ask", "--checkpoint", "valid", "q"], handler, local: true));
        Assert.Empty(handler.Requests);
        Assert.Throws<ArgumentException>(() => Command.Parse(["ask", "--pause-after", "1", "q"]));
        Assert.Throws<ArgumentException>(() => Command.Parse(["ask", "--resume", "one", "--checkpoint", "two", "q"]));
        Assert.Throws<ArgumentException>(() => Command.Parse(["ask", "--checkpoint", "one", "--memory", "work", "q"]));
    }

    public void Dispose() => _root.Delete(true);

    private Task<int> RunAsync(string[] args, HttpMessageHandler model, bool local = false)
    {
        var source = new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?>
            {
                ["OPENAI_API_KEY"] = "private-test-key",
                ["SimpleAgent:ChatEndpoint"] = local ? "http://localhost:11434/v1/" : null
            }
        };
        return Program.RunAsync(args, command => Composition.Build(command, source, services =>
        {
            services.Configure<JournalOptions>(options => options.Root = _root.FullName);
            services.AddSingleton<IModelConnection>(_ => new ModelConnection(model));
        }));
    }

    private static IAgentRunner Runner(Scenario scenario, IRunJournal journal) =>
        TestAgentFactory.Create(scenario, scenario, scenario, Options.Create(new RunOptions()),
            new RecordingLogger<AgentRunner>(), journal);

    private FileRunJournal Journal(bool resume) =>
        new(Options.Create(new JournalOptions { Root = _root.FullName, Name = "work", Resume = resume }),
            Options.Create(new RunOptions()), Options.Create(new OpenAiOptions()));

    private static ConsoleClarification Review(string input) => new(new StringReader(input), TextWriter.Null, true);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
}
