using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class ConversationTests
{
    [Fact]
    public async Task ResumesOnlyCompletedResponsesAcrossHostsAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            ConversationStore Open(string name) => new(Options.Create(new SessionOptions
            {
                DirectoryPath = directory.FullName,
                SessionName = name
            }));
            var command = Command.Parse(["ask", "--session", "work", "--no-web", "Private question"]);
            using (var first = new Session(new ScriptedHandler(Complete("resp_a", Message("secret"))),
                store: Open("work")))
            {
                await first.ConsoleSession.RunAsync(command, default);
            }
            Assert.Equal("resp_a", File.ReadAllText(Assert.Single(directory.GetFiles()).FullName));
            Assert.Null(Open("other").Load());
            using (var failed = new Session(new ScriptedHandler("data: [DONE]\n\n"), store: Open("work")))
            {
                await Assert.ThrowsAsync<EndOfStreamException>(() => failed.ConsoleSession.RunAsync(command, default));
            }
            var model = new ScriptedHandler(Complete("resp_b", Message("Done")));
            using var next = new Session(model, store: Open("work"));
            await next.ConsoleSession.RunAsync(command, default);
            Assert.Equal("resp_a", model.Requests.Single().GetProperty("previous_response_id").GetString());
            Assert.Equal("resp_b", Open("work").Load()?.Value);
            Open("work").Reset();
            Assert.Null(Open("work").Load());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Theory]
    [InlineData("../other")]
    [InlineData("C:\\work")]
    [InlineData(" ")]
    public void RejectsSessionPaths(string name) =>
        Assert.Throws<ArgumentException>(() => new ConversationStore(Options.Create(
            new SessionOptions { SessionName = name })));
}
