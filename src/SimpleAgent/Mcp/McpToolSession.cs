using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Mcp;

/// <summary>Discovers and calls MCP tools over connections that live for one agent run.</summary>
internal sealed class McpToolSession : IExternalTools, IAsyncDisposable
{
    private McpToolSession() { }

    internal static async Task<McpToolSession> OpenAsync(IOptions<McpOptions> options, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(options);
        var servers = options.Value.Servers!;
        var session = new McpToolSession();
        try
        {
            foreach (var (name, server) in servers)
            {
                await session.DiscoverAsync(name, server!, token);
            }

            return session;
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<ExternalToolDefinition> Definitions => _definitions;

    internal IReadOnlyDictionary<string, string[]> ConnectedServers => _servers;

    /// <inheritdoc />
    public async Task<ToolExecution> ExecuteAsync(FunctionCall call, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(call);
        token.ThrowIfCancellationRequested();
        if (!_tools.TryGetValue(call.Name, out var tool))
        {
            return ToolExecution.Failed(call, "This MCP tool is unavailable.");
        }

        Dictionary<string, JsonElement>? arguments;
        try
        {
            arguments = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(call.Arguments);
        }
        catch (JsonException)
        {
            return ToolExecution.Failed(call, "MCP arguments must be a JSON object.");
        }

        if (arguments is null)
        {
            return ToolExecution.Failed(call, "MCP arguments must be a JSON object.");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(_operationTimeout);
        try
        {
            var result = await tool.Client.CallToolAsync(new CallToolRequestParams
            {
                Name = tool.Name,
                Arguments = arguments
            }, deadline.Token);
            if (result.IsError == true)
            {
                return ToolExecution.Failed(call, "The MCP tool reported an error.");
            }

            string? output = result.StructuredContent?.GetRawText();
            if (output is null)
            {
                var text = result.Content.OfType<TextContentBlock>().Select(block => block.Text).ToArray();
                if (text.Length == 0 && result.Content.Count != 0)
                {
                    return ToolExecution.Failed(call, "The MCP result contains no text or structured data.");
                }

                output = string.Join(TEXT_BLOCK_SEPARATOR, text);
            }

            return ToolExecution.FromExternalTool(call, output);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return ToolExecution.Failed(call, "The MCP tool timed out.");
        }
        catch (Exception ex) when (IsTransportError(ex))
        {
            token.ThrowIfCancellationRequested();
            return ToolExecution.Failed(call, "The MCP tool call failed.");
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            await Task.WhenAll(_clients.Select(async client => await client.DisposeAsync()));
        }
        catch (Exception ex) when (IsTransportError(ex))
        {
            throw new InvalidOperationException("Could not close the MCP connections.");
        }
        finally
        {
            _http.Dispose();
        }
    }

    private async Task DiscoverAsync(string name, McpServerOptions config, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(_operationTimeout);
        IList<McpClientTool> tools;
        McpClient client;
        try
        {
            client = await McpClient.CreateAsync(CreateTransport(name, config), cancellationToken: deadline.Token);
            _clients.Add(client);
            tools = client.ServerCapabilities?.Tools is null ? [] : await client.ListToolsAsync(
                cancellationToken: deadline.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException($"MCP server '{name}' took too long to connect or list tools.");
        }
        catch (Exception ex) when (IsTransportError(ex))
        {
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException($"Could not connect to MCP server '{name}' or list its tools.");
        }

        if (config.Tools is { } allowed && allowed.Except(tools.Select(tool => tool.Name), StringComparer.Ordinal).Any())
        {
            throw new ArgumentException($"MCP server '{name}' does not offer every tool listed in its config.");
        }

        foreach (var tool in tools.OrderBy(tool => tool.Name, StringComparer.Ordinal))
        {
            if (config.Tools is not null && !config.Tools.Contains(tool.Name, StringComparer.Ordinal))
            {
                continue;
            }

            string alias = CreateAlias(name, tool.Name, _definitions.Count + 1);
            _definitions.Add(new ExternalToolDefinition(alias, tool.Description ?? $"Run {tool.Name} on {name}.",
                tool.ProtocolTool.InputSchema.GetRawText()));
            _tools.Add(alias, new ConnectedTool(client, tool.Name));
        }

        _servers.Add(name, _tools.Values.Where(tool => ReferenceEquals(tool.Client, client))
            .Select(tool => tool.Name).ToArray());
    }

    private IClientTransport CreateTransport(string name, McpServerOptions config)
    {
        if (config.Url is { } url)
        {
            return new HttpClientTransport(new HttpClientTransportOptions
            {
                Name = name,
                Endpoint = url,
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = config.Headers?.ToDictionary(entry => entry.Key, entry => entry.Value!)
            }, _http);
        }

        var environment = StdioClientTransportOptions.GetDefaultEnvironmentVariables();
        if (config.Env is { } overrides)
        {
            foreach (var (key, value) in overrides)
            {
                environment[key] = value;
            }
        }

        return new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = name,
            Command = config.Command!,
            Arguments = config.Args?.Select(arg => arg!).ToArray(),
            InheritEnvironmentVariables = false,
            EnvironmentVariables = environment
        });
    }

    private static string CreateAlias(string server, string tool, int sequence)
    {
        string number = sequence.ToString(CultureInfo.InvariantCulture);
        string alias = $"mcp_{number}_" + _invalidFunctionName.Replace($"{server}_{tool}", "_");
        return alias[..Math.Min(alias.Length, MAX_FUNCTION_NAME_LENGTH)];
    }

    private static bool IsTransportError(Exception ex) => ex is McpException or HttpRequestException or
        Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException or
        ArgumentException or JsonException or FormatException or NotSupportedException;

    /// <summary>Routes a model-facing function name to the original MCP client and tool.</summary>
    /// <param name="Client">The connection that discovered the tool.</param>
    /// <param name="Name">The exact name expected by the server.</param>
    private sealed record ConnectedTool(McpClient Client, string Name);

    private const string TEXT_BLOCK_SEPARATOR = "\n";
    private const int MAX_FUNCTION_NAME_LENGTH = 64;
    private const int OPERATION_TIMEOUT_SECONDS = 30;
    private static readonly TimeSpan _operationTimeout = TimeSpan.FromSeconds(OPERATION_TIMEOUT_SECONDS);
    private static readonly Regex _invalidFunctionName = new("[^A-Za-z0-9_-]",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private readonly List<McpClient> _clients = [];
    private readonly Dictionary<string, string[]> _servers = [];
    private readonly List<ExternalToolDefinition> _definitions = [];
    private readonly Dictionary<string, ConnectedTool> _tools = new(StringComparer.Ordinal);
    private readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
}
