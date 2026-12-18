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

    private static ResearchBrief Brief => new("Current year", "Verify prices", "English report");
}
