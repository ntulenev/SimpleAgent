namespace SimpleAgent.Hosting;

/// <summary>Identifies a failed planning rule without recording the model response.</summary>
/// <param name="Code">Stable rule identifier.</param>
/// <param name="Step">One-based step in the complete plan when known.</param>
public sealed record WorkPlanIssue(string Code, int? Step)
{
    internal static InvalidDataException Invalid(string code, string message, int? step = null)
    {
        var error = new InvalidDataException(message);
        error.Data[typeof(WorkPlanIssue)] = new WorkPlanIssue(code, step);
        return error;
    }

    internal static WorkPlanIssue From(Exception error)
    {
        if (error.Data[typeof(WorkPlanIssue)] is WorkPlanIssue issue)
        {
            return issue;
        }
        return error is System.Text.Json.JsonException json
            ? new(WorkPlanIssueCodes.PLAN_JSON, null) { Line = json.LineNumber, Byte = json.BytePositionInLine }
            : new(error is ArgumentException ? WorkPlanIssueCodes.PLAN_STEPS : WorkPlanIssueCodes.INVALID_PLAN, null);
    }

    /// <summary>Gets the message count for malformed or ambiguous model output.</summary>
    public int? Messages { get; init; }
    /// <summary>Gets the content block count across those messages.</summary>
    public int? Blocks { get; init; }
    /// <summary>Gets the zero-based line of a JSON error after removing the optional outer fence.</summary>
    public long? Line { get; init; }
    /// <summary>Gets the zero-based UTF-8 byte position within the line when supplied by the parser.</summary>
    public long? Byte { get; init; }
}
