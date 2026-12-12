using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using Xunit;

namespace SimpleAgent.Tests;

public sealed partial class RunTests
{
    [Theory]
    [InlineData("Кто выиграл чемпионат мира по футболу?", true)]
    [InlineData("Explain tennis scoring", true)]
    [InlineData("На Мальте щас проходит Backyard Ultra. Найди таймлайн прошлого года", true)]
    [InlineData("Транспорт в Таллине", false)]
    [InlineData("Check the weather", false)]
    public async Task ReinforcesSportsFormatOnlyForRelevantChatQuestionsAsync(string question, bool sports)
    {
        var transport = new ScriptedHandler(Complete("chat", Message("Answer")), Complete("cli", Message("Answer")));
        using var session = new Session(transport);
        await session.Runner.RunAsync(AgentTask.ForChat(question, [], null), default);
        await session.Runner.RunAsync(new AgentTask(question, false, null), default);

        const string reminder = "For this request use the desktop sports card";
        string desktop = transport.Requests[0].GetProperty("instructions").GetString()!;
        Assert.Equal(sports, desktop.Contains(reminder, StringComparison.Ordinal));
        Assert.DoesNotContain("```sports", transport.Requests[1].GetProperty("instructions").GetString());
    }

    [Theory]
    [InlineData("Мальта Backyard Ultra, таймлайн прошлого года")]
    [InlineData("Who won the marathon last year?")]
    public async Task AnchorsLastYearToLocalDateInChatAsync(string question)
    {
        var transport = new ScriptedHandler(Complete("chat", Message("Answer")));
        using var session = new Session(transport);
        await session.Runner.RunAsync(AgentTask.ForChat(question, [], null), default);
        var input = transport.Requests[0].GetProperty("input");
        Assert.Equal("user", input[0].GetProperty("role").GetString());
        Assert.Equal(question, input[0].GetProperty("content").GetString());
        Assert.Equal("developer", input[1].GetProperty("role").GetString());
        Assert.Contains($"Last year means {DateTimeOffset.Now.Year - 1}.", input[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task WeatherHintAndRelativeDatesSurviveToolCallsAsync()
    {
        var transport = new ScriptedHandler(Complete("tool", Call("a", ToolNames.CALCULATOR,
            """{"operation":"multiply","left":1,"right":2}""")), Complete("answer", Message("Done")));
        using var session = new Session(transport);
        await session.Runner.RunAsync(AgentTask.ForChat("Какая погода в Таллине?", [], null), default);

        Assert.Equal(2, transport.Requests.Count);
        Assert.All(transport.Requests, request =>
        {
            string instructions = request.GetProperty("instructions").GetString()!;
            Assert.Contains("For this weather request", instructions);
            Assert.Contains("Local date:", instructions);
        });
    }

    [Fact]
    public async Task ResolvedConversionPrioritizesClocksOverAnEventTimelineAsync()
    {
        const string args = """
            {"operation":"convert","start":"2026-12-12T20:30","start_zone":"Europe/Berlin",
             "end":null,"end_zone":"Asia/Tokyo"}
            """;
        var transport = new ScriptedHandler(Complete("convert", Call("time", ToolNames.DATE_MATH, args)),
            Complete("answer", Message("04:30")));
        using var session = new Session(transport);
        await session.Runner.RunAsync(AgentTask.ForChat("What time in Tokyo?", [], null), default);
        Assert.DoesNotContain("never timeline", transport.Requests[0].GetProperty("instructions").GetString());
        Assert.Contains("never timeline", transport.Requests[1].GetProperty("instructions").GetString());
    }

    [Fact]
    public async Task OnlyDesktopRequestsUseRichAnswersAsync()
    {
        var transport = new ScriptedHandler(Complete("chat", Message("**42**")), Complete("cli", Message("42")));
        using var session = new Session(transport);
        var result = await session.Runner.RunAsync(AgentTask.ForChat("Result?", [], null), default);
        await session.Runner.RunAsync(new AgentTask("Result?", false, null), default);

        Assert.Equal("**42**", result.Answer);
        string desktop = transport.Requests[0].GetProperty("instructions").GetString()!;
        Assert.Contains("Markdown", desktop);
        Assert.Contains("```weather", desktop);
        Assert.Contains("```sports", desktop);
        Assert.Contains("```result", desktop);
        Assert.Contains("```bars", desktop);
        Assert.Contains("```unsolved", desktop);
        Assert.Contains("```timeline", desktop);
        Assert.Contains("```checklist", desktop);
        Assert.Contains("```clocks", desktop);
        Assert.Contains("```trend", desktop);
        Assert.Contains("```tradeoffs", desktop);
        Assert.DoesNotContain("plain terminal", desktop);
        Assert.DoesNotContain("in English", desktop);
        string terminal = transport.Requests[1].GetProperty("instructions").GetString()!;
        Assert.Contains("plain terminal", terminal);
        Assert.DoesNotContain("```timeline", terminal);
        Assert.DoesNotContain("```checklist", terminal);
        Assert.DoesNotContain("```clocks", terminal);
        Assert.DoesNotContain("```trend", terminal);
        Assert.DoesNotContain("```tradeoffs", terminal);
        Assert.DoesNotContain("Markdown", terminal);
        Assert.DoesNotContain("```weather", terminal);
        Assert.DoesNotContain("```sports", terminal);
        Assert.DoesNotContain("```unsolved", terminal);
    }

    [Fact]
    public async Task JoinsTwoAttachedCsvSheetsEvenAfterSwitchingTheActiveFileAsync()
    {
        var duties = Attachment.FromSheets("duties.csv", [new TableSheet("CSV", [["Day", "Name"], ["Sat", "Ada"]])]);
        var staff = Attachment.FromSheets("staff.csv", [new TableSheet("CSV", [["Name", "Team"], ["Ada", "Support"]])]);
        const string join = """
            {"sources":[{"document":"file1","sheet":"CSV","range":null},{"document":"file2","sheet":"CSV","range":null}],
             "sql":"SELECT Team, COUNT(*) FROM t1 JOIN t2 USING(Name) WHERE Day='Sat' GROUP BY Team"}
            """;
        var transport = new ScriptedHandler(Complete("switch", Call("a", ToolNames.SELECT_ATTACHMENT, """{"number":2}""")),
            Complete("join", Call("b", ToolNames.DATA_QUERY, join)), Complete("answer", Message("Support")));
        using var session = new Session(transport);
        var result = await session.Runner.RunAsync(AgentTask.ForChat("Count shifts by team", [duties, staff], null),
            default);
        Assert.Equal<string?>(["Support", "1"], Assert.Single(result.Executions[^1].QueryResult!.Rows));
        var schema = transport.Requests[0].GetProperty("tools").EnumerateArray()
            .Single(tool => tool.TryGetProperty("name", out var name) && name.GetString() == ToolNames.DATA_QUERY);
        Assert.Contains("file1 = duties.csv", schema.GetProperty("description").GetString());
        Assert.Contains("file2 = staff.csv", schema.GetProperty("description").GetString());
    }

    [Fact]
    public async Task DesktopChatReadsSelectedFilesAndContinuesFromItsLastAnswerAsync()
    {
        var transport = new ScriptedHandler(
            Complete("switch", Call("first", "read_file", "{}"), Call("select", "select_attachment", """{"number":2}""")),
            Complete("read", Call("second", "read_file", "{}")),
            Complete("answer", Message("42")),
            Complete("followup", Message("Forty-two.")));
        using var session = new Session(transport);
        var task = AgentTask.ForChat("Combine the files.",
            [Attachment.FromUtf8("first.txt", "40"u8), Attachment.FromUtf8("second.txt", "2"u8)], null);
        var result = await session.Runner.RunAsync(task, default);
        await session.Runner.RunAsync(AgentTask.ForChat("Spell it.", [], result.FinalResponse), default);

        Assert.Equal("40", transport.Requests[1].GetProperty("input")[0].GetProperty("output").GetString());
        Assert.Equal("2", transport.Requests[2].GetProperty("input")[0].GetProperty("output").GetString());
        Assert.Equal("answer", transport.Requests[3].GetProperty("previous_response_id").GetString());
        Assert.Equal("Spell it.", transport.Requests[3].GetProperty("input").GetString());
    }
}
