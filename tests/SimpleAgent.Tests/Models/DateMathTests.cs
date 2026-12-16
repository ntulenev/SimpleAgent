using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Tools;
using SimpleAgent.OpenAI;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Models")]
public sealed class DateMathTests
{
    [Fact]
    public async Task DisplaysWhyTheOvernightShiftLastsFiveHoursAsync()
    {
        string args = JsonSerializer.Serialize(new
        {
            operation = "elapsed",
            start = "2024-03-30T22:30",
            start_zone = "Europe/Berlin",
            end = "2024-03-31T04:30",
            end_zone = "Europe/Berlin"
        });
        var responses = new ScriptedHandler(Complete("a", Call("time", ToolNames.DATE_MATH, args)),
            Complete("b", Message("5")));
        using var session = new Session(responses);
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "How long was the shift?",
            "--no-web"]), default);

        var tool = Assert.Single(result.Executions);
        Assert.Null(tool.Error);
        string trace = session.Output.ToString();
        foreach (string evidence in new[] { "22:30:00 +01:00", "04:30:00 +02:00", "21:30:00Z", "02:30:00Z",
            "6 h (06:00:00)", "5 h (05:00:00)" })
        {
            Assert.Contains(evidence, trace);
            Assert.Contains(evidence, tool.Output);
        }
    }

    [Theory]
    [InlineData("2024-03-18T09:00", "America/New_York", "Europe/Berlin", "2024-03-18 14:00:00 +01:00")]
    [InlineData("2024-03-18T23:00:15Z", "UTC", "Asia/Kathmandu", "2024-03-19 04:45:15 +05:45")]
    [InlineData("2024-10-27T02:30+02:00", "Europe/Berlin", "UTC", "2024-10-27 00:30:00 +00:00")]
    [InlineData("2024-10-27T02:30+01:00", "Europe/Berlin", "UTC", "2024-10-27 01:30:00 +00:00")]
    public void ConvertsOneInstantUsingRulesForTheSpecifiedDate(string start, string zone, string target,
        string expected)
    {
        var result = DateCall("convert", start, zone, null, target);
        Assert.Null(result.Error);
        Assert.Contains(expected, result.Output);
        Assert.Contains("UTC instant", result.Output);
    }

    [Theory]
    [InlineData("convert", "2024-03-31T02:30", "Europe/Berlin", null, "UTC", "does not exist")]
    [InlineData("convert", "2024-10-27T02:30", "Europe/Berlin", null, "UTC", "occurs twice")]
    [InlineData("convert", "2024-10-27T02:30+03:00", "Europe/Berlin", null, "UTC", "does not match")]
    [InlineData("convert", "2024-03-18T09:00", "Unknown/City", null, "UTC", "Unknown time zone")]
    [InlineData("convert", "03/18/24", "UTC", null, "UTC", "yyyy-MM-dd")]
    [InlineData("elapsed", "2024-04-04T12:00", "UTC", "2024-04-03T12:00", "UTC", "precedes")]
    [InlineData("elapsed", "2024-04-04T12:00", "UTC", null, "UTC", "both local timestamps")]
    [InlineData("convert", "2024-04-04T12:00", "UTC", "2024-04-03T12:00", "UTC", "end=null")]
    public void ReturnsRecoverableDateErrors(string op, string start, string zone, string? end, string target,
        string expected)
    {
        Assert.Contains(expected, DateCall(op, start, zone, end, target).Error);
    }

    [Fact]
    public void MeasuresAnOverlapAndEqualInstantsAcrossZones()
    {
        var repeated = DateCall("elapsed", "2024-10-27T02:30+02:00", "Europe/Berlin", "2024-10-27T02:30+01:00",
            "Europe/Berlin");
        Assert.Contains("Elapsed: 1 h", repeated.Output);
        Assert.Contains("Wall clock: 0 h", repeated.Output);
        var same = DateCall("elapsed", "2024-03-18T09:00", "America/New_York", "2024-03-18T14:00", "Europe/Berlin");
        Assert.Contains("Elapsed: 0 h", same.Output);
        Assert.DoesNotContain("Wall clock", same.Output);
    }

    private static ToolExecution DateCall(string operation, string start, string startZone, string? end, string endZone)
    {
        string args = JsonSerializer.Serialize(new
        {
            operation,
            start,
            start_zone = startZone,
            end,
            end_zone = endZone
        });
        return new Toolbox().Execute(new(new("test"), ToolNames.DATE_MATH, args), null);
    }
}
