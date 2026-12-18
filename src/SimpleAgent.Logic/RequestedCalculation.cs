using System.Globalization;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Logic;

/// <summary>Checks an explicit calculator request against the numeric answer and cited operands.</summary>
internal static class RequestedCalculation
{
    internal static bool Supported(string question, RunResult draft, IReadOnlyList<string> records)
    {
        if (CalculationRequest.RequiredValue(question, draft.Answer) is not { } expected)
        {
            return true;
        }
        var attempts = draft.Executions.Where(e => e.Error is null && e.Call.Name == ToolNames.CALCULATOR)
            .Select(e => e.Calculation).OfType<Calculation>();
        if (records is not [var first, var second] || !Amount(first, out decimal a) || !Amount(second, out decimal b))
        {
            return attempts.Any(calculation => calculation.Value == expected);
        }

        if (RecordSelection.Dividend(question) is { } operation)
        {
            return RecordSelection.VerifiedDivision(question, operation, attempts, a, b, expected);
        }

        // Retain which cited inputs can reach each observed value, in execution order.
        var inputs = new Dictionary<decimal, int> { [a] = FIRST };
        inputs[b] = inputs.GetValueOrDefault(b) | SECOND;
        foreach (var calculation in attempts)
        {
            if (!inputs.TryGetValue(calculation.Left, out int left)
                || !inputs.TryGetValue(calculation.Right, out int right))
            {
                continue;
            }
            int used = left | right;
            if (used == BOTH && calculation.Value == expected)
            {
                return true;
            }
            inputs[calculation.Value] = inputs.GetValueOrDefault(calculation.Value) | used;
        }
        return false;
    }

    private static bool Amount(string row, out decimal amount)
    {
        int position = row.LastIndexOfAny([PIPE, TAB]);
        amount = default;
        return position >= 0 && TryNumber(row[(position + 1)..].Trim(), out amount);
    }

    private static bool TryNumber(string text, out decimal number) =>
        decimal.TryParse(text.Replace(COMMA, DOT).Replace(MINUS, DASH), NUMBER_STYLE,
            CultureInfo.InvariantCulture, out number);

    private const int FIRST = 1;
    private const int SECOND = 2;
    private const int BOTH = FIRST | SECOND;
    private const char PIPE = '|';
    private const char TAB = '\t';
    private const char MINUS = '−';
    private const char DASH = '-';
    private const char COMMA = ',';
    private const char DOT = '.';
    private const NumberStyles NUMBER_STYLE = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
}
