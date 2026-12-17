namespace SimpleAgent.Hosting;

/// <summary>Pairs a routing decision with the exact check result that selected it.</summary>
/// <param name="Action">Next operation.</param>
/// <param name="Finding">Original finding from this validation pass.</param>
internal sealed record WorkDecision(WorkAction Action, WorkFinding Finding)
{
    internal string Reason => Finding.Message;
}
