using System.Text.Json;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using SimpleAgent.Mcp;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;
using HttpServer = ResearchMcp.Http.Program;

namespace SimpleAgent.Tests;

[Collection(nameof(ProcessStartupCollection))]
[Trait("Category", "Mcp")]
public sealed class ResearchMcpRunTests
{
    [Fact]
    public async Task CallsResearchToolsOverStdioAndHttpInTheSameAgentRunAsync()
    {
        using var deadline = new CancellationTokenSource(_researchTimeout);
        var token = deadline.Token;
        await using var server = HttpServer.Build(["--urls", "http://127.0.0.1:0"]);
        await server.StartAsync(token);
        var endpoint = new Uri(new Uri(Assert.Single(server.Urls)), HttpServer.MCP_PATH);
        var options = Options.Create(new McpOptions
        {
            Servers = new Dictionary<string, McpServerOptions?>
            {
                ["research"] = new()
                {
                    Command = "dotnet",
                    Args = [Path.Combine(AppContext.BaseDirectory, "research-mcp", "ResearchMcp.dll")]
                },
                ["research_http"] = new() { Url = endpoint }
            }
        });
        await using var tools = await McpToolSession.OpenAsync(options, token);

        Assert.Equal(5, tools.Definitions.Count);
        string Alias(string name) => Assert.Single(tools.Definitions,
            tool => tool.Name.EndsWith("_" + name, StringComparison.Ordinal)).Name;
        var model = new ScriptedHandler(
            Complete("first",
                Call("distance", Alias("geo_distance"),
                    """{"startLatitude":0,"startLongitude":179,"endLatitude":0,"endLongitude":-179}"""),
                Call("weekdays", Alias("weekday_counts"), """{"start":"2024-02-28","end":"2024-03-07"}"""),
                Call("frequencies", Alias("rank_frequencies"),
                    """{"values":["Beta","BETA","alpha","ALPHA","gamma"],"ignoreCase":true,"limit":1}"""),
                Call("numbers", Alias("summarize_numbers"), """{"values":[12,1,8,3]}"""),
                Call("balancedNumbers", Alias("summarize_numbers"), """{"values":[-1e20,1,1e20]}"""),
                Call("comparison", Alias("compare_lists"),
                    """{"left":["York","Leeds","YORK"],"right":["leeds","Hull"],"ignoreCase":true}"""),
                Call("badDateRange", Alias("weekday_counts"), """{"start":"2024-03-07","end":"2024-02-28"}"""),
                Call("emptyNumbers", Alias("summarize_numbers"), """{"values":[]}""")),
            Complete("second", Message("Research complete.")));
        using var session = new Session(model);
        await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Work through the research evidence.", "--no-web"]),
            token, tools);

        var outputs = model.Requests[1].GetProperty("input");
        var distance = ParseResearchOutput(outputs, "distance");
        Assert.InRange(distance.GetProperty("kilometers").GetDouble(), 222.38, 222.40);

        var weekdays = ParseResearchOutput(outputs, "weekdays");
        Assert.Equal(9, weekdays.GetProperty("totalDays").GetInt32());
        Assert.Equal(2, weekdays.GetProperty("wednesday").GetInt32());
        Assert.Equal(2, weekdays.GetProperty("thursday").GetInt32());
        Assert.Equal(1, weekdays.GetProperty("sunday").GetInt32());

        var frequencies = ParseResearchOutput(outputs, "frequencies");
        Assert.Equal(5, frequencies.GetProperty("totalCount").GetInt32());
        Assert.Equal(3, frequencies.GetProperty("distinctCount").GetInt32());
        var entry = Assert.Single(frequencies.GetProperty("entries").EnumerateArray());
        Assert.Equal("alpha", entry.GetProperty("value").GetString());
        Assert.Equal(2, entry.GetProperty("count").GetInt32());

        var numbers = ParseResearchOutput(outputs, "numbers");
        Assert.Equal(4, numbers.GetProperty("count").GetInt32());
        Assert.Equal(1, numbers.GetProperty("minimum").GetDouble());
        Assert.Equal(12, numbers.GetProperty("maximum").GetDouble());
        Assert.Equal(6, numbers.GetProperty("mean").GetDouble(), precision: 12);
        Assert.Equal(5.5, numbers.GetProperty("median").GetDouble());
        var balancedNumbers = ParseResearchOutput(outputs, "balancedNumbers");
        Assert.Equal(1d / 3, balancedNumbers.GetProperty("mean").GetDouble(), precision: 12);

        var comparison = ParseResearchOutput(outputs, "comparison");
        Assert.Equal("Leeds", Assert.Single(comparison.GetProperty("shared").EnumerateArray()).GetString());
        Assert.Equal("York", Assert.Single(comparison.GetProperty("onlyLeft").EnumerateArray()).GetString());
        Assert.Equal("Hull", Assert.Single(comparison.GetProperty("onlyRight").EnumerateArray()).GetString());
        Assert.Contains("Tool error:", ResearchOutput(outputs, "badDateRange"));
        Assert.Contains("Tool error:", ResearchOutput(outputs, "emptyNumbers"));
    }

    private static JsonElement ParseResearchOutput(JsonElement outputs, string callId)
    {
        using var result = JsonDocument.Parse(ResearchOutput(outputs, callId));
        return result.RootElement.Clone();
    }

    private static string ResearchOutput(JsonElement outputs, string callId) =>
        Assert.Single(outputs.EnumerateArray(), output => output.GetProperty("call_id").GetString() == callId)
            .GetProperty("output").GetString()!;

    private static readonly TimeSpan _researchTimeout = TimeSpan.FromSeconds(20);
}
