using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Hosting;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class DeepResearchTests : WorkTestBase
{
    [Fact]
    public async Task PersistsBriefAndRequiresPlanReviewAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN));
        await host.StartAsync();
        var setup = new WorkSetup { Research = Brief };
        var item = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync("investigation", "Compare prices", setup, null, default);
        Assert.Equal(WorkState.Paused, item.State);
        Assert.True(item.Validate);
        Assert.False(item.CanSchedule);
        Assert.Empty(item.Results);
        Assert.Equal(Brief, host.Services.GetRequiredService<IWorkStore>().Get(item.Name).Research);
        await host.StopAsync();
    }

    [Fact]
    public void BriefCanOnlyTightenExistingLimits()
    {
        var limits = new WorkOptions { InputUsdPerMillion = 2m, OutputUsdPerMillion = 10m };
        var brief = Brief with { MaxUsd = 0.01m };
        Assert.Equal(1000, brief.Apply(limits).MaxTokens);
        Assert.Throws<ArgumentException>(() => brief.Apply(new WorkOptions()));
        Assert.Throws<ArgumentException>(() => (Brief with { Completion = " " }).Validate());
        Assert.Throws<ArgumentException>(() => (Brief with { MaxReplans = 4 }).Validate());
    }

    [Fact]
    public async Task EditedResearchPlansKeepDependenciesAndRejectDuplicateQuestionsAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN));
        await host.StartAsync();
        var setup = new WorkSetup { Research = Brief, Parallel = true };
        var task = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync("plan", "Check pricing", setup, null, default);
        var store = host.Services.GetRequiredService<IWorkStore>();
        Assert.Single(task.Questions);
        Assert.ThrowsAny<InvalidDataException>(() => store.Edit(task, ["Report only"]));
        Assert.ThrowsAny<InvalidDataException>(() => store.Edit(task, ["Prices", "+ prices", "Report"]));
        var edited = store.Edit(task, ["Prices", "+ Taxes", "Compare totals", "Report"]);
        Assert.Empty(edited.Questions[1].DependsOn);
        Assert.Equal([1, 2], edited.Questions[2].DependsOn.ToArray());
        Assert.Equal("Taxes", edited.Questions[1].Instruction);
        await host.StopAsync();
    }

    [Fact]
    public async Task ResumedSiblingCannotSeeItsPeersEvenWhenExecutionIsSerialAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN));
        await host.StartAsync();
        var setup = new WorkSetup { Research = Brief, Parallel = true };
        var task = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync("parallel", "Research", setup, null, default);
        var plan = task with { Steps = ["Base", "Left", "+ Right", "Report"] };
        Assert.Throws<InvalidOperationException>(() => ResearchQuestion.ContextFor(plan, 1));
        var resumed = plan with { Results = ["Prior", "Sibling secret"] };
        var visible = ResearchQuestion.ContextFor(resumed, 2);
        Assert.Equal("Prior", Assert.Single(visible.Results));
        Assert.DoesNotContain("Sibling secret", WorkPromptBuilder.Build(visible, 2, "Right", null, null));
        Assert.Same(resumed, ResearchQuestion.ContextFor(resumed, 3));
        Assert.Equal(1, resumed.Requests);
        await host.StopAsync();
    }

    [Fact]
    public async Task SeparatesCitationsFromQuotesAndKeepsDisputedValuesAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN));
        await host.StartAsync();
        var setup = new WorkSetup { Research = Brief };
        var task = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync("sources", "Check fares", setup, null, default);
        var first = new WorkClaim("Fare", "Fare: 25", "S1.1");
        var collected = task with
        {
            Steps = ["First", "Second", "Report"],
            Evidence =
            [
                new WorkEvidence
                {
                    Step = 1,
                    Sources = [new WorkSource("S1.1", "reader", "a.txt", "Fare: 25", "", true)],
                    Claims = [first, first, new WorkClaim("Bad", "Fare: 30", "S1.1")]
                },
                new WorkEvidence
                {
                    Step = 2,
                    Sources =
                    [
                        new WorkSource("S2.1", "lookup", "table", "Fare: 35", ""),
                        new WorkSource("S2.2", "web_search", "https://example.org", "Fare: 40", "")
                    ],
                    Claims = [first, new WorkClaim("Fare", "Fare: 35", "S2.1")]
                }
            ]
        };
        Assert.Equal(3, collected.Findings.Length);
        Assert.Equal([1, 2], collected.Findings[0].Steps.ToArray());
        Assert.Null(collected.Findings[2].Quote);
        Assert.Contains("S1.1, S2.1", Assert.Single(collected.Discrepancies));
        await host.StopAsync();
    }

    [Fact]
    public async Task OnlyCommittedMatchedAnswersCountAsCoverageAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN));
        await host.StartAsync();
        var setup = new WorkSetup { Research = Brief };
        var task = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync("coverage", "Check fares", setup, null, default);
        var evidence = new WorkEvidence
        {
            Step = 1,
            Sources = [new WorkSource("S1.1", "reader", "a.txt", "Fare: 25", "", true)],
            Claims = [new WorkClaim("Fare", "Fare: 25", "S1.1")],
            Fulfilled = true,
            Assumptions = ["Standard class"]
        };
        var next = new WorkEvidence { Step = 2, Questions = ["Which date?"] };
        var partial = task with
        {
            Steps = ["Fare", "Date", "Time", "Report"],
            Results = ["Fare"],
            Evidence = [evidence],
            PendingDraft = new WorkDraft("Ask", next, "Decision")
        };
        var coverage = Assert.IsType<ResearchCoverage>(partial.Coverage);
        Assert.Equal(1, Assert.Single(coverage.Supported));
        Assert.Equal(2, Assert.Single(coverage.Gaps));
        Assert.Equal(3, Assert.Single(coverage.Pending));
        Assert.Equal("Which date?", Assert.Single(coverage.OpenQuestions));
        Assert.Equal("Standard class", Assert.Single(coverage.Assumptions));
        Assert.Null((partial with { Research = null }).Coverage);
        await host.StopAsync();
    }

    [Fact]
    public async Task RechecksOnlyNewGapsAndReservesCapacityForReviewAndReportAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN));
        await host.StartAsync();
        var setup = new WorkSetup { Research = Brief };
        var task = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync("replan", "Check fares", setup, null, default);
        var gap = task with
        {
            State = WorkState.Running,
            Results = ["First observation"],
            Evidence = [new WorkEvidence { Step = 1, NeedsLookup = true }]
        };
        var expanded = Assert.IsType<WorkItem>(ResearchFollowUp.Next(gap));
        Assert.Equal(1, expanded.Replans);
        Assert.Equal(gap.Steps[^1], expanded.Steps[^1]);
        Assert.Contains("question 1", expanded.Steps[1]);
        Assert.Null(ResearchFollowUp.Next(expanded with { Results = [.. gap.Results, "Still unclear"] }));
        Assert.Null(ResearchFollowUp.Next(gap with { Research = Brief with { MaxReplans = 0 } }));
        Assert.Null(ResearchFollowUp.Next(gap with { Requests = gap.Limits.MaxRequests - 2 }));
        Assert.Null(ResearchFollowUp.Next(gap with { State = WorkState.Pausing }));
        await host.StopAsync();
    }

    [Fact]
    public async Task IndependentReviewerCanBlockTheReportAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN, Calculate(), Finding("found", "calculator", "6"),
            ReviewResponse(false)));
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var plan = await engine.CreateAsync("review", "Check totals", new WorkSetup { Research = Brief },
            null, default);
        var stopped = await engine.ResumeReviewedAsync(plan, false, null, default);
        Assert.Equal(WorkState.NeedsReview, stopped.State);
        Assert.False(stopped.Review?.Ready);
        Assert.Equal("Check totals", stopped.Error);
        Assert.Single(stopped.Results);
        Assert.Equal(4, stopped.Requests);
        Assert.True(stopped.Timeline[^1].Planning);
        var reloaded = host.Services.GetRequiredService<IWorkStore>().Get(stopped.Name);
        Assert.True(reloaded.Timeline[^1].Reviewing);
        Assert.Equal(stopped.Review!.Ready, reloaded.Review!.Ready);
        Assert.Equal(stopped.Review.Assessment, reloaded.Review.Assessment);
        Assert.Equal(stopped.Review.Claims.ToArray(), reloaded.Review.Claims.ToArray());
        await host.StopAsync();
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"ready":true}""")]
    [InlineData("""{"ready":true,"assessment":" "}""")]
    [InlineData("""{"ready":true,"assessment":"ok","tools":true}""")]
    public void AmbiguousReviewsCannotAuthorizeSynthesis(string text) => Assert.False(ResearchReview.Parse(text).Ready);

    internal static string ReviewResponse(bool ready, bool supported = true, int gap = 0,
        int requirements = 3, int claims = 1)
    {
        var response = System.Text.Json.Nodes.JsonNode.Parse(PLAN)!;
        response["output"]![0]!["content"]![0]!["text"] = System.Text.Json.JsonSerializer.Serialize(new
        {
            ready,
            assessment = ready ? "Sufficient" : "Check totals",
            coverage = Enumerable.Range(1, requirements).Select(number => new
            {
                number,
                passed = number != gap,
                reason = "Check scope"
            }),
            disputes = Array.Empty<object>(),
            claims = Enumerable.Range(1, claims).Select(number => new
            {
                number,
                passed = supported,
                reason = "Check scope"
            })
        });
        return response.ToJsonString();
    }

    [Fact]
    public async Task UnsupportedClaimOverridesPositiveOverallReviewAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN, Calculate(), Finding("found", "calculator", "6"),
            ReviewResponse(true, false)));
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var plan = await engine.CreateAsync("meaning", "Check totals", new WorkSetup { Research = Brief },
            null, default);
        var stopped = await engine.ResumeReviewedAsync(plan, false, null, default);
        Assert.Equal(WorkState.NeedsReview, stopped.State);
        Assert.False(stopped.Review!.Ready);
        Assert.False(Assert.Single(stopped.Review.Claims).Passed);
        Assert.Equal("Check scope", stopped.Error);
        Assert.Equal(1, Assert.Single(stopped.Coverage!.Gaps));
        await host.StopAsync();
    }

    [Fact]
    public void MissingOrReorderedClaimJudgmentsFailClosed()
    {
        const string review = """
            {"ready":true,"assessment":"ok","claims":[{"number":2,"passed":true,"reason":"ok"}]}
            """;
        Assert.False(ResearchReview.Parse(review, 1).Ready);
        Assert.False(ResearchReview.Parse(review, 2).Ready);
        Assert.False(ResearchMeaning.Reversed("Both monthly and annual rates", "Annual rate"));
    }

    [Fact]
    public async Task ExportsReviewedReportWithObservedSourceAndQuoteAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN, Calculate(), Finding("found", "calculator", "6"),
            ReviewResponse(true), Finding("report", "S1.1", "6"), ReviewResponse(true)));
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var plan = await engine.CreateAsync("report", "Check totals", new WorkSetup { Research = Brief },
            null, default);
        Assert.Throws<InvalidOperationException>(() => plan.FinalResult);
        var done = await engine.ResumeReviewedAsync(plan, false, null, default);
        Assert.Equal(WorkState.Completed, done.State);
        Assert.Equal(6, done.Requests);
        Assert.Equal(42, done.Tokens);
        Assert.True(done.Critique?.Ready);
        Assert.Contains("Final critique", done.FinalResult);
        Assert.True(done.Timeline[^1].Reviewing);
        Assert.True(done.Review?.Ready);
        Assert.Contains("Sufficient", done.FinalResult);
        Assert.Contains("### S1.1", done.FinalResult);
        Assert.Contains("    6", done.FinalResult);
        Assert.Contains("1/1", done.FinalResult);
        Assert.DoesNotContain("## Evidence by claim", done.Results[^1]);
        string path = Path.Combine(_root.FullName, "report.md");
        done.Export(path);
        Assert.Equal(done.FinalResult, await File.ReadAllTextAsync(path));
        Assert.Throws<IOException>(() => done.Export(path));
        await host.StopAsync();
    }

    [Fact]
    public async Task ReviewsDocumentFactsBeforePublishingAndReusesNoToolsForReviewAsync()
    {
        const string row = "Cove | current fee per carton | 17";
        string path = Path.Combine(_root.FullName, "east.txt");
        await File.WriteAllTextAsync(path, row);
        var handler = new ScriptedHandler(PLAN.Replace("Compute", "[file:east.txt] Extract current fee"),
            Complete("read", Call("a", "read_file", "{}")),
            Complete("facts", Message(System.Text.Json.JsonSerializer.Serialize(new
            {
                facts = new[] { row },
                question = "",
                conflict = "",
                needsLookup = false
            }))),
            ReviewResponse(true), Finding("last", "S1.1", row, row), ReviewResponse(true));
        using var host = Build(handler);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var plan = await engine.CreateAsync("fees", "Check fees", new WorkSetup { Files = [path], Research = Brief },
            null, default);
        var done = await engine.ResumeReviewedAsync(plan, false, null, default);
        Assert.Equal(WorkState.Completed, done.State);
        var review = handler.Requests[^3];
        var critique = handler.Requests[^1];
        Assert.Contains("Independently audit", critique.ToString());
        Assert.False(critique.TryGetProperty("tools", out var criticTools) && criticTools.GetArrayLength() > 0);
        Assert.Contains("research_review", review.ToString());
        Assert.False(review.TryGetProperty("tools", out var tools) && tools.GetArrayLength() > 0);
        Assert.Contains("east.txt", done.FinalResult);
        Assert.Contains(row, done.FinalResult);
        await host.StopAsync();
    }

    [Fact]
    public async Task RestartRetainsUsageAndPausesBeforeUnaffordableReviewAsync()
    {
        using (var first = Build(new ScriptedHandler(PLAN)))
        {
            await first.StartAsync();
            var engine = first.Services.GetRequiredService<IWorkEngine>();
            var plan = await engine.CreateAsync("restart", "Check totals", new WorkSetup { Research = Brief },
                null, default);
            Assert.Equal(1, plan.Requests);
            await first.StopAsync();
        }
        using var next = Build(new ScriptedHandler(Calculate(), Finding("found", "calculator", "6")), requests: 4);
        await next.StartAsync();
        var saved = next.Services.GetRequiredService<IWorkStore>().Get("restart");
        var done = await next.Services.GetRequiredService<IWorkEngine>()
            .ResumeReviewedAsync(saved, false, null, default);
        Assert.Equal(WorkState.NeedsReview, done.State);
        Assert.Equal(3, done.Requests);
        Assert.Equal(4, done.Limits.MaxRequests);
        Assert.Single(done.Results);
        Assert.Null(done.Review);
        Assert.Contains("Insufficient budget", done.Error);
        await next.StopAsync();
    }

    [Fact]
    public async Task RejectsResearchContextFromAnotherAccountBeforePlanningAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN));
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var setup = new WorkSetup
        {
            ProjectOwner = new ProviderIdentity("another-provider", "fixture", "other"),
            Research = Brief with { Project = "Confidential" }
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.CreateAsync("wrong-owner", "Check", setup, null, default));
        await host.StopAsync();
    }

    [Fact]
    public void RepeatedOriginsAndCopiesDoNotCountAsIndependent()
    {
        var ratings = ResearchSourceQuality.Assess(
        [
            new WorkSource("S1.1", "read_web_page", "https://a.example/one", "First report", ""),
            new WorkSource("S1.2", "read_web_page", "https://b.example/two", "Second report", ""),
            new WorkSource("S1.3", "read_web_page", "https://a.example/mirror", "Second  report", ""),
            new WorkSource("S1.4", "read_file", "terms.txt", "Expires: 2020-06-30", "", true),
            new WorkSource("S1.5", "web_search", "https://example.org", "A result", ""),
            new WorkSource("S1.6", "read_file", "price.txt", "Valid through 2026-03-01", "", true)
        ], new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Single(ratings.Take(3).Select(rating => rating.Group).Distinct());
        Assert.Equal("Unknown", ratings[0].Freshness);
        Assert.Equal("Expired", ratings[3].Freshness);
        Assert.False(ratings[3].Eligible);
        Assert.False(ratings[4].Eligible);
        Assert.True(ratings[5].Eligible);
        Assert.Equal("Selected document", ratings[5].Authority);
    }

    [Fact]
    public void ConflictsRequireRealDistinctClaimReferences()
    {
        const string review = """
            {"ready":true,"assessment":"ok",
             "claims":[{"number":1,"passed":true,"reason":"ok"},{"number":2,"passed":true,"reason":"ok"}],
             "coverage":[],
             "disputes":[{"left":1,"right":2,"reason":"The same policy both grants and denies entry."}]}
            """;
        var verdict = ResearchReview.Parse(review, 2);
        Assert.False(verdict.Ready);
        Assert.Single(verdict.Disputes);
        Assert.Empty(ResearchReview.Parse(review.Replace("right\":2", "right\":3"), 2).Disputes);
        var source = new WorkSource("S1.1", "reader", "terms", "Admission is free", "");
        var other = source with { Id = "S2.1" };
        var first = new ResearchFinding([1], source, "Admission", source.Excerpt);
        var last = new ResearchFinding([2], other, "Admission", "Admission is not free.");
        Assert.Single(ResearchDispute.Opposing([first, last]));
        Assert.Empty(ResearchDispute.Opposing([first, last with { Quote = "Parking is not free" }]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task MissingQuestionGoalOrCriterionBlocksSynthesisAsync(int gap)
    {
        using var host = Build(new ScriptedHandler(PLAN, Calculate(), Finding("found", "calculator", "6"),
            ReviewResponse(true, gap: gap)));
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var plan = await engine.CreateAsync("partial", "Check totals", new WorkSetup { Research = Brief },
            null, default);
        var stopped = await engine.ResumeReviewedAsync(plan, false, null, default);
        Assert.Equal(WorkState.NeedsReview, stopped.State);
        Assert.False(stopped.Review!.Coverage[gap - 1].Passed);
        Assert.Equal(gap == 1, stopped.Coverage!.Gaps.Contains(1));
        var multiple = stopped with { Research = Brief with { Completion = "Verify prices\r\nCheck taxes" } };
        Assert.Equal(4, ResearchRequirement.From(multiple).Length);
        Assert.False((stopped.Review with { Ready = true }).Covers(multiple));
        await host.StopAsync();
    }

    [Fact]
    public async Task ConfidenceRequiresBothSemanticSupportAndDistinctProvenanceAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN));
        await host.StartAsync();
        var task = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync("confidence", "Check", new WorkSetup { Research = Brief }, null, default);
        var first = new WorkSource("S1.1", "reader", "a.txt", "Price: 25", "", true);
        var last = new WorkSource("S1.2", "reader", "b.txt", "Price: 25 current", "", true);
        var evidence = new WorkEvidence
        {
            Step = 1,
            Sources = [first, last],
            Claims = [new WorkClaim("Price 25", "25", "S1.1"), new WorkClaim("Price 25", "25", "S1.2")]
        };
        var pending = task with { Evidence = [evidence] };
        Assert.Equal("Pending", Assert.Single(pending.Confidence).Level);
        var review = new ResearchReview(true, "Matches")
        {
            Claims = [new ResearchJudgment(1, true, "ok"), new ResearchJudgment(2, true, "ok")]
        };
        var checkedTask = pending with { Review = review };
        Assert.Equal("Corroborated", Assert.Single(checkedTask.Confidence).Level);
        var copy = evidence with { Sources = [first, last with { Excerpt = first.Excerpt }] };
        Assert.Equal("Single source", Assert.Single((checkedTask with { Evidence = [copy] }).Confidence).Level);
        var disputed = review with { Disputes = [new ResearchDispute(1, 2, "Unclear")] };
        Assert.Equal("Contested", Assert.Single((pending with { Review = disputed }).Confidence).Level);
        await host.StopAsync();
    }

    [Fact]
    public async Task RejectedFinalCritiqueCannotPublishAnOtherwiseValidAnswerAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN, Calculate(), Finding("found", "calculator", "6"),
            ReviewResponse(true), Finding("report", "S1.1", "6"), ReviewResponse(false)));
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var plan = await engine.CreateAsync("critic", "Check totals", new WorkSetup { Research = Brief },
            null, default);
        var stopped = await engine.ResumeReviewedAsync(plan, false, null, default);
        Assert.Equal(WorkState.NeedsReview, stopped.State);
        Assert.Null(stopped.Critique);
        Assert.False(stopped.PendingDraft?.Critique?.Ready);
        Assert.Single(stopped.Results);
        Assert.Throws<InvalidOperationException>(() => stopped.FinalResult);
        Assert.Equal("Check totals", host.Services.GetRequiredService<IWorkStore>()
            .Get(stopped.Name).PendingDraft?.Critique?.Assessment);
        await host.StopAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RewritesRejectedReportOnceAndStopsOnNoProgressAsync(bool improved)
    {
        string revised = improved ? "Verified total 6" : "Total 6";
        var handler = new ScriptedHandler(PLAN, Calculate(), Finding("found", "calculator", "6"),
            ReviewResponse(true), Finding("draft", "S1.1", "6"), ReviewResponse(false),
            Finding("rewrite", "S1.1", "6", revised), ReviewResponse(true));
        using var host = Build(handler);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var plan = await engine.CreateAsync("correct", "Check totals",
            new WorkSetup { Research = Brief with { MaxCorrections = 1 } }, null, default);
        var result = await engine.ResumeReviewedAsync(plan, false, null, default);
        var saved = host.Services.GetRequiredService<IWorkStore>().Get(result.Name);
        Assert.Equal(1, saved.Corrections);
        Assert.Equal(1, saved.Rejections);
        Assert.Equal(improved ? 8 : 7, saved.Requests);
        Assert.Contains("Revise the rejected report", handler.Requests[6].ToString());
        if (improved)
        {
            Assert.Equal(WorkState.Completed, saved.State);
            Assert.Equal(revised, saved.Results[^1]);
            Assert.Null(saved.PendingDraft);
        }
        else
        {
            Assert.Equal(WorkState.NeedsReview, saved.State);
            Assert.Single(saved.Results);
            Assert.Equal(ResearchCorrection.NO_PROGRESS, saved.Error);
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData(7, false)]
    [InlineData(14, true)]
    public async Task CorrectionsRequireFeedbackAndBudgetForBothCallsAsync(int requests, bool malformed)
    {
        string verdict = malformed ? PLAN : ReviewResponse(false);
        var handler = new ScriptedHandler(PLAN, Calculate(), Finding("found", "calculator", "6"),
            ReviewResponse(true), Finding("draft", "S1.1", "6"), verdict);
        using var host = Build(handler, requests);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var plan = await engine.CreateAsync("limited", "Check totals",
            new WorkSetup { Research = Brief with { MaxCorrections = 1 } }, null, default);
        var stopped = await engine.ResumeReviewedAsync(plan, false, null, default);
        Assert.Equal(WorkState.NeedsReview, stopped.State);
        Assert.Equal(6, stopped.Requests);
        Assert.Equal(0, stopped.Corrections);
        Assert.False(stopped.PendingDraft?.Critique?.Ready);
        Assert.Throws<InvalidDataException>(() => WorkInvariants.Validate(stopped with { Corrections = 2 }));
        await host.StopAsync();
    }

    private static ResearchBrief Brief => new("Current year", "Verify prices", "English report");
}
