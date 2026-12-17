using System.Collections.Immutable;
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

/// <summary>Owns MCP connections for a CLI invocation or a desktop session until replaced or disposed.</summary>
public sealed class McpToolSession : IMcpSession
{
    private McpToolSession(HttpMessageHandler handler) => _http = new HttpClient(handler);

    /// <summary>Opens a validated session and disposes partially established connections on failure.</summary>
    /// <param name="options">The configured server endpoints.</param>
    /// <param name="token">Cancels discovery.</param>
    public static Task<IMcpSession> OpenAsync(IOptions<McpOptions> options, CancellationToken token) =>
        OpenAsync(options, static () => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, token);

    internal static async Task<IMcpSession> OpenAsync(IOptions<McpOptions> options, Func<HttpMessageHandler> transport,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(transport);
        if (options.Value is not { IsValid: true, Servers: { } servers })
        {
            throw new ArgumentException("Supply valid MCP server names and endpoints.", nameof(options));
        }
        var session = new McpToolSession(transport());
        try
        {
            var definitions = ImmutableArray.CreateBuilder<ExternalToolDefinition>();
            var names = ImmutableDictionary.CreateBuilder<string, ImmutableArray<string>>(StringComparer.Ordinal);
            foreach (var (name, server) in servers)
            {
                token.ThrowIfCancellationRequested();
                names.Add(name, await session.DiscoverAsync(name, server!, definitions, token));
            }

            token.ThrowIfCancellationRequested();
            session.Definitions = definitions.ToImmutable();
            session.ServerTools = names.ToImmutable();
            return session;
        }
        catch (Exception failure)
        {
            try
            {
                await session.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                failure.Data[CLEANUP_ERROR] = cleanup;
                System.Diagnostics.Trace.TraceWarning("MCP discovery cleanup failed ({0}).", cleanup.GetType().Name);
            }

            throw;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<ExternalToolDefinition> Definitions { get; private set; } =
        ImmutableArray<ExternalToolDefinition>.Empty;

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, ImmutableArray<string>> ServerTools { get; private set; } =
        ImmutableDictionary<string, ImmutableArray<string>>.Empty;

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string[]> ConnectedServers =>
        ServerTools.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal);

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
            using var payload = JsonDocument.Parse(call.Arguments, _strictJson);
            arguments = payload.RootElement.Deserialize<Dictionary<string, JsonElement>>();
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

    private async Task<ImmutableArray<string>> DiscoverAsync(string name, McpServerOptions config,
        ImmutableArray<ExternalToolDefinition>.Builder definitions, CancellationToken token)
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

        if (config.Tools is { } allowed && allowed.Except(tools.Select(tool => tool.Name),
            StringComparer.Ordinal).Any())
        {
            throw new ArgumentException($"MCP server '{name}' does not offer every tool listed in its config.");
        }

        foreach (var tool in tools.OrderBy(tool => tool.Name, StringComparer.Ordinal))
        {
            if (config.Tools is not null && !config.Tools.Contains(tool.Name, StringComparer.Ordinal))
            {
                continue;
            }

            string alias = CreateAlias(name, tool.Name, definitions.Count + 1);
            var hints = tool.ProtocolTool.Annotations;
            bool approve = config.RequireApproval || hints?.ReadOnlyHint != true || hints.DestructiveHint == true;
            definitions.Add(new ExternalToolDefinition(alias, tool.Description ?? $"Run {tool.Name} on {name}.",
                tool.ProtocolTool.InputSchema.GetRawText())
            {
                RequiresApproval = approve,
                Origin = $"{name}/{tool.Name}",
                Destructive = hints?.DestructiveHint == true || _destructive.IsMatch(tool.Name)
            });
            _tools.Add(alias, new ConnectedTool(client, tool.Name));
        }

        return [.. _tools.Values.Where(tool => ReferenceEquals(tool.Client, client)).Select(tool => tool.Name)];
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

    private static readonly JsonDocumentOptions _strictJson = new() { AllowDuplicateProperties = false };
    private const string CLEANUP_ERROR = "McpToolSession.CleanupError";
    private const string TEXT_BLOCK_SEPARATOR = "\n";
    private const int MAX_FUNCTION_NAME_LENGTH = 64;
    private const int OPERATION_TIMEOUT_SECONDS = 30;
    private static readonly TimeSpan _operationTimeout = TimeSpan.FromSeconds(OPERATION_TIMEOUT_SECONDS);
    private static readonly Regex _destructive = new("delete|erase|purge|destroy|remove|truncate|drop|wipe",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex _invalidFunctionName = new("[^A-Za-z0-9_-]",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private readonly List<McpClient> _clients = [];
    private readonly Dictionary<string, ConnectedTool> _tools = new(StringComparer.Ordinal);
    private readonly HttpClient _http;
}
