using SimpleAgent.Hosting;
using SimpleAgent.Models.Teams;

namespace SealBot;

/// <summary>One control role or worker assignment in the saved team dashboard.</summary>
/// <param name="Title">Role with its one-based step when assigned.</param>
/// <param name="Status">Current phase or decision.</param>
/// <param name="Detail">Approved instructions and prerequisites.</param>
/// <param name="Route">Pinned provider and model.</param>
/// <param name="Usage">Aggregate observed charges and elapsed model time.</param>
/// <param name="Calls">Tool attempts in request order.</param>
/// <param name="Result">Committed answer or assessment.</param>
internal sealed record AgentRow(string Title, string Status, string Detail, string Route, string Usage,
    string Calls, string Result)
{
    internal static string Summary(WorkItem item)
    {
        if (item.Metrics is not { } metrics)
        {
            return string.Empty;
        }
        string progress = $"{item.Results.Length}/{item.Steps.Length} steps accepted";
        string coverage = $"{metrics.Supported}/{metrics.Questions} questions supported";
        string decision = item.Approval is { } approval ? $"Approval pending · {approval.Tool}"
            : item.Question ?? item.Error ?? item.State.ToString();
        return $"{progress} · {coverage} · {metrics.Elapsed.TotalSeconds:N1}s\n{decision}";
    }

    internal static IEnumerable<AgentRow> ForTask(WorkItem item)
    {
        yield return new AgentRow("Supervisor", item.State.ToString(), "Local dispatch and budget checks",
            string.Empty, string.Empty, string.Empty, string.Empty);
        yield return Control(item, AgentRole.Planner, item.Steps.IsEmpty ? null : "Plan available");
        var results = item.AgentResults;
        foreach (var assignment in item.Assignments)
        {
            int step = assignment.Id.Step;
            if (assignment.Role == AgentRole.Writer)
            {
                yield return Control(item, AgentRole.Verifier, item.Review?.Assessment);
            }
            var completed = results.FirstOrDefault(entry => entry.Assignment.Id == assignment.Id);
            var requests = item.Timeline.Where(row => row.Role == assignment.Role && row.Step == step).ToArray();
            string status = completed is not null ? "Accepted"
                : item.Buffered.Any(entry => entry.Evidence.Step == step) ? "Awaiting validation"
                : step == item.Results.Length + 1 && item.Approval is not null ? "Awaiting approval"
                : !item.Active && step == item.Results.Length + 1 ? item.State.ToString()
                : item.Active && requests.LastOrDefault() is { Duration: null } ? "Running"
                : assignment.Dependencies.Any(id => id.Step > results.Length) ? "Blocked" : "Pending";
            string detail = assignment.Instruction;
            if (!assignment.Dependencies.IsEmpty)
            {
                detail += "\nDepends on " + string.Join(", ", assignment.Dependencies.Select(id => id.Step));
            }
            string result = completed?.Answer ?? string.Empty;
            if (completed is not null && !completed.Sources.IsEmpty)
            {
                result += "\nSources · " + string.Join(", ", completed.Sources.Select(id => id.Value));
            }
            string title = $"{step} · {assignment.Role}";
            if (item.Evidence.Any(entry => entry.Step == step && entry.LocalCalculation))
            {
                yield return new AgentRow(title, status, detail, "Local calculation", "1 tool",
                    SimpleAgent.Models.Tools.ToolNames.CALCULATOR, result);
                continue;
            }
            yield return Describe(item, assignment.Role, requests, title, status, detail, result);
        }
        var critique = item.Critique ?? item.PendingDraft?.Critique;
        yield return Control(item, AgentRole.Critic, critique?.Assessment);
    }

    private static AgentRow Control(WorkItem item, AgentRole role, string? result)
    {
        var requests = item.Timeline.Where(row => row.Role == role).ToArray();
        bool rejected = role == AgentRole.Verifier && item.Review is { Ready: false }
            || role == AgentRole.Critic && item.PendingDraft?.Critique is { Ready: false };
        string status = rejected ? "Needs review" : result is not null ? "Complete"
            : requests.Length == 0 ? "Pending"
            : item.Active && requests[^1].Duration is null ? "Running" : "Attempted";
        return Describe(item, role, requests, role.ToString(), status, string.Empty, result ?? string.Empty);
    }

    private static AgentRow Describe(WorkItem item, AgentRole role, IReadOnlyList<WorkRequest> entries,
        string title, string status, string detail, string result)
    {
        var route = item.AgentRoutes.FirstOrDefault(entry => entry.Role == role);
        string model = $"{route?.Provider ?? item.Provider} · {route?.Model ?? item.Model}";
        string tokens = entries.All(row => row.Total.HasValue) ? $"{entries.Sum(row => row.Total):N0}" : "unknown";
        string timing = $"{entries.Sum(row => row.Duration?.TotalSeconds ?? 0):N1}s";
        string calls = string.Join(" → ", entries.SelectMany(row => row.ToolNames));
        string usage = $"{entries.Count} requests · {tokens} tokens · {entries.Sum(row => row.Tools)} tools";
        if (entries.Any(row => row.ToolErrors > 0))
        {
            usage += $" · {entries.Sum(row => row.ToolErrors)} failed";
        }
        if (entries.Count > 0 && entries.All(row => row.EstimatedUsd.HasValue))
        {
            usage += " · " + TaskEvidenceView.Cost(entries.Sum(row => row.EstimatedUsd));
        }
        return new AgentRow(title, status, detail, model, $"{usage} · {timing}", calls, result);
    }
}
