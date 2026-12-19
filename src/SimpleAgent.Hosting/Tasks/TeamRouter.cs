using System.Collections.Immutable;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using SimpleAgent.Models.Teams;
using SimpleAgent.OpenAI;

namespace SimpleAgent.Hosting;

/// <summary>Shares the host transport while isolating specialist endpoints and their credentials.</summary>
internal sealed class TeamRouter : ITeamRouter, IDisposable
{
    internal TeamRouter(IOptions<TeamRoutingOptions> routing, IOptions<OpenAiOptions> settings, IChatClient primary,
        Func<IOptions<OpenAiOptions>, IChatClient> create)
    {
        ArgumentNullException.ThrowIfNull(routing);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(primary);
        ArgumentNullException.ThrowIfNull(create);
        _primary = (primary, settings);
        var routes = ImmutableArray.CreateBuilder<AgentRoute>();
        foreach (var (key, endpoint) in routing.Value.Routes)
        {
            var role = Enum.Parse<AgentRole>(key, true);
            var options = Options.Create(endpoint.Apply(settings.Value));
            var identity = ProviderIdentity.Api(options.Value);
            routes.Add(new AgentRoute(role, identity.Provider, identity.Model));
            _clients.Add(role, (new Lazy<IChatClient>(() => create(options)), options));
        }
        Routes = [.. routes.OrderBy(route => route.Role)];
    }

    /// <inheritdoc/>
    public ImmutableArray<AgentRoute> Routes { get; }

    /// <inheritdoc/>
    public (IChatClient Client, IOptions<OpenAiOptions> Settings) Resolve(AgentRole? role) =>
        role is { } key && _clients.TryGetValue(key, out var route) ? (route.Client.Value, route.Settings) : _primary;

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var route in _clients.Values.Where(route => route.Client.IsValueCreated))
        {
            route.Client.Value.Dispose();
        }
    }

    private readonly (IChatClient Client, IOptions<OpenAiOptions> Settings) _primary;
    private readonly Dictionary<AgentRole, (Lazy<IChatClient> Client, IOptions<OpenAiOptions> Settings)> _clients = [];
}
