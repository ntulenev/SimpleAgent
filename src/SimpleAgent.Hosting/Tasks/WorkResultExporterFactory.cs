namespace SimpleAgent.Hosting;

/// <summary>Creates a default service for callers outside a configured host.</summary>
internal static class WorkResultExporterFactory
{
    internal static IWorkResultExporter Create() => new WorkResultExporter();
}
