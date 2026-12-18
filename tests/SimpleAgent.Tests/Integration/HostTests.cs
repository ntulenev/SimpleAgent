using System.Text.Json;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Turns;
using SimpleAgent.OpenAI;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class HostTests
{
    [Fact]
    [Trait("Category", "Architecture")]
    public void FixturesRespectCliAndAgentRegistrations()
    {
        using var host = Composition.Build(Command.Parse(["ask", "Hello"]), new MemoryConfigurationSource(), services =>
        {
            Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IAgentRunner));
            Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(ITaskSession));
            SharedRegistrationTests.CheckRegistrations(services);
        });
    }

    [Fact]
    public void OfflineResetDoesNotRequireModelCredentials()
    {
        using var host = Composition.Build(Command.Parse(["ask", "Hello"]), new MemoryConfigurationSource());
        var store = host.Services.GetRequiredService<IConversationStore>();
        store.Reset();
        Assert.Null(store.Load());
    }

    [Fact]
    public void RemotePlaintextTelemetryIsRejectedBeforeExport()
    {
        var config = new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?> { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://example.org" }
        };
        Assert.Throws<ArgumentException>(() => Composition.Build(Command.Parse(["demo"]), config));
    }

    [Fact]
    public void DesktopReusesItsObserversWithoutRegisteringTerminalServices()
    {
        var observer = new Scenario();
        var progress = new DiagnosticEvents();
        using var host = AgentHost.Desktop(observer, progress);
        Assert.Same(observer, host.Services.GetRequiredService<IRunObserver>());
        Assert.Same(progress, host.Services.GetRequiredService<IResponseProgress>());
        Assert.Null(host.Services.GetService<ITaskSession>());
    }

    [Fact]
    public async Task EvaluationEntryPointReadsJsonLinesAndWritesTheObservedUsageAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var input = Path.Combine(directory.FullName, "metadata.jsonl");
            var output = Path.Combine(directory.FullName, "submission.jsonl");
            var report = Path.Combine(directory.FullName, "report.jsonl");
            await File.WriteAllTextAsync(input, """{"task_id":"sample","Question":"Two plus two?"}""");
            var model = new ScriptedHandler(Complete("answer", Message("4")));
            var exitCode = await RunAsync(["eval", "gaia", "--no-web", "--dataset", input, "--output", output,
                "--report", report, "--plain"], model);
            Assert.Equal(0, exitCode);
            Assert.Single(model.Requests);
            using var submitted = JsonDocument.Parse(await File.ReadAllTextAsync(output));
            Assert.Equal("4", submitted.RootElement.GetProperty("model_answer").GetString());
            using var metrics = JsonDocument.Parse(await File.ReadAllTextAsync(report));
            Assert.Equal(7, metrics.RootElement.GetProperty("response_tokens").GetInt32());
            Assert.Equal(1, metrics.RootElement.GetProperty("model_turns").GetInt32());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task AskExportsOnlyToTheSuppliedDestinationThroughTheRegisteredWriterAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var output = Path.Combine(directory.FullName, "answer.md");
            var model = new ScriptedHandler(Complete("tool", Call("a", "write_report", """{"markdown":"# OK"}""")),
                Complete("finish", Message("Done")));
            Assert.Equal(0, await RunAsync(["ask", "Save", "--plain", "--no-web",
                "--out", output, "--clarify"], model));
            Assert.Equal("# OK", (await File.ReadAllTextAsync(output)).Trim());
            Assert.Equal(2, model.Requests.Count);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task AskWithoutExportReturnsACorrelatedErrorAndContinuesAsync()
    {
        var model = new ScriptedHandler(Complete("tool", Call("save", "write_report", """{"markdown":"# OK"}""")),
            Complete("finish", Message("No export requested.")));

        Assert.Equal(0, await RunAsync(["ask", "Summarize", "--plain", "--no-web"], model));

        var output = model.Requests[1].GetProperty("input")[0];
        Assert.Equal("save", output.GetProperty("call_id").GetString());
        Assert.Contains("disabled", output.GetProperty("output").GetString());
    }

    [Fact]
    public async Task DesktopDiscoveryRejectsUnavailableCallsBeforeReachingTheServerAsync()
    {
        await using var server = new McpFixture();
        var file = Path.GetTempFileName();
        try
        {
            var settings = new
            {
                mcpServers = new
                {
                    orders = new
                    {
                        url = server.Url,
                        tools = new[] { "echo.order" }
                    }
                }
            };
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(settings));
            await using var session = await AgentHost.ConnectAsync(file, default);
            var legacy = session.ConnectedServers;
            legacy["orders"][0] = "changed";
            Assert.Equal("echo.order", Assert.Single(session.ServerTools["orders"]));
            Assert.NotSame(legacy, session.ConnectedServers);
            Assert.False(session.Definitions is List<SimpleAgent.Models.Tools.ExternalToolDefinition>);
            Assert.Equal(["echo.order"], session.ConnectedServers["orders"]);
            var name = Assert.Single(session.Definitions).Name;
            Assert.NotNull((await session.ExecuteAsync(new FunctionCall(new("a"), name, "null"), default)).Error);
            Assert.NotNull((await session.ExecuteAsync(new FunctionCall(new("b"), "unknown", "{}"), default)).Error);
            Assert.Empty(server.Calls);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("""{"question":1}""")]
    [InlineData("""{"question":" "}""")]
    [InlineData("""{"question":"first\nsecond"}""")]
    public void InvalidClarificationsDoNotReachTheUser(string input) =>
        Assert.Null(InteractionText.ReadQuestion(input));

    private static Task<int> RunAsync(string[] args, HttpMessageHandler model)
    {
        var source = new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?> { ["OPENAI_API_KEY"] = "fixture" }
        };
        return Program.RunAsync(args, command => Composition.Build(command, source, services =>
            services.AddSingleton<IModelConnection>(_ => new ModelConnection(model))));
    }
}
