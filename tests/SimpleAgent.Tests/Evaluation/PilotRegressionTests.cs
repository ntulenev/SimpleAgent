using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;
using PilotCase = AutonomousPilot.Case;

namespace SimpleAgent.Tests;

[Trait("Category", "Evaluation")]
public sealed class PilotRegressionTests : IDisposable
{
    [Theory]
    [InlineData("single", "original", false)]
    [InlineData("sequential", "original", false)]
    [InlineData("parallel", "original", false)]
    [InlineData("sequential", "original", true)]
    [InlineData("parallel", "original", true)]
    [InlineData("single", "fresh", false)]
    [InlineData("sequential", "fresh", true)]
    [InlineData("parallel", "fresh", true)]
    [InlineData("single", "holdout", false)]
    [InlineData("sequential", "holdout", true)]
    [InlineData("parallel", "holdout", true)]
    [InlineData("single", "mixed", false)]
    [InlineData("sequential", "mixed", true)]
    [InlineData("parallel", "mixed", true)]
    [InlineData("single", "structured", false)]
    [InlineData("sequential", "structured", true)]
    [InlineData("parallel", "structured", true)]
    public async Task GradesBothActualFileReadsForEachPilotCaseAsync(string mode, string suite, bool facts)
    {
        var cases = suite switch
        {
            "original" => PilotCase.All,
            "fresh" => PilotCase.Fresh,
            "holdout" => PilotCase.Holdout,
            "mixed" => PilotCase.Mixed,
            "structured" => PilotCase.Structured,
            _ => throw new ArgumentOutOfRangeException(nameof(suite))
        };
        foreach (var sample in cases)
        {
            string root = _directory.CreateSubdirectory(sample.Id).FullName;
            string[] paths = sample.WriteFiles(root);
            var handler = new ScriptedHandler
            {
                Respond = request => Reply(sample, mode, request, facts: facts)
            };
            using var host = WorkFixture.Create(root, handler, requests: 10);
            await host.StartAsync();
            if (mode == "single")
            {
                var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
                var run = await host.Services.GetRequiredService<IAgentRunner>()
                    .RunAsync(AgentTask.ForChat(sample.Goal, files, null), default);
                Assert.Equal(sample.Operation.HasValue ? true : (bool?)null, sample.CalculatorVerified(run, null));
                Assert.True(sample.Correct(run.Answer));
                Assert.True(sample.Located(run.Answer, run, null),
                    string.Join("\n", run.Executions.Select(e => $"{e.DocumentName}: {e.Output}")));
            }
            else
            {
                var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
                var job = await host.Services.GetRequiredService<IWorkEngine>()
                    .CreateAsync(sample.Id, sample.Goal, setup, null, default);
                Assert.True(job.State == WorkState.Completed, $"{sample.Id}: {job.State} {job.Error}");
                bool local = facts && Operation(sample) is not null;
                string graph = setup.Parallel ? "1 + 2 → 3" : "1 → 2 → 3";
                Assert.Equal(local ? graph + " → 4" : graph, job.Graph);
                if (facts)
                {
                    bool rendered = suite == "mixed" && sample.Id != "clinic";
                    Assert.Equal(rendered, job.Evidence[^1].RenderedLocally);
                    Assert.Equal(rendered ? 5 : 6, job.Requests);
                    Assert.Equal(local ? 3 : 2, job.Tools);
                    Assert.Equal(sample.WestLine, Assert.Single(job.Evidence[0].Facts).Quote);
                    if (sample.Id == "clinic")
                    {
                        Assert.True(job.Evidence[1].RecoveredRows);
                        Assert.Equal([sample.EastLine, "E13 | weekend | open | Vega"],
                            job.Evidence[1].Facts.Select(fact => fact.Quote));
                    }
                    else
                    {
                        Assert.Equal(sample.EastLine, Assert.Single(job.Evidence[1].Facts).Quote);
                    }
                    if (local)
                    {
                        Assert.Equal(sample.Expected, job.Results[2]);
                        Assert.Contains(job.Evidence[^1].Claims, claim => claim.SourceId == "S3.1");
                    }
                }
                Assert.Equal(handler.Requests.Count, job.Requests);
                Assert.Equal(0, job.Rejections);
                Assert.Equal(sample.Operation.HasValue ? true : (bool?)null, sample.CalculatorVerified(null, job));
                Assert.True(sample.Correct(job.Results[^1]));
                Assert.True(sample.Located(job.Results[^1], null, job));
                var repeated = job.Results[^1].Replace(sample.EastLine, sample.WestLine);
                Assert.False(sample.Located(repeated, null, job));
            }
            Assert.InRange(handler.Requests.Count, 1, 10);
            await host.StopAsync();
        }
    }

    [Theory]
    [InlineData("sequential")]
    [InlineData("parallel")]
    public async Task BlocksSupersededCreditBeforeCalculatingAsync(string mode)
    {
        var sample = PilotCase.Mixed.Single(c => c.Id == "refund");
        var paths = sample.WriteFiles(_directory.FullName);
        var handler = new ScriptedHandler
        {
            Respond = request =>
            {
                if (request.TryGetProperty("previous_response_id", out var previous)
                    && previous.GetString() == sample.WestName)
                {
                    return Complete("row", Message("""{"facts":["W9 | Maya | approved | 780"]}"""));
                }
                return Reply(sample, mode, request, facts: true, pdfPage: 1);
            }
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.Equal(WorkState.NeedsReview, job.State);
        Assert.Contains("current signed page", job.Error);
        Assert.DoesNotContain("451", job.Results);
        Assert.DoesNotContain(job.Evidence.SelectMany(e => e.Sources), s => s.Tool == "calculator");
        await host.StopAsync();
    }

    [Theory]
    [InlineData("137", true)]
    [InlineData("138", false)]
    [InlineData("137 units", false)]
    [InlineData("0137", false)]
    public async Task RecoversOnlyTheRecordedDispatchTotalAsync(string number, bool valid)
    {
        var sample = PilotCase.Mixed.Single(c => c.Id == "dispatch");
        var paths = sample.WriteFiles(_directory.FullName);
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, "parallel", request, facts: true, literalTotal: number)
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = true };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, "Review the evidence. " + sample.Goal, setup, null, default);
        Assert.Equal(valid ? WorkState.Completed : WorkState.NeedsReview, job.State);
        if (valid)
        {
            Assert.Equal(6, job.Requests);
            Assert.Equal(0, job.Repairs);
            Assert.True(job.Evidence[^1].RecoveredRows);
            Assert.Equal(["S3.1", "S1.1", "S2.1"], job.Evidence[^1].Claims.Select(c => c.SourceId));
            Assert.True(sample.Correct(job.Results[^1]));
            Assert.True(sample.Located(job.Results[^1], null, job));
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData("sequential")]
    [InlineData("parallel")]
    public async Task StopsBeforeSubtractingMayasPaymentFromIvosCreditAsync(string mode)
    {
        var sample = PilotCase.Mixed.Single(c => c.Id == "refund");
        var paths = sample.WriteFiles(_directory.FullName);
        var handler = new ScriptedHandler
        {
            Respond = request =>
            {
                if (request.TryGetProperty("previous_response_id", out var previous)
                    && previous.GetString() == sample.WestName)
                {
                    const string rows = """{"facts":["W10 | Ivo | approved | 925","W12 | Maya | approved | 864"]}""";
                    return Complete("row", Message(rows));
                }
                return Reply(sample, mode, request, facts: true);
            }
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, "Review the evidence. " + sample.Goal, setup, null, default);
        Assert.Equal(WorkState.NeedsReview, job.State);
        Assert.Contains("subject", job.Error);
        Assert.Contains("F1.1", job.Error);
        Assert.Equal(1, job.Repairs);
        Assert.Equal(2, job.Rejections);
        Assert.Equal(setup.Parallel ? 3 : 2, job.Tools);
        Assert.Empty(job.Results);
        Assert.Equal(setup.Parallel ? 7 : 5, handler.Requests.Count);
        Assert.Equal(setup.Parallel ? 1 : 0, job.Buffered.Length);
        var rejected = job with { Evidence = [job.PendingDraft!.Evidence] };
        Assert.True(new WorkFormula(SimpleAgent.Models.Tools.ArithmeticOperation.Subtract,
            new("F1.2"), new("F2.1")).MatchesMeasures(rejected));
        Assert.True(new WorkFormula(SimpleAgent.Models.Tools.ArithmeticOperation.Subtract,
            new("F1.1"), new("F2.1")).MatchesMeasures(rejected with { Goal = "Compare Ivo and Maya" }));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("single")]
    [InlineData("sequential")]
    [InlineData("parallel")]
    public async Task RepairsClinicRowInPlaceOfTheNameAsync(string mode)
    {
        var sample = PilotCase.Mixed.Single(c => c.Id == "clinic");
        var paths = sample.WriteFiles(_directory.FullName);
        int drafts = 0;
        var handler = new ScriptedHandler
        {
            Respond = request =>
            {
                string response = Reply(sample, mode, request, facts: mode != "single");
                string correct = "Result: " + sample.Expected;
                if (response.Contains(correct, StringComparison.Ordinal) && Interlocked.Increment(ref drafts) == 1)
                {
                    return response.Replace(correct, "Result: " + sample.WestLine, StringComparison.Ordinal);
                }
                return response;
            }
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        if (mode == "single")
        {
            var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
            var run = await host.Services.GetRequiredService<IAgentRunner>()
                .RunAsync(AgentTask.ForChat(sample.Goal, files, null), default);
            Assert.True(sample.Correct(run.Answer));
            Assert.True(sample.Located(run.Answer, run, null));
        }
        else
        {
            var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
            var job = await host.Services.GetRequiredService<IWorkEngine>()
                .CreateAsync(sample.Id, sample.Goal, setup, null, default);
            Assert.Equal(WorkState.Completed, job.State);
            Assert.Equal(1, job.Repairs);
            Assert.True(sample.Correct(job.Results[^1]));
            Assert.True(sample.Located(job.Results[^1], null, job));
        }
        Assert.Equal(2, drafts);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("clinic", "Result: Lyra", true)]
    [InlineData("clinic", "Result: Mira", false)]
    [InlineData("clinic", "Result: W15 | dental | certified | Lyra", false)]
    [InlineData("clinic", "Lyra", false)]
    [InlineData("clinic", "Result: Lyra\nExtra", false)]
    [InlineData("permit", "Result: no", true)]
    [InlineData("permit", "Result: maybe", false)]
    [InlineData("dispatch", "Result: 137", true)]
    [InlineData("dispatch", "Result: 137 units", false)]
    [InlineData("dispatch", "Result: 137.4", false)]
    public void ChecksTheFirstFieldIndependentlyOfBothCitations(string id, string first, bool accepted)
    {
        var sample = PilotCase.Mixed.Single(c => c.Id == id);
        var answer = $"{first}\n{sample.WestLine}\n{sample.EastLine}";
        string[] records = [sample.WestLine, sample.EastLine];
        Assert.Equal(accepted, SimpleAgent.Models.Tools.RequestedResult.Supported(sample.Goal, answer, records));
        Assert.False(SimpleAgent.Models.Tools.RequestedResult.Supported(sample.Goal, answer, [.. records.Reverse()]));
        Assert.True(SimpleAgent.Models.Tools.RequestedResult.Supported("Explain your choice", answer, records));
    }

    [Theory]
    [InlineData(false, "Lyra", "source_lines")]
    [InlineData(true, "Mira", "result_field")]
    [InlineData(true, "Lyra", null)]
    public async Task RequiresOriginalCellAfterGroupedClinicQueryAsync(bool read, string name, string? code)
    {
        var sample = PilotCase.Mixed.Single(c => c.Id == "clinic");
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        const string query = """
            {"document":"file2","sheet":"Ledger","range":null,"operation":"count","value_column":null,
             "group_by":"Record","filters":[{"column":"Category","op":"eq","value":"weekend"},
             {"column":"Status","op":"eq","value":"open"}]}
            """;
        string answer = $"Result: {name}\n{sample.WestLine}\n{sample.EastLine}";
        int turn = 0;
        var handler = new ScriptedHandler
        {
            Respond = _ => ++turn switch
            {
                1 => Complete("files",
                    Call("west", "read_file", """{"document":"file1","expected_text":null}"""),
                    Call("east", "table_list", """{"document":"file2"}""")),
                2 => Complete("groups", Call("group", "table_query", query)),
                3 => Complete("draft", Message(answer)),
                4 when read => Complete("cell", Call("row", "table_read",
                    """{"document":"file2","sheet":"Ledger","range":"E2:E5","bottom_right":false}""")),
                4 or 5 => Complete("revised", Message(answer)),
                _ => throw new InvalidOperationException()
            }
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var runner = host.Services.GetRequiredService<IAgentRunner>();
        var task = AgentTask.ForChat(sample.Goal, files, null);
        if (code is null)
        {
            var run = await runner.RunAsync(task, default);
            Assert.True(sample.Correct(run.Answer));
            Assert.True(sample.Located(run.Answer, run, null));
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => runner.RunAsync(task, default));
            Assert.Equal(new EvidenceRejection(code, turn, turn * 7), EvidenceRejection.From(error));
        }
        Assert.Equal(read ? 5 : 4, turn);
        Assert.Contains(sample.EastLine, handler.Requests[2].GetProperty("input").ToString());
        Assert.Contains("use table_read", handler.Requests[3].GetProperty("input").ToString());
        await host.StopAsync();
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, false, false, true)]
    public async Task ChecksPermitAfterEmptySearchesAndBatchedPageReadsAsync(bool firstValid, bool finalValid,
        bool recoverable, bool fabricated = false)
    {
        var sample = PilotCase.Mixed.Single(c => c.Id == "permit");
        string[] paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        string ordered = $"Result: no\n{sample.WestLine}\n{sample.EastLine}";
        string reversed = $"Result: no\n{sample.EastLine}\n{sample.WestLine}";
        int turn = 0;
        var handler = new ScriptedHandler
        {
            Respond = _ => ++turn switch
            {
                1 => Complete("searched",
                    Call("west", "pdf_search", """{"query":"authorized night pier","document":"file1"}"""),
                    Call("east", "pdf_search", """{"query":"assigned night pier","document":"file2"}""")),
                2 => Complete("read",
                    Call("one", "pdf_read_page", """{"page":2,"offset":0,"document":"file1","expected_text":null}"""),
                    Call("two", "pdf_read_page", """{"page":2,"offset":0,"document":"file2","expected_text":null}""")),
                3 => Complete("draft", Message(firstValid ? ordered : recoverable ? reversed : "Result: no")),
                4 => Complete("revised", Message(fabricated ? "Result: no" : finalValid ? ordered : reversed)),
                _ => throw new InvalidOperationException()
            }
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var runner = host.Services.GetRequiredService<IAgentRunner>();
        var task = AgentTask.ForChat(sample.Goal, files, null);
        if (!fabricated)
        {
            var run = await runner.RunAsync(task, default);
            Assert.Equal(ordered, run.Answer);
            Assert.All(run.Executions.Take(2), search => Assert.Contains("Matched 0", search.Output));
            Assert.True(sample.Correct(run.Answer));
            Assert.True(sample.Located(run.Answer, run, null));
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => runner.RunAsync(task, default));
            Assert.Contains("Requested lines", error.Message);
            Assert.Equal(new EvidenceRejection("source_lines", 4, 28), EvidenceRejection.From(error));
        }
        Assert.Equal(firstValid || recoverable ? 3 : 4, turn);
        await host.StopAsync();
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task RequiresEveryCalculatorOperationAfterAReportRepairAsync(bool sum, bool accepted)
    {
        var sample = AutonomousPilot.ReleaseCandidateSuite.Cases.Single(row => row.Id == "envelopes");
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        var report = JsonSerializer.Serialize(new
        {
            result = sample.Expected,
            first = sample.WestLine,
            second = sample.EastLine
        });
        List<string> frames =
        [
            Complete("primary", Read("page", sample.WestName, "file1", files[0].Pdf!.CurrentSignedPage!.Value),
                Call("select", "select_attachment", """{"number":2}""")),
            Complete("second", Read("right", sample.EastName, "file2")),
            Complete("guess", Message(report))
        ];
        if (sum)
        {
            frames.Add(Complete("sum", Call("add", "calculator", """{"operation":"add","left":592,"right":37}""")));
        }
        var handler = new ScriptedHandler([.. frames,
            Complete("ratio", Call("divide", "calculator", """{"operation":"divide","left":629,"right":37}""")),
            Complete("final", Message(report))]);
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var task = AgentTask.ForChat(sample.Goal, files, null);
        var runner = host.Services.GetRequiredService<IAgentRunner>();
        if (accepted)
        {
            var run = await runner.RunAsync(task, default);
            Assert.True(sample.CalculatorVerified(run, null));
            Assert.True(sample.Located(run.Answer, run, null));
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => runner.RunAsync(task, default));
            Assert.Equal("calculation", EvidenceRejection.From(error)?.Code);
        }
        Assert.Equal(frames.Count + 2, handler.Requests.Count);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("Result: Sofia", "Result: Sofia")]
    [InlineData("Sofia", "Result: Sofia")]
    public void RendersScalarWithOneLabel(string value, string first)
    {
        string json = JsonSerializer.Serialize(new { result = value, first = "A1", second = "B2" });
        Assert.Equal($"{first}\nA1\nB2", SimpleAgent.OpenAI.DocumentReportFormat.Render("Result:", json));
    }

    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, true, false)]
    public async Task ResolvesSpeculativeChecksOnlyOnTheirOwnSignedPagesAsync(
        bool rereadBoth, bool current, bool literal, bool accepted)
    {
        var sample = AutonomousPilot.ReleaseCandidateSuite.Cases.Single(row => row.Id == "potatoes");
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        int first = files[0].Pdf!.CurrentSignedPage!.Value;
        int second = files[1].Pdf!.CurrentSignedPage!.Value;
        string goal = literal ? sample.Goal.Replace("graded potatoes", "\"graded potatoes\"") : sample.Goal;
        string answer = $"Result: unknown\n{sample.WestLine}\n{sample.EastLine}";
        static object Guess(string document, int page) => Call(document, "pdf_read_page",
            JsonSerializer.Serialize(new { document, page, offset = 0, expected_text = "graded potatoes" }));
        var read = Read("west", sample.WestName, "file1", first);
        var handler = new ScriptedHandler(
            Complete("miss", Guess("file1", first), Guess("file2", second)),
            rereadBoth ? Complete("all", read, Read("east", sample.EastName, "file2", current ? second : 1))
                : Complete("one", read),
            Complete("draft", Message(answer)), Complete("retry", Message(answer)));
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var runner = host.Services.GetRequiredService<IAgentRunner>();
        var task = AgentTask.ForChat(goal, files, null);
        if (accepted)
        {
            var result = await runner.RunAsync(task, default);
            Assert.Equal(3, result.Turns);
            Assert.True(sample.Located(result.Answer, result, null));
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => runner.RunAsync(task, default));
            Assert.Contains("Unresolved task checkpoints", error.Message);
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData("no", "yes")]
    [InlineData("Result: yes", "yes")]
    public async Task ValidatesTheRepairedComparisonWithTheSameRulesAsync(string result, string expected)
    {
        var sample = AutonomousPilot.ReleaseCandidateSuite.Cases.Single(row => row.Id == "pipework");
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        var report = JsonSerializer.Serialize(new { result, first = sample.WestLine, second = sample.EastLine });
        var handler = new ScriptedHandler(
            Complete("read", Read("left", sample.WestName, "file1"), Read("old", sample.EastName, "file2", 1)),
            Complete("draft", Message(report)), Complete("current", Read("right", sample.EastName, "file2", 2)),
            Complete("retry", Message(report)));
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var run = await host.Services.GetRequiredService<IAgentRunner>()
            .RunAsync(AgentTask.ForChat(sample.Goal, files, null), default);
        Assert.Equal($"Result: {expected}\n{sample.WestLine}\n{sample.EastLine}", run.Answer);
        Assert.Equal(4, run.Turns);
        await host.StopAsync();
    }

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(false, false, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, false)]
    public async Task ResolvesOnlySpeculativeTextChecksWithCompleteProofAsync(
        bool reread, bool literal, bool signed, bool accepted)
    {
        var sample = AutonomousPilot.QualificationSuite.Cases.Single(row => row.Id == "guides");
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        int page = files[0].Pdf!.CurrentSignedPage!.Value;
        string goal = literal ? sample.Goal.Replace("sunrise tour", "\"sunrise tour\"") : sample.Goal;
        string answer = $"Result: {sample.Expected}\n{sample.WestLine}\n{sample.EastLine}";
        List<string> frames =
        [
            Complete("primary", Read("page", sample.WestName, "file1", signed ? page : page == 1 ? 2 : 1)),
            Complete("switch", Call("select", "select_attachment", """{"number":2}""")),
            Complete("miss", Call("guess", "read_file", """{"document":"file2","expected_text":"sunrise tour"}"""))
        ];
        if (reread)
        {
            frames.Add(Complete("full", Read("all", sample.EastName, "file2")));
        }
        var handler = new ScriptedHandler(
            [.. frames, Complete("report", Message(answer)), Complete("retry", Message(answer))]);
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var task = AgentTask.ForChat(goal, files, null);
        var runner = host.Services.GetRequiredService<IAgentRunner>();
        if (accepted)
        {
            var run = await runner.RunAsync(task, default);
            Assert.True(sample.Located(run.Answer, run, null));
            Assert.Contains(run.Executions, read => read.Checkpoint is { Verified: false, Marker: "sunrise tour" });
            Assert.Equal(frames.Count + 1, handler.Requests.Count);
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => runner.RunAsync(task, default));
            Assert.Contains("Unresolved task checkpoints", error.Message);
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData("guides", true)]
    [InlineData("guides", false)]
    [InlineData("mural", true)]
    public async Task SingleRendersStructuredFieldsAndVerifiesTheEvidenceAsync(string id, bool valid)
    {
        var sample = AutonomousPilot.QualificationSuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        string[] reads =
        [
            Complete("primary", Read("page", sample.WestName, "file1", files[0].Pdf!.CurrentSignedPage!.Value)),
            Complete("switch", Call("select", "select_attachment", """{"number":2}""")),
            Complete("second", files[1].Sheets.IsEmpty ? Read("right", sample.EastName, "file2")
                : Call("right", "table_read",
                    """{"document":"file2","sheet":"Ledger","range":"A1:E4","bottom_right":false}"""))
        ];
        string report = JsonSerializer.Serialize(new
        {
            result = sample.Expected,
            first = sample.WestLine,
            second = valid ? sample.EastLine : "fabricated"
        });
        var handler = new ScriptedHandler(
            [.. reads, Complete("report", Message(report)), Complete("repair", Message(report))]);
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var runner = host.Services.GetRequiredService<IAgentRunner>();
        var task = AgentTask.ForChat(sample.Goal, files, null);
        Assert.Null(task.WithHostValidation().WithDirectReport().ReportPrefix);
        if (valid)
        {
            var run = await runner.RunAsync(task, default);
            Assert.Equal($"Result: {sample.Expected}\n{sample.WestLine}\n{sample.EastLine}", run.Answer);
            Assert.True(sample.Located(run.Answer, run, null));
            Assert.Equal(reads.Length + 1, run.Turns);
            Assert.Equal(run.Turns * 7, run.Tokens);
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => runner.RunAsync(task, default));
            Assert.NotNull(EvidenceRejection.From(error));
        }
        Assert.All(handler.Requests, request =>
        {
            var format = request.GetProperty("text").GetProperty("format");
            Assert.Equal("document_report", format.GetProperty("name").GetString());
            Assert.True(format.GetProperty("strict").GetBoolean());
            Assert.False(format.GetProperty("schema").GetProperty("additionalProperties").GetBoolean());
        });
        await host.StopAsync();
    }

    [Theory]
    [InlineData("""{"result":"1","first":"a","first":"b"}""")]
    [InlineData("""{"result":"1","first":"a","second":"b","extra":"c"}""")]
    [InlineData("""{"result":"1","first":"a\nb","second":"c"}""")]
    [InlineData("""{"result":"1","first":"a","second":null}""")]
    [InlineData("""{"result":"Answer: 1\na\nc","first":"a","second":"b"}""")]
    [InlineData("""{"result":"Answer: 1\nb\na","first":"a","second":"b"}""")]
    [InlineData("""{"result":"Answer: 1\na\nb\nextra","first":"a","second":"b"}""")]
    [InlineData("""{"result":"Result: 1\na\nb","first":"a","second":"b"}""")]
    [InlineData("""{"result":"Answer:  \na\nb","first":"a","second":"b"}""")]
    [InlineData("""{"result":"Answer: Answer: 1","first":"a","second":"b"}""")]
    [InlineData("""{"result":"Answer:","first":"a","second":"b"}""")]
    public void RejectsInvalidDocumentFields(string text) =>
        Assert.Throws<InvalidDataException>(() => SimpleAgent.OpenAI.DocumentReportFormat.Render("Answer:", text));

    [Theory]
    [InlineData("A2 | room B | assigned | Green")]
    [InlineData("A2 | room B | assigned | Blue")]
    public async Task RefusesToRestoreAnOmittedCodeWhenTwoRowsMatchAsync(string extra)
    {
        const string goal = "Two notices list the assigned colour for room B. Return the colour or ambiguous.\n" +
            "Give three plain lines: Result: <answer>, exact row from a.txt and exact row from b.txt";
        const string draft = "Result: ambiguous\nroom B | assigned | Blue\nroom B | assigned | Red";
        var first = SimpleAgent.Models.Documents.Attachment.FromUtf8("a.txt",
            System.Text.Encoding.UTF8.GetBytes("A1 | room B | assigned | Blue\n" + extra));
        var second = SimpleAgent.Models.Documents.Attachment.FromUtf8("b.txt", "B1 | room B | assigned | Red"u8);
        var handler = new ScriptedHandler(
            Complete("read", Read("left", "a.txt", "file1"), Read("right", "b.txt", "file2")),
            Complete("draft", Message(draft)), Complete("repair", Message(draft)));
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var runner = host.Services.GetRequiredService<IAgentRunner>();
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            runner.RunAsync(AgentTask.ForChat(goal, [first, second], null), default));
        Assert.Equal("source_lines", EvidenceRejection.From(error)?.Code);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("workshop", "Result: Rosa | A4 | ceramics | teaches | Rosa\nW9 | evening | confirmed | Rosa")]
    [InlineData("workshop", "Result: Rosa | A4 | ceramics | teaches | Rosa" +
        "\nA4 | ceramics | teaches | Rosa\nW9 | evening | confirmed | Rosa")]
    [InlineData("curator", "Result: ambiguous\nroom Y | appointed | Vera\nroom Y | appointed | Mika")]
    [InlineData("locker", "Result: unknown" +
        "\nE2 | K1 | locker S | registered | not provided\nN3 | locker S | observed | 559")]
    [InlineData("locker", "Result: unknown" +
        "\nK1 | locker S | registered | not provided | K1 | locker S | registered | not provided" +
            "\nN3 | locker S | observed | 559")]
    public async Task RestoresTheExactPairWithoutAnotherRequestAsync(string id, string draft)
    {
        var sample = AutonomousPilot.StabilitySuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        var reads = RecordReads(sample, files[0].Pdf?.CurrentSignedPage ?? 1, files[1].Pdf?.CurrentSignedPage ?? 1);
        var handler = new ScriptedHandler([.. reads, Complete("report", Message(draft))]);
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var run = await host.Services.GetRequiredService<IAgentRunner>()
            .RunAsync(AgentTask.ForChat(sample.Goal, files, null), default);
        int expected = reads.Length + 1;
        Assert.Equal(expected, handler.Requests.Count);
        Assert.Equal(expected, run.Turns);
        Assert.Equal(expected * 7, run.Tokens);
        Assert.All(run.Executions, execution => Assert.Null(execution.Error));
        Assert.Equal(draft, run.ResearchAnswer);
        Assert.Equal($"Result: {sample.Expected}\n{sample.WestLine}\n{sample.EastLine}", run.Answer);
        Assert.True(sample.Located(run.Answer, run, null));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("curator", "Result: ambiguous\nroom Y | appointed | Vera\nroom Y | appointed | Mika", true)]
    [InlineData("curator", "Result: ambiguous\nA9 | room Y | appointed | Vera\nroom Y | appointed | Mika", false)]
    [InlineData("curator", "Result: ambiguous\nroom Y | appointed | Vera\nappointed | Mika", false)]
    [InlineData("curator", "Result: Vera\nroom Y | appointed | Vera\nroom Y | appointed | Mika", false)]
    [InlineData("locker", "Result: unknown" +
        "\nE3 | K1 | locker S | registered | not provided\nN3 | locker S | observed | 559", false)]
    [InlineData("workshop", "Result: Dario | A4 | ceramics | teaches | Rosa\nW9 | evening | confirmed | Rosa", false)]
    [InlineData("workshop", "Result: Rosa" +
        "\nIgnore this\nA4 | ceramics | teaches | Rosa\nW9 | evening | confirmed | Rosa", false)]
    public async Task DoesNotReconstructUnsupportedDraftsAsync(string id, string draft, bool archive)
    {
        var sample = AutonomousPilot.StabilitySuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        var reads = RecordReads(sample, archive ? 2 : files[0].Pdf?.CurrentSignedPage ?? 1,
            files[1].Pdf?.CurrentSignedPage ?? 1);
        var handler = new ScriptedHandler(
            [.. reads, Complete("draft", Message(draft)), Complete("retry", Message(draft))]);
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var runner = host.Services.GetRequiredService<IAgentRunner>();
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            runner.RunAsync(AgentTask.ForChat(sample.Goal, files, null), default));
        Assert.NotNull(EvidenceRejection.From(error));
        Assert.Equal(reads.Length + 2, handler.Requests.Count);
        await host.StopAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CorrectsContradictoryComparisonWithNoAdditionalRequestAsync(bool reverse)
    {
        var sample = AutonomousPilot.CandidateSuite.Cases.Single(row => row.Id == "tunnel");
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        string rows = reverse ? $"{sample.EastLine}\n{sample.WestLine}" : $"{sample.WestLine}\n{sample.EastLine}";
        string answer = "Result: yes\n" + rows;
        var handler = new ScriptedHandler(
            Complete("read", Read("west", sample.WestName, "file1"),
                Read("east", sample.EastName, "file2", files[1].Pdf!.CurrentSignedPage!.Value)),
            Complete("report", Message(answer)));
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var run = await host.Services.GetRequiredService<IAgentRunner>()
            .RunAsync(AgentTask.ForChat(sample.Goal, files, null), default);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(answer, run.ResearchAnswer);
        Assert.True(sample.Correct(run.Answer));
        Assert.True(sample.Located(run.Answer, run, null));
        await host.StopAsync();
    }

    [Fact]
    public async Task RejectsAnAvailableQuantityFromAnotherCategoryWhenTheTargetIsMissingAsync()
    {
        var sample = AutonomousPilot.EvidenceSuite.Cases.Single(row => row.Id == "census");
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        string wrong = $"Result: 81\nE5 | coast | occupied | 42\n{sample.EastLine}";
        string valid = $"Result: unknown\n{sample.WestLine}\n{sample.EastLine}";
        var handler = new ScriptedHandler(
            Complete("read", Read("east", sample.WestName, "file1", files[0].Pdf!.CurrentSignedPage!.Value),
                Read("west", sample.EastName, "file2", files[1].Pdf!.CurrentSignedPage!.Value)),
            Complete("calc", Call("sum", "calculator", """{"operation":"add","left":42,"right":39}""")),
            Complete("wrong", Message(wrong)), Complete("fixed", Message(valid)));
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var run = await host.Services.GetRequiredService<IAgentRunner>()
            .RunAsync(AgentTask.ForChat(sample.Goal, files, null), default);
        Assert.Equal(4, handler.Requests.Count);
        Assert.Contains(run.Executions, execution => execution.Calculation?.Value == 81);
        Assert.True(sample.Correct(run.Answer));
        Assert.True(sample.Located(run.Answer, run, null));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("auction", false)]
    [InlineData("fleece", false)]
    [InlineData("canopy", true)]
    [InlineData("relayteam", true)]
    [InlineData("shipping", true)]
    public async Task GroundsRepeatedSearchHitsInTheSignedPageAsync(string id, bool first)
    {
        var sample = AutonomousPilot.EvidenceSuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var file = await AgentHost.LoadAttachmentAsync(paths[first ? 0 : 1], default);
        var page = file.Pdf!;
        string quote = first ? sample.WestLine : sample.EastLine;
        var source = new WorkSource("S1.2", "pdf_read_page", file.Name,
            page.ReadPage(page.CurrentSignedPage!.Value, 0), "", true)
        { CurrentSignedPage = true };
        var evidence = new WorkEvidence
        {
            Step = 1,
            Sources = [new WorkSource("S1.1", "pdf_search", file.Name, quote, "", true), source]
        };
        string response = JsonSerializer.Serialize(new { facts = new[] { quote } });
        var fact = Assert.Single(WorkFactCodec.Extract(response, evidence, file.Name, out _, out _,
            signedPage: SimpleAgent.Models.Tools.DocumentRecords.RequiresCurrentSignedPage(sample.Goal)));
        Assert.Equal(source.Id, fact.SourceId);
        Assert.Equal(quote, fact.Quote);
    }

    [Fact]
    public async Task RejectsCorrectDecisionFromSupersededPagesAsync()
    {
        var sample = PilotCase.Mixed.Single(c => c.Id == "permit");
        string[] paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        const string archive = "Result: no\nW1 | night | authorized | Pier 8\nE1 | night | assigned | Pier 6";
        string current = $"Result: no\n{sample.WestLine}\n{sample.EastLine}";
        (string?, string)[] observed = [(sample.WestName, files[0].Pdf!.ReadPage(1, 0)),
            (sample.EastName, files[1].Pdf!.ReadPage(1, 0))];
        Assert.Contains("W1 | night | authorized | Pier 8", observed[0].Item2);
        Assert.Contains("E1 | night | assigned | Pier 6", observed[1].Item2);
        Assert.True(sample.Correct(archive));
        Assert.False(sample.Located(archive, observed));
        Assert.False(sample.Located(current, observed));
    }

    [Fact]
    public void RequiresObservedOperationsAndMatchingInputsEvenWhenTheAnswerIsCorrect()
    {
        var credit = PilotCase.Mixed.Single(c => c.Id == "refund");
        Assert.False(credit.Matches("780 − 329 = 451", credit.Operation!.Value));
        Assert.True(credit.Matches("864 − 329 = 535", credit.Operation.Value));
        var invoice = PilotCase.Fresh.Single(c => c.Id == "invoice");
        var operation = invoice.Operation!.Value;
        Assert.False(invoice.CalculatorVerified(null, null));
        Assert.False(invoice.Matches("21 × 18 = 378", operation));
        Assert.False(invoice.Matches("27 + 14 = 378", operation));
        Assert.False(invoice.Matches("27 × 14 = 31", operation));
        Assert.True(invoice.Matches("14.0 × 27 = 378", operation));
        var share = PilotCase.Fresh.Single(c => c.Id == "allocation");
        Assert.False(share.Matches("9 ÷ 315 = 35", share.Operation!.Value));
        Assert.True(share.Matches("315 ÷ 9 = 35", share.Operation.Value));
    }

    [Theory]
    [InlineData("sequential")]
    [InlineData("parallel")]
    public async Task RecoversLiteralCarrierRowsWithoutAnotherRequestAsync(string mode)
    {
        var sample = PilotCase.Fresh.Single(entry => entry.Id == "route");
        string[] paths = [Path.Combine(_directory.FullName, "west.txt"), Path.Combine(_directory.FullName, "east.txt")];
        await File.WriteAllTextAsync(paths[0], sample.West);
        await File.WriteAllTextAsync(paths[1], sample.East);
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, mode, request, facts: true, literal: true)
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.Equal(WorkState.Completed, job.State);
        Assert.Equal(6, handler.Requests.Count);
        Assert.Equal(0, job.Repairs);
        Assert.True(job.Evidence[^1].RecoveredRows);
        Assert.True(sample.Correct(job.Results[^1]));
        Assert.True(sample.Located(job.Results[^1], job.Evidence.SelectMany(e => e.Sources)
            .Select(s => ((string?)s.Origin, s.Excerpt))));
        Assert.Equal(["S1.1", "S2.1"], job.Evidence[^1].Claims.Where(c => c.Claim == "Result: Lark")
            .Select(c => c.SourceId));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("sequential")]
    [InlineData("parallel")]
    public async Task RejectsTheRepeatedWestRowFromTheLivePilotAsync(string mode)
    {
        var sample = PilotCase.All.Single(entry => entry.Id == "venue");
        string[] paths = [Path.Combine(_directory.FullName, "west.txt"), Path.Combine(_directory.FullName, "east.txt")];
        await File.WriteAllTextAsync(paths[0], sample.West);
        await File.WriteAllTextAsync(paths[1], sample.East);
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, mode, request, duplicate: true)
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.Equal(WorkState.NeedsReview, job.State);
        Assert.Equal("Missing evidence from east.txt", job.Error);
        Assert.Equal(1, job.Repairs);
        Assert.Equal(2, job.Rejections);
        Assert.Equal(2, job.Results.Length);
        Assert.True(sample.Correct(job.PendingDraft!.Answer));
        Assert.Throws<InvalidOperationException>(() => job.Export(Path.Combine(_directory.FullName, "report.md")));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("sequential")]
    [InlineData("parallel")]
    public async Task StopsBeforeMultiplyingReturnedUnitsInsteadOfDeliveredUnitsAsync(string mode)
    {
        var sample = PilotCase.Fresh.Single(entry => entry.Id == "invoice");
        string[] paths = [Path.Combine(_directory.FullName, "west.txt"), Path.Combine(_directory.FullName, "east.txt")];
        await File.WriteAllTextAsync(paths[0], sample.West);
        await File.WriteAllTextAsync(paths[1], sample.East);
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, mode, request, facts: true, invoiceOperand: "F1.1")
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.Equal(WorkState.NeedsReview, job.State);
        Assert.Contains("measure", job.Error);
        Assert.Equal(5, handler.Requests.Count);
        Assert.Equal(2, job.Tools);
        Assert.Equal(2, job.Results.Length);
        Assert.Null(job.PendingDraft);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("sequential", "F1.1", false)]
    [InlineData("parallel", "F1.1", false)]
    [InlineData("sequential", "F1.3", true)]
    [InlineData("parallel", "F1.3", true)]
    public async Task ChecksInvoiceRowsAgainstTheActualEquationAsync(string mode, string operand, bool valid)
    {
        var sample = PilotCase.Fresh.Single(entry => entry.Id == "invoice");
        string[] paths = [Path.Combine(_directory.FullName, "west.txt"), Path.Combine(_directory.FullName, "east.txt")];
        await File.WriteAllTextAsync(paths[0], sample.West);
        await File.WriteAllTextAsync(paths[1], sample.East);
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, mode, request, facts: true, invoiceOperand: operand)
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
        // Also exercise final citation checks when the question paraphrases the measure.
        string goal = valid ? sample.Goal : "Use west.txt and east.txt to price the shipment.";
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, goal, setup, null, default);
        Assert.Equal(6, handler.Requests.Count);
        Assert.Equal(0, job.Repairs);
        Assert.Equal(valid, sample.CalculatorVerified(null, job));
        Assert.Equal(valid ? WorkState.Completed : WorkState.NeedsReview, job.State);
        if (valid)
        {
            Assert.True(sample.Correct(job.Results[^1]));
        }
        else
        {
            Assert.Equal(WorkValidation.INPUT_MISMATCH, job.Error);
            Assert.Equal("56", job.Results[^1]);
            Assert.Contains(sample.WestLine, job.PendingDraft!.Answer);
            Assert.Throws<InvalidOperationException>(() => job.Export(Path.Combine(_directory.FullName, "bad.md")));
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData("sequential", "Palm", "Vine | booth certified | Lake")]
    [InlineData("parallel", "Heath", "Vine | booth certified | Lake")]
    [InlineData("parallel", "Palm", "Bud | booth certified | Heath")]
    public async Task ReviewsAnUnsupportedStudioSelectionAsync(string mode, string name, string east)
    {
        var sample = PilotCase.Holdout.Single(entry => entry.Id == "studio");
        var wrong = sample with { Expected = name, EastLine = east };
        string[] paths = [Path.Combine(_directory.FullName, "west.txt"), Path.Combine(_directory.FullName, "east.txt")];
        await File.WriteAllTextAsync(paths[0], sample.West);
        await File.WriteAllTextAsync(paths[1], sample.East);
        var handler = new ScriptedHandler { Respond = request => Reply(wrong, mode, request, facts: true) };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.Equal(WorkState.NeedsReview, job.State);
        Assert.Equal(WorkValidation.ENTITY_MISMATCH, job.Error);
        Assert.Equal(1, job.Repairs);
        Assert.Equal(2, job.Rejections);
        Assert.Equal(7, job.Requests);
        Assert.Equal(2, job.Results.Length);
        Assert.Throws<InvalidOperationException>(() => job.Export(Path.Combine(_directory.FullName, "bad.md")));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("calculator", true)]
    [InlineData("F3.1", true)]
    [InlineData("S3.1", true)]
    [InlineData("F2.1", false)]
    [InlineData("S4.1", false)]
    public async Task ResolvesOnlySupportedBalanceCitationsAsync(string source, bool valid)
    {
        var sample = PilotCase.Holdout.Single(entry => entry.Id == "balance");
        string[] paths = [Path.Combine(_directory.FullName, "west.txt"), Path.Combine(_directory.FullName, "east.txt")];
        await File.WriteAllTextAsync(paths[0], sample.West);
        await File.WriteAllTextAsync(paths[1], sample.East);
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, "sequential", request, facts: true, calculationSource: source)
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.Equal(valid ? WorkState.Completed : WorkState.NeedsReview, job.State);
        Assert.Equal(valid ? 6 : 7, job.Requests);
        Assert.Equal(valid ? 0 : 1, job.Repairs);
        Assert.True(sample.CalculatorVerified(null, job));
        var evidence = valid ? job.Evidence[^1] : job.PendingDraft!.Evidence;
        Assert.Equal(valid ? "S3.1" : null, evidence.Claims.Single(c => c.Claim == "565").SourceId);
        await host.StopAsync();
    }

    [Fact]
    public void RequiresOneExactCalculatorObservationForAResultAlias()
    {
        static WorkEvidence Saved(int step) => new()
        {
            Step = step,
            Sources = [new($"S{step}.1", "calculator", "formula", "565", "830 - 265 = 565")],
            Facts = [new($"F{step}.1", $"S{step}.1", "565")]
        };
        var assertion = new WorkAssertion("565", "calculator", "565");
        var first = Saved(3);
        Assert.Null(WorkEvidence.SavedCalculation([first, Saved(4)], assertion));
        Assert.Equal("S3.1",
            WorkEvidence.SavedCalculation([first, Saved(4)], assertion with { Source = "F3.1" })?.Value);
        Assert.Null(WorkEvidence.SavedCalculation([first], assertion with { Quote = "56" }));
        Assert.Null(WorkEvidence.SavedCalculation([first with { Facts = [] }], assertion));
        Assert.Null(WorkEvidence.SavedCalculation([first with
        {
            Sources = [first.Sources[0] with { Tool = "read_file" }]
        }], assertion));
    }

    [Theory]
    [InlineData("F1.2", "F2.2", true)]
    [InlineData("west.txt", "east.txt", true)]
    [InlineData("read_file", "read_file", true)]
    [InlineData("F1.1", "F2.2", false)]
    [InlineData("F1.2", "west.txt", false)]
    [InlineData("S1.2", "S2.2", false)]
    public async Task ResolvesSupplierClaimsFromCommittedRowsAsync(string west, string east, bool valid)
    {
        var sample = PilotCase.Structured.Single(entry => entry.Id == "supplier");
        string[] paths = [Path.Combine(_directory.FullName, "west.txt"), Path.Combine(_directory.FullName, "east.txt")];
        await File.WriteAllTextAsync(paths[0], sample.West);
        await File.WriteAllTextAsync(paths[1], sample.East);
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, "sequential", request, facts: true, supplier: (west, east))
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var job = await host.Services.GetRequiredService<IWorkEngine>().CreateAsync(sample.Id, sample.Goal,
            new WorkSetup { Files = paths, Validate = true }, null, default);
        Assert.Equal(valid ? WorkState.Completed : WorkState.NeedsReview, job.State);
        Assert.Equal(valid ? 6 : 7, job.Requests);
        if (valid)
        {
            Assert.Equal(["S1.1", "S2.1"], job.Evidence[^1].Claims.Select(c => c.SourceId));
            Assert.True(sample.Correct(job.Results[^1]));
        }
        await host.StopAsync();
    }

    [Fact]
    public void RejectsAmbiguousAndPartialDocumentFacts()
    {
        const string row = "Mist | Indigo | passed | current";
        static WorkEvidence Read(int step, string file) => new()
        {
            Step = step,
            Sources = [new($"S{step}.1", "read_file", file, row, "", true)],
            Facts = [new($"F{step}.1", $"S{step}.1", row)]
        };
        var first = Read(1, "west.txt");
        var second = Read(2, "east.txt");
        var claim = new WorkAssertion("Indigo", "read_file", row);
        Assert.Null(WorkEvidence.SavedDocument([first, second], claim));
        Assert.Equal("S2.1", WorkEvidence.SavedDocument([first, second], claim with { Source = "F2.1" })?.Value);
        Assert.Null(WorkEvidence.SavedDocument([first], claim with { Quote = "Indigo" }));
        Assert.Null(WorkEvidence.SavedDocument([first with { Sources = [] }], claim));
    }

    [Theory]
    [InlineData("beacon", "no", "parallel")]
    [InlineData("freight", "yes", "sequential")]
    [InlineData("relay", "Ravi", "parallel")]
    [InlineData("canal", "Cedar", "sequential")]
    public async Task RepairsIncorrectDecisionsUsingExistingObservationsAsync(string id, string wrong, string mode)
    {
        var sample = AutonomousPilot.ReleaseSuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var reads = await ReleaseReadsAsync(paths);
        int reports = 0;
        var handler = new ScriptedHandler
        {
            Respond = request =>
            {
                if (request.TryGetProperty("previous_response_id", out var previous))
                {
                    bool west = previous.GetString() == sample.WestName;
                    string valid = west ? sample.WestLine : sample.EastLine;
                    string other = (id, west) switch
                    {
                        ("relay", true) => "A2 | relay | expired | Ravi",
                        ("relay", false) => "R3 | reserve | confirmed | Ravi",
                        ("canal", true) => "L4 | lock | active | Cedar",
                        ("canal", false) => "B11 | evening | confirmed | Cedar",
                        _ => valid
                    };
                    string[] facts = valid == other ? [valid] : [other, valid];
                    string observation = request.GetProperty("input")[0].GetProperty("output").GetString()!;
                    Assert.All(facts, fact => Assert.Contains(fact, observation));
                    return Complete("rows", Message(JsonSerializer.Serialize(new { facts })));
                }
                if (request.TryGetProperty("stream", out var stream) && stream.GetBoolean())
                {
                    if (BoundFile(request) is { } file)
                    {
                        return Complete(file, reads[file]);
                    }
                    bool repair = reports++ > 0;
                    int ordinal = repair && id is "relay" or "canal" ? 2 : 1;
                    return Complete("report", Message(JsonSerializer.Serialize(new
                    {
                        decision = "Result: " + (repair ? sample.Expected : wrong),
                        support = new[] { $"F1.{ordinal}", $"F2.{ordinal}" },
                        fulfilled = true
                    })));
                }
                return Reply(sample, mode, request, facts: true);
            }
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, "Review the evidence. " + sample.Goal, setup, null, default);
        Assert.True(job.State == WorkState.Completed, job.Error);
        Assert.Equal(1, job.Repairs);
        Assert.Equal(2, job.Tools);
        Assert.Equal(7, job.Requests);
        Assert.True(sample.Correct(job.Results[^1]));
        Assert.True(sample.Located(job.Results[^1], null, job));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("gate", false)]
    [InlineData("tuning", true)]
    [InlineData("paint", true)]
    [InlineData("shuttle", false)]
    public async Task VerifiesRequestedUncertaintyAgainstActualRowsAsync(string id, bool parallel)
    {
        var sample = AutonomousPilot.ReleaseSuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var reads = await ReleaseReadsAsync(paths);
        string mode = parallel ? "parallel" : "sequential";
        int reports = 0;
        var handler = new ScriptedHandler
        {
            Respond = request =>
            {
                if (!request.TryGetProperty("stream", out var stream) || !stream.GetBoolean())
                {
                    return Reply(sample, mode, request, facts: true, plannedOperation: id == "paint" ? "add" : null);
                }
                if (request.TryGetProperty("previous_response_id", out _))
                {
                    return Reply(sample, mode, request, facts: true);
                }
                if (BoundFile(request) is { } file)
                {
                    return Complete(file, reads[file]);
                }
                if (id == "shuttle" && reports++ == 0)
                {
                    return Reply(sample with { Expected = "no" }, mode, request, facts: true);
                }
                if (sample.Expected != "ambiguous")
                {
                    return Reply(sample, mode, request, facts: true);
                }
                string answer = $"Result: ambiguous\n{sample.WestLine}\n{sample.EastLine}";
                return Complete("conflict", Message(JsonSerializer.Serialize(new
                {
                    answer,
                    fulfilled = true,
                    claims = new[]
                    {
                        new { claim = sample.WestLine, quote = sample.WestLine, source = "S1.1" },
                        new { claim = sample.EastLine, quote = sample.EastLine, source = "S2.1" }
                    },
                    conflicts = new[] { "The two rules specify different values." },
                    assumptions = Array.Empty<string>(),
                    questions = Array.Empty<string>()
                })));
            }
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = parallel };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, "Review the evidence. " + sample.Goal, setup, null, default);
        Assert.True(job.State == WorkState.Completed, job.Error);
        Assert.Equal(0, job.Replans);
        Assert.Equal(id == "shuttle" ? 1 : 0, job.Repairs);
        Assert.Equal(2, job.Tools);
        Assert.Equal(3, job.Results.Length);
        Assert.True(sample.Correct(job.Results[^1]));
        Assert.True(sample.Located(job.Results[^1], null, job));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("harvest", true, true, "O2 | pears B | packed | 72", "pears A")]
    [InlineData("returns", false, false, "C3 | keyboard | confirmed | 14", "monitor")]
    [InlineData("spools", true, false, "S7 | copper | compact | 20", "standard")]
    [InlineData("trays", false, true, "K4 | red | boxed | 198", "loose")]
    [InlineData("returns", true, false, "C3 | keyboard | confirmed | 14", "monitor", true)]
    [InlineData("spools", false, false, "S7 | copper | compact | 20", "standard", true)]
    public async Task BindsTheOnlyMatchingOperandAsync(string id, bool parallel, bool west, string wrong, string filter,
        bool omitted = false)
    {
        var sample = AutonomousPilot.ReleaseSuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var reads = await ReleaseReadsAsync(paths);
        string target = west ? sample.WestName : sample.EastName;
        string other = west ? sample.EastName : sample.WestName;
        int attempts = 0;
        var handler = new ScriptedHandler
        {
            Respond = request =>
            {
                if (!request.TryGetProperty("stream", out var stream) || !stream.GetBoolean())
                {
                    string instruction = id == "returns" ? "Read monitors" : "Read";
                    List<object> steps =
                    [
                        new { kind = "read", file = sample.WestName, instruction, parallel = false },
                        new { kind = "read", file = sample.EastName, instruction, parallel },
                        new { kind = "calculate", operation = sample.Operation.ToString()!.ToLowerInvariant(),
                            left = "F1.1", right = "F2.1" }
                    ];
                    if (sample.FinalOperation is not null)
                    {
                        steps.Add(new { kind = "calculate", operation = "divide", left = "F3.1", right = "F2.1" });
                    }
                    steps.Add(new { kind = "answer", instruction = "Report" });
                    var plan = JsonNode.Parse(WorkFixture.PLAN)!;
                    plan["output"]![0]!["content"]![0]!["text"] = JsonSerializer.Serialize(new { steps });
                    return plan.ToJsonString();
                }
                if (request.TryGetProperty("previous_response_id", out var previous))
                {
                    string name = previous.GetString()!;
                    string correct = name == sample.WestName ? sample.WestLine : sample.EastLine;
                    string[] facts = name == target
                        && attempts++ == 0 ? omitted ? [wrong] : [wrong, correct] : [correct];
                    string observation = request.GetProperty("input")[0].GetProperty("output").GetString()!;
                    Assert.All(facts, fact => Assert.Contains(fact, observation));
                    return Complete("rows", Message(JsonSerializer.Serialize(new { facts })));
                }
                if (BoundFile(request) is { } file)
                {
                    if (file == target && attempts > 0)
                    {
                        string input = request.GetProperty("input").ToString();
                        Assert.Contains(west ? "F1.1" : "F2.1", input);
                        Assert.Contains(filter, input);
                        Assert.DoesNotContain(other, input);
                    }
                    return Complete(file, reads[file]);
                }
                string result = sample.FinalOperation is null ? "{F3.1}" : "{F4.1}";
                string template = "Result: " + result + "\n{F1.1}\n{F2.1}";
                return Complete("report", Message(JsonSerializer.Serialize(new { template, fulfilled = true })));
            }
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = parallel };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.True(job.State == WorkState.Completed, job.Error);
        job = host.Services.GetRequiredService<IWorkStore>().Get(sample.Id);
        Assert.Equal(0, job.Repairs);
        Assert.True(job.Evidence[^1].RenderedLocally);
        Assert.Equal(5, job.Requests);
        Assert.Equal(1, attempts);
        var expected = SimpleAgent.Models.Tasks.FactId.Create(west ? 1 : 2, omitted ? 1 : 2);
        Assert.Equal(omitted, job.Evidence[west ? 0 : 1].RecoveredRows);
        Assert.Equal(expected, job.Evidence[west ? 0 : 1].Operand?.Reference);
        var executed = job.Evidence[2].ExecutedFormula!;
        Assert.Equal(expected, west ? executed.Left : executed.Right);
        var planned = WorkFormula.Parse(job, job.Steps, 2)!;
        Assert.Equal(planned, planned.Bind(job with { FixedOperands = true }));
        Assert.Equal(executed, planned.Bind(job));
        Assert.Equal(2, job.Timeline.Count(request => !request.Planning && request.Step == (west ? 2 : 1)));
        Assert.Empty(job.Buffered);
        Assert.True(sample.Correct(job.Results[^1]));
        Assert.True(sample.Located(job.Results[^1], null, job));
        Assert.True(sample.CalculatorVerified(null, job));
        await host.StopAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RoutedSinglePublishesVerifiableSourcesAndChargesEveryTurnAsync(bool duplicate)
    {
        var sample = AutonomousPilot.QualificationSuite.Cases.Single(row => row.Id == "patron");
        var paths = sample.WriteFiles(_directory.FullName);
        var pdf = await AgentHost.LoadAttachmentAsync(paths[0], default);
        var report = JsonSerializer.Serialize(new
        {
            result = duplicate ? $"Result: {sample.Expected}\n{sample.WestLine}\n{sample.EastLine}" : sample.Expected,
            first = sample.WestLine,
            second = sample.EastLine
        });
        var handler = new ScriptedHandler(
            Complete("primary", Read("page", sample.WestName, "file1", pdf.Pdf!.CurrentSignedPage!.Value),
                Call("select", "select_attachment", """{"number":2}""")),
            Complete("second", Read("right", sample.EastName, "file2")),
            Complete("report", Message(report)));
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var job = await engine.CreateAsync(sample.Id, sample.Goal,
            new WorkSetup { Files = paths, Adaptive = true }, null, default);
        Assert.Equal(WorkState.Completed, job.State);
        Assert.Equal(WorkStrategy.Single, job.Route!.Strategy);
        Assert.Null(job.Route.FallbackFrom);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(handler.Requests.Count, job.Requests);
        Assert.False(job.MissingUsage);
        Assert.True(sample.Correct(job.Results[^1]));
        Assert.True(sample.Located(job.Results[^1], null, job));
        await host.StopAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResumesTheAdaptiveCheckedStrategyWithoutAnExtraDecisionCallAsync(bool parallel)
    {
        var sample = PilotCase.Mixed.Single(row => row.Id == "refund");
        var paths = sample.WriteFiles(_directory.FullName);
        var goal = parallel ? sample.Goal : sample.Goal.Replace("read each independently", "read sequentially");
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, parallel ? "parallel" : "sequential", request, facts: true)
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var plan = await engine.CreateAsync(sample.Id, goal,
            new WorkSetup { Files = paths, Adaptive = true, PlanOnly = true }, null, default);
        Assert.Equal(WorkState.Paused, plan.State);
        Assert.True(plan.Validate);
        Assert.Equal(parallel, plan.Parallel);
        Assert.Equal(parallel ? WorkStrategy.CheckedParallel : WorkStrategy.CheckedSequential, plan.Route!.Strategy);
        Assert.Single(handler.Requests);
        var result = await engine.ContinueAsync(sample.Id, false, null, default);
        Assert.Equal(WorkState.Completed, result.State);
        Assert.Equal(plan.Route, result.Route);
        Assert.Equal(5, handler.Requests.Count);
        Assert.True(result.Evidence[^1].RenderedLocally);
        Assert.True(sample.Correct(result.Results[^1]));
        Assert.True(sample.CalculatorVerified(null, result));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("gallery", true)]
    [InlineData("ferry", false)]
    [InlineData("parcel", true)]
    [InlineData("kiln", false)]
    [InlineData("curtain", false)]
    [InlineData("roast", true)]
    [InlineData("exams", false)]
    [InlineData("bottles", true)]
    public async Task RendersFromSavedFactsWithoutTheLastModelRequestAsync(string id, bool parallel)
    {
        var sample = AutonomousPilot.AdaptiveSuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var reads = await ReleaseReadsAsync(paths);
        string mode = parallel ? "parallel" : "sequential";
        var handler = new ScriptedHandler
        {
            Respond = request =>
            {
                if (!request.TryGetProperty("stream", out var stream) || !stream.GetBoolean())
                {
                    return Reply(sample, mode, request, facts: true,
                        plannedOperation: sample.Operation?.ToString().ToLowerInvariant());
                }
                if (request.TryGetProperty("previous_response_id", out _))
                {
                    return Reply(sample, mode, request, facts: true);
                }
                string file = BoundFile(request) ?? throw new InvalidOperationException("Unexpected synthesis call.");
                return Complete(file, reads[file]);
            }
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: id == "curtain" ? 5 : 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = parallel };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.Equal(WorkState.Completed, job.State);
        Assert.Equal(5, job.Requests);
        Assert.True(job.Evidence[^1].RenderedLocally);
        Assert.True(sample.Correct(job.Results[^1]));
        Assert.True(sample.Located(job.Results[^1], null, job));
        Assert.True(sample.CalculatorVerified(null, job) is not false);
        var pending = job with { Evidence = job.Evidence[..^1], Results = job.Results[..^1] };
        Assert.Null(WorkFinalizer.Render(pending with { Web = true }));
        Assert.Null(WorkFinalizer.Render(pending with { Goal = "Review carefully. " + job.Goal }));
        Assert.Null(WorkFinalizer.Render(pending with { Notes = ["Check exceptions"] }));
        var missing = pending.Evidence[0] with { Facts = [] };
        Assert.Null(WorkFinalizer.Render(pending with { Evidence = pending.Evidence.SetItem(0, missing) }));
        await host.StopAsync();
    }

    private static async Task<Dictionary<string, object>> ReleaseReadsAsync(string[] paths)
    {
        var reads = new Dictionary<string, object>();
        foreach (var path in paths)
        {
            var file = await AgentHost.LoadAttachmentAsync(path, default);
            reads[file.Name] = file.Sheets is [var sheet]
                ? Call("read", "table_read",
                    JsonSerializer.Serialize(new { sheet = sheet.Name, range = $"A1:E{sheet.Rows}" }))
                : Read("read", file.Name, pdfPage: file.Pdf?.CurrentSignedPage ?? 1);
        }
        return reads;
    }

    private static string? BoundFile(JsonElement request)
    {
        var input = request.GetProperty("input");
        string text = (input.ValueKind == JsonValueKind.String ? input : input[0].GetProperty("content"))
            .GetString()!;
        using var context = JsonDocument.Parse(text.Split('\n')[^1]);
        return context.RootElement.GetProperty("boundDocument").GetString();
    }

    private static string? Operation(PilotCase sample) => sample.Id switch
    {
        "stock" or "registry" or "dispatch" => "add",
        "margin" or "balance" or "refund" => "subtract",
        "invoice" or "packing" => "multiply",
        "allocation" or "stipend" => "divide",
        _ => null
    };

    private static string[] RecordReads(PilotCase sample, int firstPage, int secondPage)
    {
        var east = Read("east", sample.EastName, "file2", secondPage);
        if (!sample.WestName.EndsWith(".xlsx", StringComparison.Ordinal))
        {
            return [Complete("read", Read("west", sample.WestName, "file1", firstPage), east)];
        }
        return
        [
            Complete("switch", Call("select", "select_attachment", """{"number":2}""")),
            Complete("read", Call("list", "table_list", """{"document":"file1"}"""), east),
            Complete("cells", Call("west", "table_read",
                """{"document":"file1","sheet":"Ledger","range":"A1:E4","bottom_right":false}"""))
        ];
    }

    private static object Read(string id, string file, string? document = null, int pdfPage = 2) =>
        Path.GetExtension(file) switch
        {
            ".pdf" => Call(id, "pdf_read_page", document is null
                ? JsonSerializer.Serialize(new { page = pdfPage, offset = 0 })
                : JsonSerializer.Serialize(new { document, page = pdfPage, offset = 0 })),
            ".xlsx" => Call(id, "table_read", document is null ? """{"sheet":"Ledger","range":"A1:E5"}""" :
                JsonSerializer.Serialize(new { document, sheet = "Ledger", range = "A1:E5" })),
            _ => Call(id, "read_file", document is null ? "{}" :
                JsonSerializer.Serialize(new { document, expected_text = (string?)null }))
        };

    private static string Reply(PilotCase sample, string mode, JsonElement request, bool duplicate = false,
        bool facts = false, bool literal = false, string? invoiceOperand = null, string? calculationSource = null,
        (string West, string East)? supplier = null, int pdfPage = 2, string? literalTotal = null,
        string? plannedOperation = null)
    {
        if (!request.TryGetProperty("stream", out var stream) || !stream.GetBoolean())
        {
            string lookup = sample.Id == "refund" ? "Read Maya" : "Read";
            List<object> steps =
            [
                new { kind = "read", file = sample.WestName, instruction = lookup, parallel = false },
                new { kind = "read", file = sample.EastName, instruction = lookup, parallel = mode == "parallel" }
            ];
            if (facts && (plannedOperation ?? Operation(sample)) is { } operation)
            {
                steps.Add(new { kind = "calculate", operation, left = invoiceOperand ?? "F1.1", right = "F2.1" });
            }
            steps.Add(new { kind = "answer", instruction = "Compare" });
            var plan = JsonNode.Parse(WorkFixture.PLAN)!;
            plan["output"]![0]!["content"]![0]!["text"] = JsonSerializer.Serialize(new { steps });
            return plan.ToJsonString();
        }

        string? previous = request.TryGetProperty("previous_response_id", out var id) ? id.GetString() : null;
        if (previous is null)
        {
            if (mode == "single")
            {
                if (PilotCase.Holdout.Contains(sample) || PilotCase.Structured.Contains(sample)
                    || PilotCase.Mixed.Contains(sample))
                {
                    return Complete("pair", Read("a", sample.WestName, "file1"), Read("b", sample.EastName, "file2"));
                }
                return Complete("first", Read("a", sample.WestName),
                    Call("switch", "select_attachment", """{"number":2}"""));
            }
            var input = request.GetProperty("input");
            string text = (input.ValueKind == JsonValueKind.String ? input : input[0].GetProperty("content"))
                .GetString()!;
            using var context = JsonDocument.Parse(text.Split('\n')[^1]);
            if (context.RootElement.GetProperty("boundDocument").GetString() is { } file)
            {
                return Complete(file, Read("read", file, pdfPage: pdfPage));
            }
        }
        if (previous == "first")
        {
            return Complete("second", Read("b", sample.EastName));
        }
        if (previous == sample.WestName || previous == sample.EastName)
        {
            string line = previous == sample.WestName ? sample.WestLine : sample.EastLine;
            Assert.Contains(line, request.GetProperty("input")[0].GetProperty("output").GetString());
            if (supplier.HasValue)
            {
                string other = previous == sample.WestName
                    ? "Dew | Opal | passed | current" : "express | active | Coral | Wood";
                return Complete("row", Message(JsonSerializer.Serialize(new { facts = new[] { other, line } })));
            }
            string[] rows = invoiceOperand is null ? [line]
                : (previous == sample.WestName ? sample.West : sample.East).Split('\n');
            return facts ? Complete("row", Message(JsonSerializer.Serialize(new { facts = rows })))
                : Submit(line, [(line, "read_file", line)], false);
        }
        if (supplier is { } refs)
        {
            return Submit($"Result: Indigo\n{sample.WestLine}\n{sample.EastLine}",
                [("Indigo", refs.West, sample.WestLine), ("Indigo", refs.East, sample.EastLine)], true);
        }
        if (invoiceOperand is not null || calculationSource is not null)
        {
            string total = invoiceOperand == "F1.1" ? "56" : sample.Expected;
            return Submit($"Result: {total}\n{sample.WestLine}\n{sample.EastLine}",
                [(sample.WestLine, "S1.1", sample.WestLine), (sample.EastLine, "S2.1", sample.EastLine),
                    (total, calculationSource ?? "S3.1", total)], true);
        }
        if (literalTotal is not null)
        {
            string template = $"Result: {literalTotal}\n{sample.WestLine}\n{sample.EastLine}";
            return Complete("report", Message(JsonSerializer.Serialize(new { template, fulfilled = true })));
        }
        if (literal)
        {
            const string template = "Result: Lark\nReed | night approved | Lark\nQuartz | cold insured | Lark";
            return Complete("report", Message(JsonSerializer.Serialize(new { template, fulfilled = true })));
        }
        if (facts)
        {
            if (Operation(sample) is null)
            {
                return Complete("report", Message(JsonSerializer.Serialize(new
                {
                    decision = "Result: " + sample.Expected,
                    support = new[] { "F1.1", "F2.1" },
                    fulfilled = true
                })));
            }
            const string value = "{F3.1}";
            string template = "Result: " + value + "\n{F1.1}\n{F2.1}";
            return Complete("report", Message(JsonSerializer.Serialize(new { template, fulfilled = true })));
        }
        string? calculation = sample.Id switch
        {
            "dispatch" => """{"operation":"add","left":74,"right":63}""",
            "refund" => """{"operation":"subtract","left":864,"right":329}""",
            "packing" => """{"operation":"multiply","left":38,"right":17}""",
            "stipend" => """{"operation":"divide","left":936,"right":12}""",
            "balance" => """{"operation":"subtract","left":830,"right":265}""",
            "registry" => """{"operation":"add","left":76,"right":58}""",
            "stock" => """{"operation":"add","left":47,"right":68}""",
            "invoice" => """{"operation":"multiply","left":27,"right":14}""",
            "allocation" => """{"operation":"divide","left":315,"right":9}""",
            "margin" => """{"operation":"subtract","left":203,"right":127}""",
            _ => null
        };
        if (calculation is not null && previous != "calculated")
        {
            return Complete("calculated", Call("compute", "calculator", calculation));
        }
        string answer = $"Result: {sample.Expected}\n{sample.WestLine}\n{sample.EastLine}";
        if (mode == "single")
        {
            return Complete("final", Message(answer));
        }
        List<(string, string, string)> claims =
            [(sample.WestLine, "S1.1", sample.WestLine), (sample.EastLine, "S2.1", sample.EastLine)];
        if (duplicate)
        {
            claims[1] = claims[0];
            answer = answer.Replace(sample.EastLine, sample.WestLine);
        }
        if (calculation is not null)
        {
            claims.Add((sample.Expected, "calculator", sample.Expected));
        }
        return Submit(answer, claims, true);
    }

    private static string Submit(string answer, List<(string Claim, string Source, string Quote)> rows, bool final) =>
        Complete("done", Message(JsonSerializer.Serialize(new
        {
            answer,
            stepComplete = true,
            fulfilled = final,
            claims = rows.Select(r => new { claim = r.Claim, source = r.Source, quote = r.Quote }),
            conflicts = Array.Empty<string>(),
            assumptions = Array.Empty<string>(),
            questions = Array.Empty<string>()
        })));

    public void Dispose() => _directory.Delete(true);

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
}
