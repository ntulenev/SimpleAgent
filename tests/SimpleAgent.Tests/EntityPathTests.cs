using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Entities;
using SimpleAgent.Models.Tools;
using Xunit;

namespace SimpleAgent.Tests;

public sealed partial class RunTests
{
    [Fact]
    public async Task FollowsFilmDirectorAndBirthplaceThroughTheConsoleAsync()
    {
        var http = new DocumentHandler(url =>
        {
            if (url.Query.Contains("wbgetclaims"))
            {
                return JsonBody(url.Query.Contains("entity=Q114819&property=P57") ? Claims("P57", ["Q2071"]) :
                    url.Query.Contains("entity=Q2071&property=P19") ? Claims("P19", ["Q189602"]) :
                    throw new InvalidOperationException("Unexpected source or property."));
            }

            return JsonBody("""
                {"entities":{"Q114819":{"labels":{"en":{"value":"Dune"}},"descriptions":{"en":{"value":"1984 film"}}},
                 "Q2071":{"labels":{"en":{"value":"David Lynch"}}},"Q189602":{"labels":{"en":{"value":"Missoula"}}}}}
                """);
        });
        using var entities = new SimpleAgent.Tools.WikidataReader(http);
        var call = Call("p", ToolNames.ENTITY_PATH,
            """{"entity":"Q114819","via":"director","property":"place_of_birth","include_root":false}""");
        var responses = new ScriptedHandler(Complete("a", call), Complete("b", Message("Missoula")));
        using var session = new Session(responses, entities: entities);
        var command = Command.Parse(["ask", "Where was the director born?"]);
        var run = await session.ConsoleSession.RunAsync(command, default);
        var path = Assert.IsType<EntityPathResult>(Assert.Single(run.Executions).EntityPath);
        Assert.Equal(4, http.Urls.Count);
        Assert.Contains("director (P57) → David Lynch (Q2071)", path.Output);
        Assert.Contains("place of birth (P19) → Missoula (Q189602)", path.Output);
        Assert.Equal(new[] { "https://www.wikidata.org/wiki/Q114819#P57", "https://www.wikidata.org/wiki/Q2071#P19" },
            path.Sources.Select(s => s.Url));
        Assert.Contains("Missoula (Q189602)", session.Output.ToString());
    }

    [Fact]
    public async Task ReturnsBothFamilyBranchesWithYearsSourcesAndTheExactModelOutputAsync()
    {
        var reader = new PathReader();
        var responses = new ScriptedHandler(Complete("a", PathCall(compare: true)), Complete("b", Message("Done")));
        using var session = new Session(responses, entities: reader);
        var run = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Read the family awards"]), default);
        var result = Assert.Single(run.Executions);
        Assert.Null(result.Error);
        Assert.Equal(new[] { "Q1:child", "Q1:award_received", "Q2:award_received", "Q3:award_received" }, reader.Reads);
        var path = Assert.IsType<EntityPathResult>(result.EntityPath);
        Assert.Equal(4, path.Sources.Length);
        Assert.Equal(4, run.Sources.Length);
        Assert.Contains("Root comparison", path.Output);
        Assert.Equal(2, path.Rows.Count(row => row.Label == "Hop 2"));
        Assert.Contains("Prize (Q4) · year 1935", path.Output);
        Assert.Contains("award received (P166) · showing 0 of 0", path.Output);
        Assert.Contains("Hop 2", session.Output.ToString());
        Assert.Contains("https://www.wikidata.org/wiki/Q3#P166", session.Output.ToString());
        Assert.Equal(path.Output, responses.Requests[1].GetProperty("input")[0].GetProperty("output").GetString());
        var schema = responses.Requests[0].GetProperty("tools").EnumerateArray().Single(tool =>
            tool.TryGetProperty("name", out var name) && name.GetString() == ToolNames.ENTITY_PATH);
        var parameters = schema.GetProperty("parameters");
        Assert.Equal(new[] { "entity", "via", "property", "include_root" },
            parameters.GetProperty("required").EnumerateArray().Select(value => value.GetString()));
    }

    [Fact]
    public async Task PathKeepsSuccessfulSiblingsAndMarksFailedAndUnvisitedDestinationsAsync()
    {
        var reader = new PathReader("Q2", "Q3", "Q3", "Q4", "Q5") { FailingId = "Q2" };
        var responses = new ScriptedHandler(Complete("a", PathCall()), Complete("b", Message("Partial")));
        using var session = new Session(responses, entities: reader);
        var run = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Check each branch"]), default);
        var result = Assert.Single(run.Executions);
        Assert.Null(result.Error);
        Assert.Equal(new[] { "Q1:child", "Q2:award_received", "Q3:award_received", "Q4:award_received" },
            reader.Reads);
        Assert.Contains("Unread: Q2 (Q2) · award_received · Service unavailable", result.Output);
        Assert.Contains("Unread: Q5 (Q5) · award_received · Path branch limit reached.", result.Output);
        Assert.DoesNotContain(run.Sources, source => source.Url.EndsWith("Q2#P166"));
        Assert.Contains(run.Sources, source => source.Url.EndsWith("Q3#P166"));
    }

    [Fact]
    public async Task PathUsesTheSameEightReadsAsOrdinaryLookupsAsync()
    {
        var calls = Enumerable.Range(1, 6).Select(i => Lookup($"s{i}", "Name", "search")).Append(PathCall())
            .Append(Lookup("last", "Name", "search")).ToArray();
        var reader = new PathReader();
        var responses = new ScriptedHandler(Complete("a", calls), Complete("b", Message("Partial")));
        using var session = new Session(responses, entities: reader);
        var run = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Check remaining evidence"]), default);
        Assert.Contains("Task lookup limit reached.", run.Executions[^2].Output);
        Assert.Contains("limit", run.Executions[^1].Error);
        Assert.Equal(8, reader.Reads.Count);
    }

    [Theory]
    [InlineData(true, "Q1", "")]
    [InlineData(true, "Q1", "\"via\":\"child\"")]
    [InlineData(true, "Q1", "\"via\":\"child\",\"property\":\"invented\",\"include_root\":false")]
    [InlineData(true, "Q1", "\"via\":\"child\",\"property\":\"award_received\",\"include_root\":42")]
    [InlineData(true, "Name", "\"via\":\"child\",\"property\":\"award_received\",\"include_root\":false")]
    [InlineData(false, "Q1", "\"via\":\"child\",\"property\":\"award_received\",\"include_root\":false")]
    public async Task RejectsInvalidOrDisabledPathsBeforeNetworkAccessAsync(bool web, string entity, string fields)
    {
        var reader = new PathReader();
        string extra = fields.Length > 0 ? "," + fields : "";
        var call = Call("p", ToolNames.ENTITY_PATH, $$"""{"entity":"{{entity}}"{{extra}}}""");
        var responses = new ScriptedHandler(Complete("a", call), Complete("b", Message("Done")));
        using var session = new Session(responses, entities: reader);
        var run = await session.ConsoleSession.RunAsync(Command.Parse(web ? ["ask", "Read"] :
            ["ask", "Read", "--no-web"]), default);
        Assert.Empty(reader.Reads);
        Assert.NotNull(Assert.Single(run.Executions).Error);
        Assert.Equal(web, responses.Requests[0].GetProperty("tools").EnumerateArray().Any(tool =>
            tool.TryGetProperty("name", out var name) && name.GetString() == ToolNames.ENTITY_PATH));
    }

    [Fact]
    public async Task ReportsAnEmptyFirstHopWithoutTryingAnySecondHopAsync()
    {
        var reader = new PathReader([]);
        var responses = new ScriptedHandler(Complete("a", PathCall()), Complete("b", Message("Done")));
        using var session = new Session(responses, entities: reader);
        var run = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Read"]), default);
        var output = Assert.Single(run.Executions).Output;
        Assert.Contains("child (P40) · showing 0 of 0", output);
        Assert.DoesNotContain("Hop 2", output);
        Assert.Single(reader.Reads);
    }

    private static object PathCall(bool compare = false) => Call("path", ToolNames.ENTITY_PATH,
        System.Text.Json.JsonSerializer.Serialize(new { entity = "Q1", via = "child", property = "award_received",
            include_root = compare }));

    private sealed class PathReader : IEntityReader
    {
        internal PathReader() : this("Q2", "Q3") { }

        internal PathReader(params string[] children) => _children = children;

        public Task<EntityLookupResult> SearchAsync(string query, CancellationToken token)
        {
            Reads.Add("search");
            return Task.FromResult(EntityLookupResult.Candidates([Item("Q1")]));
        }

        public Task<EntityLookupResult> FollowAsync(EntityId id, EntityProperty property, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Reads.Add($"{id.Value}:{property.Name}");
            if (id.Value == FailingId)
            {
                throw new HttpRequestException("Service unavailable");
            }

            (EntityItem Item, string? Year)[] targets = id.Value switch
            {
                "Q1" when property.Name == "child" => [.. _children.Select(id => (Item(id), (string?)null))],
                "Q2" => [(new EntityItem(new("Q4"), "Prize", ""), "1935")],
                _ => []
            };
            return Task.FromResult(EntityLookupResult.Relations(Item(id.Value), property, targets, targets.Length));
        }

        private static EntityItem Item(string id) => new(new(id), id, "");

        internal string? FailingId { get; init; }
        internal List<string> Reads { get; } = [];
        private readonly string[] _children;
    }
}
