namespace SimpleAgent.Hosting;

/// <summary>A decision for exactly one live framework call, never transferable to another run.</summary>
/// <param name="Id">Random single-use identifier.</param>
/// <param name="Tool">Server and tool name.</param>
/// <param name="Arguments">Exact JSON arguments.</param>
/// <param name="Granted">Null until the user decides.</param>
public sealed record WorkApproval(Guid Id, string Tool, string Arguments, bool? Granted = null)
{
    [System.Text.Json.Serialization.JsonInclude]
    internal Guid Attempt { get; init; }
}
