using SimpleAgent.Abstractions;

namespace SimpleAgent.Logic;

/// <summary>Creates a fresh dispatcher for each invocation, isolating its user decisions.</summary>
public sealed class RunToolDispatcherFactory : IRunToolDispatcherFactory
{
    /// <inheritdoc/>
    public IRunToolDispatcher Create(ILocalTools local, IExternalTools? external, IUserClarification? clarification)
    {
        ArgumentNullException.ThrowIfNull(local);
        return new RunToolDispatcher(local, external, clarification);
    }

    /// <summary>Gets the default factory for standalone runners.</summary>
    public static IRunToolDispatcherFactory Default { get; } = new RunToolDispatcherFactory();
}
