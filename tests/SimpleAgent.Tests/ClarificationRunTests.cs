using SimpleAgent.Hosting;
using SimpleAgent.Terminal;
using Xunit;

namespace SimpleAgent.Tests;

public sealed partial class RunTests
{
    [Fact]
    public async Task ResumesTheOriginalTaskAfterTheUserRepliesAsync()
    {
        var transport = new ScriptedHandler(
            Complete("question", Call("ask-year", "ask_user", """{"question":"Which report year, 2023 or 2024?"}""")),
            Complete("answer", Message("Annual net sales were 240.")));
        using var input = new StringReader("2024, the revised report");
        using var prompt = new StringWriter();
        using var session = new Session(transport, clarification: new ConsoleClarification(input, prompt));

        var result = await session.ConsoleSession.RunAsync(
            Command.Parse(["ask", "What were annual net sales?", "--no-web", "--clarify"]), default);

        Assert.Equal("Annual net sales were 240.", result.Answer);
        Assert.Contains("Which report year, 2023 or 2024?", prompt.ToString());
        Assert.Contains(transport.Requests[0].GetProperty("tools").EnumerateArray(),
            tool => tool.GetProperty("name").GetString() == "ask_user");
        Assert.DoesNotContain(transport.Requests[1].GetProperty("tools").EnumerateArray(),
            tool => tool.GetProperty("name").GetString() == "ask_user");
        Assert.Equal("question", transport.Requests[1].GetProperty("previous_response_id").GetString());
        var reply = transport.Requests[1].GetProperty("input")[0];
        Assert.Equal("ask-year", reply.GetProperty("call_id").GetString());
        Assert.Equal("2024, the revised report", reply.GetProperty("output").GetString());
        Assert.Contains("User reply received", session.Output.ToString());
        Assert.DoesNotContain("2024, the revised report", session.Output.ToString());
    }

    [Fact]
    public async Task SkippedAndRepeatedQuestionsReturnToolErrorsAsync()
    {
        const string question = """{"question":"Which report year?"}""";
        var transport = new ScriptedHandler(
            Complete("questions", Call("first", "ask_user", question), Call("duplicate", "ask_user", question)),
            Complete("answer", Message("The report year is ambiguous.")));
        using var prompt = new StringWriter();
        using var session = new Session(transport, clarification: new ConsoleClarification(TextReader.Null, prompt));

        var result = await session.ConsoleSession.RunAsync(
            Command.Parse(["ask", "What were annual net sales?", "--no-web", "--clarify"]), default);

        Assert.Equal("The report year is ambiguous.", result.Answer);
        Assert.Single(prompt.ToString().Split("Which report year?").Skip(1));
        var outputs = transport.Requests[1].GetProperty("input");
        Assert.Contains("did not provide", outputs[0].GetProperty("output").GetString());
        Assert.Contains("unavailable", outputs[1].GetProperty("output").GetString());
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public async Task OmitsClarificationWithoutOptInOrAFollowUpTurnAsync(bool optIn, int maxTurns)
    {
        var transport = new ScriptedHandler(Complete("answer", Message("240")));
        using var prompt = new StringWriter();
        using var session = new Session(transport, maxTurns: maxTurns,
            clarification: new ConsoleClarification(TextReader.Null, prompt));
        var args = new List<string> { "ask", "What were annual net sales?", "--no-web" };
        if (optIn)
        {
            args.Add("--clarify");
        }

        await session.ConsoleSession.RunAsync(Command.Parse(args.ToArray()), default);

        Assert.DoesNotContain(Assert.Single(transport.Requests).GetProperty("tools").EnumerateArray(),
            tool => tool.GetProperty("name").GetString() == "ask_user");
        Assert.Empty(prompt.ToString());
    }

    [Fact]
    public async Task CancellationWhileWaitingForInputEndsTheRunAsync()
    {
        var transport = new ScriptedHandler(
            Complete("question", Call("ask-year", "ask_user", """{"question":"Which year?"}""")));
        using var input = new PendingInput();
        using var prompt = new StringWriter();
        using var session = new Session(transport, clarification: new ConsoleClarification(input, prompt));
        using var cancel = new CancellationTokenSource();

        var run = session.ConsoleSession.RunAsync(Command.Parse(["ask", "--clarify", "What were net sales?"]),
            cancel.Token);
        await input.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Single(transport.Requests);
    }

    private sealed class PendingInput : TextReader
    {
        public override ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            Started.SetResult();
            return new(_reply.Task.WaitAsync(cancellationToken));
        }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<string?> _reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
