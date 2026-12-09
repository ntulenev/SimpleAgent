using SimpleAgent.Hosting;
using SimpleAgent.Models.Tools;
using Xunit;

namespace SimpleAgent.Tests;

public sealed partial class RunTests
{
    [Fact]
    public async Task SearchesOnlyPreviouslyOpenedFilesAndSendsBothCitationsToTheModelAsync()
    {
        const string find = """{"query":"PO-1842"}""";
        var responses = new ScriptedHandler(
            Complete("a", Call("mail", ToolNames.ARCHIVE_OPEN, """{"path":"order-email.txt"}"""),
                Call("amend", ToolNames.ARCHIVE_OPEN, """{"path":"amendment.pdf"}"""),
                Call("early", ToolNames.EVIDENCE_FIND, find)),
            Complete("b", Call("found", ToolNames.EVIDENCE_FIND, find)), Complete("c", Message("15")));
        using var session = new Session(responses);
        string file = Path.Combine(AppContext.BaseDirectory, "evidence", "purchase-order.zip");
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "What lead time applies to PO-1842?",
            "--file", file, "--no-web"]), default);

        Assert.NotNull(result.Executions[2].Error);
        Assert.DoesNotContain(responses.Requests[0].GetProperty("tools").EnumerateArray(),
            item => item.GetProperty("name").GetString() == ToolNames.EVIDENCE_FIND);
        Assert.Contains(responses.Requests[1].GetProperty("tools").EnumerateArray(),
            item => item.GetProperty("name").GetString() == ToolNames.EVIDENCE_FIND);
        var search = result.Executions[^1];
        Assert.Null(search.Error);
        Assert.Equal(2, search.Search!.Hits.Length);
        Assert.Contains("zip1/order-email.txt · line 4", search.Output);
        Assert.Contains("zip2/amendment.pdf · page 2", search.Output);
        Assert.Contains("10 calendar days", search.Output);
        Assert.Contains("15 calendar days", search.Output);
        Assert.Equal(search.Output, responses.Requests[2].GetProperty("input")[0].GetProperty("output").GetString());
        string trace = session.Output.ToString();
        Assert.Contains("Quote", trace);
        Assert.Contains("amendment.pdf", trace);
        Assert.Contains("15 calendar days", trace);
    }
}
