using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace SimpleAgent.Tests;

internal sealed class ChatTransport(string endpoint, string key) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Assert.Equal(endpoint + "chat/completions", request.RequestUri!.AbsoluteUri);
        Assert.Equal(key, request.Headers.Authorization!.Parameter);
        var body = await request.Content!.ReadAsStringAsync(token);
        var payload = JsonSerializer.Deserialize<JsonElement>(body);
        Requests.Add(payload);
        Assert.Equal("fixture", payload.GetProperty("model").GetString());
        Assert.False(payload.TryGetProperty("previous_response_id", out _));
        Assert.DoesNotContain("must-not-leak", body);
        Assert.DoesNotContain("\"web_search\"", body);
        bool call = Requests.Count == 1;
        var function = new { name = "calculator", arguments = """{"operation":"add","left":2,"right":3}""" };
        var tool = new { id = "sum", type = "function", function };
        object message = call ? new { role = "assistant", tool_calls = new[] { tool } }
            : new { role = "assistant", content = "Five" };
        var choice = new { index = 0, message, finish_reason = call ? "tool_calls" : "stop" };
        var response = new
        {
            id = "repeated",
            @object = "chat.completion",
            created = 1700000000,
            model = "fixture",
            choices = new[] { choice }
        };
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(response), Encoding.UTF8, "application/json")
        };
    }

    public List<JsonElement> Requests { get; } = [];
}
