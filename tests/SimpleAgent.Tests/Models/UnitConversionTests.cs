using System.Globalization;
using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Measurements;
using SimpleAgent.Models.Tools;
using SimpleAgent.OpenAI;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Models")]
public sealed class UnitConversionTests
{
    [Fact]
    public async Task ComparesRoutesUsingTheDeclaredUnitToolAndDisplaysItsFactorsAsync()
    {
        const string args = """{"value":3.2,"from":"mi","to":"km"}""";
        var responses = new ScriptedHandler(Complete("a", Call("route", ToolNames.UNIT_CONVERT, args)),
            Complete("b", Message("Canal")));
        using var session = new Session(responses);
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask",
            "The Ridge route is 3.2 miles and the Canal route is 5 km. Which route is shorter?", "--no-web"]), default);

        var tool = Assert.Single(result.Executions);
        Assert.Equal(5.1499008m, tool.Conversion!.Value);
        Assert.Equal("Canal", result.Answer);
        var trace = session.Output.ToString();
        Assert.Contains("unit_convert", trace);
        Assert.Contains("1 mi = 1609.344 m", trace);
        Assert.Contains("1 km = 1000 m", trace);
        Assert.Contains("3.2 mi → 5.1499008 km", trace);
        string? returned = responses.Requests[1].GetProperty("input")[0].GetProperty("output").GetString();
        Assert.Equal(tool.Output, returned);
        var schema = responses.Requests[0].GetProperty("tools").EnumerateArray().Single(item =>
            item.GetProperty("name").GetString() == ToolNames.UNIT_CONVERT);
        var fields = schema.GetProperty("parameters").GetProperty("properties");
        foreach (string field in new[] { "from", "to" })
        {
            Assert.Equal(UnitConversion.Symbols, fields.GetProperty(field).GetProperty("enum").EnumerateArray()
                .Select(symbol => symbol.GetString()));
        }
    }

    [Theory]
    [InlineData("1", "mi", "yd", "1760")]
    [InlineData("1", "lb", "oz", "16")]
    [InlineData("1", "US gal", "mL", "3785.411784")]
    [InlineData("1", "imp gal", "L", "4.54609")]
    [InlineData("1", "d", "min", "1440")]
    [InlineData("1", "ha", "km2", "0.01")]
    [InlineData("60", "mph", "km/h", "96.56064")]
    [InlineData("36", "km/h", "m/s", "10")]
    [InlineData("32", "degF", "degC", "0")]
    [InlineData("-40", "degC", "degF", "-40")]
    [InlineData("-459.67", "degF", "K", "0")]
    [InlineData("0", "K", "degC", "-273.15")]
    [InlineData("17", "kg", "kg", "17")]
    public void ConvertsKnownDimensionsAndTemperatureOrigins(string amount, string from, string to, string expected)
    {
        var conversion = UnitConversion.Convert(decimal.Parse(amount, CultureInfo.InvariantCulture), from, to);
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), conversion.Value);
    }

    [Theory]
    [InlineData("1", "m", "kg", "different quantities")]
    [InlineData("1", "gal", "L", "Unknown unit")]
    [InlineData("1", "m", "KM", "Unknown unit")]
    [InlineData("-0.01", "K", "K", "below")]
    [InlineData("-274", "degC", "degF", "below")]
    [InlineData("79228162514264337593543950335", "km", "m", "decimal range")]
    public void RejectsUnsupportedOrImpossibleQuantities(string amount, string from, string to, string error)
    {
        string args = JsonSerializer.Serialize(new
        {
            value = decimal.Parse(amount, CultureInfo.InvariantCulture),
            from,
            to
        });
        var result = new Toolbox().Execute(new(new("test"), ToolNames.UNIT_CONVERT, args), null);
        Assert.Null(result.Conversion);
        Assert.Contains(error, result.Error);
    }

    [Fact]
    public void RoundsOnlyTheFinalResultIncludingMidpointsAndLargeQuantities()
    {
        const decimal quantum = 0.0000000000000000000000000001m;
        Assert.Equal(16 * quantum, UnitConversion.Convert(quantum, "lb", "oz").Value);
        Assert.Equal(0, UnitConversion.Convert(5 * quantum, "mm", "cm").Value);
        Assert.Equal(-2 * quantum, UnitConversion.Convert(-15 * quantum, "mm", "cm").Value);
        Assert.Equal(1m / 12m, UnitConversion.Convert(1, "in", "ft").Value);
        Assert.Equal(decimal.MaxValue / 16, UnitConversion.Convert(decimal.MaxValue, "oz", "lb").Value);
    }
}
