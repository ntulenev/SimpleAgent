namespace SimpleAgent.Hosting;

/// <summary>A UTC trigger for a frozen, explicitly reviewed research plan.</summary>
/// <param name="Name">Original task name.</param>
/// <param name="Due">Next scheduled occurrence.</param>
/// <param name="Frequency">Once, daily or weekly.</param>
/// <param name="Priority">Higher priority is served first.</param>
public sealed record WorkSchedule(string Name, DateTimeOffset Due, string Frequency, int Priority)
{
    // The concurrency token is independent of the public trigger value.
    internal string? Stamp { get; init; }

    /// <inheritdoc/>
    public bool Equals(WorkSchedule? other) => other is not null && Name == other.Name
        && Due == other.Due && Frequency == other.Frequency && Priority == other.Priority;

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Name, Due, Frequency, Priority);

    internal void Validate()
    {
        WorkItem.ValidateName(Name);
        if (!Frequencies.Contains(Frequency) || Priority is < 0 or > MAX_PRIORITY)
        {
            throw new ArgumentException("Choose once, daily or weekly and priority 0 through 9.");
        }
    }

    internal DateTimeOffset? Next(DateTimeOffset now)
    {
        if (Frequency == ONCE)
        {
            return null;
        }
        var period = Frequency == WEEKLY ? TimeSpan.FromDays(WEEK) : TimeSpan.FromDays(1);
        return Due.AddTicks(checked(((now - Due).Ticks / period.Ticks + 1) * period.Ticks));
    }

    internal static IReadOnlyList<string> Frequencies { get; } = Array.AsReadOnly<string>([ONCE, DAILY, WEEKLY]);

    internal const string DEFAULT_FREQUENCY = ONCE;
    private const string ONCE = "once";
    private const string DAILY = "daily";
    private const string WEEKLY = "weekly";
    private const int WEEK = 7;
    private const int MAX_PRIORITY = 9;
}
