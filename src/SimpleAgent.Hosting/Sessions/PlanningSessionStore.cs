using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using SimpleAgent.Logic;
using SimpleAgent.OpenAI;

namespace SimpleAgent.Hosting;

/// <summary>Stores local planner history independently of the server-backed research pointer.</summary>
internal sealed class PlanningSessionStore : IAgentSessionStore
{
    /// <summary>Uses the active provider to scope named planning history.</summary>
    /// <param name="options">The validated profile and conversation name.</param>
    /// <param name="client">The same chat client that will send the plan.</param>
    /// <param name="model">Configured API provider and model.</param>
    public PlanningSessionStore(IOptions<SessionOptions> options, IChatClient client, IOptions<OpenAiOptions> model)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(model);
        _settings = options.Value;
        if (!_settings.IsValid || !Path.IsPathFullyQualified(_settings.DirectoryPath))
        {
            throw new ArgumentException("Invalid planner storage settings.", nameof(options));
        }
        _identitySource = client.GetService<IProviderIdentitySource>();
        _identity = _identitySource?.Identity ?? ProviderIdentity.Api(model.Value);
    }

    /// <inheritdoc/>
    public async ValueTask<AgentSession> OpenAsync(AIAgent agent, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(agent);
        if (_settings.SessionName is not { } name)
        {
            return await agent.CreateSessionAsync(token);
        }

        var identity = _identitySource is null ? _identity : await _identitySource.ResolveIdentityAsync(token);
        string directory = identity.PlanningDirectory(_settings.DirectoryPath);
        _path = Path.Combine(directory, $"plan-v1-{name}.json");
        try
        {
            await using var file = File.OpenRead(_path);
            if (file.Length > MAX_BYTES)
            {
                throw new InvalidDataException("The saved planning session exceeds the size limit.");
            }
            using var document = await JsonDocument.ParseAsync(file, cancellationToken: token);
            return await agent.DeserializeSessionAsync(document.RootElement.Clone(), cancellationToken: token);
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return await agent.CreateSessionAsync(token);
        }
    }

    /// <inheritdoc/>
    public async ValueTask SaveAsync(AIAgent agent, AgentSession session, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentNullException.ThrowIfNull(session);
        if (_path is null)
        {
            return;
        }

        var state = await agent.SerializeSessionAsync(session, cancellationToken: token);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string temporary = _path + "." + Path.GetRandomFileName();
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }
            await using (var file = new FileStream(temporary, options))
            {
                await JsonSerializer.SerializeAsync(file, state, cancellationToken: token);
                if (file.Length > MAX_BYTES)
                {
                    throw new InvalidDataException("The planning session exceeds the size limit.");
                }
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private const int MAX_BYTES = 8 * 1024 * 1024;
    private readonly SessionOptions _settings;
    private readonly IProviderIdentitySource? _identitySource;
    private readonly ProviderIdentity _identity;
    private string? _path;
}
