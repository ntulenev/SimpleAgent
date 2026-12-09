namespace SimpleAgent.Models.Turns;

/// <summary>A pending function call whose argument payload is interpreted by the tool adapter.</summary>
public sealed record FunctionCall
{
    /// <summary>Associates one operation with the ID required for its result.</summary>
    /// <param name="id">The tool call identifier.</param>
    /// <param name="name">The requested function name.</param>
    /// <param name="arguments">The original arguments, including malformed payloads the tool can reject.</param>
    public FunctionCall(ToolCallId id, string name, string arguments)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(arguments);
        Id = id;
        Name = name;
        Arguments = arguments;
    }

    /// <summary>Gets the result correlation ID.</summary>
    public ToolCallId Id { get; }
    /// <summary>Gets the requested function.</summary>
    public string Name { get; }
    /// <summary>Gets the original tool arguments.</summary>
    public string Arguments { get; }
}
