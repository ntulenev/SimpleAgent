using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;

namespace SimpleAgent.Tests;

internal sealed class InteractiveFixtureSite : HttpMessageHandler
{
    internal InteractiveFixtureSite(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = root;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var url = request.RequestUri!;
        Visits.Add(url.AbsolutePath);
        string name = url.AbsolutePath.TrimStart('/');
        if (url.GetLeftPart(UriPartial.Authority) != "https://north-quay.example.org" ||
            !_files.TryGetValue(name, out string? type))
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        var content = new ByteArrayContent(File.ReadAllBytes(Path.Combine(_root, name)));
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }

    internal ConcurrentBag<string> Visits { get; } = [];
    private readonly string _root;
    private static readonly Dictionary<string, string> _files = new()
    {
        ["departures.html"] = "text/html",
        ["reports.html"] = "text/html",
        ["departures.js"] = "text/javascript",
        ["reports.js"] = "text/javascript",
        ["catalog.json"] = "application/json",
        ["services.json"] = "application/json",
        ["annual-r7.xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
    };
}
