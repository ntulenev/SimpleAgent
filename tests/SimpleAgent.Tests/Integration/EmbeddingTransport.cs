using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace SimpleAgent.Tests;

internal sealed class EmbeddingTransport : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Assert.Equal("http://localhost:11434/v1/embeddings", request.RequestUri!.AbsoluteUri);
        Assert.Equal("local", request.Headers.Authorization!.Parameter);
        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        var inputs = body.RootElement.GetProperty("input").EnumerateArray().Select(x => x.GetString()!).ToArray();
        Requests.Add(inputs);
        if (Offline)
        {
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
        var result = new
        {
            @object = "list",
            model = "fixture",
            data = inputs.Select((text, index) => new
            {
                index,
                @object = "embedding",
                embedding = Vector(text is "railway" or "Take the train")
            }),
            usage = new { prompt_tokens = 1, total_tokens = 1 }
        };
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(result), Encoding.UTF8, "application/json")
        };
    }

    private static string Vector(bool rail)
    {
        float[] vector = rail ? [1, 0] : [0, 1];
        return Convert.ToBase64String(System.Runtime.InteropServices.MemoryMarshal.AsBytes(vector.AsSpan()));
    }

    internal List<string[]> Requests { get; } = [];
    internal bool Offline { get; set; }
}
