using System.Net;
using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Hosting;
using SimpleAgent.Tools;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class ResilienceTests
{
    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, 2)]
    [InlineData(HttpStatusCode.TooManyRequests, 2)]
    [InlineData(HttpStatusCode.Forbidden, 1)]
    public async Task PublicReadsRetryOnlyTransientStatusesAsync(HttpStatusCode status, int expected)
    {
        var handler = new DocumentHandler(_ => new HttpResponseMessage(status));
        using var client = new HttpClient(ReadResilience.Wrap(handler));
        using var response = await client.GetAsync("https://example.org/");
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(expected, handler.Urls.Count);
    }

    [Fact]
    public async Task ModelOutageOpensACircuitWithoutRepeatingRequestsAsync()
    {
        var handler = new ScriptedHandler("a", "b", "c", "d", "e") { Status = HttpStatusCode.ServiceUnavailable };
        using var services = new ServiceCollection()
            .AddSingleton<IModelConnection>(_ => new ModelConnection(handler))
            .BuildServiceProvider();
        var client = services.GetRequiredService<IModelConnection>().Http;
        client.DefaultRequestHeaders.Authorization = new("Bearer", "fixture");
        const string endpoint = "https://api.openai.com/v1/responses";
        for (int attempt = 0; attempt < 5; attempt++)
        {
            using var body = new StringContent("{}");
            using var response = await client.PostAsync(endpoint, body);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
        using var blocked = new StringContent("{}");
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.PostAsync(endpoint, blocked));
        Assert.Contains("paused", error.Message);
        Assert.Equal(5, handler.Requests.Count);
    }
}
