using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.OpenAI;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "OpenAI")]
public sealed class ResearchProviderTests : IChatClient
{
    [Fact]
    public async Task MiddlewareCanRemoveAProviderCallBeforeItReachesTheHarnessAsync()
    {
        var handler = new ScriptedHandler(ResponseFrames.Complete("a",
            ResponseFrames.Call("original", "calculator", """{"operation":"add","left":2,"right":3}""")));
        using var http = new HttpClient(handler);
        var settings = Options.Create(new OpenAiOptions { ApiKey = "fixture" });
        var trace = new DiagnosticEvents();
        using var provider = ResponsesClient.CreateProvider(http, settings, trace).AsBuilder()
            .Use(async (messages, options, next, token) =>
            {
                var response = await next.GetResponseAsync(messages, options, token);
                var call = Assert.Single(response.Messages.Single().Contents.OfType<FunctionCallContent>());
                Assert.Equal("original", call.CallId);
                response.Messages = [new ChatMessage(ChatRole.Assistant, "Blocked")];
                return response;
            }, null).Build();
        var client = new ResponsesClient(provider, settings, trace, TimeProvider.System);
        var turn = await client.SendAsync(new AgentTask("Add", false, null), null, default);
        Assert.Empty(turn.Calls);
        Assert.Equal("Blocked", turn.Answer);
    }

    [Fact]
    public async Task HostAcceptsStandardChatClientWithNoOpenAiSdkServiceAsync()
    {
        var command = Command.Parse(["ask", "--plain", "--no-web", "Add two and three"]);
        using var host = Composition.Build(command, new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?> { ["OPENAI_API_KEY"] = "unused" }
        }, services => services.AddSingleton<IChatClient>(this));
        await host.StartAsync();
        try
        {
            var result = await host.Services.GetRequiredService<ITaskSession>().RunAsync(command, default);
            Assert.Equal("Five", result.Answer);
            Assert.Equal(5m, Assert.Single(result.Executions).Calculation!.Value);
            Assert.Equal(2, _requests);
            Assert.Equal(10, result.Tokens);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        _requests++;
        Assert.NotNull(options);
        Assert.False(string.IsNullOrWhiteSpace(options.Instructions));
        var input = Assert.Single(messages);
        ChatMessage reply;
        if (_requests == 1)
        {
            Assert.Null(options.ConversationId);
            Assert.Equal("Add two and three", input.Text);
            var tool = Assert.Single(options.Tools!, tool => tool.Name == ToolNames.CALCULATOR);
            Assert.IsAssignableFrom<AIFunctionDeclaration>(tool);
            Assert.IsNotAssignableFrom<AIFunction>(tool);
            var call = new FunctionCallContent("sum", tool.Name, new Dictionary<string, object?>
            {
                ["operation"] = "add",
                ["left"] = 2,
                ["right"] = 3
            });
            reply = new ChatMessage(ChatRole.Assistant, [call]);
        }
        else
        {
            Assert.Equal("conversation", options.ConversationId);
            var output = Assert.IsType<FunctionResultContent>(Assert.Single(input.Contents));
            Assert.Equal("sum", output.CallId);
            Assert.Contains("5", output.Result!.ToString());
            reply = new ChatMessage(ChatRole.Assistant, "Five");
        }
        return Task.FromResult(new ChatResponse(reply)
        {
            ConversationId = "conversation",
            ResponseId = $"message-{_requests}",
            Usage = new UsageDetails { TotalTokenCount = 5 }
        });
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }

    private int _requests;
}
