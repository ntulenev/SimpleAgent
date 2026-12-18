using SimpleAgent.Models.Runs;

namespace SealBot;

/// <summary>Formats the latest visible request estimate without inferring hidden provider state.</summary>
/// <param name="Budget">The last attempted research request, if any.</param>
internal sealed record ContextMeter(ContextBudget? Budget)
{
    public bool Visible => Budget.HasValue;
    public bool HasWindow => Budget?.Fraction is not null;
    public double Fill => Math.Min(1, Budget?.Fraction ?? 0);

    public string Label => Budget is { } value
        ? $"Context ≈ {value.Required:N0}" + (value.Fraction is { } fraction
            ? $" / {value.Window:N0} · {fraction:P0}" : " tokens") + (value.RemoteHistory ? " · visible only" : "")
        : string.Empty;

    public string Detail => Budget is { } value
        ? $"Last request estimate · {value.Input:N0} input + {value.Reserve:N0} reserved output tokens. " +
            $"{value.Removed} messages removed. " +
            (value.Window is null ? "Window unknown. " : "") +
            (value.RemoteHistory ? "Provider history is excluded. " : "") +
            "See Trace for reported usage."
        : string.Empty;
}
