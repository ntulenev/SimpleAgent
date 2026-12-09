namespace SimpleAgent.Models.Tables;

/// <summary>Identifies the calculation applied to each group of matching rows.</summary>
public enum TableAggregate
{
    /// <summary>Counts matching rows.</summary>
    Count,
    /// <summary>Adds the numeric values.</summary>
    Sum,
    /// <summary>Finds the smallest numeric value.</summary>
    Min,
    /// <summary>Finds the largest numeric value.</summary>
    Max,
    /// <summary>Calculates the arithmetic mean of the numeric values.</summary>
    Average
}
