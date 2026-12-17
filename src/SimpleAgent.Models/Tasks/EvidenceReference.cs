using System.Globalization;

namespace SimpleAgent.Models.Tasks;

/// <summary>Validates the one-based step and ordinal in a saved evidence reference.</summary>
internal static class EvidenceReference
{
    internal static bool Valid(string? value, char kind)
    {
        if (string.IsNullOrEmpty(value) || value[0] != kind)
        {
            return false;
        }
        int separator = value.IndexOf(SEPARATOR);
        return separator > 1 && Positive(value.AsSpan(1, separator - 1)) && Positive(value.AsSpan(separator + 1));
    }

    private static bool Positive(ReadOnlySpan<char> digits) =>
        !digits.IsEmpty && digits[0] != ZERO
        && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 0
        && !digits.ContainsAnyExceptInRange(ZERO, NINE);

    private const char ZERO = '0';
    private const char NINE = '9';
    private const char SEPARATOR = '.';
}
