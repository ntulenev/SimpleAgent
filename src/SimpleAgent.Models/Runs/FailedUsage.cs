namespace SimpleAgent.Models.Runs;

/// <summary>Token counts reported on a terminal provider response that could not become a model turn.</summary>
/// <param name="Total">Provider total, or null when absent or invalid.</param>
/// <param name="Input">Reported input token count.</param>
/// <param name="Output">Reported output token count.</param>
public sealed record FailedUsage(int? Total, long? Input, long? Output)
{
    /// <summary>Preserves the original failure while attaching only valid counters from this reply.</summary>
    /// <param name="error">Original response failure.</param>
    /// <param name="total">Provider total, if available.</param>
    /// <param name="input">Provider input count, if available.</param>
    /// <param name="output">Provider output count, if available.</param>
    public static void Attach(Exception error, long? total, long? input, long? output)
        => Attach(error, total, input, output, 0, 0);

    /// <summary>Attaches the terminal usage and hosted searches observed before a response failed.</summary>
    /// <param name="error">Original response failure.</param>
    /// <param name="total">Reported total tokens.</param>
    /// <param name="input">Reported input tokens.</param>
    /// <param name="output">Reported output tokens.</param>
    /// <param name="searches">Hosted search attempts in this turn.</param>
    /// <param name="searchErrors">Failed or incomplete attempts among those searches.</param>
    public static void Attach(Exception error, long? total, long? input, long? output, int searches, int searchErrors)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentOutOfRangeException.ThrowIfNegative(searches);
        ArgumentOutOfRangeException.ThrowIfNegative(searchErrors);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(searchErrors, searches);
        bool valid = new TokenUsage(input, output, total).CanCharge;
        error.Data[typeof(FailedUsage)] = new FailedUsage(valid && total <= int.MaxValue ? (int?)total : null,
            input is >= 0 ? input : null, output is >= 0 ? output : null)
        {
            Searches = searches,
            SearchErrors = searchErrors
        };
    }

    /// <summary>Gets the hosted search attempts charged for this response.</summary>
    public int Searches { get; private init; }

    /// <summary>Gets the failed or incomplete hosted search attempts.</summary>
    public int SearchErrors { get; private init; }
}
