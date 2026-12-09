using System.Net;
using System.Text;
using System.Text.Json;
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
            var command = Command.Parse(["ask", "Use the file.", "--no-web", "--file", path]);
            await session.ConsoleSession.RunAsync(command, default);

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

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "Check OPENAI_API_KEY")]
    [InlineData(HttpStatusCode.TooManyRequests, "Check quota and rate limits")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "Check model access")]
    public async Task HttpFailureShowsActionableHintWithoutUpstreamBodyAsync(HttpStatusCode status, string hint)
    {
        var handler = new ScriptedHandler("private upstream text") { Status = status };
        using var session = new Session(handler);
        var error = await Assert.ThrowsAsync<HttpRequestException>(
            () => session.ConsoleSession.RunAsync(Command.Parse(["ask", "hello"]), default));
        Assert.Contains(((int)status).ToString(), error.Message);
        Assert.Contains(hint, error.Message);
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

    [Fact]
    public async Task PacedInteractiveReplayDisplaysTheFinalToolResultAsync()
    {
        using var session = new Session(new ReplayHandler(true), interactive: true);
        await session.ConsoleSession.RunAsync(Command.Parse(["demo"]), default);
        Assert.Contains("2 × 12 = 24", session.Output.ToString());
        Assert.Contains("Completed", session.Output.ToString());
    }

    [Fact]
    public async Task SearchQueriesActionsAndRefusalSurviveTheStreamAsync()
    {
        static string Search(object action)
        {
            var item = new { type = "web_search_call", action };
            return "data: " + JsonSerializer.Serialize(new { type = "response.output_item.done", item }) + "\n\n";
        }

        var refusal = new { type = "refusal", refusal = "Declined." };
        string stream = Search(new { type = "search", queries = new[] { "orbital period" } })
            + Search(new { type = "open_page", url = "https://example.org/" })
            + Complete("final", new { type = "message", content = new[] { refusal } });
        using var session = new Session(new ScriptedHandler(stream));
        await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Research"]), default);
        string trace = session.Output.ToString();
        Assert.Contains("orbital period", trace);
        Assert.Contains("open_page", trace);
        Assert.Contains("Declined.", trace);
        Assert.Contains("Calculator  Not called", trace);
    }

    [Fact]
    public async Task PerTurnDeadlineIsDistinctFromCallerCancellationAsync()
    {
        using var deadlineSession = new Session(new WaitingHandler(), timeoutSeconds: 1);
        await Assert.ThrowsAsync<TimeoutException>(() =>
            deadlineSession.ConsoleSession.RunAsync(Command.Parse(["ask", "hello"]), default));

        using var cancel = new CancellationTokenSource();
        var handler = new WaitingHandler();
        using var cancelledSession = new Session(handler);
        Task running = cancelledSession.ConsoleSession.RunAsync(Command.Parse(["ask", "hello"]), cancel.Token);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.DoesNotContain("Completed", cancelledSession.Output.ToString());
    }

    private sealed class WaitingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken token)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("The delay should end through cancellation.");
        }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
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
        public Session(HttpMessageHandler handler, int maxTurns = 6, int timeoutSeconds = 120, bool interactive = false)
        {
            var console = AnsiConsole.Create(new AnsiConsoleSettings
            {
                Out = new AnsiConsoleOutput(Output),
                Ansi = interactive ? AnsiSupport.Yes : AnsiSupport.No,
                Interactive = interactive ? InteractionSupport.Yes : InteractionSupport.No
            });
            console.Profile.Width = 180;
            _client = new HttpClient(handler);
            var options = Options.Create(new OpenAiOptions { ApiKey = "fixture", TimeoutSeconds = timeoutSeconds });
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
        public RecordingLogger<AgentRunner> Logger { get; } = new();
        private readonly HttpClient _client;
    }
}
