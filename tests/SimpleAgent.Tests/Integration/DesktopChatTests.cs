using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class DesktopChatTests
{
    [Fact]
    public async Task ReviewedAnswerPrecedesTheNextUserQuestionWithoutChangingTheWorkerIdAsync()
    {
        var transport = new ScriptedHandler(Complete("chat", Message("Answer")));
        using var session = new Session(transport);
        var task = AgentTask.ForChat("Why?", [], new("worker")).WithPreviousReview("Corrected count 42");
        await session.Runner.RunAsync(task, default);
        var request = Assert.Single(transport.Requests);
        Assert.Equal("worker", request.GetProperty("previous_response_id").GetString());
        var input = request.GetProperty("input");
        Assert.Equal("assistant", input[0].GetProperty("role").GetString());
        Assert.Contains("Corrected count 42", input[0].GetProperty("content").GetString());
        Assert.Equal("Why?", input[1].GetProperty("content").GetString());
        Assert.DoesNotContain("Corrected count 42", request.GetProperty("instructions").GetString());
        Assert.Null(task.Resume(new("another")).PreviousReviewedAnswer);
        Assert.Throws<InvalidOperationException>(() =>
            AgentTask.ForChat("New chat", [], null).WithPreviousReview("stale"));
    }

    [Theory]
    [InlineData("Во что поиграть?", "games")]
    [InlineData("Recommend a board game", "games")]
    [InlineData("Последние новости об играх", "news")]
    [InlineData("Today's headlines?", "news")]
    [InlineData("Поздравь с Новым годом", "newyear")]
    [InlineData("New Year's Eve ideas", "newyear")]
    [InlineData("Что подарить на Рождество?", "christmas")]
    [InlineData("Christmas greetings", "christmas")]
    [InlineData("Список городов", "list")]
    [InlineData("List of books", "list")]
    [InlineData("Мой список покупок", null)]
    [InlineData("Make a packing list", null)]
    [InlineData("List of games", "games")]
    [InlineData("Где находится музей?", "address")]
    [InlineData("Street address of the library?", "address")]
    [InlineData("What is an IP address?", null)]
    [InlineData("Адрес электронной почты", null)]
    [InlineData("Адрес и часы работы музея на Новый год", "hours")]
    [InlineData("Is the museum open on Christmas?", "hours")]
    [InlineData("Как испечь рождественский пирог?", "recipe")]
    [InlineData("Recipe for two?", "recipe")]
    [InlineData("Как отмыть окно?", "steps")]
    [InlineData("Step-by-step guide to folding a letter", "steps")]
    [InlineData("Museum address?", "address")]
    [InlineData("Работает ли музей в воскресенье?", "hours")]
    [InlineData("Новости без карточек", null)]
    [InlineData("Олимпийские игры", null)]
    [InlineData("Покажи игры только текстом", null)]
    public async Task SuggestsIllustratedCardsOnlyInDesktopChatAsync(string question, string? tag)
    {
        var transport = new ScriptedHandler(Complete("chat", Message("Answer")), Complete("cli", Message("Answer")));
        using var session = new Session(transport);
        await session.Runner.RunAsync(AgentTask.ForChat(question, [], null), default);
        await session.Runner.RunAsync(new AgentTask(question, false, null), default);
        string desktop = transport.Requests[0].GetProperty("instructions").GetString()!;
        string terminal = transport.Requests[1].GetProperty("instructions").GetString()!;
        const string reminder = "For this topic prefer the ```";
        if (tag is null)
        {
            Assert.DoesNotContain(reminder, desktop);
            return;
        }
        Assert.Contains(reminder + tag + " widget", desktop);
        Assert.DoesNotContain("```" + tag, terminal);
    }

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
            {"sources":[{"document":"file1","sheet":"CSV","range":null},
            """ + """
            {"document":"file2","sheet":"CSV","range":null}],
             "sql":"SELECT Team, COUNT(*) FROM t1 JOIN t2 USING(Name) WHERE Day='Sat' GROUP BY Team"}
            """;
        var transport = new ScriptedHandler(Complete("switch", Call("a",
            ToolNames.SELECT_ATTACHMENT, """{"number":2}""")),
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

    [Theory]
    [InlineData("Use the calculator", "Result: 137", 137)]
    [InlineData("Используй калькулятор", "Ответ: −8", -8)]
    [InlineData("Call the calculator", "74 + 63 = 137", 137)]
    [InlineData("Do not use the calculator", "Result: 137", null)]
    [InlineData("For arithmetic use the calculator", "Result: yes\nW4 | night | Pier 5", null)]
    [InlineData("For arithmetic use the calculator", "Result: Studio 54\nC2 | Studio 54", null)]
    [InlineData("What is the answer?", "Result: 137", null)]
    public void IdentifiesTheExplicitCalculationTarget(string question, string answer, int? expected)
    {
        Assert.Equal((decimal?)expected, CalculationRequest.RequiredValue(question, answer));
    }

    [Theory]
    [InlineData(ResearchMode.Single)]
    [InlineData(ResearchMode.Workflow)]
    public async Task TargetsMalformedResultWithoutRepeatingTheLookupAsync(ResearchMode mode)
    {
        var transport = new ScriptedHandler(
            Complete("read", Call("w", "read_file", "{}")),
            Complete("draft", Message("Result: 42 units\nCount | 42")),
            Complete("verified", Message("Result: 42\nCount | 42")));
        using var session = new Session(transport, maxTurns: 3);
        var task = AgentTask.ForChat("Give an integer. Result: <answer> and the exact row from w.txt.",
            [Attachment.FromUtf8("w.txt", "Count | 42"u8)], null).WithMode(mode);
        var run = await session.Runner.RunAsync(task, default);
        Assert.Equal("Result: 42\nCount | 42", run.Answer);
        string instruction = transport.Requests[2].GetProperty("input").ToString();
        Assert.Contains("result field failed", instruction);
        Assert.DoesNotContain("calculator", instruction);
        Assert.Single(run.Executions);
        Assert.Equal(21, run.Tokens);
    }

    [Fact]
    public async Task RepairsMissingCalculatorInsideTheOriginalBudgetAsync()
    {
        var transport = new ScriptedHandler(
            Complete("guessed", Message("Result: 137")),
            Complete("compute", Call("sum", "calculator", """{"operation":"add","left":74,"right":63}""")),
            Complete("verified", Message("Result: 137")));
        using var session = new Session(transport, maxTurns: 3);
        var task = AgentTask.ForChat("Use the calculator to add 74 and 63.", [], null);
        var run = await session.Runner.RunAsync(task, default);
        Assert.Equal(3, run.Turns);
        Assert.Equal(137m, Assert.Single(run.Executions).Calculation!.Value);
        Assert.Contains("calculation was not verified", transport.Requests[1].GetProperty("input").ToString());
    }

    [Theory]
    [InlineData(30, true)]
    [InlineData(31, false)]
    public async Task TracksCalculatorDependenciesInExecutionOrderAsync(int intermediate, bool accepted)
    {
        var transport = new ScriptedHandler(
            Complete("read", Call("w", "read_file", """{"document":"file1","expected_text":null}"""),
                Call("e", "read_file", """{"document":"file2","expected_text":null}""")),
            Complete("sum", Call("sum", "calculator", """{"operation":"add","left":25,"right":5}""")),
            Complete("ratio", Call("ratio", "calculator", System.Text.Json.JsonSerializer.Serialize(
                new { operation = "divide", left = intermediate, right = 5 }))),
            Complete("final", Message(accepted
                ? "Result: 6\nWest | 25\nEast | 5" : "Result: 6.2\nWest | 25\nEast | 5")));
        using var session = new Session(transport, maxTurns: 4);
        var task = AgentTask.ForChat("Use the calculator. Give the exact row from w.txt and the exact row from e.txt.",
            [Attachment.FromUtf8("w.txt", "West | 25"u8), Attachment.FromUtf8("e.txt", "East | 5"u8)], null);
        if (accepted)
        {
            var result = await session.Runner.RunAsync(task, default);
            Assert.StartsWith("Result: 6", result.Answer);
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.Runner.RunAsync(task, default));
            Assert.Equal("calculation", EvidenceRejection.From(error)?.Code);
        }
    }

    [Theory]
    [InlineData("add", 1, 136)]
    [InlineData("subtract", 74, 63)]
    [InlineData("divide", 137, 0)]
    public async Task RejectsUnrelatedFailedAndIncorrectCalculationsAsync(string operation, int left, int right)
    {
        var arguments = System.Text.Json.JsonSerializer.Serialize(new { operation, left, right });
        var transport = new ScriptedHandler(
            Complete("read", Call("w", "read_file", """{"document":"file1","expected_text":null}"""),
                Call("e", "read_file", """{"document":"file2","expected_text":null}""")),
            Complete("compute", Call("sum", "calculator", arguments)),
            Complete("answer", Message("Result: 137\nWest | 74\nEast | 63")));
        using var session = new Session(transport, maxTurns: 3);
        var task = AgentTask.ForChat("Use the calculator. Give the exact row from w.txt and the exact row from e.txt.",
            [Attachment.FromUtf8("w.txt", "West | 74"u8), Attachment.FromUtf8("e.txt", "East | 63"u8)], null);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => session.Runner.RunAsync(task, default));
        Assert.Contains("calculator", error.Message);
        Assert.Equal(new EvidenceRejection("calculation", 3, 21), EvidenceRejection.From(error));
        Assert.Equal(3, transport.Requests.Count);
    }

    [Fact]
    public async Task BatchesPdfReadsWithoutSelectingAnActiveFileAsync()
    {
        var west = Attachment.FromPdf("west.pdf", new PdfTextDocument(["Archived", "Current - signed\nWest"]));
        var east = Attachment.FromPdf("east.pdf", new PdfTextDocument(["Current - signed\nEast"]));
        var transport = new ScriptedHandler(
            Complete("read", Call("a", "pdf_read_page", """{"document":"file2","page":1,"offset":0}"""),
                Call("b", "pdf_read_page", """{"document":"file1","page":2,"offset":0}""")),
            Complete("answer", Message("East\nWest")));
        using var session = new Session(transport);
        var task = AgentTask.ForChat("Give the exact row from east.pdf and the exact row from west.pdf.",
            [west, east], null);
        var run = await session.Runner.RunAsync(task, default);
        Assert.Equal(["east.pdf", "west.pdf"], run.Executions.Select(e => e.DocumentName));
        Assert.All(run.Executions, read => Assert.True(read.CurrentSignedPage));
        var tools = transport.Requests[0].GetProperty("tools").EnumerateArray()
            .Where(tool => tool.TryGetProperty("name", out _)).ToArray();
        Assert.DoesNotContain("select_attachment", tools.Select(t => t.GetProperty("name").GetString()));
        foreach (string name in new[] { "pdf_search", "pdf_read_page" })
        {
            var tool = tools.Single(t => t.GetProperty("name").GetString() == name);
            Assert.Contains("file1 = west.pdf (2 pages, page 2 current", tool.GetProperty("description").GetString());
            Assert.Contains("file2 = east.pdf", tool.GetProperty("description").GetString());
            var schema = tool.GetProperty("parameters");
            Assert.Contains("document", schema.GetProperty("required").EnumerateArray().Select(p => p.GetString()));
            Assert.Equal(["file1", "file2"], schema.GetProperty("properties").GetProperty("document")
                .GetProperty("enum").EnumerateArray().Select(p => p.GetString()));
        }
    }

    [Fact]
    public async Task PdfToolsRejectMissingActiveAndWrongKindHandlesAsync()
    {
        var pdf = Attachment.FromPdf("guide.pdf", new PdfTextDocument(["Details"]));
        var transport = new ScriptedHandler(
            Complete("search", Call("a", "pdf_search", """{"query":"Details"}"""),
                Call("b", "pdf_search", """{"query":"Details","document":"local"}"""),
                Call("c", "pdf_search", """{"query":"Details","document":"file1"}"""),
                Call("d", "pdf_search", """{"query":"Details","document":"file2"}""")),
            Complete("answer", Message("Done")));
        using var session = new Session(transport);
        var task = AgentTask.ForChat("Compare", [Attachment.FromUtf8("note.txt", "a"u8), pdf], null);
        var run = await session.Runner.RunAsync(task, default);
        Assert.Equal(4, run.Executions.Length);
        Assert.All(run.Executions.Take(3), read => Assert.NotNull(read.Error));
        Assert.Equal("guide.pdf", run.Executions[^1].DocumentName);
        Assert.Contains("Matched 1", run.Executions[^1].Output);
    }

    [Fact]
    public async Task RepairsSupersededPdfRecordWithAnObservedCurrentPageAsync()
    {
        const string old = "W9 | Maya | approved | 780";
        const string current = "W12 | Maya | approved | 864";
        var file = Attachment.FromPdf("credit.pdf",
            new PdfTextDocument(["Archive - superseded\n" + old, "Current - signed\n" + current]));
        var transport = new ScriptedHandler(
            Complete("read", Call("a", "pdf_read_page", """{"page":1,"offset":0}""")),
            Complete("draft", Message(old)),
            Complete("new", Call("b", "pdf_read_page", """{"page":2,"offset":0}""")),
            Complete("fixed", Message(current)));
        using var session = new Session(transport, maxTurns: 4);
        var task = AgentTask.ForChat("Give the exact record from credit.pdf using the current signed page.",
            [file], null);
        var result = await session.Runner.RunAsync(task, default);
        Assert.Equal(current, result.Answer);
        Assert.False(result.Executions[0].CurrentSignedPage);
        Assert.True(result.Executions[1].CurrentSignedPage);
        Assert.Contains("page 2 current and signed", transport.Requests[0].GetProperty("tools").ToString());
    }

    [Theory]
    [InlineData("Name | Slot\nStage | Name")]
    [InlineData("Robin | evening\nmain | River")]
    [InlineData("main | Robin\nRobin | evening")]
    [InlineData("Robin | evening\nRobin | evening")]
    [InlineData("Robin | evening\nmain | Rob")]
    public async Task RepairsUnverifiedNamedLinesOnceAsync(string bad)
    {
        const string answer = "Robin\nRobin | evening\nmain | Robin";
        var transport = new ScriptedHandler(
            Complete("read", Call("a", "read_file", """{"document":"file1","expected_text":null}"""),
                Call("b", "read_file", """{"document":"file2","expected_text":null}""")),
            Complete("draft", Message("Robin\n" + bad)),
            Complete("fixed", Message(answer)));
        using var session = new Session(transport, maxTurns: 3);
        var task = AgentTask.ForChat("Give the exact decisive line from west.txt and the verbatim row from east.txt.",
            [Attachment.FromUtf8("west.txt", "Name | Slot\nRobin | evening"u8),
                Attachment.FromUtf8("east.txt", "Stage | Name\nmain | Robin"u8)], null);
        var result = await session.Runner.RunAsync(task, default);
        Assert.Equal(answer, result.Answer);
        Assert.Equal(3, result.Turns);
        Assert.Equal("draft", transport.Requests[^1].GetProperty("previous_response_id").GetString());
        Assert.Contains("complete matching data rows", transport.Requests[^1].GetProperty("input").ToString());
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(5, 3)]
    public async Task RefusesUnsupportedLinesWithinTheOriginalBudgetAsync(int limit, int calls)
    {
        var transport = new ScriptedHandler(Complete("read", Call("a", "read_file", "{}")),
            Complete("draft", Message("absent")), Complete("bad", Message("still absent")));
        using var session = new Session(transport, maxTurns: limit);
        var task = AgentTask.ForChat("Покажи точную строку из data.txt.", [Attachment.FromUtf8("data.txt", "row"u8)],
            null);
        await Assert.ThrowsAsync<InvalidDataException>(() => session.Runner.RunAsync(task, default));
        Assert.Equal(calls, transport.Requests.Count);
    }

    [Fact]
    public async Task ReadsTwoNamedDocumentsInOneTurnWithIndependentOriginsAsync()
    {
        var transport = new ScriptedHandler(
            Complete("read", Call("a", "read_file", """{"document":"file2","expected_text":null}"""),
                Call("b", "read_file", """{"document":"file1","expected_text":null}""")),
            Complete("answer", Message("42")));
        using var session = new Session(transport);
        var task = AgentTask.ForChat("Combine",
            [Attachment.FromUtf8("west.txt", "40"u8), Attachment.FromUtf8("east.txt", "2"u8)], null);
        var result = await session.Runner.RunAsync(task, default);
        Assert.Equal(["2", "40"], result.Executions.Select(e => e.Output));
        Assert.Equal(["east.txt", "west.txt"], result.Executions.Select(e => e.Origin));
        var schema = transport.Requests[0].GetProperty("tools").EnumerateArray()
            .Single(tool => tool.TryGetProperty("name", out var name) && name.GetString() == ToolNames.READ_FILE);
        Assert.Contains("file1 = west.txt", schema.GetProperty("description").GetString());
        Assert.Contains("file2 = east.txt", schema.GetProperty("description").GetString());
        var parameters = schema.GetProperty("parameters");
        Assert.Contains("document", parameters.GetProperty("required").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal(["file1", "file2"], parameters.GetProperty("properties").GetProperty("document")
            .GetProperty("enum").EnumerateArray().Select(p => p.GetString()));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"document":"file3"}""")]
    [InlineData("""{"document":"local"}""")]
    public async Task RejectsAmbiguousOrUnlistedReadsInABatchAsync(string argument)
    {
        var transport = new ScriptedHandler(
            Complete("read", Call("a", "read_file", argument), Call("b", "read_file", argument)),
            Complete("answer", Message("No observations")));
        using var session = new Session(transport);
        var task = AgentTask.ForChat("Compare",
            [Attachment.FromUtf8("a.txt", "one"u8), Attachment.FromUtf8("b.txt", "two"u8)], null);
        var result = await session.Runner.RunAsync(task, default);
        Assert.Equal(2, result.Executions.Length);
        Assert.All(result.Executions, e => Assert.NotNull(e.Error));
    }

    [Fact]
    public async Task DesktopChatReadsSelectedFilesAndContinuesFromItsLastAnswerAsync()
    {
        var transport = new ScriptedHandler(
            Complete("switch", Call("first", "read_file", "{}"), Call("select",
                "select_attachment", """{"number":2}""")),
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
