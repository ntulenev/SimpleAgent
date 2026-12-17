using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Tools;
using SimpleAgent.Terminal;
using SimpleAgent.Tools;
using Xunit;
using static SimpleAgent.Tests.DocumentResponses;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "OpenAI")]
public sealed class SearchRecoveryRunTests(ReaderFixture readers) : IClassFixture<ReaderFixture>
{
    [Fact]
    public async Task ResumesDutyRosterWithTheCalendarUrlAfterSearchFailsAsync()
    {
        const string url = "https://example.org/malta/calendar/2026";
        const string question = "Which site should I use to verify Malta’s December 2026 public holidays?";
        const string task = "Who was on duty on public holidays in Malta in December 2026?";
        var responses = new ScriptedHandler(
            Complete("search-failed", HostedSearch("failed")),
            Complete("needs-calendar", HostedSearch("completed"),
                Call("ask-calendar", ToolNames.ASK_USER, JsonSerializer.Serialize(new { question }))),
            Complete("read-calendar", Call("calendar", ToolNames.READ_WEB_PAGE,
                JsonSerializer.Serialize(new { url, find = "2026-12-25" }))),
            Complete("read-roster", Call("roster", ToolNames.TABLE_READ, """{"sheet":"CSV","range":"A3:B3"}""")),
            Complete("final", Message("25 December — Elena Morozova.")));
        var web = new DocumentHandler(_ => Body(
            "<title>Holiday calendar</title><p>2026-12-25 (Christmas Day)</p>"u8.ToArray(), "text/html"));
        using var pages = new WebDocumentReader(readers.Downloads, web);
        using var input = new StringReader(url);
        using var prompt = new StringWriter();
        using var session = new Session(responses, maxTurns: 5, pages: pages,
            clarification: new ConsoleClarification(input, prompt));
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string roster = Path.Combine(directory.FullName, "roster.csv");
            await File.WriteAllTextAsync(roster,
                "Duty Date,Employee Name\n2026-12-24,Other\n2026-12-25,Elena Morozova");
            var result = await session.ConsoleSession.RunAsync(
                Command.Parse(["ask", task, "--file", roster, "--clarify"]), default);

            var retry = responses.Requests[1];
            Assert.Equal(3, retry.GetProperty("max_tool_calls").GetInt32());
            Assert.Equal("search-failed", retry.GetProperty("previous_response_id").GetString());
            var retryInput = Assert.Single(retry.GetProperty("input").EnumerateArray());
            Assert.Equal("developer", retryInput.GetProperty("role").GetString());
            Assert.Contains("Try a different query or source", retryInput.GetProperty("content").GetString());
            Assert.Contains("ask for its URL", retry.GetProperty("instructions").GetString());
            Assert.Contains("Retrying after a provider failure", session.Output.ToString());
            Assert.Contains(question, prompt.ToString());

            var resumed = responses.Requests[2];
            Assert.Equal("needs-calendar", resumed.GetProperty("previous_response_id").GetString());
            Assert.Contains("use an available reader or search tool", resumed.GetProperty("instructions").GetString());
            var reply = Assert.Single(resumed.GetProperty("input").EnumerateArray());
            Assert.Equal("ask-calendar", reply.GetProperty("call_id").GetString());
            Assert.Equal(url, reply.GetProperty("output").GetString());
            Assert.Equal(url, Assert.Single(web.Urls).AbsoluteUri);
            Assert.Equal(url, Assert.Single(result.Sources).Url);
            Assert.Contains("2026-12-25 (Christmas Day)", result.Executions[1].Output);
            Assert.Contains("Elena Morozova", result.Executions[2].Output);
            Assert.Equal("25 December — Elena Morozova.", result.Answer);
            Assert.Equal(5, result.Turns);
            Assert.Equal(35L, result.Tokens);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("incomplete")]
    public async Task StopsAfterOneAutomaticSearchRetryAsync(string status)
    {
        var responses = new ScriptedHandler(
            Complete("first", HostedSearch(status)), Complete("second", HostedSearch(status)));
        using var session = new Session(responses);

        var failure = await Assert.ThrowsAsync<InvalidDataException>(() =>
            session.ConsoleSession.RunAsync(Command.Parse(["ask", "Find the public holidays."]), default));

        Assert.Contains("search failed", failure.Message);
        Assert.Equal(2, responses.Requests.Count);
    }

    [Fact]
    public async Task DoesNotSpendTheAnswerTurnOnSearchRetryAsync()
    {
        var responses = new ScriptedHandler(Complete("failed", HostedSearch("failed")));
        using var session = new Session(responses, maxTurns: 2);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            session.ConsoleSession.RunAsync(Command.Parse(["ask", "Find the public holidays."]), default));

        Assert.Single(responses.Requests);
    }

    private static object HostedSearch(string status) => new { type = "web_search_call", status };
}
