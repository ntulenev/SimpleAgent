using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Durability;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.OpenAI;
using SimpleAgent.Presentation;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class CodexProviderTests : IResponseProgress, IResearchMemory
{
    [Theory]
    [InlineData("failed")]
    [InlineData("completed")]
    public async Task FailedTurnOrInvalidToolReplyRetainsItsUsageAsync(string status)
    {
        var transcript = """
            {"id":1,"result":{}}
            {"id":2,"result":{"account":{"type":"chatgpt","email":"a@example.org","planType":"plus"}}}
            {"id":3,"result":{"thread":{"id":"a"}}}
            {"id":4,"result":{"turn":{"id":"t"}}}
            {"method":"thread/tokenUsage/updated","params":{"turnId":"t","tokenUsage":{"total":{"totalTokens":7}}}}
            {"method":"item/completed","params":{"turnId":"t","item":{"type":"agentMessage","text":"bad json"}}}
            {"method":"turn/completed","params":{"threadId":"a","turn":{"id":"t","status":"STATUS"}}}
            """.Replace("STATUS", status);
        using var provider = new CodexProvider(Options.Create(new CodexOptions()),
            () => new CodexChat(new StringReader(transcript), TextWriter.Null));
        var options = new ChatOptions { Tools = [AIFunctionFactory.Create(() => "value", "read")] };
        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            provider.GetResponseAsync([new ChatMessage(ChatRole.User, "Read")], options));
        if (status == "completed")
        {
            Assert.IsAssignableFrom<JsonException>(error);
        }
        Assert.Equal(7, Assert.IsType<FailedUsage>(error.Data[typeof(FailedUsage)]).Total);
    }

    IReadOnlyList<string> IResearchMemory.Recall(string question) => ["Remembered project Florence"];

    void IResponseProgress.Detail(string name, string detail) { }

    [Fact]
    public void IdentityCapabilityPreservesOwnerAndRejectsAnAccountSwitch()
    {
        using IChatClient client = AgentHost.CreateSubscription(() => throw new InvalidOperationException());
        var provider = Assert.IsAssignableFrom<ISubscriptionProvider>(client);
        var source = Assert.IsAssignableFrom<IProviderIdentitySource>(client.GetService<IProviderIdentitySource>());
        provider.BindAccount("first");
        var identity = ProviderIdentity.From(client, new OpenAiOptions { UseCodex = true });
        Assert.Equal(source.Identity, identity);
        Assert.Equal(ProviderIdentity.AccountKey("first"), identity.AccountId);
        Assert.Throws<AccountChangedException>(() => provider.BindAccount("second"));
        provider.ResetAccount();
        Assert.Null(source.Identity.AccountId);
    }

    [Theory]
    [InlineData("gpt-5.4-mini", "fixed", "high")]
    [InlineData("another-api", "fixed", "high")]
    [InlineData(" ", "fixed", "high")]
    [InlineData(" ", null, null)]
    public async Task SubscriptionUsesOnlyItsOwnModelAsync(string apiModel, string? model, string? effort)
    {
        var settings = new Dictionary<string, string?>
        {
            ["SimpleAgent:Model"] = apiModel,
            ["SimpleAgent:TranscriptionModel"] = " ",
            ["SimpleAgent:ChatEndpoint"] = "http://[",
            ["SimpleAgent:TimeoutSeconds"] = "37"
        };
        if (model is not null)
        {
            settings["SimpleAgent:CodexModel"] = model;
            settings["SimpleAgent:CodexEffort"] = effort;
        }
        using var host = Composition.Build(Command.Parse(["chatgpt", "Hi"]),
            new MemoryConfigurationSource { InitialData = settings });
        await host.StartAsync();
        var provider = Assert.IsType<CodexProvider>(host.Services.GetRequiredService<IChatClient>());
        var options = host.Services.GetRequiredService<IOptions<OpenAiOptions>>().Value;
        Assert.Equal(model, provider.Model);
        Assert.Equal(effort, provider.Effort);
        Assert.Equal(TimeSpan.FromSeconds(37), provider.Timeout);
        var task = new AgentTask("Count", false, null, answerOnly: true).WithRemainingTurns(1);
        foreach (var request in new[] { task, DocumentReportTask() })
        {
            var metadata = ((IChatClient)provider).GetService<ChatClientMetadata>();
            var (_, chat) = await ResponsesRequestBuilder.BuildAsync(request, null, options, this,
                TimeProvider.System, default, null, metadata?.DefaultModelId);
            Assert.Equal(model, chat.ModelId);
            Assert.IsAssignableFrom<ChatResponseFormatJson>(chat.ResponseFormat);
        }
        provider.Model = "next";
        Assert.Equal(provider.Identity.Model, ((IChatClient)provider).GetService<ChatClientMetadata>()?.DefaultModelId);
    }

    [Theory]
    [InlineData("CodexModel", " ")]
    [InlineData("CodexEffort", " ")]
    [InlineData("CodexModel", "")]
    [InlineData("CodexEffort", "")]
    public async Task BlankSelectionFailsOnlyForSubscriptionAsync(string key, string value)
    {
        var settings = new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?>
            { ["SimpleAgent:" + key] = value, ["OPENAI_API_KEY"] = "mock" }
        };
        using var host = Composition.Build(Command.Parse(["chatgpt", "Hi"]), settings);
        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
        Assert.Contains(key, error.Message);
        using var api = Composition.Build(Command.Parse(["ask", "Hi"]), settings);
        await api.StartAsync();
    }

    [Theory]
    [InlineData(true, true, "Find the official standard", true, false)]
    [InlineData(true, true, "Read https://example.org/doc.html", false, true)]
    [InlineData(true, false, "Find the official standard", false, false)]
    [InlineData(false, true, "Find the official standard", true, true)]
    public async Task BackgroundSearchAvoidsGuessingPageUrlsAsync(bool codex, bool web, string question,
        bool search, bool reader)
    {
        var task = new AgentTask(question, web, null).ForBackgroundStep();
        var (_, options) = await ResponsesRequestBuilder.BuildAsync(task, null,
            new OpenAiOptions { UseCodex = codex }, this, TimeProvider.System, default, null);
        Assert.Equal(search, options.Tools!.OfType<HostedWebSearchTool>().Any());
        Assert.Equal(reader, options.Tools!.Any(tool => tool.Name == "read_web_page"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PlanHistoryStaysWithProviderAsync(bool apiFirst)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var options = Options.Create(new SessionOptions { SessionName = "same", DirectoryPath = root.FullName });
            string legacy = Path.Combine(root.FullName, "plan-v1-same.json");
            File.WriteAllText(legacy, "Unverified legacy history");
            using var output = new StringWriter();
            var handler = new ScriptedHandler("""
                {"id":"resp_end","status":"completed","object":"response","model":"gpt-5.4-mini",
                 "output":[{"type":"message","role":"assistant","id":"msg_a","status":"completed",
                 "content":[{"type":"output_text","text":"ApiReply","annotations":[]}]}]}
                """);
            var settings = new MemoryConfigurationSource
            {
                InitialData = new Dictionary<string, string?> { ["OPENAI_API_KEY"] = "mock" }
            };
            async Task RunAsync(string[] args)
            {
                var command = Command.Parse(args);
                using var host = Composition.Build(command, settings, services =>
                {
                    services.AddSingleton(options);
                    services.AddSingleton<IModelConnection>(_ => new ModelConnection(handler));
                }, () => Reply(Decision("__final_answer__", "{}", "BravoPlan"), output));
                await host.StartAsync();
                var planner = host.Services.GetRequiredService<IPlanRunner>();
                await planner.PlanAsync(command.Question, default);
                Assert.Equal("Unverified legacy history", File.ReadAllText(legacy));
                await host.StopAsync();
            }
            if (!apiFirst)
            {
                await RunAsync(["chatgpt", "plan", "--session", "same", "PrivateCodexPlan"]);
                await RunAsync(["plan", "--session", "same", "ApiFollowup"]);
                Assert.DoesNotContain("PrivateCodexPlan", Assert.Single(handler.Requests).GetRawText());
                return;
            }
            await RunAsync(["plan", "--session", "same", "PrivateAlphaPlan"]);
            await RunAsync(["chatgpt", "plan", "--session", "same", "BravoFollowup"]);
            Assert.Contains("BravoFollowup", output.ToString());
            Assert.DoesNotContain("PrivateAlphaPlan", output.ToString());
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task NamedPlansStayWithTheirAccountEvenIfLoginChangesAfterOpeningAsync()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            const string first = "a@example.org";
            const string second = "b@example.org";
            using var output = new StringWriter();
            async Task PlanAsync(string owner, string question, string? changed = null)
            {
                output.GetStringBuilder().Clear();
                var command = Command.Parse(["chatgpt", "plan", "--session", "same", question]);
                int connections = 0;
                using var host = Composition.Build(command, new MemoryConfigurationSource(), services =>
                    services.AddSingleton(Options.Create(new SessionOptions
                    {
                        SessionName = command.SessionName,
                        DirectoryPath = root.FullName
                    })), () => Reply(Decision("__final_answer__", "{}", "Finished"), output,
                        email: ++connections == 1 ? owner : changed ?? owner));
                await host.StartAsync();
                await host.Services.GetRequiredService<IPlanRunner>().PlanAsync(question, default);
                await host.StopAsync();
            }

            await PlanAsync(first, "AlphaPlan");
            await PlanAsync(second, "BravoPlan");
            Assert.DoesNotContain("AlphaPlan", output.ToString());
            Assert.Contains("BravoPlan", output.ToString());
            await Assert.ThrowsAsync<AccountChangedException>(() => PlanAsync(first, "BlockedPlan", second));
            Assert.DoesNotContain("turn/start", output.ToString());
            await PlanAsync(first, "ContinueAlpha");
            Assert.Contains("AlphaPlan", output.ToString());
            Assert.DoesNotContain("BravoPlan", output.ToString());
            Assert.DoesNotContain("BlockedPlan", output.ToString());
            var files = root.GetFiles("*.json", SearchOption.AllDirectories);
            Assert.Equal(2, files.Length);
            Assert.All(files, file => Assert.DoesNotContain("@example.org", file.FullName));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task CheckpointPinsTheDefaultModelBeforeTheFirstTurnAsync()
    {
        using var output = new StringWriter();
        const string catalog = """
            {"id":1,"result":{}}
            {"id":2,"result":{"account":{"type":"chatgpt","email":"a@example.org","planType":"plus"}}}
            {"id":3,"result":{"data":[{"model":"selected","displayName":"Selected","isDefault":true}]}}
            """;
        int connections = 0;
        using var provider = new CodexProvider(Defaults, () => ++connections == 1
            ? new CodexChat(new StringReader(catalog), output) : Reply("Done", output))
        { Checkpoint = true };
        var identity = await provider.ResolveIdentityAsync(default);
        Assert.Equal("selected", identity.Model);
        Assert.DoesNotContain("turn/start", output.ToString());
        await provider.GetResponseAsync([new ChatMessage(ChatRole.User, "Hello")]);
        Assert.Contains("\"model\":\"selected\"", output.ToString());
    }

    [Fact]
    public async Task CheckpointRequiresTheSameCodexAccountAndModelButIgnoresTheApiModelAsync()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var output = new StringWriter();
            Task<int> RunAsync(string model, bool resume, string email = "a@example.org")
            {
                output.GetStringBuilder().Clear();
                string[] args = resume ? ["chatgpt", "--no-web", "--resume", "check", "Compute"]
                    : ["chatgpt", "--no-web", "--checkpoint", "check", "--pause-after", "1", "Compute"];
                string decision = resume ? Decision("__final_answer__", "{}", "42")
                    : Decision("calculator", """{"operation":"multiply","left":6,"right":7}""", "");
                var settings = new MemoryConfigurationSource
                {
                    InitialData = new Dictionary<string, string?>
                    {
                        ["SimpleAgent:CodexModel"] = model,
                        ["SimpleAgent:Model"] = resume ? "changed-api" : "original-api"
                    }
                };
                return Program.RunAsync(args, command => Composition.Build(command, settings, services =>
                    services.Configure<JournalOptions>(options => options.Root = root.FullName),
                    () => Reply(decision, output, email: email)));
            }
            Assert.Equal(3, await RunAsync("first", false));
            Assert.DoesNotContain("a@example.org", File.ReadAllText(Path.Combine(root.FullName, "codex-check.json")));
            Assert.Equal(1, await RunAsync("other", true));
            Assert.DoesNotContain("thread/resume", output.ToString());
            Assert.DoesNotContain("turn/start", output.ToString());
            Assert.Equal(1, await RunAsync("first", true, "b@example.org"));
            Assert.DoesNotContain("thread/resume", output.ToString());
            Assert.DoesNotContain("turn/start", output.ToString());
            Assert.Equal(0, await RunAsync("first", true));
            Assert.Contains("thread/resume", output.ToString());
            Assert.Contains("turn/start", output.ToString());
            Assert.Equal(1, await RunAsync("first", true, "b@example.org"));
            Assert.Equal(0, await RunAsync("first", true));
            Assert.DoesNotContain("turn/start", output.ToString());
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task LiveSearchUsesLowContextAndCountsEveryActionAsync()
    {
        using var output = new StringWriter();
        var provider = new CodexProvider(Defaults, () => Reply("Verified", output, true));
        var options = new ChatOptions { Tools = [new HostedWebSearchTool()] };
        var response = await provider.GetResponseAsync([new ChatMessage(ChatRole.User, "Find a standard")], options);
        var config = output.ToString();
        Assert.Contains("\"web_search\":\"live\"", config);
        Assert.Contains("\"context_size\":\"low\"", config);
        var turn = Assert.IsType<SimpleAgent.Models.Turns.ModelTurn>(response.RawRepresentation);
        Assert.Equal(2, turn.SearchStatuses.Length);
        Assert.Equal(7L, response.Usage?.TotalTokenCount);
    }

    [Fact]
    public void BackgroundStepsKeepToolsAndSkillsWithoutDesktopWidgets()
    {
        var file = Attachment.FromUtf8("shift.txt", "Berlin"u8);
        var chat = AgentTask.ForChat("Calculate the shift", [file], null).WithSkill("Check time zones.");
        var step = chat.ForBackgroundStep().SelectFile(1);
        var full = AgentInstructions.InstructionsFor(chat, null, false);
        var compact = AgentInstructions.InstructionsFor(step, null, false);
        Assert.Contains("desktop widgets", full);
        Assert.DoesNotContain("desktop widgets", compact);
        Assert.Contains("Check time zones.", compact);
        Assert.Contains("date_math", compact);
        Assert.Equal(chat.Tools.ToArray(), step.Tools.ToArray());
        Assert.True(compact.Length < full.Length / 2);
    }

    [Fact]
    public async Task CodexPreservesUnicodeAndReportsFullUsageAsync()
    {
        using var output = new StringWriter();
        var provider = new CodexProvider(Defaults, () => Reply("ok", output));
        const string text = "Смена в Берлине: \"ночь\"\n23 ÷ 5";
        var response = await provider.GetResponseAsync([new ChatMessage(ChatRole.User, text)]);
        Assert.Equal(7L, response.Usage?.TotalTokenCount);
        var calls = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
        JsonElement Args(string method) => calls.Single(c => c.GetProperty("method").GetString() == method)
            .GetProperty("params");
        var config = Args("thread/start").GetProperty("config");
        Assert.False(config.GetProperty("skills").GetProperty("include_instructions").GetBoolean());
        Assert.False(config.GetProperty("features").GetProperty("shell_tool").GetBoolean());
        var prompt = Args("turn/start").GetProperty("input")[0].GetProperty("text").GetString()!;
        Assert.Contains("Смена в Берлине", prompt);
        var history = JsonSerializer.Deserialize<JsonElement>(prompt).GetProperty("history");
        Assert.Equal(text, history[0].GetProperty("content").GetProperty("text").GetString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task PlannerSeesOnlyBudgetedExecutionToolsAsync(int used)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var limits = new WorkOptions { Root = root.FullName, MaxTools = 1 };
            using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
                .AddSingleton(Options.Create(limits))).BuildServiceProvider();
            var repository = storeServices.GetRequiredService<IWorkRepository>();
            var leases = storeServices.GetRequiredService<IWorkLease>();
            using var lease = leases.Acquire("test");
            var item = repository.Create(new WorkItem
            {
                Name = "test",
                Goal = "Convert a temperature",
                Model = "m",
                Provider = "fixture",
                Limits = limits,
                State = WorkState.Planning,
                Tools = used
            });
            using var output = new StringWriter();
            var provider = new CodexProvider(Defaults, () => Reply("""{"steps":["Convert"]}""", output));
            using var planner = new PlanningChatClient(provider, Options.Create(new OpenAiOptions { UseCodex = true }));
            await WorkPlanner.PlanAsync(planner, new WorkExecution(repository, item, null), default);
            var turn = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => JsonSerializer.Deserialize<JsonElement>(line))
                .Single(line => line.GetProperty("method").GetString() == "turn/start");
            var input = turn.GetProperty("params").GetProperty("input")[0].GetProperty("text").GetString();
            var prompt = JsonSerializer.Deserialize<JsonElement>(input!);
            Assert.Empty(prompt.GetProperty("functions").EnumerateArray());
            var context = JsonSerializer.Deserialize<JsonElement>(
                prompt.GetProperty("history")[1].GetProperty("content").GetProperty("text").GetString()!);
            var tools = context.GetProperty("executionTools").Deserialize<string[]>();
            Assert.Equal(used == 0 ? new AgentTask(item.Goal, false,
                null).Tools.ToArray() : Array.Empty<string>(), tools);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task BackgroundTasksUseSubscriptionWithoutApiCredentialsAsync()
    {
        var command = Command.Parse(["chatgpt", "task", "resume", "example"]);
        Assert.True(command.Subscription);
        Assert.True(command.Work?.Live);
        var provider = new CodexProvider(Defaults);
        using var host = AgentHost.DesktopTasks(this, provider);
        await host.StartAsync();
        try
        {
            Assert.Empty(host.Services.GetRequiredService<IOptions<OpenAiOptions>>().Value.ApiKey);
            Assert.Same(provider, host.Services.GetRequiredService<IChatClient>());
            Assert.NotNull(host.Services.GetRequiredService<IWorkEngine>());
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task DesktopAgentExecutesExternalToolAndKeepsFollowUpHistoryAsync()
    {
        using var output = new StringWriter();
        var decisions = new Queue<string>([
            Decision("lookup", "{}", ""),
            Decision("__final_answer__", "{}", "The result is remote."),
            Decision("__final_answer__", "{}", "Still remote.")
        ]);
        var provider = new CodexProvider(Defaults, () => Reply(decisions.Dequeue(), output))
        { Model = "other", Effort = "high" };
        using var host = AgentHost.Desktop(new Scenario(), this, null, provider);
        await host.StartAsync();
        try
        {
            var options = host.Services.GetRequiredService<IOptions<OpenAiOptions>>().Value;
            Assert.Empty(options.ApiKey);
            Assert.True(options.UseCodex);
            Assert.Same(provider, host.Services.GetRequiredService<IChatClient>());
            var runner = host.Services.GetRequiredService<IAgentRunner>();
            var tools = new RecordingExternalTools("lookup");
            var task = AgentTask.ForChat("Use lookup", [], null).WithExternalTools(tools.Definitions);
            var first = await runner.RunAsync(task, default, tools);
            Assert.Equal("The result is remote.", first.Answer);
            Assert.Single(tools.Calls);
            var next = AgentTask.ForChat("Repeat", [], first.ResearchResponse);
            var followUp = await runner.RunAsync(next, default);
            Assert.Equal("Still remote.", followUp.Answer);
            var requests = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => JsonSerializer.Deserialize<JsonElement>(line))
                .Where(line => line.GetProperty("method").GetString() == "turn/start")
                .Select(line => line.GetProperty("params")).ToArray();
            Assert.Equal(3, requests.Length);
            Assert.All(requests, request =>
            {
                Assert.Equal("other", request.GetProperty("model").GetString());
                Assert.Equal("high", request.GetProperty("effort").GetString());
            });
            Assert.Contains("remote", requests[1].GetProperty("input")[0].GetProperty("text").GetString());
            Assert.Contains("Use lookup", requests[2].GetProperty("input")[0].GetProperty("text").GetString());
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Theory]
    [InlineData("""{"action":"__final_answer__","action":"read","arguments":"{}","answer":"ok"}""")]
    [InlineData("""{"action":"read","arguments":"{\"x\":1,\"x\":2}","answer":"ok"}""")]
    public async Task RejectsAmbiguousDecisionsBeforeIssuingACallAsync(string decision)
    {
        using var output = new StringWriter();
        using var provider = new CodexProvider(Defaults, () => Reply(decision, output));
        var options = new ChatOptions { Tools = [AIFunctionFactory.Create((int x) => x, "read")] };
        await Assert.ThrowsAnyAsync<JsonException>(() => provider.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Read")], options, default));
    }

    [Fact]
    public async Task UnadvertisedToolsCannotExecuteAsync()
    {
        using var output = new StringWriter();
        var provider = new CodexProvider(Defaults, () => Reply(Decision("unknown", "{}", ""), output));
        using var host = AgentHost.Desktop(new Scenario(), this, null, provider);
        var client = host.Services.GetRequiredService<IModelClient>();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            client.SendAsync(new AgentTask("Hello", false, null), null, default));
        Assert.Contains("\"web_search\":\"disabled\"", output.ToString());
    }

    [Fact]
    public void ChatGptUsesExistingCliOptions()
    {
        var command = Command.Parse(["chatgpt", "Count", "--file", "x.csv", "--workflow", "--no-web"]);
        Assert.True(command.Subscription);
        Assert.True(command.Workflow);
        Assert.Equal("x.csv", command.File);
        Assert.False(command.Web);
        Assert.False(Command.Parse(["ask", "Hello"]).Subscription);
        Assert.True(Command.Parse(["chatgpt", "plan", "Trip"]).Plan);
    }

    [Fact]
    public async Task DesktopAgentReadsAttachedTextAndIncludesSkillAsync()
    {
        using var output = new StringWriter();
        var decisions = new Queue<string>([
            Decision("read_file", "{}", ""),
            Decision("__final_answer__", "{}", "The code is ABC321.")
        ]);
        var provider = new CodexProvider(Defaults, () => Reply(decisions.Dequeue(), output));
        using var host = AgentHost.Desktop(new Scenario(), this, null, provider);
        var task = AgentTask.ForChat("Read the code from the attachment.",
            [Attachment.FromUtf8("sample.txt", "Code ABC321"u8)], null).WithSkill("Include the code verbatim.");
        var result = await host.Services.GetRequiredService<IAgentRunner>().RunAsync(task, default);
        Assert.Equal("read_file", Assert.Single(result.Executions).Call.Name);
        Assert.Contains("ABC321", result.Answer);
        Assert.Contains("Code ABC321", output.ToString());
        Assert.Contains("Include the code verbatim.", output.ToString());
    }

    [Fact]
    public async Task SubscriptionEvaluationsEnforceTheirRequestBudgetAsync()
    {
        using var output = new StringWriter();
        var provider = new CodexProvider(Defaults, () => Reply("OK", output)) { RequestLimit = 1 };
        ChatMessage[] messages = [new(ChatRole.User, "Hello")];
        Assert.Equal("OK", (await provider.GetResponseAsync(messages)).Text);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetResponseAsync(messages));
        Assert.Contains("budget exhausted", error.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AChangedThreadCannotReceiveTheNextTurnAsync(bool checkpoint)
    {
        using var output = new StringWriter();
        using var chat = Reply("OK", output);
        var previous = CodexChat.BindThread("a@example.org", Guid.NewGuid().ToString());
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            chat.SendAsync("Private question", default, persist: true, previous: previous, checkpoint: checkpoint));
        Assert.Contains("thread/resume", output.ToString());
        Assert.DoesNotContain("turn/start", output.ToString());
        Assert.DoesNotContain("Private question", output.ToString());
        Assert.Null(chat.ThreadReference);
    }

    [Fact]
    public async Task NamedThreadResumesWithNewInstructionsAsync()
    {
        using var output = new StringWriter();
        var provider = new CodexProvider(Defaults, () => Reply("OK", output));
        const string previous = "d88439ac-1f91-4c93-bdba-30a412545456";
        await provider.GetResponseAsync([new ChatMessage(ChatRole.User, "Hello")], new ChatOptions
        {
            ConversationId = CodexChat.BindThread("a@example.org", previous),
            Instructions = "Current guidance",
            AdditionalProperties = new() { ["codex.persist"] = true }
        });
        Assert.Contains("thread/resume", output.ToString());
        Assert.Contains(previous, output.ToString());
        Assert.Contains("Current guidance", output.ToString());
    }

    [Fact]
    public async Task MemoryAndKnowledgeReachTheSameCodexTurnAsync()
    {
        using var output = new StringWriter();
        var provider = new CodexProvider(Defaults, () => Reply(Decision("__final_answer__", "{}", "Ready"), output));
        var client = new ResponsesClient(provider, Options.Create(new OpenAiOptions { UseCodex = true }),
            this, TimeProvider.System, this);
        var file = Attachment.FromUtf8("notes.txt", "Florence launch date: December"u8);
        var task = AgentTask.ForChat("Florence launch date", [file], null)
            .WithKnowledge(new KnowledgeBase([file]), default);
        await client.SendAsync(task, null, default);
        Assert.Contains("Remembered project Florence", output.ToString());
        Assert.Contains("Florence launch date: December", output.ToString());
    }

    [Fact]
    public async Task DocumentLookupKeepsStructuredAnswerAlongsideToolsAsync()
    {
        using var output = new StringWriter();
        var facts = new { facts = new[] { "December" }, question = "", conflict = "", needsLookup = false };
        var decision = JsonSerializer.Serialize(new { action = "__final_answer__", arguments = "{}", answer = facts });
        var provider = new CodexProvider(Defaults, () => Reply(decision, output));
        var client = new ResponsesClient(provider, Options.Create(new OpenAiOptions { UseCodex = true }),
            this, TimeProvider.System);
        var file = Attachment.FromUtf8("notes.txt", "Launch in December"u8);
        var turn = await client.SendAsync(AgentTask.ForExtraction("When?", file), null, default);
        Assert.Contains("needsLookup", output.ToString());
        Assert.Equal(JsonSerializer.Serialize(facts), turn.Answer);
    }

    [Fact]
    public async Task SavedTasksResumeOnlyWithTheirProviderAndModelAsync()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var output = new StringWriter();
            int chats = 0;
            CodexProvider Codex(string? model) => new(Defaults, () =>
            {
                chats++;
                return Reply("""{"steps":["Convert"]}""", output);
            })
            { Model = model };
            async Task<WorkItem> RunAsync(Microsoft.Extensions.Hosting.IHost host,
                Func<IWorkEngine, Task<WorkItem>> action)
            {
                await host.StartAsync();
                try
                {
                    return await action(host.Services.GetRequiredService<IWorkEngine>());
                }
                finally
                {
                    await host.StopAsync();
                }
            }

            using (var host = WorkFixture.Create(root.FullName, new ScriptedHandler(), codex: Codex("other")))
            {
                var item = await RunAsync(host, e => e.StartAsync("codex", "Convert", [], false, true, null, default));
                Assert.Equal(("codex", "other", WorkState.Paused), (item.Provider, item.Model, item.State));
            }
            var api = new ScriptedHandler(WorkFixture.PLAN);
            using (var host = WorkFixture.Create(root.FullName, api))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    RunAsync(host, e => e.ContinueAsync("codex", false, null, default)));
                Assert.Empty(api.Requests);
            }
            using (var host = WorkFixture.Create(root.FullName, api))
            {
                await RunAsync(host, e => e.StartAsync("api", "Convert", [], false, true, null, default));
            }
            int planned = chats;
            foreach (var (name, model) in new[] { ("api", "other"), ("codex", "default") })
            {
                using var host = WorkFixture.Create(root.FullName, new ScriptedHandler(), codex: Codex(model));
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    RunAsync(host, e => e.ContinueAsync(name, false, null, default)));
            }
            Assert.Equal(planned, chats);
            using (var host = WorkFixture.Create(root.FullName, new ScriptedHandler(), codex: Codex("other")))
            {
                var resumed = await RunAsync(host, e => e.ReplanAsync("codex", null, default));
                Assert.Equal(WorkState.Paused, resumed.State);
            }
            Assert.Equal(planned + 2, chats);
            Assert.Single(api.Requests);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EvaluationAnswerIsDecodedOnceThroughLocalHistoryAsync(bool search)
    {
        using var output = new StringWriter();
        const string envelope = """{"answer":"42"}""";
        var options = Options.Create(new OpenAiOptions { UseCodex = true });
        var evaluation = new ResponsesClient(
            new CodexProvider(Defaults, () => Reply(envelope, output, search)), options,
            this, TimeProvider.System);
        var turn = await evaluation.SendAsync(
            new AgentTask("How many?", false, null, answerOnly: true).WithRemainingTurns(1), null, default);
        Assert.Equal("42", turn.Answer);
        Assert.Contains("outputSchema", output.ToString());
        var chat = new ResponsesClient(new CodexProvider(Defaults, () => Reply(envelope, output, search)), options,
            this, TimeProvider.System);
        var ordinary = await chat.SendAsync(new AgentTask("How many?", false,
            null).WithRemainingTurns(1), null, default);
        Assert.Equal(envelope, ordinary.Answer);
    }

    [Fact]
    public async Task LegacyTaskRequiresExplicitBindingAsync()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var output = new StringWriter();
            using var provider = new CodexProvider(Defaults, () => Reply("", output));
            using var host = WorkFixture.Create(root.FullName, new ScriptedHandler(), codex: provider);
            await host.StartAsync();
            var store = host.Services.GetRequiredService<IWorkStore>();
            var repository = host.Services.GetRequiredService<IWorkRepository>();
            var engine = host.Services.GetRequiredService<IWorkEngine>();
            repository.Create(new WorkItem
            {
                Name = "old",
                Goal = "Private",
                Model = provider.Identity.Model,
                Provider = provider.Identity.Provider,
                Limits = new WorkOptions(),
                Steps = ["Read"],
                State = WorkState.Paused
            });
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                engine.ContinueAsync("old", false, null, default));
            Assert.Throws<ArgumentException>(() => WorkCommand.Parse(["bind-account", "old"]));
            await WorkCommand.Parse(["bind-account", "old", "--confirm"]).ExecuteAsync(host.Services, default);
            Assert.Equal(ProviderIdentity.AccountKey("a@example.org"), store.Get("old").AccountId);
            await Assert.ThrowsAsync<InvalidOperationException>(() => engine.BindAccountAsync("old", default));
            Assert.DoesNotContain("turn/start", output.ToString());
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task OnlyTheMatchingWorkerClaimsASubscriptionScheduleAsync()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var output = new StringWriter();
            var replies = new Queue<string>([
                """{"steps":["Convert"]}""",
                Decision("__final_answer__", "{}", "Finished")
            ]);
            int connections = 0;
            var provider = new CodexProvider(Defaults,
                () => Reply(++connections is 2 or 5 ? replies.Dequeue() : "", output))
            { Model = "other" };
            using var subscription = WorkFixture.Create(root.FullName, new ScriptedHandler(), codex: provider);
            await subscription.StartAsync();
            var store = subscription.Services.GetRequiredService<IWorkStore>();
            var engine = subscription.Services.GetRequiredService<IWorkEngine>();
            await engine.StartAsync("subscription", "Convert", [], false, true, null, default);
            store.Schedule(new WorkSchedule("subscription", DateTimeOffset.UtcNow.AddMinutes(-1), "once", 1));

            var apiTransport = new ScriptedHandler();
            using var api = WorkFixture.Create(root.FullName, apiTransport);
            using var apiWorker = ActivatorUtilities.CreateInstance<ScheduleWorker>(api.Services, TimeProvider.System);
            Assert.False(await apiWorker.DispatchAsync(default));
            Assert.Empty(apiTransport.Requests);
            Assert.Single(store.Schedules());

            using var other = WorkFixture.Create(root.FullName, new ScriptedHandler(),
                codex: new CodexProvider(Defaults));
            using var otherWorker = ActivatorUtilities.CreateInstance<ScheduleWorker>(other.Services,
                TimeProvider.System);
            Assert.False(await otherWorker.DispatchAsync(default));
            Assert.Single(store.Schedules());

            using var foreignOutput = new StringWriter();
            using var foreign = WorkFixture.Create(root.FullName, new ScriptedHandler(), codex:
                new CodexProvider(Defaults, () => Reply("", foreignOutput,
                    email: "b@example.org"))
                { Model = "other" });
            await foreign.StartAsync();
            using var foreignWorker = ActivatorUtilities.CreateInstance<ScheduleWorker>(
                foreign.Services, TimeProvider.System);
            Assert.False(await foreignWorker.DispatchAsync(default));
            Assert.Single(store.Schedules());
            Assert.Single(store.List());
            var foreignEngine = foreign.Services.GetRequiredService<IWorkEngine>();
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                foreignEngine.ContinueAsync("subscription", false, null, default));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                foreignEngine.ReplanAsync("subscription", null, default));
            Assert.DoesNotContain("turn/start", foreignOutput.ToString());
            Assert.DoesNotContain("Convert", foreignOutput.ToString());

            using var worker = ActivatorUtilities.CreateInstance<ScheduleWorker>(subscription.Services,
                TimeProvider.System);
            Assert.True(await worker.DispatchAsync(default));
            Assert.Empty(store.Schedules());
            var copy = Assert.Single(store.List(), entry => entry.ScheduledBy == "subscription");
            Assert.Equal(WorkState.Completed, copy.State);
            Assert.Equal(ProviderIdentity.AccountKey("a@example.org"), copy.AccountId);
            Assert.Equal("Finished", Assert.Single(copy.Results));
            Assert.Empty(replies);
            await subscription.StopAsync();
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CodexUsesTheSameDocumentReportFormatAsResponsesAsync(bool persist)
    {
        using var output = new StringWriter();
        const string report = """
            {"action":"__final_answer__","arguments":"{}","answer":{"result":"Sofia","first":"A1","second":"B2"}}
            """;
        var client = new ResponsesClient(new CodexProvider(Defaults, () => Reply(report, output)),
            Options.Create(new OpenAiOptions { UseCodex = true, PersistCodex = persist }), this, TimeProvider.System);
        var task = DocumentReportTask();
        Assert.Equal("Result:", task.ReportPrefix);

        var turn = await client.SendAsync(task, null, default);
        Assert.Equal("Result: Sofia\nA1\nB2", turn.Answer);
        Assert.Contains("outputSchema", output.ToString());
        Assert.Contains("answer value alone in result", output.ToString());
    }

    [Fact]
    public async Task InvalidCodexDocumentReportKeepsFailedUsageAsync()
    {
        using var output = new StringWriter();
        var client = new ResponsesClient(
            new CodexProvider(Defaults, () => Reply(Decision("__final_answer__", "{}", "{}"), output)),
            Options.Create(new OpenAiOptions { UseCodex = true }), this, TimeProvider.System);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            client.SendAsync(DocumentReportTask(), null, default));
        Assert.Equal(new FailedUsage(7, null, null), error.Data[typeof(FailedUsage)]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnownedCheckpointCannotResumeAsync(bool legacy)
    {
        using var output = new StringWriter();
        using var chat = Reply("Unexpected response", output);
        string id = Guid.NewGuid().ToString("D");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => chat.SendAsync("Resume", default,
            persist: true, previous: legacy ? id : CodexChat.BindThread("different@example.org",
                id), checkpoint: true));
        Assert.Contains("signed-in ChatGPT account", error.Message);
        Assert.DoesNotContain("thread/resume", output.ToString());
        Assert.DoesNotContain("thread/start", output.ToString());
    }

    [Fact]
    public void ForgettingTheCodexThreadKeepsTheNamedApiSession()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var options = Options.Create(new SessionOptions
            {
                SessionName = "research",
                DirectoryPath = root.FullName
            });
            var api = new ConversationStore(options);
            var codex = new ConversationStore(options, true);
            api.Save(new SimpleAgent.Models.Turns.ResponseId("resp_api"));
            codex.Save(new SimpleAgent.Models.Turns.ResponseId("thread-old"));
            codex.Reset();
            Assert.Null(codex.Load());
            Assert.Equal("resp_api", api.Load()?.Value);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task ImagesAndReviewSchemasReachCodexWithoutEnablingSearchAsync()
    {
        using var output = new StringWriter();
        var provider = new CodexProvider(Defaults, () => Reply("{}", output));
        var schema = JsonSerializer.SerializeToElement(new { type = "object" });
        var options = new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(schema, "review") };
        var image = new DataContent(new byte[] { 1, 2, 3 }, "image/jpeg");
        await provider.GetResponseAsync([new ChatMessage(ChatRole.User, [image])], options);
        Assert.Contains("data:image/jpeg;base64,AQID", output.ToString());
        Assert.Contains("\"outputSchema\":{\"type\":\"object\"}", output.ToString());
        Assert.Contains("\"web_search\":\"disabled\"", output.ToString());
    }

    private static IOptions<CodexOptions> Defaults => Options.Create(new CodexOptions());

    private static string Decision(string action, string arguments, string answer) =>
        JsonSerializer.Serialize(new { action, arguments, answer });

    private static AgentTask DocumentReportTask() => AgentTask.ForChat(
        "Return three lines: Result: <name>, exact line from first.txt and exact line from second.txt.",
        [Attachment.FromUtf8("first.txt", "A1"u8), Attachment.FromUtf8("second.txt", "B2"u8)], null).WithDirectReport();

    private static CodexChat Reply(string response, TextWriter output, bool search = false,
        string email = "a@example.org")
    {
        const string start = """
            {"id":1,"result":{}}
            {"id":2,"result":{"account":{"type":"chatgpt","email":"a@example.org","planType":"plus"}}}
            {"id":3,"result":{"thread":{"id":"d88439ac-1f91-4c93-bdba-30a412545456"}}}
            {"id":4,"result":{}}
            {"method":"thread/tokenUsage/updated","params":{"tokenUsage":{
            """ + """
            "total":{"totalTokens":7},"last":{"totalTokens":7}}}}
            """;
        string item = JsonSerializer.Serialize(new
        {
            method = "item/completed",
            @params = new { item = new { type = "agentMessage", text = response } }
        });
        const string end = """{"method":"turn/completed","params":{"turn":{"status":"completed"}}}""";
        const string action = """{"method":"item/completed","params":{"item":{"type":"webSearch"}}}""";
        string events = search ? action + "\n" + action + "\n" : "";
        var messages = start.Replace("a@example.org", email) + "\n" + events + item + "\n" + end;
        return new CodexChat(new StringReader(messages), output);
    }
}
