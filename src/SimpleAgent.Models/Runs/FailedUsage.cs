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
    {
        ArgumentNullException.ThrowIfNull(error);
        bool valid = new TokenUsage(input, output, total).CanCharge;
        error.Data[typeof(FailedUsage)] = new FailedUsage(valid && total <= int.MaxValue ? (int?)total : null,
            input is >= 0 ? input : null, output is >= 0 ? output : null);
    }
}
