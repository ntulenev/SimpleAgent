using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using SimpleAgent.Logic;
using SimpleAgent.Models.Runs;

namespace SimpleAgent.Hosting;

/// <summary>Validates strict JSON and checks literal evidence before publishing a replacement answer.</summary>
/// <param name="validateWidgets">Optional validation of desktop widget blocks against the rendering contracts.</param>
internal sealed class ReviewFormat(Func<string, string, bool>? validateWidgets = null) : IReviewFormat
{
    /// <inheritdoc/>
    public ChatResponseFormat Format => _format;

    /// <inheritdoc/>
    public ReviewDecision Read(string text, IReadOnlyDictionary<int, string> visible, AgentTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(visible);
        ArgumentNullException.ThrowIfNull(text);
        ReviewPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<ReviewPayload>(text, _json);
        }
        catch (JsonException)
        {
            return Invalid(ReviewRejection.MalformedPayload, "Malformed decision.");
        }
        if (payload is null || string.IsNullOrWhiteSpace(payload.Reason)
            || payload.Evidence is null || payload.Evidence.Length > MAX_QUOTES)
        {
            return Invalid(ReviewRejection.InvalidPayload, "Missing reason or invalid evidence list.");
        }
        foreach (var reference in payload.Evidence)
        {
            if (reference is null || string.IsNullOrWhiteSpace(reference.Quote))
            {
                return Invalid(ReviewRejection.EmptyQuote, "Missing quoted passage.");
            }
            if (!visible.TryGetValue(reference.Id, out string? output))
            {
                return Invalid(ReviewRejection.UnknownEvidence, "Unknown evidence reference.");
            }
            if (!output.Contains(reference.Quote, StringComparison.Ordinal))
            {
                return Invalid(ReviewRejection.QuoteMismatch, "Passage not found in referenced evidence.");
            }
        }
        string? correction = payload.Correction?.Trim();
        var verdict = payload.Verdict switch
        {
            APPROVE when correction is null => ReviewVerdict.Approve,
            UNCERTAIN when correction is null => ReviewVerdict.Uncertain,
            CORRECT when !string.IsNullOrWhiteSpace(correction) => ReviewVerdict.Correct,
            _ => ReviewVerdict.Invalid
        };
        if (verdict == ReviewVerdict.Invalid)
        {
            return Invalid(ReviewRejection.InvalidVerdict, "Inconsistent decision.");
        }
        if (verdict == ReviewVerdict.Correct && payload.Evidence.Length == 0)
        {
            return Invalid(ReviewRejection.MissingEvidence, "Correction lacks a quote.");
        }
        if (correction is not null && task.IsChat && validateWidgets?.Invoke(task.Question, correction) == false)
        {
            return Invalid(ReviewRejection.InvalidWidget, "Invalid desktop widget.");
        }
        return new ReviewDecision(verdict, correction, payload.Reason, [.. payload.Evidence]);
    }

    private static ReviewDecision Invalid(ReviewRejection rejection, string reason) =>
        new(ReviewVerdict.Invalid, null, reason, []) { Rejection = rejection };

    private const int MAX_QUOTES = 8;
    private const string APPROVE = "approve";
    private const string CORRECT = "correct";
    private const string UNCERTAIN = "uncertain";
    private static readonly JsonSerializerOptions _json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private static readonly ChatResponseFormat _format = ChatResponseFormat.ForJsonSchema(
        JsonSerializer.SerializeToElement(new
        {
            type = "object",
            additionalProperties = false,
            required = new[] { "verdict", "correction", "reason", "evidence" },
            properties = new
            {
                verdict = new { type = "string", @enum = new[] { APPROVE, CORRECT, UNCERTAIN } },
                correction = new { type = new[] { "string", "null" } },
                reason = new { type = "string" },
                evidence = new
                {
                    type = "array",
                    maxItems = MAX_QUOTES,
                    items = new
                    {
                        type = "object",
                        additionalProperties = false,
                        required = new[] { "id", "quote" },
                        properties = new { id = new { type = "integer" }, quote = new { type = "string" } }
                    }
                }
            }
        }), "review_decision");
}
