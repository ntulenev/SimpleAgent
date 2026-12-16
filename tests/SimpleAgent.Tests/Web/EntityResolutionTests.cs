using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Entities;
using SimpleAgent.Models.Tools;
using SimpleAgent.Tools;
using Xunit;
using static SimpleAgent.Tests.EntityResponses;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Web")]
public sealed class EntityResolutionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResumesTheOriginalWikidataReadAfterResolvingAQualifiedTitleAsync(bool path)
    {
        var http = ResolutionTransport();
        using var entities = new WikidataReader(http);
        object call = ResolutionCall("Dune 1984 film", path);
        var answer = path ? "Missoula" : "David Lynch";
        var responses = new ScriptedHandler(Complete("a", call), Complete("b", Message(answer)));
        using var session = new Session(responses, entities: entities);
        var command = Command.Parse(["ask", "In which city was the director of the 1984 film Dune born?"]);
        var run = await session.ConsoleSession.RunAsync(command, default);
        var read = Assert.Single(run.Executions);
        Assert.Null(read.Error);
        Assert.Equal("Q114819", read.Resolution!.Selected!.Id.Value);
        Assert.Contains("Resolved: Dune (Q114819) · Dune (1984 film)", read.Output);
        Assert.Contains("director (P57) → David Lynch (Q2071)", read.Output);
        if (path)
        {
            Assert.Contains("place of birth (P19) → Missoula (Q189602)", read.Output);
        }

        Assert.Equal(read.Output, responses.Requests[1].GetProperty("input")[0].GetProperty("output").GetString());
        Assert.Contains("Resolved", session.Output.ToString());
        Assert.Contains(run.Sources, source => source.Url.EndsWith("Q114819#P57"));
        Assert.Equal(path ? 2 : 1, http.Urls.Count(url => url.Query.Contains("wbgetclaims")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AsksWhichFilmTheUserMeansBeforeReadingAnyClaimsAsync(bool path)
    {
        var http = ResolutionTransport();
        using var entities = new WikidataReader(http);
        const string question = "Which item did you mean — Dune (2021 film) or Dune (1984 film)?";
        var responses = new ScriptedHandler(Complete("a", ResolutionCall("Dune film", path)),
            Complete("b", Message(question)));
        using var session = new Session(responses, entities: entities);
        var run = await session.ConsoleSession.RunAsync(
            Command.Parse(["ask", "In which city was the director of the film Dune born?"]), default);
        var read = Assert.Single(run.Executions);
        Assert.Null(read.Error);
        Assert.Null(read.Resolution!.Selected);
        Assert.Contains($"Clarify: {question}", read.Output);
        Assert.DoesNotContain("soundtrack", read.Output);
        Assert.Contains(question, responses.Requests[1].GetProperty("input")[0].GetProperty("output").GetString());
        Assert.Empty(run.Sources);
        Assert.DoesNotContain(http.Urls, url => url.Query.Contains("wbgetclaims"));
        Assert.Null(read.EntityPath);
        Assert.Null(read.Entity);
    }

    [Fact]
    public void UnknownMetadataCannotBreakATieOrConfirmAFuzzyHit()
    {
        var known = new EntityItem(new("Q1"), "Harbor", "1984 film by A", "Harbor (1984 film)");
        var unknown = new EntityItem(new("Q2"), "Harbor", "work by B");
        var search = EntityLookupResult.Candidates([unknown, known]);
        Assert.Null(EntityResolution.Match("1984 film Harbor", search).Selected);
        Assert.Null(EntityResolution.Match("Different Harbor (1984 film)", search).Selected);
        Assert.Null(EntityResolution.Match("Harbor film", EntityLookupResult.Candidates([])).Selected);
        var album = new EntityItem(new("Q3"), "Harbor", "soundtrack album for the 1984 film");
        var withAlbum = EntityLookupResult.Candidates([album, known, known]);
        Assert.Same(known, EntityResolution.Match("Harbor (1984 movie)", withAlbum).Selected);
        Assert.Null(EntityResolution.Match("Harbor 2021 film", withAlbum).Selected);
        var score = new EntityItem(new("Q5"), "Harbor", "1984 film by A", "Harbor (1984 soundtrack)");
        var withScore = EntityLookupResult.Candidates([score, known]);
        Assert.Same(known, EntityResolution.Match("1984 film Harbor", withScore).Selected);
        var filmByDescription = new EntityItem(new("Q6"), "Harbor", "1984 film by A");
        Assert.Same(filmByDescription, EntityResolution.Match("Harbor (1984 movie)",
            EntityLookupResult.Candidates([album, filmByDescription])).Selected);
        var numeric = new EntityItem(new("Q4"), "1984", "1956 film", "1984 (1956 film)");
        var numericResult = EntityResolution.Match("1984 (1956 film)", EntityLookupResult.Candidates([numeric]));
        Assert.Same(numeric, numericResult.Selected);
    }

    [Theory]
    [InlineData("Dune (Q114819)", true)]
    [InlineData("Other title (Q114819)", false)]
    [InlineData("Dune (Q555)", false)]
    public async Task AcceptsTheTraceDisplayNameOnlyWhenBothNameAndIdAgreeAsync(string input, bool accepted)
    {
        var http = ResolutionTransport();
        using var entities = new WikidataReader(http);
        var responses = new ScriptedHandler(Complete("a", ResolutionCall(input, false)),
            Complete("b", Message("Done")));
        using var session = new Session(responses, entities: entities);
        var run = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Find the director"]), default);
        var read = Assert.Single(run.Executions);
        Assert.Equal(accepted, read.Resolution!.Selected is not null);
        Assert.Equal(accepted, http.Urls.Any(url => url.Query.Contains("wbgetclaims")));
        Assert.DoesNotContain(http.Urls, url => url.Query.Contains("%28Q"));
    }

    [Fact]
    public async Task ResolutionCannotUseTheLastSearchAttemptForASecondReadAsync()
    {
        var prior = Enumerable.Range(1, 7).Select(i => Lookup($"s{i}", "Dune", "search"));
        var calls = prior.Append(ResolutionCall("Dune 1984 film", true)).ToArray();
        var responses = new ScriptedHandler(Complete("a", calls), Complete("b", Message("Limit reached")));
        var http = ResolutionTransport();
        using var entities = new WikidataReader(http);
        using var session = new Session(responses, entities: entities);
        var run = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Find"]), default);
        Assert.Contains("limit", run.Executions[^1].Error);
        Assert.Equal("Q114819", run.Executions[^1].Resolution!.Selected!.Id.Value);
        Assert.DoesNotContain(http.Urls, url => url.Query.Contains("wbgetclaims"));
    }

    private static object ResolutionCall(string entity, bool path) => path
        ? Call("p", ToolNames.ENTITY_PATH, JsonSerializer.Serialize(new
        { entity, via = "director", property = "place_of_birth", include_root = false }))
        : Lookup("p", entity, "director");

    private static DocumentHandler ResolutionTransport() => new(url =>
    {
        if (url.Query.Contains("wbsearchentities"))
        {
            return JsonBody("""{"search":[{"id":"Q1755129"},{"id":"Q60834962"},{"id":"Q114819"}]}""");
        }
        if (url.Query.Contains("action=query"))
        {
            return JsonBody("""{"query":{"search":[{"title":"Q60834962"},{"title":"Q114819"}]}}""");
        }
        if (url.Query.Contains("wbgetclaims"))
        {
            return JsonBody(url.Query.Contains("entity=Q114819&property=P57") ? Claims("P57", ["Q2071"]) :
                url.Query.Contains("entity=Q2071&property=P19") ? Claims("P19", ["Q189602"]) :
                throw new InvalidOperationException("The selected source or property is wrong."));
        }
        if (url.Query.Contains("sitefilter=enwiki"))
        {
            return JsonBody("""
                {"entities":{
                "Q1755129":{"labels":{"en":{"value":"Dune"}},
                  "descriptions":{"en":{"value":"soundtrack for the 1984 film"}},
                  "sitelinks":{"enwiki":{"title":"Dune (1984 soundtrack)"}}},
                "Q114819":{"labels":{"en":{"value":"Dune"}},"sitelinks":{"enwiki":{"title":"Dune (1984 film)"}}},
                "Q60834962":{"labels":{"en":{"value":"Dune"}},"sitelinks":{"enwiki":{"title":"Dune (2021 film)"}}}}}
                """);
        }

        return JsonBody("""
            {"entities":{"Q114819":{"labels":{"en":{"value":"Dune"}}},"Q2071":{"labels":{"en":{"value":"David Lynch"}}},
             "Q189602":{"labels":{"en":{"value":"Missoula"}}}}}
            """);
    });
}
