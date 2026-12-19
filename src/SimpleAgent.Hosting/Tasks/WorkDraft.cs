namespace SimpleAgent.Hosting;

/// <summary>A pending step preserved for review without adding it to the completed results.</summary>
/// <param name="Answer">Proposed Markdown content.</param>
/// <param name="Evidence">Sources and claims from this attempt.</param>
/// <param name="Reason">Local check that prevented publication.</param>
public sealed record WorkDraft(string Answer, WorkEvidence Evidence, string Reason)
{
    /// <summary>Gets the critique of this specific rejected report, if reviewed.</summary>
    public ResearchReview? Critique { get; init; }

    /// <summary>Gets structured correction details for the rejected document, if applicable.</summary>
    public WorkRepair? Issue { get; init; }
}
