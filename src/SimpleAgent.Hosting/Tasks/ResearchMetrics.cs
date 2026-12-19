namespace SimpleAgent.Hosting;

/// <summary>Comparable observed quality, resource use and active time for one research run.</summary>
/// <param name="Published">Whether the report passed both independent reviews and was committed.</param>
/// <param name="Supported">Questions with supported findings.</param>
/// <param name="Questions">Total investigative questions.</param>
/// <param name="Requests">Attempted model calls across retries.</param>
/// <param name="Tools">Observed tool attempts, including local calculations.</param>
/// <param name="Tokens">Provider-reported usage, absent if any attempt lacks usage.</param>
/// <param name="EstimatedUsd">Estimated cost if all calls were priced.</param>
/// <param name="Elapsed">Active wall time excluding waits between attempts.</param>
public sealed record ResearchMetrics(bool Published, int Supported, int Questions, int Requests, int Tools,
    long? Tokens, decimal? EstimatedUsd, TimeSpan Elapsed)
{
    internal static ResearchMetrics? Measure(WorkItem item)
    {
        if (item.Coverage is not { } coverage)
        {
            return null;
        }
        bool published = item.State == WorkState.Completed && item.Review?.Ready == true
            && item.Critique?.Ready == true;
        bool measured = !item.MissingUsage && item.Timeline.Length == item.Requests
            && item.Timeline.All(row => row.Total.HasValue);
        return new ResearchMetrics(published, coverage.Supported.Length, item.Questions.Length,
            item.Requests, item.Tools, measured ? item.Tokens : null, item.EstimatedUsd, item.Elapsed);
    }
}
