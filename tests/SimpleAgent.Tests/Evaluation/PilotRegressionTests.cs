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
public sealed class PilotRegressionTests : PilotTestBase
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
}
