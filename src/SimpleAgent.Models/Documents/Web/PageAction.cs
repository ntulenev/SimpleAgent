namespace SimpleAgent.Models.Documents;

/// <summary>A bounded request to operate a visible button, tab or select control by its label.</summary>
public sealed class PageAction
{
    /// <summary>Validates an interaction before counting or dispatching it.</summary>
    /// <param name="kind">Either click or select.</param>
    /// <param name="label">The accessible name shown by the page reader.</param>
    /// <param name="value">The visible option for a select, or an empty string for a click.</param>
    public PageAction(string kind, string label, string value)
    {
        if (kind is not (CLICK or SELECT) || string.IsNullOrWhiteSpace(label) || label.Length > MAX_LABEL
            || value is null || value.Length > MAX_LABEL
                || (kind == CLICK ? value.Length != 0 : string.IsNullOrWhiteSpace(value)))
        {
            throw new FormatException("Choose click with an empty value, or select with a visible option and label.");
        }

        Kind = kind;
        Label = label;
        Value = value;
    }

    /// <summary>Rejects oversized requests before parsing or dispatching individual actions.</summary>
    /// <param name="count">Number of actions in the requested batch.</param>
    public static void ValidateBatchSize(int count)
    {
        if (count < 0 || count > LIMIT)
        {
            throw new FormatException($"Choose at most {LIMIT} actions on a page.");
        }
    }

    /// <summary>Gets the interaction kind.</summary>
    public string Kind { get; }
    /// <summary>Gets the control name.</summary>
    public string Label { get; }
    /// <summary>Gets the selected option, when applicable.</summary>
    public string Value { get; }
    /// <summary>Activates a button or tab.</summary>
    public const string CLICK = "click";
    /// <summary>Selects an option by its displayed label.</summary>
    public const string SELECT = "select";
    /// <summary>Maximum attempted interactions on one page across a task.</summary>
    public const int LIMIT = 3;
    private const int MAX_LABEL = 120;
}
