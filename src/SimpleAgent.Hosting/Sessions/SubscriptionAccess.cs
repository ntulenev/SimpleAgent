namespace SimpleAgent.Hosting;

/// <summary>Connects desktop subscription operations to independent local Codex sessions.</summary>
internal sealed class SubscriptionAccess : ISubscriptionAccess
{
    internal SubscriptionAccess(Func<CodexChat>? create)
    {
        _create = create ?? (() => new CodexChat());
    }

    /// <inheritdoc/>
    public ISubscriptionAccount Open() => _create();

    /// <inheritdoc/>
    public ISubscriptionProvider CreateProvider(string? model = null, string? effort = null) =>
        AgentHost.CreateSubscription(_create, model, effort);

    private readonly Func<CodexChat> _create;
}
