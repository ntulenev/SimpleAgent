using System.Text;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Turns;
using SimpleAgent.OpenAI;
using SimpleAgent.Tools;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "OpenAI")]
public sealed class ToolboxTests
{
    [Fact]
    public void InterfaceConstructorRejectsMissingTranscription()
    {
        SimpleAgent.Abstractions.ITranscriptionClient missing = null!;
        Assert.Throws<ArgumentNullException>("transcription", () => new Toolbox(missing, null));
    }

    [Theory]
    [InlineData("multiply", "0.2", "3", "0.6")]
    [InlineData("add", "0.1", "0.2", "0.3")]
    [InlineData("subtract", "1", "2", "-1")]
    [InlineData("divide", "3", "4", "0.75")]
    public void CalculatorUsesInvariantDecimalArithmetic(string op, string left, string right, string expected)
    {
        var tools = new Toolbox();
        string args = $$"""{"operation":"{{op}}","left":{{left}},"right":{{right}}}""";
        Assert.Equal(expected, tools.Execute(new FunctionCall(new("call"), "calculator", args), null).Output);
    }

    [Fact]
    public void InvalidCallsAreRecoverable()
    {
        var tools = new Toolbox();
        const string divideByZero = """{"operation":"divide","left":1,"right":0}""";
        Assert.Equal("Division by zero.", tools.Execute(new(new("a"), "calculator", divideByZero), null).Error);
        Assert.Equal("This tool is unavailable.", tools.Execute(new(new("b"), "read_file", "{}"), null).Error);
        Assert.NotNull(tools.Execute(new(new("c"), "calculator", "{"), null).Error);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"operation":"add","left":1,"left":2,"right":3}""")]
    [InlineData("""{"operation":"power","left":2,"right":3}""")]
    [InlineData("""{"operation":null,"left":1,"right":2}""")]
    [InlineData("""{"operation":"add","left":"one","right":2}""")]
    [InlineData("""{"operation":"multiply","left":79228162514264337593543950335,"right":2}""")]
    public void RejectedCalculatorPayloadsRetainTheCallIdAndCannotClaimAnEquation(string arguments)
    {
        var call = new FunctionCall(new("pending"), "calculator", arguments);
        var result = new Toolbox().Execute(call, null);
        Assert.Equal(call.Id, result.Call.Id);
        Assert.NotNull(result.Error);
        Assert.Null(result.Calculation);
        Assert.StartsWith("Tool error:", result.Output);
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
