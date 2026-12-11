using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SimpleAgent.Demo;
using SimpleAgent.Abstractions;
using SimpleAgent.Tools;
using SimpleAgent.Evaluation;
using SimpleAgent.Logic;
using SimpleAgent.Hosting;
using SimpleAgent.OpenAI;
using SimpleAgent.Terminal;
using Spectre.Console;
using Xunit;

namespace SimpleAgent.Tests;

public sealed partial class RunTests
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
            using var session = new Session(transport, maxTurns: 3);
            var command = Command.Parse(["ask", "Use the file.", "--no-web", "--file", path]);
            await session.ConsoleSession.RunAsync(command, default);

            Assert.Equal(3, transport.Requests.Count);
            for (int i = 0; i < transport.Requests.Count; i++)
            {
                var instructions = transport.Requests[i].GetProperty("instructions").GetString();
                Assert.Contains($"Model turns remaining (including this turn): {3 - i}.", instructions);
            }
            var first = transport.Requests[0];
            Assert.Contains("last turn is reserved", first.GetProperty("instructions").GetString());
            Assert.Equal("Use the file.", first.GetProperty("input").GetString());
            Assert.False(first.TryGetProperty("previous_response_id", out _));
            var tools = first.GetProperty("tools").EnumerateArray().ToArray();
            Assert.Equal(["calculator", "read_file", "unit_convert", "date_math"], tools.Select(t => t.GetProperty("name").GetString()));
            Assert.True(first.GetProperty("stream").GetBoolean());
            Assert.Equal("first", transport.Requests[1].GetProperty("previous_response_id").GetString());
            var outputs = transport.Requests[1].GetProperty("input");
            Assert.Equal("function_call_output", outputs[0].GetProperty("type").GetString());
            Assert.Equal("a", outputs[0].GetProperty("call_id").GetString());
            Assert.Equal(fileText, outputs[0].GetProperty("output").GetString());
            Assert.Equal("b", outputs[1].GetProperty("call_id").GetString());
            Assert.StartsWith("Tool error:", outputs[1].GetProperty("output").GetString());
            Assert.NotEmpty(transport.Requests[1].GetProperty("tools").EnumerateArray());
            var last = transport.Requests[2];
            Assert.Empty(last.GetProperty("tools").EnumerateArray());
            Assert.Equal("none", last.GetProperty("tool_choice").GetString());
            Assert.Contains("Give the final answer now", last.GetProperty("instructions").GetString());
            Assert.Equal("second", last.GetProperty("previous_response_id").GetString());
            Assert.Equal("c", last.GetProperty("input")[0].GetProperty("call_id").GetString());
            Assert.Equal("36", last.GetProperty("input")[0].GetProperty("output").GetString());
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
    public async Task SingleTurnReservesTheAnswerEvenForADirectDocumentUrlAsync()
    {
        const string question = "Which file is linked at https://example.org/report.pdf?";
        var transport = new ScriptedHandler(Complete("answer", Message("report.pdf")));
        using var session = new Session(transport, maxTurns: 1);
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", question]), default);

        var only = Assert.Single(transport.Requests);
        Assert.Equal(question, only.GetProperty("input").GetString());
        Assert.Empty(only.GetProperty("tools").EnumerateArray());
        Assert.Equal("none", only.GetProperty("tool_choice").GetString());
        var instructions = only.GetProperty("instructions").GetString();
        Assert.Contains("Model turns remaining (including this turn): 1.", instructions);
        Assert.Equal("report.pdf", result.Answer);
        Assert.Empty(result.Executions);
    }

    [Fact]
    public async Task LimitStopsBeforeExecutingAnUnusableFunctionAsync()
    {
        var transport = new ScriptedHandler(Complete("last", Call("a", "calculator", "{}")));
        using var session = new Session(transport, maxTurns: 1);
        var exception = await Assert.ThrowsAsync<TurnLimitExceededException>(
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

    [Fact]
    public async Task WorkbookToolsAreAdvertisedDispatchedAndRenderedThroughTheSameSessionAsync()
    {
        const string query = """
            {"sheet":"Orders","range":null,"filters":[{"column":"Status","op":"eq","value":"Shipped"}],
             "operation":"sum","value_column":"Units","group_by":"Region"}
            """;
        var transport = new ScriptedHandler(Complete("workbook", Call("a", "table_list", "{}"),
            Call("b", "table_read", """{"sheet":"Orders","range":"A1:D1"}"""), Call("c", "table_query", query)),
            Complete("answer", Message("West")));
        using var session = new Session(transport);
        string file = Path.Combine(AppContext.BaseDirectory, "tables", "orders.xlsx");
        await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Compare regions.", "--file", file, "--no-web"]),
            default);

        var schemas = transport.Requests[0].GetProperty("tools").EnumerateArray().ToArray();
        Assert.Equal(["calculator", "table_list", "table_read", "table_query", "table_compare", "table_join", "data_query", "unit_convert", "date_math"],
            schemas.Select(schema => schema.GetProperty("name").GetString()));
        Assert.All(schemas, schema => Assert.True(schema.GetProperty("strict").GetBoolean()));
        var outputs = transport.Requests[1].GetProperty("input").EnumerateArray().ToArray();
        Assert.Equal(["a", "b", "c"], outputs.Select(item => item.GetProperty("call_id").GetString()));
        using var listing = JsonDocument.Parse(outputs[0].GetProperty("output").GetString()!);
        Assert.Equal("ShipDate", listing.RootElement[0].GetProperty("headers")[0].GetString());
        Assert.Contains("West", outputs[2].GetProperty("output").GetString());
        string trace = session.Output.ToString();
        Assert.Contains("Orders · A1:D7 · 5/6 rows matched · sum Units", trace);
        Assert.Contains("Calculator  Not called", trace);
    }

    [Fact]
    public async Task EvaluationRunsIndependentTasksAndSubmitsOnlyFinalAnswersAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string manifest = Path.Combine(directory, "metadata.jsonl");
        string output = Path.Combine(directory, "predictions.jsonl");
        var command = Command.Parse(["eval", "gaia", "--dataset", manifest, "--output", output,
            "--limit", "3", "--no-web"]);
        GaiaEvaluation.DatasetRow[] rows = [new("one", "First question", null, "UNSEEN_LABEL"),
            new("two", "Second question", null, "?"), new("three", "Third question", null, "True")];
        var handler = new ScriptedHandler(Complete("a", Message("One")), Complete("b", Message("Two")),
            Complete("c", Call("pending", "calculator", "{}")));
        using var session = new Session(handler, maxTurns: 1);
        try
        {
            List<GaiaEvaluation.ScoredAnswer> labels = [];
            Task<bool[]> Score(GaiaEvaluation.ScoredAnswer[] pairs, CancellationToken _)
            {
                labels.AddRange(pairs);
                return Task.FromResult(pairs.Select(pair => pair.Answer == pair.Expected).ToArray());
            }
            await GaiaEvaluation.RunBatchAsync(command, session.ConsoleSession, rows, null, Score, default);
            Assert.Equal(["UNSEEN_LABEL", "True"], labels.Select(label => label.Expected));
            string[] lines = await File.ReadAllLinesAsync(output);
            Assert.Equal(["{\"task_id\":\"one\",\"model_answer\":\"One\"}",
                "{\"task_id\":\"two\",\"model_answer\":\"Two\"}",
                "{\"task_id\":\"three\",\"model_answer\":\"\"}"], lines);
            Assert.Equal(["First question", "Second question", "Third question"],
                handler.Requests.Select(payload => payload.GetProperty("input").GetString()));
            Assert.All(handler.Requests, payload =>
            {
                Assert.False(payload.TryGetProperty("previous_response_id", out _));
                Assert.DoesNotContain("UNSEEN_LABEL", payload.ToString());
                string instructions = payload.GetProperty("instructions").GetString()!;
                Assert.Contains("only the final answer", instructions);
                Assert.Contains("percentage change with %", instructions);
                Assert.Contains("number-only request, return just the number", instructions);
            });
            await Assert.ThrowsAsync<IOException>(() =>
                GaiaEvaluation.RunBatchAsync(command, session.ConsoleSession, rows, null, Score, default));
            Assert.Equal(3, handler.Requests.Count);
        }
        finally
        {
            File.Delete(output);
            Directory.Delete(directory);
        }
    }

    [Fact]
    public async Task ImagePixelsAreSentOnlyOnceAndTheCalculatorEvidenceIsVisibleAsync()
    {
        var handler = new ScriptedHandler(
            Complete("visual", Call("a", "inspect_image", "{}"), Call("b", "inspect_image", "{}")),
            Complete("math", Call("c", "inspect_image", "{}"),
                Call("d", "calculator", """{"operation":"subtract","left":19,"right":12}""")),
            Complete("answer", Message("7")));
        using var session = new Session(handler);
        string file = Path.Combine(AppContext.BaseDirectory, "media", "orders.png");
        await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Compare orders.", "--no-web", "--file", file]),
            default);

        var first = handler.Requests[0];
        Assert.Equal("Compare orders.", first.GetProperty("input").GetString());
        Assert.Equal(["calculator", "inspect_image", "ocr_read", "unit_convert", "date_math"], first.GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString()));
        var results = handler.Requests[1].GetProperty("input");
        Assert.Equal("a", results[0].GetProperty("call_id").GetString());
        var image = Assert.Single(results[0].GetProperty("output").EnumerateArray());
        Assert.Equal("input_image", image.GetProperty("type").GetString());
        Assert.Equal("low", image.GetProperty("detail").GetString());
        string url = image.GetProperty("image_url").GetString()!;
        const string prefix = "data:image/jpeg;base64,";
        Assert.StartsWith(prefix, url);
        byte[] jpeg = Convert.FromBase64String(url[prefix.Length..]);
        using var data = SkiaSharp.SKData.CreateCopy(jpeg);
        using var codec = SkiaSharp.SKCodec.Create(data);
        Assert.Equal(SkiaSharp.SKEncodedImageFormat.Jpeg, codec.EncodedFormat);
        Assert.Equal((400, 250), (codec.Info.Width, codec.Info.Height));
        Assert.Contains("already supplied", results[1].GetProperty("output").GetString());
        Assert.Contains("already supplied", handler.Requests[2].GetProperty("input")[0].GetProperty("output").GetString());
        Assert.Contains("19 − 12 = 7", session.Output.ToString());
        Assert.DoesNotContain("base64", session.Output.ToString());
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(5, 0, 0)]
    [InlineData(2097153, 0, 0)]
    [InlineData(0, 2100, 2100)]
    [InlineData(0, 4097, 1)]
    public async Task InvalidImagesMakeNoApiRequestsAsync(int junkBytes, int width, int height)
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        try
        {
            if (width > 0)
            {
                using var bitmap = new SkiaSharp.SKBitmap(width, height);
                bitmap.Erase(SkiaSharp.SKColors.White);
                using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                await File.WriteAllBytesAsync(path, png.ToArray());
            }
            else
            {
                await File.WriteAllBytesAsync(path, new byte[junkBytes]);
            }

            var handler = new ScriptedHandler();
            using var session = new Session(handler);
            await Assert.ThrowsAsync<InvalidDataException>(() => session.ConsoleSession.RunAsync(
                Command.Parse(["ask", "Describe the picture.", "--file", path]), default));
            Assert.Empty(handler.Requests);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task APreviewPreservesTheAspectRatioOfALargerJpegAsync()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.JPEG");
        try
        {
            using var bitmap = new SkiaSharp.SKBitmap(1200, 300);
            bitmap.Erase(SkiaSharp.SKColors.Blue);
            using var jpeg = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90);
            await File.WriteAllBytesAsync(path, jpeg.ToArray());
            var attachment = await SimpleAgent.Tools.AttachmentReader.LoadAsync(path, default);
            Assert.Equal((512, 128), (attachment.Image!.Width, attachment.Image.Height));
            Assert.InRange(attachment.Image.Jpeg.Length, 1, SimpleAgent.Models.Documents.ImagePreview.MAX_BYTES);
            Assert.False(attachment.HasText);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task PdfEvidenceIsFetchedByPageAndNeverIncludedInTheFirstRequestAsync()
    {
        var handler = new ScriptedHandler(
            Complete("search", Call("a", "pdf_search", """{"query":"Delivery Window"}""")),
            Complete("read", Call("b", "pdf_read_page", """{"page":2,"offset":0}"""),
                Call("c", "pdf_read_page", """{"page":5,"offset":0}""")),
            Complete("answer", Message("14:30 (page 2)")));
        string file = Path.Combine(AppContext.BaseDirectory, "media", "dispatch-note.pdf");
        using var session = new Session(handler);
        await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Confirm the start time.", "--file", file,
            "--no-web"]), default);

        var first = handler.Requests[0];
        Assert.Equal(["calculator", "pdf_search", "pdf_read_page", "evidence_find", "unit_convert", "date_math"], first.GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString()));
        Assert.Equal("Confirm the start time.", first.GetProperty("input").GetString());
        string search = handler.Requests[1].GetProperty("input")[0].GetProperty("output").GetString()!;
        Assert.Contains("Matched 1 of 2 pages", search);
        Assert.Contains("Page 2", search);
        Assert.DoesNotContain("14:30", search);
        var read = handler.Requests[2].GetProperty("input");
        Assert.Contains("14:30", read[0].GetProperty("output").GetString());
        Assert.DoesNotContain("Shipment overview", read[0].GetProperty("output").GetString());
        Assert.StartsWith("Tool error:", read[1].GetProperty("output").GetString());
        Assert.All(handler.Requests, request => Assert.DoesNotContain("base64", request.ToString()));
        Assert.Contains("local text extraction", session.Output.ToString());
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(41, 0)]
    [InlineData(2097153, 0)]
    [InlineData(0, 1)]
    [InlineData(0, 33)]
    public async Task InvalidOrBlankPdfsMakeNoApiRequestsAsync(int junkBytes, int blankPages)
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.PDF");
        try
        {
            byte[] data = new byte[junkBytes];
            if (blankPages > 0)
            {
                var document = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
                for (int page = 0; page < blankPages; page++)
                {
                    document.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
                }

                data = document.Build();
            }

            await File.WriteAllBytesAsync(path, data);
            var handler = new ScriptedHandler();
            using var session = new Session(handler);
            await Assert.ThrowsAsync<InvalidDataException>(() => session.ConsoleSession.RunAsync(
                Command.Parse(["ask", "Find the time.", "--file", path]), default));
            Assert.Empty(handler.Requests);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ExportPublishesOnlyToTheAuthorizedFileAndReturnsAReceiptAsync()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        string path = Path.Combine(directory, "trip.md");
        try
        {
            var command = Command.Parse(["ask", "Save my report.", "--out", path, "--no-web"]);
            var handler = new ScriptedHandler(Complete("save", Call("a", "write_report", """{"markdown":"# Trip"}""")),
                Complete("answer", Message("Saved.")));
            using var session = new Session(handler, reports: new MarkdownReportWriter(command.Report!));
            await session.ConsoleSession.RunAsync(command, default);
            Assert.Equal("# Trip", await File.ReadAllTextAsync(path));
            var schema = handler.Requests[0].GetProperty("tools")[1];
            Assert.Equal("write_report", schema.GetProperty("name").GetString());
            Assert.Equal(["markdown"], schema.GetProperty("parameters").GetProperty("required").EnumerateArray()
                .Select(p => p.GetString()));
            Assert.DoesNotContain(directory, handler.Requests[0].ToString());
            Assert.Contains("Saved trip.md", handler.Requests[1].GetProperty("input")[0].GetProperty("output").GetString());
            Assert.Contains("6 UTF-8 bytes", session.Output.ToString());
            Assert.Throws<IOException>(() => Command.Parse(["ask", "Again.", "--out", path]));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task AnAnswerWithoutARequestedExportCannotClaimCompletionAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.md");
        var command = Command.Parse(["ask", "Save.", "--out", path]);
        using var session = new Session(new ScriptedHandler(Complete("answer", Message("Done."))),
            reports: new MarkdownReportWriter(command.Report!));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ConsoleSession.RunAsync(command, default));
        Assert.False(File.Exists(path));
        Assert.DoesNotContain("Completed", session.Output.ToString());
    }

    [Fact]
    public async Task RecordingReplaysTheExactTraceWithoutExecutingTheExportAgainAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string log = Path.Combine(directory.FullName, "run.jsonl");
            string report = Path.Combine(directory.FullName, "trip.md");
            var command = Command.Parse(["ask", "Save the total.", "--out", report, "--record", log, "--no-web"]);
            var handler = new ScriptedHandler(Complete("math",
                Call("a", "calculator", """{"operation":"multiply","left":3,"right":4}""")),
                Complete("export", Call("b", "write_report", """{"markdown":"# Total: 12"}""")),
                Complete("answer", Message("The total is 12.")));
            using var session = new Session(handler, reports: new MarkdownReportWriter(command.Report!));
            await session.ConsoleSession.RunAsync(command, default);
            File.Delete(report);

            using var output = new StringWriter();
            var console = AnsiConsole.Create(new AnsiConsoleSettings
            {
                Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No, Interactive = InteractionSupport.No
            });
            console.Profile.Width = 180;
            await new TraceDisplay(console).ReplayAsync(log, default);
            string expected = session.Output.ToString().Replace("LIVE  ·", "OFFLINE REPLAY  ·")
                .Replace("✓ Completed", "✓ Replayed (recorded totals)");
            Assert.Equal(expected, output.ToString());
            Assert.False(File.Exists(report));
            Assert.DoesNotContain("fixture", await File.ReadAllTextAsync(log));
            Assert.DoesNotContain("Authorization", await File.ReadAllTextAsync(log));
        }
        finally
        {
            directory.Delete(true);
        }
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

    private sealed class ScriptedHandler : HttpMessageHandler
    {
        internal ScriptedHandler(params string[] streams) => _streams = streams;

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
                Content = new StringContent(_streams[Requests.Count - 1], Encoding.UTF8, "text/event-stream")
            };
        }

        private readonly string[] _streams;
    }

    private sealed class Session : IDisposable
    {
        public Session(HttpMessageHandler handler, int maxTurns = 6, int timeoutSeconds = 120, bool interactive = false,
            IReportWriter? reports = null, IWebDocumentReader? documents = null, IWebPageReader? pages = null,
            IOcrReader? ocr = null, bool observeEvaluation = false, IEntityReader? entities = null,
            IUserClarification? clarification = null)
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
            Observer = new EvaluationObserver(trace);
            Runner = new AgentRunner(new ResponsesClient(_client, options, trace),
                new Toolbox(new TranscriptionClient(_client, options, trace), reports, documents, pages, ocr,
                    new ArchiveReader(), new SqliteWorksheetReader(), entities),
                observeEvaluation ? Observer : trace, runOptions, Logger);
            ConsoleSession = new ConsoleSession(Runner, trace, options, clarification);
        }

        public void Dispose()
        {
            _client.Dispose();
            Output.Dispose();
        }

        public StringWriter Output { get; } = new();
        public ConsoleSession ConsoleSession { get; }
        public AgentRunner Runner { get; }
        public EvaluationObserver Observer { get; }
        public RecordingLogger<AgentRunner> Logger { get; } = new();
        private readonly HttpClient _client;
    }
}
