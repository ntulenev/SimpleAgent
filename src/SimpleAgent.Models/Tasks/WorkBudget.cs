namespace SimpleAgent.Hosting;

/// <summary>Computes the remaining whole-task allowance from the latest committed charges.</summary>
internal readonly record struct WorkBudget
{
    internal WorkBudget(int requestLimit, int requests, long tokenLimit, long tokens, int toolLimit, int tools)
    {
        Tools = Math.Max(0, toolLimit - tools);
        Requests = requestLimit - requests;
        Tokens = tokenLimit - tokens;
    }

    internal static int ToolLimit(int limit, int? policy) => Math.Min(limit, policy ?? limit);

    internal bool CanContinue(bool missingUsage, TimeSpan elapsed, int minutes) =>
        !missingUsage && Requests > 0 && Tokens > 0 && elapsed < TimeSpan.FromMinutes(minutes);

    internal int Tools { get; }
    internal int Requests { get; }
    internal long Tokens { get; }
}
