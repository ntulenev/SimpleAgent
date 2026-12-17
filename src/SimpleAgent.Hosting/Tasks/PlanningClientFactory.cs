using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using SimpleAgent.OpenAI;

namespace SimpleAgent.Hosting;

/// <summary>Scopes planning timeouts to one operation without disposing the shared transport.</summary>
internal sealed class PlanningClientFactory : IPlanningClientFactory
{
    /// <summary>Captures the shared provider and validated settings.</summary>
    /// <param name="provider">Shared research transport.</param>
    /// <param name="options">Provider timeout and history settings.</param>
    public PlanningClientFactory(IChatClient provider, IOptions<OpenAiOptions> options)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(options);
        _provider = provider;
        _options = options;
    }

    /// <inheritdoc/>
    public IChatClient Create() => new PlanningChatClient(_provider, _options);

    private readonly IChatClient _provider;
    private readonly IOptions<OpenAiOptions> _options;
}
