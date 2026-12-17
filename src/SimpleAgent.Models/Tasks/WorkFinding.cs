using SimpleAgent.Models.Tasks;

namespace SimpleAgent.Hosting;

/// <summary>Separates validation routing and evidence identity from user-facing wording.</summary>
/// <param name="Message">Explanation preserved in task history.</param>
/// <param name="Kind">Stable reason used for routing.</param>
/// <param name="Reference">Required calculation input when the selected row is unsuitable.</param>
internal sealed record WorkFinding(string Message, WorkFindingKind Kind = WorkFindingKind.Repair,
    FactId? Reference = null);
