using System.Text;
using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Tools;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class ToolboxTests
{
    [Theory]
    [InlineData("multiply", "0.2", "3", "0.6")]
    [InlineData("add", "0.1", "0.2", "0.3")]
    [InlineData("subtract", "1", "2", "-1")]
    [InlineData("divide", "3", "4", "0.75")]
    public void CalculatorUsesInvariantDecimalArithmetic(string op, string left, string right, string expected)
    {
        var tools = new Toolbox(null, false);
        string args = $$"""{"operation":"{{op}}","left":{{left}},"right":{{right}}}""";
        Assert.Equal(expected, tools.Execute("calculator", args).Output);
    }

    [Fact]
    public void InvalidCallsAreRecoverable()
    {
        var tools = new Toolbox(null, false);
        const string divideByZero = """{"operation":"divide","left":1,"right":0}""";
        Assert.Throws<ArithmeticException>(() => tools.Execute("calculator", divideByZero));
        Assert.Throws<FormatException>(() => tools.Execute("read_file", "{}"));
        Assert.ThrowsAny<JsonException>(() => tools.Execute("calculator", "{"));
    }

    [Fact]
    public async Task AttachmentChecksSizeAndEncodingAsync()
    {
        string path = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(path, [0xff, 0xff]);
            await Assert.ThrowsAsync<DecoderFallbackException>(() => AttachmentReader.LoadAsync(path, default));
            await File.WriteAllTextAsync(path, new string('x', 32 * 1024));
            Assert.Equal(32 * 1024, (await AttachmentReader.LoadAsync(path, default)).Content.Length);
            await File.AppendAllTextAsync(path, "x");
            await Assert.ThrowsAsync<InvalidDataException>(() => AttachmentReader.LoadAsync(path, default));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("demo", "extra")]
    [InlineData("ask", "--file")]
    [InlineData("ask", "--unknown")]
    [InlineData("ask", "  ")]
    public void InvalidCommandsFailBeforeTransport(string verb, string argument) =>
        Assert.Throws<ArgumentException>(() => Command.Parse([verb, argument]));
}
