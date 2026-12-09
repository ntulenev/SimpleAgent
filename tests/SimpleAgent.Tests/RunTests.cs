using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SimpleAgent.Demo;
using SimpleAgent.Logic;
using SimpleAgent.Hosting;
using SimpleAgent.OpenAI;
using SimpleAgent.Terminal;
using Spectre.Console;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class RunTests
{
    [Fact]
    public async Task OfflineReplayCompletesUsingTheCalculatorAsync()
    {
        using var session = new Session(new ReplayHandler(false));
        await session.ConsoleSession.RunAsync(Command.Parse(["demo"]), default);

        string trace = session.Output.ToString();
        Assert.Contains("OFFLINE REPLAY", trace);
        Assert.Contains("Searching the web", trace);
        Assert.Contains("Result  24", trace);
        Assert.Contains("Calculator  2 × 12 = 24", trace);
        Assert.Contains("Source  Mars Moons", trace);
        Assert.Contains("2 model turns", trace);
        Assert.Single(session.Logger.Messages);
    }

    [Fact]
    public async Task ArithmeticInTheModelAnswerIsNotAttributedToTheCalculatorAsync()
    {
        using var session = new Session(new ScriptedHandler(Complete("answer", Message("4 × 2 = 8"))));
        await session.ConsoleSession.RunAsync(Command.Parse(["ask", "How many wheels on two cars?"]), default);

        string trace = session.Output.ToString();
        Assert.Contains("Available tools  web_search · calculator", trace);
        Assert.Contains("4 × 2 = 8", trace);
        Assert.Contains("Calculator  Not called", trace);
    }

    [Fact]
    public async Task ReturnsAllCallIdsAndFullFileEvenWhenAnotherToolFailsAsync()
    {
        string path = Path.GetTempFileName();
        try
        {
            string fileText = new string('a', 250) + "north,18";
            await File.WriteAllTextAsync(path, fileText);
            var transport = new ScriptedHandler(
                Complete("first", Call("a", "read_file", "{}"), Call("b", "calculator", "{}")),
                Complete("second", Call("c", "calculator", """{"operation":"multiply","left":18,"right":2}""")),
                Complete("third", Message("36")));
            using var session = new Session(transport);
            await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Use the file.", "--no-web", "--file", path]), default);

            var first = transport.Requests[0];
            Assert.Equal("Use the file.", first.GetProperty("input").GetString());
            Assert.False(first.TryGetProperty("previous_response_id", out _));
            var tools = first.GetProperty("tools").EnumerateArray().ToArray();
            Assert.Equal(["calculator", "read_file"], tools.Select(t => t.GetProperty("name").GetString()));
            Assert.True(first.GetProperty("stream").GetBoolean());
            Assert.Equal("first", transport.Requests[1].GetProperty("previous_response_id").GetString());
            var outputs = transport.Requests[1].GetProperty("input");
            Assert.Equal("function_call_output", outputs[0].GetProperty("type").GetString());
            Assert.Equal("a", outputs[0].GetProperty("call_id").GetString());
            Assert.Equal(fileText, outputs[0].GetProperty("output").GetString());
            Assert.Equal("b", outputs[1].GetProperty("call_id").GetString());
            Assert.StartsWith("Tool error:", outputs[1].GetProperty("output").GetString());
            Assert.Equal("second", transport.Requests[2].GetProperty("previous_response_id").GetString());
            Assert.Equal("36", transport.Requests[2].GetProperty("input")[0].GetProperty("output").GetString());
            Assert.Contains("21 tokens", session.Output.ToString());
            Assert.Contains("Calculator  Failed", session.Output.ToString());
            Assert.Contains("Calculator  18 × 2 = 36", session.Output.ToString());
            Assert.DoesNotContain(fileText, session.Output.ToString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task LimitStopsBeforeExecutingAnUnusableFunctionAsync()
    {
        var transport = new ScriptedHandler(Complete("last", Call("a", "calculator", "{}")));
        using var session = new Session(transport, maxTurns: 1);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.ConsoleSession.RunAsync(Command.Parse(["ask", "calculate"]), default));
        Assert.Contains("turn limit", exception.Message);
        Assert.Single(transport.Requests);
        Assert.DoesNotContain("local tool ·", session.Output.ToString());
    }

    [Theory]
    [InlineData("data: [DONE]\n\n", "stream ended")]
    [InlineData("data: {\"type\":\"response.failed\"}\n\n", "failed response")]
    [InlineData("data: {\"type\":\"error\"}\n\n", "failed response")]
    [InlineData("data: {\"type\":\"response.incomplete\"," +
        "\"response\":{\"incomplete_details\":{\"reason\":\"length\"}}}\n\n", "length")]
    public async Task IncompleteStreamsNeverReportSuccessAsync(string stream, string message)
    {
        using var session = new Session(new ScriptedHandler(stream));
        var error = await Record.ExceptionAsync(
            () => session.ConsoleSession.RunAsync(Command.Parse(["ask", "hello"]), default));
        Assert.Contains(message, error!.Message);
        Assert.DoesNotContain("✓ Completed", session.Output.ToString());
    }

    [Fact]
    public async Task EmptyCompletedResponseFailsAsync()
    {
        using var session = new Session(new ScriptedHandler(Complete("empty")));
        await Assert.ThrowsAsync<InvalidDataException>(
            () => session.ConsoleSession.RunAsync(Command.Parse(["ask", "task"]), default));
    }

    [Fact]
    public async Task UnauthorizedResponseHidesUpstreamBodyAsync()
    {
        var handler = new ScriptedHandler("private upstream text") { Status = HttpStatusCode.Unauthorized };
        using var session = new Session(handler);
        var error = await Assert.ThrowsAsync<HttpRequestException>(
            () => session.ConsoleSession.RunAsync(Command.Parse(["ask", "hello"]), default));
        Assert.Contains("401", error.Message);
        Assert.DoesNotContain("private upstream text", error.Message);
    }

    [Fact]
    public async Task CancellationPreventsTheFirstRequestAsync()
    {
        var handler = new ScriptedHandler();
        using var session = new Session(handler);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => session.ConsoleSession.RunAsync(Command.Parse(["ask", "hello"]), new CancellationToken(true)));
        Assert.Empty(handler.Requests);
    }

    private static object Call(string id, string name, string arguments) =>
        new { type = "function_call", call_id = id, name, arguments };

    private static object Message(string text) =>
        new { type = "message", content = new[] { new { type = "output_text", text } } };

    private static string Complete(string id, params object[] output)
    {
        var response = new { id, output, usage = new { total_tokens = 7 } };
        var frame = new { type = "response.completed", response };
        return $"data: {JsonSerializer.Serialize(frame)}\n\n";
    }

    private sealed class ScriptedHandler(params string[] streams) : HttpMessageHandler
    {
        public List<JsonElement> Requests { get; } = [];
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://api.openai.com/v1/responses", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Requests.Add(json.RootElement.Clone());
            return new HttpResponseMessage(Status)
            {
                Content = new StringContent(streams[Requests.Count - 1], Encoding.UTF8, "text/event-stream")
            };
        }
    }

    private sealed class Session : IDisposable
    {
        public Session(HttpMessageHandler handler, int maxTurns = 6)
        {
            var console = AnsiConsole.Create(new AnsiConsoleSettings
            {
                Out = new AnsiConsoleOutput(Output), Ansi = AnsiSupport.No, Interactive = InteractionSupport.No
            });
            console.Profile.Width = 180;
            _client = new HttpClient(handler);
            var options = Options.Create(new OpenAiOptions { ApiKey = "fixture" });
            var runOptions = Options.Create(new RunOptions { MaxTurns = maxTurns });
            var trace = new RunTrace(console);
            var runner = new AgentRunner(new ResponsesClient(_client, options, trace), new Toolbox(), trace,
                runOptions, Logger);
            ConsoleSession = new ConsoleSession(runner, trace, options);
        }

        public void Dispose()
        {
            _client.Dispose();
            Output.Dispose();
        }

        public StringWriter Output { get; } = new();
        public ConsoleSession ConsoleSession { get; }
        public RecordingLogger Logger { get; } = new();
        private readonly HttpClient _client;
    }

    private sealed class RecordingLogger : ILogger<AgentRunner>
    {
        public IDisposable? BeginScope<T>(T state) where T : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<T>(LogLevel level, EventId id, T state, Exception? ex, Func<T, Exception?, string> format) =>
            Messages.Add(format(state, ex));

        public List<string> Messages { get; } = [];
    }
}
