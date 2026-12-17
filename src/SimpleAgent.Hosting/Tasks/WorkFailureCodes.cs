namespace SimpleAgent.Hosting;

/// <summary>Stable diagnostic categories persisted for failed runs.</summary>
internal static class WorkFailureCodes
{
    internal const string EXECUTION_FAILURE = "execution_failure";
    internal const string INPUT_FAILURE = "input_failure";
    internal const string INTERRUPTED = "interrupted";
    internal const string INVALID_DATA = "invalid_data";
    internal const string MISSING_USAGE = "missing_usage";
    internal const string TIMEOUT = "timeout";
    internal const string TRANSPORT = "transport";
    internal const string UNRESOLVED_CHECKPOINT = "unresolved_checkpoint";
}
