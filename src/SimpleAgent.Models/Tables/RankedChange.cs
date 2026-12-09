namespace SimpleAgent.Models.Tables;

/// <summary>A ranked change and the two physical cells from which it was calculated.</summary>
/// <param name="Key">The matching row identifier.</param>
/// <param name="Before">The baseline value.</param>
/// <param name="After">The comparison value.</param>
/// <param name="Change">The signed difference or percentage change.</param>
/// <param name="LeftCell">The baseline value's A1 address.</param>
/// <param name="RightCell">The comparison value's A1 address.</param>
public sealed record RankedChange(string Key, decimal Before, decimal After, decimal Change, string LeftCell,
    string RightCell);
