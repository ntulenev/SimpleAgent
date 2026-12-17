namespace SimpleAgent.Hosting;

/// <summary>Next operation selected by local validation of a step draft.</summary>
internal enum WorkAction
{
    Accept,
    Review,
    Repair,
    Replan
}
