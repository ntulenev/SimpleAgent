using Microsoft.Extensions.AI;
using SimpleAgent.Models.Turns;
using SimpleAgent.OpenAI;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "OpenAI")]
public sealed class LocalChatHistoryTests
{
    [Fact]
    public void BranchesAndProvidersCannotMutateRetainedContent()
    {
        var history = new LocalChatHistory();
        var input = new ChatMessage(ChatRole.User, "original");
        var arguments = new Dictionary<string, object?> { ["path"] = "original.txt" };
        var call = new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("id", "read", arguments)]);
        var tool = new ChatMessage(ChatRole.Tool, [new FunctionResultContent("id", "output")]);
        var image = new ChatMessage(ChatRole.User, [new DataContent(new byte[] { 1, 2 }, "image/jpeg")]);
        var reply = new ChatResponse(new ChatMessage(ChatRole.Assistant, "answer"));
        var turn = history.Complete([input, call, tool, image], reply, false, null);
        input.Contents.Clear();
        arguments.Clear();
        reply.Messages[0].Contents.Clear();
        var left = history.Prepare(turn.Id, []);
        Assert.Equal("original", left[0].Text);
        left[0].Contents[0] = new TextContent("different");
        Assert.IsType<FunctionCallContent>(left[1].Contents[0]).Arguments!.Clear();
        left[2].Contents.Clear();
        left[3].Contents.Clear();
        var right = history.Prepare(turn.Id, []);
        Assert.Equal("original", right[0].Text);
        Assert.Equal("original.txt", Assert.IsType<FunctionCallContent>(right[1].Contents[0])
            .Arguments!["path"]!.ToString());
        Assert.Equal("output", Assert.IsType<FunctionResultContent>(right[2].Contents[0]).Result);
        Assert.Equal(new byte[] { 1, 2 }, Assert.IsType<DataContent>(right[3].Contents[0]).Data.ToArray());
        Assert.Equal("answer", right[4].Text);
        Assert.Throws<InvalidOperationException>(() => history.Prepare(new ResponseId(turn.Id.Value), []));
    }
}
