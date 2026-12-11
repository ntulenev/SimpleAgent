using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using Xunit;

namespace SimpleAgent.Tests;

public sealed partial class RunTests
{
    [Fact]
    public async Task DesktopChatReadsSelectedFilesAndContinuesFromItsLastAnswerAsync()
    {
        var transport = new ScriptedHandler(
            Complete("switch", Call("first", "read_file", "{}"), Call("select", "select_attachment", """{"number":2}""")),
            Complete("read", Call("second", "read_file", "{}")),
            Complete("answer", Message("42")),
            Complete("followup", Message("Forty-two.")));
        using var session = new Session(transport);
        var task = AgentTask.ForChat("Combine the files.",
            [Attachment.FromUtf8("first.txt", "40"u8), Attachment.FromUtf8("second.txt", "2"u8)], null);
        var result = await session.Runner.RunAsync(task, default);
        await session.Runner.RunAsync(AgentTask.ForChat("Spell it.", [], result.FinalResponse), default);

        Assert.Equal("40", transport.Requests[1].GetProperty("input")[0].GetProperty("output").GetString());
        Assert.Equal("2", transport.Requests[2].GetProperty("input")[0].GetProperty("output").GetString());
        Assert.Equal("answer", transport.Requests[3].GetProperty("previous_response_id").GetString());
        Assert.Equal("Spell it.", transport.Requests[3].GetProperty("input").GetString());
    }
}
