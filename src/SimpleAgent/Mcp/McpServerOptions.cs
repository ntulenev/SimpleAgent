namespace SimpleAgent.Mcp;

/// <summary>Describes one stdio process or Streamable HTTP endpoint and its permitted tools.</summary>
internal sealed record McpServerOptions
{
    public string? Command { get; init; }
    public string?[]? Args { get; init; }
    public Dictionary<string, string?>? Env { get; init; }
    public Uri? Url { get; init; }
    public Dictionary<string, string?>? Headers { get; init; }
    public string?[]? Tools { get; init; }

    internal bool IsValid => (Tools is null || Tools.All(name => !string.IsNullOrWhiteSpace(name)))
        && (Url is null
            ? !string.IsNullOrWhiteSpace(Command) && Headers is null
                && (Args is null || Args.All(arg => arg is not null))
                && (Env is null || Env.All(entry => !string.IsNullOrWhiteSpace(entry.Key) && entry.Value is not null))
            : Command is null && Args is null && Env is null && IsSupportedEndpoint(Url)
                && (Headers is null || Headers.All(entry => !string.IsNullOrWhiteSpace(entry.Key)
                    && entry.Value is not null && !entry.Value.Any(char.IsControl))));

    private static bool IsSupportedEndpoint(Uri uri) => uri.IsAbsoluteUri && uri.UserInfo.Length == 0
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);
}
