using Microsoft.Extensions.AI;

namespace SimpleAgent.Hosting;

/// <summary>Creates a disposable planning client over the host-owned provider.</summary>
internal interface IPlanningClientFactory
{
    /// <summary>Starts an independent, stateless planning scope.</summary>
    IChatClient Create();
}
