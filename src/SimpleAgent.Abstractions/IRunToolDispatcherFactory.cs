using SimpleAgent.Abstractions;

namespace SimpleAgent.Logic;

/// <summary>Creates the tool dispatcher for one research run.</summary>
public interface IRunToolDispatcherFactory
{
    /// <summary>Combines the local adapter with the current run's connected tools and approval channel.</summary>
    /// <param name="local">The host's local tools.</param>
    /// <param name="external">The connected external tools for this run.</param>
    /// <param name="clarification">Optional user interaction for this run.</param>
    IRunToolDispatcher Create(ILocalTools local, IExternalTools? external, IUserClarification? clarification);
}
