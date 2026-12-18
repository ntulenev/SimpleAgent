using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Hosting;
using Xunit;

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

    private static ResearchBrief Brief => new("Current year", "Verify prices", "English report");
}
