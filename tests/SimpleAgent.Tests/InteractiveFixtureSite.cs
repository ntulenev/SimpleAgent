using System.Net;
using System.Net.Http.Headers;

namespace SimpleAgent.Tests;

internal sealed class InteractiveFixtureSite(string root) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var url = request.RequestUri!;
        Visits.Add(url.AbsolutePath);
        string name = url.AbsolutePath.TrimStart('/');
        if (url.GetLeftPart(UriPartial.Authority) != "https://north-quay.example.org" ||
            !Files.TryGetValue(name, out string? type))
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        var content = new ByteArrayContent(File.ReadAllBytes(Path.Combine(root, name)));
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }

    internal System.Collections.Concurrent.ConcurrentBag<string> Visits { get; } = [];
    private static readonly Dictionary<string, string> Files = new()
    {
        ["departures.html"] = "text/html", ["reports.html"] = "text/html",
        ["departures.js"] = "text/javascript", ["reports.js"] = "text/javascript",
        ["catalog.json"] = "application/json", ["services.json"] = "application/json",
        ["annual-r7.xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
    };
}
