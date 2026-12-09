namespace SimpleAgent.Logic;

/// <summary>Limits the number of model requests in one run.</summary>
public sealed class RunOptions
{
    /// <summary>Gets the maximum number of model turns.</summary>
    public int MaxTurns { get; init; } = DEFAULT_TURNS;

    /// <summary>Gets whether the configured budget is within the supported range.</summary>
    public bool IsValid => MaxTurns is >= 1 and <= MAX_TURNS;

    /// <summary>The largest supported turn budget.</summary>
    public const int MAX_TURNS = 20;
    private const int DEFAULT_TURNS = 6;
}
