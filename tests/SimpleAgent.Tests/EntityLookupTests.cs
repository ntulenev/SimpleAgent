using System.Net;
using System.Text;
using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Entities;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Tools;
using Xunit;

namespace SimpleAgent.Tests;

public sealed partial class RunTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EntityLookupCorrelatesSelectedRelationsWithEvidenceAndWebPermissionAsync(bool web)
    {
        var http = new DocumentHandler(url =>
        {
            Assert.Equal("www.wikidata.org", url.Host);
            if (url.Query.Contains("wbsearchentities"))
            {
                return JsonBody("""{"search":[]}""");
            }
            if (url.Query.Contains("action=query"))
            {
                return JsonBody(url.Query.Contains("director") ? """{"query":{"search":[]}}""" :
                    """{"query":{"search":[{"title":"Q114819"}]}}""");
            }
            if (url.Query.Contains("wbgetclaims"))
            {
                bool film = url.Query.Contains("entity=Q114819");
                return JsonBody(Claims(film ? "P57" : "P19", [film ? "Q2071" : "Q189602"]));
            }

            return JsonBody("""
                {"entities":{
                    "Q114819":{"labels":{"en":{"value":"Dune"}},"descriptions":{"en":{"value":"1984 film"}}},
                    "Q2071":{"labels":{"en":{"value":"David Lynch"}}},
                    "Q189602":{"labels":{"en":{"value":"Missoula"}}}}}
                """);
        });
        using var entities = new WikidataReader(http);
        var responses = new ScriptedHandler(Complete("a", Lookup("first", "Dune 1984 film director", "search")),
            Complete("b", Lookup("second", "Q114819", "director")),
            Complete("c", Lookup("third", "Q2071", "place_of_birth")),
            Complete("d", Message("Missoula")));
        using var session = new Session(responses, entities: entities);
        var run = await session.ConsoleSession.RunAsync(Command.Parse(web ? ["ask", "Dune"] :
            ["ask", "Dune", "--no-web"]), default);

        var names = responses.Requests[0].GetProperty("tools").EnumerateArray();
        Assert.Equal(web, names.Any(tool => tool.TryGetProperty("name", out var n) &&
            n.GetString() == ToolNames.ENTITY_LOOKUP));
        if (!web)
        {
            Assert.Empty(http.Urls);
            Assert.All(run.Executions, result => Assert.NotNull(result.Error));
            return;
        }

        Assert.All(run.Executions, result => Assert.Null(result.Error));
        Assert.Contains("Candidate: Dune (Q114819) · 1984 film", run.Executions[0].Output);
        Assert.Contains("director (P57) → David Lynch (Q2071)", run.Executions[1].Output);
        Assert.Contains("place of birth (P19) → Missoula (Q189602)", run.Executions[2].Output);
        Assert.Contains("Selected  Dune (Q114819)", session.Output.ToString());
        Assert.Contains("Wikidata API", session.Output.ToString());
        Assert.Equal(run.Executions[1].Output,
            responses.Requests[2].GetProperty("input")[0].GetProperty("output").GetString());
        Assert.Contains(run.Sources, source => source.Url == "https://www.wikidata.org/wiki/Q114819#P57");
    }

    [Fact]
    public async Task PreservesAwardYearsAndExcludesDeprecatedAndUnknownValuesAsync()
    {
        const string claims = """
            {"claims":{"P166":[
            {"rank":"deprecated"},
            {"rank":"normal","mainsnak":{"snaktype":"somevalue"}},
            {"rank":"normal","mainsnak":{"datavalue":{"type":"wikibase-entityid","value":{"id":"Q44585"}}},
             "qualifiers":{"P585":[{"datavalue":{"value":{"time":"+1911-01-01T00:00:00Z","precision":9}}},
             {"snaktype":"somevalue"},{"datavalue":{"value":{"time":"+1900-00-00T00:00:00Z","precision":7}}}]}}]}}
            """;
        var http = new DocumentHandler(url =>
        {
            if (url.Query.Contains("wbgetclaims"))
            {
                return JsonBody(claims);
            }

            Assert.Contains("languagefallback=1", url.Query);
            return JsonBody("""
                {"entities":{"Q7186":{"labels":{"en":{"language":"mul","value":"Marie Curie"}}},
                "Q44585":{"labels":{"en":{"value":"Nobel Prize in Chemistry"}}}}}
                """);
        });
        using var reader = new WikidataReader(http);
        var result = await reader.FollowAsync(new("Q7186"), EntityProperty.Parse("award_received"), default);
        Assert.Equal(2, result.Rows.Length);
        Assert.Equal("award received (P166) → Nobel Prize in Chemistry (Q44585) · year 1911", result.Rows[1].Value);
        Assert.Contains("Marie Curie", result.Rows[0].Value);
    }

    [Fact]
    public async Task BoundsAndDeduplicatesCandidatesAndStatementsAsync()
    {
        string[] ids = Enumerable.Range(1, 15).Select(n => $"Q{n}").ToArray();
        var http = new DocumentHandler(url =>
        {
            if (url.Query.Contains("wbsearchentities"))
            {
                return JsonBody(JsonSerializer.Serialize(new { search = ids.Select(id => new { id }) }));
            }
            if (url.Query.Contains("action=query"))
            {
                var search = ids.Select(title => new { title });
                return JsonBody(JsonSerializer.Serialize(new { query = new { search } }));
            }
            if (url.Query.Contains("wbgetclaims"))
            {
                return JsonBody(Claims("P166", ids));
            }

            return JsonBody(JsonSerializer.Serialize(new { entities = ids.ToDictionary(id => id, id => new { }) }));
        });
        using var reader = new WikidataReader(http);
        var search = await reader.SearchAsync("Name & name", default);
        Assert.Equal(EntityLookupResult.MAX_CANDIDATES, search.Rows.Distinct().Count());
        Assert.Contains(http.Urls, url => url.Query.Contains("Name%20%26%20name"));
        var result = await reader.FollowAsync(new("Q1"), EntityProperty.Parse("award_received"), default);
        Assert.Equal(EntityLookupResult.MAX_RELATIONS, result.Rows.Count(row => row.Label == "Relation"));
        Assert.Contains("showing 12 of 15", result.Output);
    }

    [Fact]
    public async Task EmptyResultsAndServiceErrorsStayDistinctAsync()
    {
        var http = new DocumentHandler(url => JsonBody(url.Query.Contains("wbsearchentities") ? """{"search":[]}""" :
            url.Query.Contains("action=query") ? """{"query":{"search":[]}}""" :
            url.Query.Contains("wbgetclaims") ? """{"claims":[]}""" : """{"entities":{"Q42":{}}}"""));
        using var reader = new WikidataReader(http);
        Assert.Contains("No candidates", (await reader.SearchAsync("Unmatched", default)).Output);
        var child = await reader.FollowAsync(new("Q42"), EntityProperty.Parse("child"), default);
        Assert.Contains("showing 0 of 0", child.Output);
        using var failed = new WikidataReader(new DocumentHandler(_ => JsonBody("""{"error":{"code":"maxlag"}}""")));
        var responses = new ScriptedHandler(Complete("one", Lookup("a", "Someone", "search")),
            Complete("two", Message("Unavailable")));
        using var session = new Session(responses, entities: failed);
        var run = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Find"]), default);
        Assert.Contains("maxlag", Assert.Single(run.Executions).Error);
        Assert.Empty(run.Sources);
    }

    [Theory]
    [InlineData("Q0")]
    [InlineData("Q01")]
    [InlineData("P57")]
    [InlineData("Q4/1")]
    [InlineData("Q١")]
    public void RejectsNonCanonicalItemIds(string value) => Assert.Throws<FormatException>(() => new EntityId(value));

    [Fact]
    public async Task RejectsInvalidQueriesAndHonorsCancellationAndPerTaskLimitsAsync()
    {
        var transport = new DocumentHandler(_ => throw new InvalidOperationException("Unexpected HTTP request."));
        using var reader = new WikidataReader(transport);
        await Assert.ThrowsAsync<FormatException>(() => reader.SearchAsync("a\0b", default));
        await Assert.ThrowsAsync<FormatException>(() => reader.SearchAsync(new string('x', 101), default));
        Assert.Throws<FormatException>(() => EntityProperty.Parse("invented"));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.SearchAsync("Dune", cancel.Token));
        var allowance = new AttachmentAllowance(true);
        for (int i = 0; i < 8; i++)
        {
            Assert.True(allowance.TryLookupEntity());
        }

        Assert.False(allowance.TryLookupEntity());
        Assert.False(new AttachmentAllowance(false).TryLookupEntity());
    }

    private static object Lookup(string call, string entity, string property) =>
        Call(call, ToolNames.ENTITY_LOOKUP, JsonSerializer.Serialize(new { entity, property }));

    private static HttpResponseMessage JsonBody(string json) =>
        Body(Encoding.UTF8.GetBytes(json), "application/json");

    private static string Claims(string property, string[] ids) => JsonSerializer.Serialize(new
    {
        claims = new Dictionary<string, object> { [property] = ids.Select(id => new
        {
            rank = "normal", mainsnak = new { datavalue = new { type = "wikibase-entityid", value = new { id } } }
        }) }
    });
}
