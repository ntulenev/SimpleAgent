using System.Globalization;
using System.Text.Json;

namespace SimpleAgent.Hosting;

/// <summary>Validates clarification requests and strips control characters from visible events.</summary>
public static class InteractionText
{
    /// <summary>Removes control characters other than line breaks.</summary>
    /// <param name="value">The event text.</param>
    public static string Clean(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return string.Concat(value.Where(c => c == LINE_FEED || (!char.IsControl(c)
            && char.GetUnicodeCategory(c) != UnicodeCategory.Format)));
    }

    /// <summary>Returns the single question when the supplied payload is valid.</summary>
    /// <param name="arguments">The clarification arguments.</param>
    public static string? ReadQuestion(string arguments)
    {
        try
        {
            using var json = JsonDocument.Parse(arguments);
            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty(QUESTION_PROPERTY, out var value)
                || value.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            string question = Clean(value.GetString()!).Trim();
            return question.Length is > 0 and <= MAX_QUESTION_LENGTH && !question.Any(char.IsControl)
                ? question
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private const string QUESTION_PROPERTY = "question";
    /// <summary>Maximum number of characters in one clarification question.</summary>
    public const int MAX_QUESTION_LENGTH = 280;
    private const char LINE_FEED = '\n';
}
